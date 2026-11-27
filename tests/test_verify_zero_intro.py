"""Focused tests for the headless intro verifier's log assertions."""

from __future__ import annotations

from scripts import verify_zero_intro

BEATS = tuple(f"intro-{index:02d}" for index in range(1, 12))


def _beat(beat_id: str, session: str = "session-1") -> str:
    return (
        f"authored-sequence: beat={beat_id} clip=zero_{beat_id} "
        f"clip_status=candidate pose=talking_1 pause_after_ms=0 session={session}"
    )


def _outcome(outcome: str, completed: int, total: int, session: str = "session-1") -> str:
    return f"authored-sequence: outcome={outcome} beats={completed}/{total} session={session}"


def _completion_log() -> str:
    return "\n".join([*(_beat(beat_id) for beat_id in BEATS), _outcome("Completed", 11, 11)])


def _skip_log() -> str:
    return "\n".join(
        [
            _beat("intro-01"),
            "authored-sequence: skipped by player",
            _outcome("Skipped", 1, 11),
        ]
    )


def _interrupt_log() -> str:
    return "\n".join(
        [
            _beat("intro-01"),
            _outcome("Interrupted", 0, 11),
            "authored-sequence: interrupted; remaining beats are resumable",
            "authored-sequence: resuming after interruption",
            *(_beat(beat_id) for beat_id in BEATS),
            _outcome("Completed", 11, 11),
        ]
    )


def test_completion_trace_passes_for_eleven_ordered_beats() -> None:
    trace = verify_zero_intro.parse_intro_log(_completion_log())

    assert verify_zero_intro.check_completion(trace) == []


def test_completion_rejects_a_missing_beat() -> None:
    trace = verify_zero_intro.parse_intro_log(
        "\n".join([*(_beat(beat_id) for beat_id in BEATS[:-1]), _outcome("Completed", 11, 11)])
    )

    assert any("completion beats" in error for error in verify_zero_intro.check_completion(trace))


def test_skip_trace_passes_for_one_completed_beat() -> None:
    trace = verify_zero_intro.parse_intro_log(_skip_log())

    assert verify_zero_intro.check_skip(trace) == []


def test_skip_rejects_a_second_beat() -> None:
    trace = verify_zero_intro.parse_intro_log(
        "\n".join(
            [
                _beat("intro-01"),
                _beat("intro-02"),
                "authored-sequence: skipped by player",
                _outcome("Skipped", 1, 11),
            ]
        )
    )

    assert any("skip beats" in error for error in verify_zero_intro.check_skip(trace))


def test_interrupt_trace_passes_after_resume() -> None:
    trace = verify_zero_intro.parse_intro_log(_interrupt_log())

    assert verify_zero_intro.check_interrupt(trace) == []


def test_interrupt_rejects_missing_resume() -> None:
    trace = verify_zero_intro.parse_intro_log(
        "\n".join(
            [
                _beat("intro-01"),
                _outcome("Interrupted", 0, 11),
                "authored-sequence: interrupted; remaining beats are resumable",
                _outcome("Completed", 11, 11),
            ]
        )
    )

    assert any("resume marker" in error for error in verify_zero_intro.check_interrupt(trace))


def test_interrupt_rejects_wrong_resumed_beat_order() -> None:
    trace = verify_zero_intro.parse_intro_log(
        "\n".join(
            [
                _beat("intro-01"),
                _outcome("Interrupted", 0, 11),
                "authored-sequence: interrupted; remaining beats are resumable",
                "authored-sequence: resuming after interruption",
                *(_beat(beat_id) for beat_id in reversed(BEATS)),
                _outcome("Completed", 11, 11),
            ]
        )
    )

    assert any("resumed beats" in error for error in verify_zero_intro.check_interrupt(trace))
