"""Focused tests for the staged Windows smoke-log assertions."""

from __future__ import annotations

import subprocess

import pytest

from scripts import verify_windows_export


def _restart_log(
    *,
    initial_backend: str = "cpu",
    replacement_backend: str = "cpu",
    restart_old_pid: int = 100,
    restart_new_pid: int = 200,
    dialogue_old_pid: int = 100,
    dialogue_new_pid: int = 200,
    stop_pid: int = 200,
    old_gone: str = "true",
    old_port_closed: str = "true",
    order: tuple[str, ...] = ("ready", "start", "dialogue", "stop"),
) -> str:
    lifecycle = {
        "ready": f"llm-smoke: restart_ready old_pid=100 child_gone={old_gone} port_closed={old_port_closed}",
        "start": f"llm-smoke: restart_start old_pid={restart_old_pid} new_pid={restart_new_pid} owned=True backend={replacement_backend}",
        "dialogue": f"llm-smoke: restart_dialogue from_model=True source=llm old_pid={dialogue_old_pid} new_pid={dialogue_new_pid}",
        "stop": f"llm-smoke: child_stopped=true pid={stop_pid}",
    }
    return "\n".join(
        [
            f"llm-smoke: start backend={initial_backend} pid=100 owned=True url=http://127.0.0.1:1",
            "llm-smoke: dialogue from_model=True source=llm speech=hello",
            *(lifecycle[name] for name in order),
        ]
    )


def _normal_log(
    *,
    start_pid: int = 100,
    stop_pid: int = 100,
    unexpected_pid: int | None = None,
) -> str:
    lines = [
        f"llm-smoke: start backend=cpu pid={start_pid} owned=True url=http://127.0.0.1:1",
        "llm-smoke: dialogue from_model=True source=llm speech=hello",
    ]
    if unexpected_pid is not None:
        lines.extend(
            (
                f"llm-smoke: restart_start old_pid={start_pid} new_pid={unexpected_pid} owned=True backend=cpu",
                f"llm-smoke: restart_dialogue from_model=True source=llm old_pid={start_pid} new_pid={unexpected_pid}",
            )
        )
    lines.append(f"llm-smoke: child_stopped=true pid={stop_pid}")
    return "\n".join(lines)


def test_consistent_restart_log_passes_structural_checks() -> None:
    llm, error = verify_windows_export._assess_llm_smoke(
        _restart_log(), requested_backend="cpu", restart_smoke=True
    )

    assert error is None
    assert llm["backend"] == "cpu"
    assert llm["restart"]["replacement_backend"] == "cpu"


@pytest.mark.parametrize(
    "order",
    (
        ("start", "ready", "dialogue", "stop"),
        ("ready", "dialogue", "start", "stop"),
        ("ready", "start", "stop", "dialogue"),
        ("stop", "ready", "start", "dialogue"),
    ),
)
def test_out_of_order_restart_lifecycle_lines_fail_closed(order: tuple[str, ...]) -> None:
    _, error = verify_windows_export._assess_llm_smoke(
        _restart_log(order=order),
        requested_backend="cpu",
        restart_smoke=True,
    )

    assert error is not None
    assert "restart smoke did not prove" in error


def test_normal_log_with_matching_start_and_stop_pids_passes() -> None:
    llm, error = verify_windows_export._assess_llm_smoke(
        _normal_log(), requested_backend="cpu", restart_smoke=False
    )

    assert error is None
    assert llm["child_pids"] == [100]


def test_normal_log_with_mismatched_stop_pid_fails_closed() -> None:
    _, error = verify_windows_export._assess_llm_smoke(
        _normal_log(start_pid=100, stop_pid=101),
        requested_backend="cpu",
        restart_smoke=False,
    )

    assert error is not None
    assert "PID did not remain stable" in error


def test_normal_log_with_an_unexpected_extra_pid_fails_closed() -> None:
    _, error = verify_windows_export._assess_llm_smoke(
        _normal_log(start_pid=100, stop_pid=100, unexpected_pid=101),
        requested_backend="cpu",
        restart_smoke=False,
    )

    assert error is not None
    assert "PID did not remain stable" in error


@pytest.mark.parametrize(
    "restart_line",
    (
        "llm-smoke: restart_ready old_pid=100 child_gone=true port_closed=true",
        "llm-smoke: restart_broken",
    ),
)
def test_normal_log_with_a_restart_marker_fails_closed(restart_line: str) -> None:
    _, error = verify_windows_export._assess_llm_smoke(
        _normal_log() + "\n" + restart_line,
        requested_backend="cpu",
        restart_smoke=False,
    )

    assert error == "unexpected restart lifecycle in non-restart smoke"


@pytest.mark.parametrize(
    "malformed_line",
    (
        "llm-smoke: restart_broken",
        "llm-smoke: restart_ready malformed",
    ),
)
def test_restart_log_with_a_malformed_marker_fails_closed(
    malformed_line: str,
) -> None:
    _, error = verify_windows_export._assess_llm_smoke(
        _restart_log() + "\n" + malformed_line,
        requested_backend="cpu",
        restart_smoke=True,
    )

    assert error == "malformed restart marker in smoke log"


