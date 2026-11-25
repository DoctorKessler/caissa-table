"""The game catalog must not drift from the lab's measured pools.

`config/game-bots.json` is what the Godot table shows; `config/rating-pools.yaml`
is the rating authority and `config/engine-registry.yaml` explains each node
budget. A displayed rating or budget that disagrees with those files is a bug in
the product, so this test fails on drift instead of trusting a copied number.
"""

from __future__ import annotations

import json
from pathlib import Path

import yaml

from rating.pools import load_pools

ROOT = Path(__file__).resolve().parents[1]
CATALOG = ROOT / "config" / "game-bots.json"
POOLS = ROOT / "config" / "rating-pools.yaml"
REGISTRY = ROOT / "config" / "engine-registry.yaml"


def _catalog() -> dict:
    return json.loads(CATALOG.read_text(encoding="utf-8"))


def test_bot_ids_match_the_calibrated_pool() -> None:
    catalog = _catalog()
    definitions = load_pools(POOLS)
    definition = next(
        definition for definition in definitions
        if definition.pool.id == catalog["pool_id"]
    )
    measured = {
        opponent.opponent_id: opponent.rating for opponent in definition.opponents
    }

    assert catalog["schema"] == "caissa/game-bots/v1"
    assert catalog["bots"]
    for bot in catalog["bots"]:
        assert bot["pool_opponent"] in measured, bot["id"]
        assert bot["rating"] == measured[bot["pool_opponent"]], bot["id"]


def test_node_budgets_match_the_engine_registry() -> None:
    catalog = _catalog()
    registry = yaml.safe_load(REGISTRY.read_text(encoding="utf-8"))
    nodes = {
        bot["id"]: bot["settings"]["go"]["nodes"]
        for bot in registry["bots"]
        if bot.get("id", "").startswith("caissa-")
    }

    for bot in catalog["bots"]:
        assert bot["engine"] == "caissa"
        assert bot["nodes"] == nodes[bot["id"]], bot["id"]


def test_game_services_are_loopback() -> None:
    services = _catalog()["services"]
    assert services["llm_url"].startswith("http://127.0.0.1:")
    assert services["tts_url"].startswith("http://127.0.0.1:")
    assert services["llm_model"]
