"""Measure local embedding recall on synthetic player statements, without reading player data."""
import argparse
import json
import platform
from pathlib import Path
import statistics
import time
import urllib.request

CASES = [
    ("Batman is my favorite hero", "Which DC character do I like?"),
    ("I really enjoy listening to punk rock", "What kind of music am I into?"),
    ("My dog is named Pepper", "What do I call my pet?"),
    ("I work overnight at the hospital", "Where do I work?"),
    ("I am allergic to peanuts", "Which food can't I eat?"),
    ("I grew up in Detroit", "What city am I from?"),
    ("My sister plays the violin", "What instrument does my sibling play?"),
    ("I prefer coffee without sugar", "How do I take my coffee?"),
    ("I support the Red Wings", "Which hockey team do I follow?"),
    ("I always play chess after dinner", "When do I usually play?"),
]
DISTRACTORS = [
    "Superman is a DC character who can fly.", "My favorite villain is the Joker.",
    "My friend likes Spider-Man comics.", "I think jazz music is relaxing.",
    "My brother listens to classical music.", "My cat is named Luna.",
    "Pepper is a spice I put in soup.", "My friend works at a school.",
    "I often visit the hospital during the day.", "I love eating almonds.",
    "My cousin cannot eat dairy products.", "I visited Chicago last summer.",
    "My father lives in Detroit.", "My sister loves the piano.",
    "My brother plays the guitar.", "I drink tea with sugar.",
    "My friend likes black coffee.", "My favorite baseball team is the Tigers.",
    "The Red Wings play ice hockey.", "I play video games in the morning.",
    "My friend plays chess before breakfast.",
] + [f"In practice game {i}, I considered moving a piece on the board." for i in range(100)]


def embed(url, texts):
    """Return normalized vectors and elapsed seconds from a local llama embeddings endpoint."""
    payload = json.dumps({"input": texts}).encode()
    req = urllib.request.Request(url.rstrip("/") + "/v1/embeddings", payload,
                                 {"Content-Type": "application/json"})
    start = time.perf_counter()
    with urllib.request.urlopen(req, timeout=30) as response:
        result = json.load(response)
    return [item["embedding"] for item in sorted(result["data"], key=lambda item: item["index"])], time.perf_counter() - start


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--url", default="http://127.0.0.1:18082", help="Local embedding server URL")
    parser.add_argument("--json", action="store_true", help="Print a machine-readable report")
    parser.add_argument("--output", help="Write the same machine-readable report to this file")
    parser.add_argument("--model-id", default="unspecified", help="Model identity and version supplied by the operator")
    parser.add_argument("--backend", default="unspecified", help="Embedding server backend supplied by the operator")
    args = parser.parse_args()
    documents = [item[0] for item in CASES] + DISTRACTORS
    vectors = []
    index_seconds = 0.0
    for batch in (documents[i:i + 16] for i in range(0, len(documents), 16)):
        result, elapsed = embed(args.url, batch)
        vectors.extend(result)
        index_seconds += elapsed
    # Warm one request separately; the numbers below are warm query measurements.
    embed(args.url, ["warmup"])
    timings, rank_timings, ranks = [], [], []
    for expected, (_, question) in enumerate(CASES):
        result, elapsed = embed(args.url, [question])
        query = result[0]
        rank_started = time.perf_counter()
        if any(len(vector) != len(query) for vector in vectors):
            raise ValueError("Embedding dimensions differ")
        scores = [sum(a * b for a, b in zip(query, vector)) for vector in vectors]
        rank = sorted(range(len(scores)), key=lambda i: scores[i], reverse=True).index(expected) + 1
        rank_timings.append((time.perf_counter() - rank_started) * 1000)
        timings.append(elapsed * 1000)
        ranks.append(rank)
    report = {"dataset": "synthetic-v1", "cases": len(CASES), "documents": len(documents),
              "dimensions": len(vectors[0]), "index_seconds": round(index_seconds, 4),
              "query_ms_median": round(statistics.median(timings), 2),
              "query_ms_max": round(max(timings), 2), "ranking_ms_median": round(statistics.median(rank_timings), 2),
              "top1": sum(r == 1 for r in ranks), "top3": sum(r <= 3 for r in ranks), "ranks": ranks,
              "processor": platform.processor(), "system": platform.platform(),
              "model_id": args.model_id, "backend": args.backend,
              "note": "Synthetic examples; times are warm and exclude model startup and Zero's answer generation."}
    if args.output:
        target = Path(args.output)
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, indent=2) if args.json else report)


if __name__ == "__main__":
    main()