def test_timeout_preserves_smoke_log_for_child_cleanup(tmp_path, monkeypatch) -> None:
    staged = tmp_path
    smoke_log = staged / "smoke.log"
    smoke_log.write_text(
        "\n".join(
            (
                "llm-smoke: start backend=cpu pid=4242 owned=True",
                "llm-smoke: dialogue from_model=True source=llm speech=hello",
                "llm-smoke: child_stopped=true pid=4242",
            )
        ),
        encoding="utf-8",
    )

    def timed_out(*args, **kwargs):
        raise subprocess.TimeoutExpired(cmd="CaissaGame.exe", timeout=1)

    monkeypatch.setattr(verify_windows_export.subprocess, "run", timed_out)

    returncode, output, log_text = verify_windows_export._run_game(
        staged / "CaissaGame.exe", staged, smoke_port=1234
    )

    assert returncode == -1
    assert "timed out" in output
    assert "pid=4242" in log_text
    llm, error = verify_windows_export._assess_llm_smoke(
        log_text, requested_backend="auto", restart_smoke=False
    )
    assert error is None
    assert llm["child_pids"] == [4242]


def test_smoke_run_isolates_both_roaming_and_local_profiles(tmp_path, monkeypatch) -> None:
    captured = {}

    def fake_run(*args, **kwargs):
        captured.update(kwargs["env"])
        return subprocess.CompletedProcess(args[0], 0, stdout="", stderr="")

    monkeypatch.setattr(verify_windows_export.subprocess, "run", fake_run)
    returncode, _, _ = verify_windows_export._run_game(
        tmp_path / "CaissaGame.exe", tmp_path, smoke_port=1234
    )
    assert returncode == 0
    assert captured["APPDATA"] == str(tmp_path / "smoke-profile")
    assert captured["LOCALAPPDATA"] == str(tmp_path / "smoke-local-profile")


@pytest.mark.parametrize(
    ("initial_backend", "replacement_backend", "expected"),
    (
        ("gpu", "cpu", "exported game launched gpu"),
        ("cpu", "gpu", "restart launched gpu"),
    ),
)
def test_forced_backend_mismatch_fails_closed(
    initial_backend: str,
    replacement_backend: str,
    expected: str,
) -> None:
    _, error = verify_windows_export._assess_llm_smoke(
        _restart_log(
            initial_backend=initial_backend,
            replacement_backend=replacement_backend,
        ),
        requested_backend="cpu",
        restart_smoke=True,
    )

    assert error is not None
    assert expected in error


@pytest.mark.parametrize(
    "overrides",
    (
        {"restart_old_pid": 999},
        {"restart_new_pid": 201},
        {"dialogue_new_pid": 201},
        {"stop_pid": 999},
        {"old_gone": "false"},
        {"old_port_closed": "false"},
    ),
)
def test_inconsistent_restart_pid_or_port_logs_fail_closed(overrides: dict) -> None:
    _, error = verify_windows_export._assess_llm_smoke(
        _restart_log(**overrides),
        requested_backend="cpu",
        restart_smoke=True,
    )

    assert error is not None
    assert "restart smoke did not prove" in error


def test_attribution_notice_names_all_four_scene_authors() -> None:
    text = (verify_windows_export.ROOT / "game" / "ATTRIBUTION.md").read_text(
        encoding="utf-8"
    )

    assert verify_windows_export._missing_scene_authors(text) == []


def test_attribution_check_reports_missing_authors() -> None:
    assert verify_windows_export._missing_scene_authors("Maxpath only") == [
        "Phuong2647",
        "Kuimi3D.com",
        "QBX",
    ]


def test_tts_smoke_verifier_accepts_real_synthesis_and_child_shutdown() -> None:
    assess = getattr(verify_windows_export, "_assess_tts_smoke", None)
    assert callable(assess), "the Windows export verifier must validate a bundled TTS smoke"

    log = "\n".join(
        (
            "tts-smoke: start pid=801 owned=True url=http://127.0.0.1:19765",
            "package-smoke: tts=ok voice=sam sample_rate=24000 bytes=197804",
            "tts-smoke: child_stopped=true pid=801",
        )
    )
    tts, error = assess(log, port=19765, expected_voice="sam")

    assert error is None
    assert tts["child_pids"] == [801]
    assert tts["sample_rate"] == 24000
    assert tts["wav_bytes"] == 197804


def test_tts_smoke_verifier_rejects_voice_or_pid_mismatch() -> None:
    assess = getattr(verify_windows_export, "_assess_tts_smoke", None)
    assert callable(assess), "the Windows export verifier must validate a bundled TTS smoke"

    log = "\n".join(
        (
            "tts-smoke: start pid=801 owned=True url=http://127.0.0.1:19765",
            "package-smoke: tts=ok voice=default sample_rate=24000 bytes=197804",
            "tts-smoke: child_stopped=true pid=802",
        )
    )
    _, error = assess(log, port=19765, expected_voice="sam")

    assert error is not None
