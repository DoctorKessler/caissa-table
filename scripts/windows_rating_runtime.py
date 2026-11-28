"""Prepare the pinned Windows rating interpreter and standalone analysis engine."""

from __future__ import annotations

import hashlib
import json
import shutil
import tempfile
import urllib.request
import zipfile
from pathlib import Path

PYTHON_VERSION = "3.14.10"
PYTHON_ARCHIVE = f"python-{PYTHON_VERSION}-embed-amd64.zip"
PYTHON_URL = f"https://www.python.org/ftp/python/{PYTHON_VERSION}/{PYTHON_ARCHIVE}"
PYTHON_SHA256 = "90905e64a840557d8c1bc4f5b74db3d7ee85e3ffb217611cac1c7813acea4159"

STOCKFISH_VERSION = "19"
STOCKFISH_ARCHIVE = "stockfish-windows-x86-64-universal.zip"
STOCKFISH_URL = (
    f"https://github.com/official-stockfish/Stockfish/releases/download/sf_19/{STOCKFISH_ARCHIVE}"
)
STOCKFISH_SHA256 = "3c8bf1f9ea66a09350a40df4f632288285ac206d99f33ab5842c408fc30b48a7"
STOCKFISH_EXE_SHA256 = "45bc8e4969147db9c2eb533810637994619bff0eacc81ccfd9854394901bcbd0"
NETWORK_NAME = "nn-1a298aa575a0.nnue"
NETWORK_URL = f"https://tests.stockfishchess.org/api/nn/{NETWORK_NAME}"
NETWORK_SHA256 = "1a298aa575a085434d29027978dc36867fe9c5bcea9376654b7a8eba1e52dfc2"

PYTHON_EXE = Path("python/python.exe")
RATING_POOLS = Path("config/rating-pools.json")
STOCKFISH_EXE = Path("engines/stockfish/stockfish.exe")
STOCKFISH_SOURCE = STOCKFISH_EXE.parent / "source"

COMPONENT_NOTICES = (
    ("Apache-2.0.txt", "https://www.apache.org/licenses/LICENSE-2.0.txt",
     "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30"),
    ("Caissa-2.0-and-network.txt",
     "https://raw.githubusercontent.com/Witek902/Caissa/2.0/LICENSE",
     "ae652b1e02d00d2392d416b83ad71397e5ea91117ffd22aa6829ff22b71a71a4"),
    ("Godot-4.7.2.txt",
     "https://raw.githubusercontent.com/godotengine/godot/4.7.2-stable/LICENSE.txt",
     "b0435e3b3e4e55238f05f4b306f30524a1b2e20147810d436eaa554fa6855c80"),
    ("Godot-4.7.2-third-party.txt",
     "https://raw.githubusercontent.com/godotengine/godot/4.7.2-stable/COPYRIGHT.txt",
     "cb1980c88089573bcacd7221d777c689bb8bbd778799f24c27fca0fe5f774d6d"),
    ("dotnet-8.0.34.txt",
     "https://raw.githubusercontent.com/dotnet/runtime/v8.0.34/LICENSE.TXT",
     "cfc21f5e8bd655ae997eec916138b707b1d290b83272c02a95c9f821b8c87310"),
    ("dotnet-8.0.34-third-party.txt",
     "https://raw.githubusercontent.com/dotnet/runtime/v8.0.34/THIRD-PARTY-NOTICES.TXT",
     "97c1a7b3da6a4c6ad516448719f45114b41a4d4c5aa300a944476e2e4f5da438"),
    ("Gera.Chess-1.2.0.txt",
     "https://raw.githubusercontent.com/Geras1mleo/Chess/bc2c2b39debb2c647dbd39887ac5dd8ed4d9abf0/LICENSE.md",
     "37c0a2438b65096d4f6fcbfc664884c84242d1b73aa37eddcf94d4c624206750"),
    ("Ardalis.SmartEnum-2.0.1.txt",
     "https://raw.githubusercontent.com/ardalis/SmartEnum/aeb2e99c731b581667aa1b4957e16d55ac5467ba/LICENSE",
     "8e0a1dd30992f00b9759f9367da0925664770bd32e00fa76b52e17529af8c12e"),
    ("llama.cpp-b12651.txt",
     "https://raw.githubusercontent.com/ggml-org/llama.cpp/b12651/LICENSE",
     "94f29bbed6a22c35b992c5c6ebf0e7c92f13b836b90f36f461c9cf2f0f1d010d"),
    ("Qwen3.5-4B.txt",
     "https://huggingface.co/Qwen/Qwen3.5-4B/resolve/851bf6e806efd8d0a36b00ddf55e13ccb7b8cd0a/LICENSE",
     "bbedc3fda3305820b977265f01b8619d87570a6739de3a5582c3464840f1e57a"),
)


