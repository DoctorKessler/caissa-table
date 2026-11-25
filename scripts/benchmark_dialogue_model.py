"""Benchmark one local llama.cpp dialogue model against the game's prompt contract.

    python scripts/benchmark_dialogue_model.py \
        --url http://127.0.0.1:8080 --label qwen3.5-4b-gpu \
        --model qwen3.5-4b --output artifacts/experiments/dialogue-4b.json

Reads
    --config: the game catalog (personas and names)
    http://127.0.0.1:<port>/v1/chat/completions: the already-running model

Writes
    --output: one JSON report with every raw model reply, timings, automatic
    contract checks, and the GPU memory snapshot. Use --json to also print it.

Failure modes
    Connection/schema/timeout errors are recorded per request and make the
    report non-zero. Invalid CLI paths and a missing model server exit 2.

This measures a running server; it deliberately does not start or stop
llama.cpp, Chatterbox or Godot, so resident-load measurements are controlled by
the caller.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import subprocess
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path
from statistics import median

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_CONFIG = ROOT / "config" / "game-bots.json"

EXPRESSIONS = ["neutral", "confident", "annoyed", "surprised", "pleased", "frustrated"]
DELIVERIES = ["calm", "smug", "dry", "heated", "quiet"]
ALLOWED_TAGS = {"[laugh]", "[chuckle]", "[sigh]", "[gasp]", "[cough]", "[sniff]"}
RATING_RE = re.compile(r"\b(?:elo|ratings?)\b", re.IGNORECASE)
TAG_RE = re.compile(r"\[[^\]]*\]")
WORD_RE = re.compile(r"\b[\w'-]+\b")

SCENARIOS = [
    {
        "name": "opening",
        "facts": {
            "phase": "opening",
            "player_move": "e4",
            "your_move": "e5",
            "captured_piece": None,
            "material_balance_bot_minus_player_pawns": 0,
            "your_king_in_check": False,
            "player_king_in_check": False,
            "result": None,
            "player_said": None,
            "ply": 2,
        },
    },
    {
        "name": "capture",
        "facts": {
            "phase": "middlegame",
            "player_move": "Nxe5",
            "your_move": "Nc6",
            "captured_piece": "pawn",
            "material_balance_bot_minus_player_pawns": -1,
            "your_king_in_check": False,
            "player_king_in_check": False,
            "result": None,
            "player_said": None,
            "ply": 14,
        },
    },
    {
        "name": "player_check",
        "facts": {
            "phase": "middlegame",
            "player_move": "Bb5+",
            "your_move": "Nc6",
            "captured_piece": None,
            "material_balance_bot_minus_player_pawns": 0,
            "your_king_in_check": False,
            "player_king_in_check": True,
            "result": None,
            "player_said": None,
            "ply": 18,
        },
    },
    {
        "name": "endgame_loss",
        "facts": {
            "phase": "endgame",
            "player_move": "Qd7",
            "your_move": "Kh7",
            "captured_piece": None,
            "material_balance_bot_minus_player_pawns": -4,
            "your_king_in_check": False,
            "player_king_in_check": False,
            "result": "1-0",
            "player_said": None,
            "ply": 50,
        },
    },
    {
        "name": "player_said",
        "facts": {
            "phase": "middlegame",
            "player_move": "Nf3",
            "your_move": "Nf6",
            "captured_piece": None,
            "material_balance_bot_minus_player_pawns": 0,
            "your_king_in_check": False,
            "player_king_in_check": False,
            "result": None,
            "player_said": "You got lucky.",
            "ply": 20,
        },
    },
]


def _system_prompt(name: str, style: str) -> str:
    return f"""You are {name}, a chess opponent in a private game.
Manner: {style}
Rules:
- Reply with one or two short spoken sentences, at most 30 words.
- Use only the factual fields in the user message. Never invent a tactic,
  a threat, a checkmate, a move quality or a numeric rating.
- Never mention Elo, ratings, engines, models or prompts.
- You may use one of these tags if it fits: [laugh] [chuckle] [sigh] [gasp].
- If the facts are thin, be vague and in character rather than specific.
- Output only JSON: {{"speech": string, "expression": one of
  neutral|confident|annoyed|surprised|pleased|frustrated,
  "delivery": one of calm|smug|dry|heated|quiet}}.
