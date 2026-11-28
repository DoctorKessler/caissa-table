"""Download and verify the pinned local AI runtime and model.

Assets are large and gitignored; this script is the only supported way to fetch
them. The llama.cpp CUDA, CUDA-runtime and CPU archives are pinned by byte size
and SHA-256 and are verified before extraction. It writes a manifest beside each
asset with the exact URL, byte size and SHA-256 so the lab can reproduce the
install and the ledger can cite it. A changed download aborts before extraction
or manifest write; it never becomes trusted merely because it arrived at the
expected path.

    python scripts/setup_ai.py --all        # llama.cpp + dialogue and memory models + verify
    python scripts/setup_ai.py --verify     # hash what is already installed
    python scripts/setup_ai.py --llama --force

Contracts
    Downloads to tools/llama.cpp/ and models/.
    Exits 0 only when every requested artifact exists and matches its pin.
    Never prints or needs a token; the HF model is public.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import sys
import urllib.request
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / "tools" / "llama.cpp"
MODELS = ROOT / "models"

LLAMA_TAG = "b12651"
LLAMA_BASE = f"https://github.com/ggml-org/llama.cpp/releases/download/{LLAMA_TAG}"
LLAMA_ASSETS = {
    "llama-cuda.zip": {
        "url": f"{LLAMA_BASE}/llama-{LLAMA_TAG}-bin-win-cuda-12.4-x64.zip",
        "bytes": 358_031_654,
        "sha256": "1a6c090f76fab41260b5b7597c6fb1add1fad2efaac692ae2673a22366220a29",
        "dest": "",
    },
    "cudart.zip": {
        "url": f"{LLAMA_BASE}/cudart-llama-bin-win-cuda-12.4-x64.zip",
        "bytes": 391_443_627,
        "sha256": "8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6",
        "dest": "",
    },
    "llama-cpu.zip": {
        "url": f"{LLAMA_BASE}/llama-{LLAMA_TAG}-bin-win-cpu-x64.zip",
        "bytes": 25_096_571,
        "sha256": "b2d794fa7587aba29f654d717ff9b73e31caeabf50a7766692903008bbe0855d",
        "dest": "cpu",
    },
}

if __package__:
    from . import windows_semantic_memory as semantic_memory
else:
    import windows_semantic_memory as semantic_memory

MODEL_REPO = "ggml-org/Qwen3.5-4B-GGUF"
MODEL_REVISION = "8d43d974efc48399cb58957ad49c8b26bf5a109c"
MODEL_FILE = "Qwen3.5-4B-Q4_K_M.gguf"
MODEL_URL = f"https://huggingface.co/{MODEL_REPO}/resolve/{MODEL_REVISION}/{MODEL_FILE}"
MODEL_BYTES = 3_032_091_584
MODEL_SHA256 = "217002fa8008ef4fc6d548353a3aebef055a96e6ff8e0e2c0953ef8254a89c14"


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(8 * 1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def verify_archive(
    archive: Path, *, name: str, expected_bytes: int, expected_sha256: str
) -> tuple[int, str]:
    """Return (bytes, sha256) only when a downloaded archive matches its pin."""
    size = archive.stat().st_size
    if size != expected_bytes:
        raise SystemExit(
            f"{name} size mismatch: {size} != {expected_bytes}; refusing to extract"
        )
    digest = sha256(archive)
    if digest != expected_sha256:
        raise SystemExit(
            f"{name} sha256 mismatch: {digest} != {expected_sha256}; refusing to extract"
        )
    return size, digest


def download(url: str, target: Path) -> None:
    target.parent.mkdir(parents=True, exist_ok=True)
    temporary = target.with_suffix(target.suffix + ".part")
    print(f"downloading {url}\n  -> {target}", flush=True)
    request = urllib.request.Request(url, headers={"User-Agent": "caissa-setup/1.0"})
    with urllib.request.urlopen(request) as response, temporary.open("wb") as handle:
        total = int(response.headers.get("Content-Length") or 0)
        done = 0
        next_report = 0
        while True:
            chunk = response.read(8 * 1024 * 1024)
            if not chunk:
                break
            handle.write(chunk)
            done += len(chunk)
            if done >= next_report:
                part = f"{done / 1048576:.0f} MiB"
                if total:
                    part += f" / {total / 1048576:.0f} MiB"
                print(f"  {part}", flush=True)
                next_report = done + 128 * 1024 * 1024
    temporary.replace(target)


def install_llama(force: bool) -> None:
    TOOLS.mkdir(parents=True, exist_ok=True)
    verified = []
    for local_name, pin in LLAMA_ASSETS.items():
        archive = TOOLS / local_name
        if force or not archive.is_file():
            download(pin["url"], archive)
        size, digest = verify_archive(
            archive,
            name=local_name,
            expected_bytes=pin["bytes"],
            expected_sha256=pin["sha256"],
        )
        verified.append((local_name, pin, archive, size, digest))

    records = []
    for local_name, pin, archive, size, digest in verified:
        destination = TOOLS / pin.get("dest", "")
        destination.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(archive) as zf:
            zf.extractall(destination)
        records.append(
            {
                "asset": local_name,
                "url": pin["url"],
                "bytes": size,
                "sha256": digest,
                "expected_bytes": pin["bytes"],
                "expected_sha256": pin["sha256"],
                "dest": pin.get("dest") or ".",
                "verified": True,
            }
        )
        print(f"verified and extracted {local_name}", flush=True)

    server = TOOLS / "llama-server.exe"
    cpu_server = TOOLS / "cpu" / "llama-server.exe"
    if not server.is_file():
        raise SystemExit("GPU llama-server.exe was not found after extraction")
    if not cpu_server.is_file():
        raise SystemExit("CPU llama-server.exe was not found after extraction")

    manifest = {
        "schema": "caissa/llama-cpp/v1",
        "tag": LLAMA_TAG,
        "runtime": "cuda-12.4 + cpu",
        "server": str(server.relative_to(ROOT)),
        "cpu_server": str(cpu_server.relative_to(ROOT)),
        "backends": ["cuda", "cpu"],
        "verification": "size and sha256 checked before extraction",
        "assets": records,
    }
    (TOOLS / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print(f"llama.cpp ready: {server}")


def install_model(force: bool) -> None:
    MODELS.mkdir(parents=True, exist_ok=True)
    target = MODELS / "qwen3.5-4b-q4_k_m.gguf"
    if force or not target.is_file():
        download(MODEL_URL, target)

    size = target.stat().st_size
    if size != MODEL_BYTES:
        raise SystemExit(f"model size mismatch: {size} != {MODEL_BYTES}")
    digest = sha256(target)
    if digest != MODEL_SHA256:
        raise SystemExit(f"model hash mismatch: {digest} != {MODEL_SHA256}")

    manifest = {
        "schema": "caissa/model/v1",
        "repo": MODEL_REPO,
        "revision": MODEL_REVISION,
        "file": target.name,
        "bytes": size,
        "sha256": digest,
        "license": "Apache-2.0",
        "quantization": "Q4_K_M",
        "role": "text-only dialogue; non-thinking; never chooses moves",
    }
    (MODELS / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print(f"model ready: {target} ({size} bytes, sha256 verified)")


def install_embedding_model(force: bool) -> None:
    """Download and verify the pinned semantic-memory model."""
    target = MODELS / semantic_memory.MODEL_NAME
    if force or not target.is_file():
        download(semantic_memory.MODEL_URL, target)
    verify_archive(target, name=semantic_memory.MODEL_NAME,
        expected_bytes=semantic_memory.MODEL_BYTES, expected_sha256=semantic_memory.MODEL_SHA256)
    print(f"embedding model ready: {target} (sha256 verified)")


def verify() -> int:
    """Return 0 when every installed artifact and runtime matches its pin."""
    ok = True
    servers = {
        "cuda": TOOLS / "llama-server.exe",
        "cpu": TOOLS / "cpu" / "llama-server.exe",
    }
    for backend, server in servers.items():
        if server.is_file():
            print(f"ok: {backend} server {server}")
        else:
            print(f"missing: {backend} server {server}")
            ok = False

    if all(server.is_file() for server in servers.values()):
        manifest = TOOLS / "manifest.json"
        if manifest.is_file():
            print(f"ok: {manifest}")
            try:
                manifest_data = json.loads(manifest.read_text(encoding="utf-8"))
            except (OSError, json.JSONDecodeError) as error:
                print(f"bad: cannot read {manifest}: {error}")
                ok = False
            else:
                records = {
                    item.get("asset"): item
                    for item in manifest_data.get("assets", [])
                    if isinstance(item, dict)
                }
                for local_name, pin in LLAMA_ASSETS.items():
                    record = records.get(local_name)
                    if (
                        not record
                        or record.get("expected_bytes") != pin["bytes"]
                        or record.get("expected_sha256") != pin["sha256"]
                        or record.get("sha256") != pin["sha256"]
                        or record.get("dest") != (pin.get("dest") or ".")
                        or record.get("verified") is not True
                    ):
                        print(f"bad: {manifest} does not contain the pinned {local_name}")
                        ok = False
        else:
            print("bad: tools/llama.cpp/manifest.json is missing")
            ok = False

    for local_name, pin in LLAMA_ASSETS.items():
        archive = TOOLS / local_name
        if not archive.is_file():
            print(f"missing: {archive}")
            ok = False
            continue
        try:
            size, digest = verify_archive(
                archive,
                name=local_name,
                expected_bytes=pin["bytes"],
                expected_sha256=pin["sha256"],
            )
        except SystemExit as error:
            print(f"bad: {error}")
            ok = False
        else:
            print(f"ok: {local_name} ({size} bytes, sha256 {digest})")

    model = MODELS / "qwen3.5-4b-q4_k_m.gguf"
    if not model.is_file():
        print("missing: models/qwen3.5-4b-q4_k_m.gguf")
        ok = False
    else:
        size = model.stat().st_size
        if size != MODEL_BYTES:
            print(f"bad: model size {size} != {MODEL_BYTES}")
            ok = False
        else:
            digest = sha256(model)
            if digest == MODEL_SHA256:
                print(f"ok: model sha256 {digest}")
            else:
                print(f"bad: model sha256 {digest} != {MODEL_SHA256}")
                ok = False
    embedding_model = MODELS / semantic_memory.MODEL_NAME
    try:
        verify_archive(embedding_model, name=semantic_memory.MODEL_NAME,
            expected_bytes=semantic_memory.MODEL_BYTES, expected_sha256=semantic_memory.MODEL_SHA256)
    except (OSError, SystemExit) as error:
        print(f"bad: embedding model: {error}")
        ok = False
    else:
        print(f"ok: embedding model sha256 {semantic_memory.MODEL_SHA256}")
    return 0 if ok else 1


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--llama", action="store_true", help="install llama.cpp CUDA + CPU runtimes")
    parser.add_argument("--model", action="store_true", help="install the Qwen3.5-4B Q4_K_M GGUF")
    parser.add_argument("--embedding-model", action="store_true", help="install the pinned local memory embedding model")
    parser.add_argument("--verify", action="store_true", help="verify installed assets only")
    parser.add_argument("--all", action="store_true", help="install llama.cpp and the model")
    parser.add_argument("--force", action="store_true", help="re-download even if present")
    args = parser.parse_args(argv)

    if args.verify:
        return verify()

    everything = args.all or not (args.llama or args.model or args.embedding_model)
    if everything or args.llama:
        install_llama(args.force)
    if everything or args.model:
        install_model(args.force)
    if everything or args.embedding_model:
        install_embedding_model(args.force)
    return verify()


if __name__ == "__main__":
    raise SystemExit(main())
