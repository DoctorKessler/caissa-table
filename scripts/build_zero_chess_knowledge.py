"""Build Zero's general chess reference index from owner-provided sources.

Reads lore/zero/chess-sources/*.md and writes lore/zero/chess-knowledge.json.
Only chess reference sections are included; teaching system instructions and
external reading lists remain in the source sheets. Run --check to detect drift.
"""
from __future__ import annotations
import argparse
import hashlib
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SOURCES = [("essential", "ESSENTIAL_CHESS_KNOWLEDGE.md"), ("advanced", "ADVANCED_CHESS_GUIDE.md"),
           ("prologue", "PROLOGUE_CHESS_REFERENCE.md")]
SOURCE_DIR = ROOT / "lore" / "zero" / "chess-sources"
OUTPUT = ROOT / "lore" / "zero" / "chess-knowledge.json"


def build() -> dict:
    passages = []
    sources = []
    for source_id, name in SOURCES:
        raw = (SOURCE_DIR / name).read_bytes()
        text = raw.decode("utf-8-sig")
        sources.append({"id": source_id, "file": name, "sha256": hashlib.sha256(raw).hexdigest()})
        include = False
        heading = ""
        current = []
        counter = 0

        def flush():
            nonlocal counter, current
            body = " ".join(current).strip()
            current = []
            if not include or not body:
                return
            body = re.sub(r"\s+", " ", body)
            # Long sections are kept in bounded chunks, with section headings for context.
            while body:
                if len(body) > 600:
                    split = body.rfind(" ", 0, 600)
                    split = split if split > 200 else 600
                else:
                    split = len(body)
                chunk, body = body[:split].strip(), body[split:].strip()
                counter += 1
                passages.append({"id": f"{source_id}-{counter:04}", "source": source_id,
                                 "heading": heading, "text": chunk})

        for line in text.splitlines():
            line = line.strip()
            if line.startswith("## "):
                flush()
                title = line[3:].strip()
                include = (True if source_id == "prologue" else
                           bool(re.match(r"[1-8]\. ", title)) if source_id == "essential" else
                           bool(re.match(r"[A-I]\. ", title)))
                heading = title
            elif line.startswith("### ") and not line.startswith("#### "):
                flush()
                heading = line[4:].strip()
            elif not line or line == "---":
                flush()
            elif line.startswith(("- ", "| ")):
                flush()
                if not re.match(r"\|\s*:?-+", line):
                    current.append(line)
                flush()
            else:
                current.append(line)
        flush()
    return {"schema": "caissa/chess-reference/v1", "sources": sources, "passages": passages}


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="Exit nonzero if the existing index differs")
    parser.add_argument("--json", action="store_true", help="Print a machine-readable count and status")
    args = parser.parse_args(argv)
    result = build()
    output = json.dumps(result, ensure_ascii=False, indent=2) + "\n"
    ok = not args.check or (OUTPUT.is_file() and OUTPUT.read_text(encoding="utf-8") == output)
    if not args.check:
        OUTPUT.parent.mkdir(parents=True, exist_ok=True)
        OUTPUT.write_text(output, encoding="utf-8", newline="\n")
    print(json.dumps({"ok": ok, "passages": len(result["passages"]), "output": str(OUTPUT)}) if args.json
          else f"{'ready' if ok else 'stale'}: {len(result['passages'])} passages: {OUTPUT}")
    return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