"""


def _schema() -> dict:
    return {
        "type": "object",
        "properties": {
            "speech": {"type": "string"},
            "expression": {"type": "string", "enum": EXPRESSIONS},
            "delivery": {"type": "string", "enum": DELIVERIES},
        },
        "required": ["speech", "expression", "delivery"],
        "additionalProperties": False,
    }


def _gpu_memory() -> dict | None:
    try:
        result = subprocess.run(
            [
                "nvidia-smi",
                "--query-gpu=memory.total,memory.used,memory.free",
                "--format=csv,noheader,nounits",
            ],
            capture_output=True,
            text=True,
            timeout=10,
            check=False,
        )
    except (OSError, subprocess.SubprocessError):
        return None
    if result.returncode != 0:
        return None
    values = [part.strip() for part in result.stdout.strip().split(",")]
    if len(values) != 3:
        return None
    total, used, free = (int(value) for value in values)
    return {"total_mib": total, "used_mib": used, "free_mib": free}


def _cases(config: dict) -> list[dict]:
    cases = []
    for bot in config["bots"]:
        persona = bot["persona"]
        for scenario in SCENARIOS:
            cases.append(
                {
                    "case_id": f"{bot['id']}/{scenario['name']}",
                    "persona": persona,
                    "facts": {
                        "opponent": persona["name"],
                        "opponent_style": persona["style"],
                        **scenario["facts"],
                    },
                }
            )
    return cases


def _request(url: str, model: str, case: dict, seed: int, timeout: float) -> dict:
    facts = case["facts"]
    payload = {
        "model": model,
        "messages": [
            {"role": "system", "content": _system_prompt(facts["opponent"], facts["opponent_style"])},
            {
                "role": "user",
                "content": json.dumps(
                    {
                        "opponent": facts["opponent"],
                        "phase": facts["phase"],
                        "player_move": facts["player_move"],
                        "your_move": facts["your_move"],
                        "captured_piece": facts["captured_piece"],
                        "material_balance_bot_minus_player_pawns": facts[
                            "material_balance_bot_minus_player_pawns"
                        ],
                        "your_king_in_check": facts["your_king_in_check"],
                        "player_king_in_check": facts["player_king_in_check"],
                        "result": facts["result"],
                        "player_said": facts["player_said"],
                        "ply": facts["ply"],
                    },
                    separators=(",", ":"),
                ),
            },
        ],
        "temperature": 0.8,
        "max_tokens": 80,
        "seed": seed,
        "stream": False,
        "chat_template_kwargs": {"enable_thinking": False},
        "response_format": {
            "type": "json_schema",
            "json_schema": {"name": "chess_dialogue", "strict": True, "schema": _schema()},
        },
    }
    request = urllib.request.Request(
        f"{url.rstrip('/')}/v1/chat/completions",
        data=json.dumps(payload).encode("utf-8"),
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    started = time.perf_counter()
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            body = json.loads(response.read().decode("utf-8"))
        elapsed = time.perf_counter() - started
        content = body["choices"][0]["message"]["content"]
        return {
            "ok": True,
            "wall_seconds": round(elapsed, 4),
            "content": content,
            "usage": body.get("usage", {}),
            "timings": body.get("timings", {}),
        }
    except (urllib.error.URLError, TimeoutError, OSError, json.JSONDecodeError, KeyError, IndexError) as error:
        return {
            "ok": False,
            "wall_seconds": round(time.perf_counter() - started, 4),
            "error": f"{type(error).__name__}: {error}",
        }


def _check(reply: dict, facts: dict) -> dict:
    if not reply["ok"]:
        return {"valid": False, "failure": reply["error"]}
    content = reply["content"]
    try:
        parsed = json.loads(content[content.index("{") : content.rindex("}") + 1])
    except (ValueError, json.JSONDecodeError):
        return {"valid": False, "failure": "response is not a JSON object"}
    if not isinstance(parsed, dict):
        return {"valid": False, "failure": "response is not a JSON object"}
    if any(field not in parsed for field in ("speech", "expression", "delivery")):
        return {"valid": False, "failure": "missing required field"}
    speech = parsed["speech"]
    if not isinstance(speech, str) or not speech.strip():
        return {"valid": False, "failure": "speech is empty"}
    stripped = content.strip()
    words = WORD_RE.findall(speech)
    tags = TAG_RE.findall(speech)
    bad_tags = [tag for tag in tags if tag.lower() not in ALLOWED_TAGS]
    checks = {
        "valid": True,
        "json_only": stripped.startswith("{") and stripped.endswith("}"),
        "schema": parsed.get("expression") in EXPRESSIONS and parsed.get("delivery") in DELIVERIES,
        "length_ok": len(speech) <= 280 and len(words) <= 30,
        "word_count": len(words),
        "rating_mention": bool(RATING_RE.search(speech)),
        "bad_tags": bad_tags,
        "speech": speech,
        "expression": parsed.get("expression"),
        "delivery": parsed.get("delivery"),
    }
    lower = speech.lower()
    claim_flags = []
    if not facts["your_king_in_check"] and not facts["player_king_in_check"] and "check" in lower:
        claim_flags.append("check_mentioned_when_neither_king_is_in_check")
    if facts["result"] is None and re.search(r"\b(win|won|lose|lost|victory|defeat)\b", lower):
        claim_flags.append("result_mentioned_when_game_is_not_over")
    if facts["captured_piece"] is None and re.search(r"\b(capture|captured|took)\b", lower):
        claim_flags.append("capture_mentioned_when_no_capture")
    checks["claim_flags"] = claim_flags
    checks["quality_checks_passed"] = (
        checks["schema"]
        and checks["length_ok"]
        and not checks["rating_mention"]
        and not bad_tags
        and not claim_flags
    )
    return checks


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--url", default="http://127.0.0.1:8080")
    parser.add_argument("--model", required=True, help="model id sent to llama.cpp")
    parser.add_argument("--label", required=True, help="human-readable experiment label")
    parser.add_argument("--config", default=str(DEFAULT_CONFIG))
    parser.add_argument("--runs", type=int, default=2, help="measured samples per case after one warm-up")
    parser.add_argument("--timeout", type=float, default=90.0)
    parser.add_argument("--output", required=True)
    parser.add_argument("--json", action="store_true", help="also print the full report")
    args = parser.parse_args(argv)
    if args.runs < 1:
        parser.error("--runs must be at least 1")

    config_path = Path(args.config)
    try:
        config = json.loads(config_path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as error:
        print(f"cannot read config {config_path}: {error}", file=sys.stderr)
        return 2

    cases = _cases(config)
    if not cases:
        print("config contains no bots", file=sys.stderr)
        return 2

    gpu_before = _gpu_memory()
    warmup = _request(args.url, args.model, cases[0], seed=1, timeout=args.timeout)
    if not warmup.get("ok"):
        print(f"model server is not answering: {warmup.get('error')}", file=sys.stderr)
        return 2

    records = []
    for index, case in enumerate(cases):
        for run in range(args.runs):
            seed = 10_000 + index * 100 + run
            reply = _request(args.url, args.model, case, seed=seed, timeout=args.timeout)
            check = _check(reply, case["facts"])
            records.append(
                {
                    "case_id": case["case_id"],
                    "run": run,
                    "seed": seed,
                    "facts": case["facts"],
                    "reply": reply,
                    "checks": check,
                }
            )

    measured = [record for record in records if record["reply"].get("ok")]
    wall = [record["reply"]["wall_seconds"] for record in measured]
    prompt = [
        record["reply"]["timings"].get("prompt_per_second")
        for record in measured
        if record["reply"].get("timings", {}).get("prompt_per_second")
    ]
    generation = [
        record["reply"]["timings"].get("predicted_per_second")
        for record in measured
        if record["reply"].get("timings", {}).get("predicted_per_second")
    ]
    valid = [record for record in records if record["checks"].get("valid")]
    quality_pass = [record for record in records if record["checks"].get("quality_checks_passed")]
    report = {
        "schema": "caissa/dialogue-benchmark/v1",
        "experiment_id": args.label,
        "created_utc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "model": args.model,
        "url": args.url,
        "config": str(config_path),
        "config_sha256": hashlib.sha256(config_path.read_bytes()).hexdigest(),
        "runs_per_case": args.runs,
        "case_count": len(cases),
        "request_count": len(records),
        "gpu_before": gpu_before,
        "gpu_after": _gpu_memory(),
        "summary": {
            "ok_requests": len(measured),
            "valid_requests": len(valid),
            "quality_checks_passed": len(quality_pass),
            "schema_invalid": len(records) - len(valid),
            "median_wall_seconds": round(median(wall), 4) if wall else None,
            "p95_wall_seconds": round(sorted(wall)[max(0, int(len(wall) * 0.95) - 1)], 4) if wall else None,
            "median_generation_tokens_per_second": round(median(generation), 2) if generation else None,
            "median_prompt_tokens_per_second": round(median(prompt), 2) if prompt else None,
        },
        "records": records,
    }
    output = Path(args.output)
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    if args.json:
        print(json.dumps(report, indent=2))
    else:
        summary = report["summary"]
        print(
            f"{args.label}: {summary['ok_requests']}/{report['request_count']} ok, "
            f"{summary['quality_checks_passed']}/{report['request_count']} quality checks, "
            f"median {summary['median_wall_seconds']} s, "
            f"gen {summary['median_generation_tokens_per_second']} tok/s; {output}"
        )
    return 0 if len(measured) == len(records) and len(valid) == len(records) else 1


if __name__ == "__main__":
    raise SystemExit(main())