def sha256(path: Path) -> str:
    """Hash a file without retaining its contents in memory."""
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def _download(cache: Path, url: str, expected: str, filename: str | None = None) -> Path:
    path = cache / (filename or url.rsplit("/", 1)[-1])
    if not path.is_file():
        with tempfile.TemporaryDirectory(dir=cache) as scratch:
            temporary = Path(scratch) / path.name
            with urllib.request.urlopen(url, timeout=60) as response, temporary.open("wb") as output:
                shutil.copyfileobj(response, output)
            if sha256(temporary) != expected:
                raise ValueError(f"SHA-256 mismatch for {url}")
            temporary.replace(path)
    if sha256(path) != expected:
        raise ValueError(f"SHA-256 mismatch for {path}; replace it with the pinned upstream file")
    return path


def prepare(root: Path, cache: Path, payload: Path) -> None:
    """Write the release payload to an empty directory, fetching pinned archives as needed.

    Raises OSError or ValueError when a required file cannot be read or verified.
    """
    import yaml  # Build environment only, never imported by the bundled JSON path.

    cache.mkdir(parents=True, exist_ok=True)
    licenses = payload / "licenses"
    licenses.mkdir()
    for name, url, expected in COMPONENT_NOTICES:
        shutil.copy2(_download(cache, url, expected, name), licenses / name)
    python_archive = _download(cache, PYTHON_URL, PYTHON_SHA256)
    stockfish_archive = _download(cache, STOCKFISH_URL, STOCKFISH_SHA256)
    network = _download(cache, NETWORK_URL, NETWORK_SHA256)
    python_dir = payload / PYTHON_EXE.parent
    with zipfile.ZipFile(python_archive) as archive:
        archive.extractall(python_dir)
    # The official ._pth loads the stdlib zip and the interpreter directory in
    # isolation. Place only the rating module on that path, without pip/site.
    rating_dir = python_dir / "rating"
    rating_dir.mkdir()
    for file in sorted((root / "rating").glob("*.py")):
        shutil.copy2(file, rating_dir / file.name)

    pools = payload / RATING_POOLS
    pools.parent.mkdir(parents=True, exist_ok=True)
    source_pools = root / "config" / "rating-pools.yaml"
    pools.write_text(json.dumps(yaml.safe_load(source_pools.read_text(encoding="utf-8")),
                                indent=2) + "\n", encoding="utf-8")

    engine = payload / STOCKFISH_EXE
    source = payload / STOCKFISH_SOURCE
    source.mkdir(parents=True)
    binary_member = "stockfish/stockfish-windows-x86-64-universal.exe"
    with zipfile.ZipFile(stockfish_archive) as archive:
        with archive.open(binary_member) as stream, engine.open("wb") as output:
            shutil.copyfileobj(stream, output)
        for member in archive.infolist():
            if member.is_dir() or member.filename == binary_member:
                continue
            relative = Path(member.filename).relative_to("stockfish")
            target = source / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            with archive.open(member) as stream, target.open("wb") as output:
                shutil.copyfileobj(stream, output)
    if sha256(engine) != STOCKFISH_EXE_SHA256:
        raise ValueError("Stockfish executable does not match the pinned release")
    shutil.copy2(network, source / "src" / NETWORK_NAME)
    (engine.parent / "SOURCE.md").write_text(
        f"# Stockfish {STOCKFISH_VERSION}\n\n"
        "Unmodified upstream Windows x86-64 universal executable. "
        "The accompanying GPLv3 notice is in source/Copying.txt.\n\n"
        "The source folders from the exact upstream release archive, "
        "its build instructions and the matching NNUE network are in source/.\n\n"
        f"Release archive: {STOCKFISH_URL}\n\n"
        f"Release archive SHA-256: {STOCKFISH_SHA256}\n\n"
        f"Executable SHA-256: {STOCKFISH_EXE_SHA256}\n\n"
        f"Network: {NETWORK_URL}\n\nNetwork SHA-256: {NETWORK_SHA256}\n",
        encoding="utf-8",
    )
