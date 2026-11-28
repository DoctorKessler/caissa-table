"""Keep the generated general chess reference faithful to its owner-provided sources."""
from scripts import build_zero_chess_knowledge as knowledge


def test_reference_is_current_and_covers_rules_and_advanced_concepts():
    data = knowledge.build()
    assert len(data["passages"]) >= 300
    assert len({p["id"] for p in data["passages"]}) == len(data["passages"])
    text = "\n".join(p["heading"] + " " + p["text"] for p in data["passages"])
    assert "en passant" in text.lower()
    assert "Nf3" in text
    assert "ADV-B03" in text
    assert "KN-OPP-INTRO" in text
    assert "EP-RULE-08" in text
    assert knowledge.main(["--check"]) == 0
