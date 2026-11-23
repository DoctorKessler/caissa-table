"""Static HTML report: the numbers, the games, and the caveats that go with them."""

from __future__ import annotations

import html
import json
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

from .metrics import head_to_head, standings
from .ranking import official_leaderboard
from .storage import Store


def build_report(store: Store, experiment_id: str | None = None, out: Path | str | None = None) -> Path:
    games = store.games(experiment_id=experiment_id, limit=5000)
    exp = next((e for e in store.experiments() if e["id"] == experiment_id), None) if experiment_id else None
    rows = standings(games)
    pairs = head_to_head(games)
    trials = store.trials()
    rankings = official_leaderboard(trials)
    title = f"Tiny Chess Lab report — {experiment_id or 'all games'}"
    stamp = datetime.now(timezone.utc).strftime("%Y-%m-%d %H:%M UTC")

    def esc(value: Any) -> str:
        return html.escape(str(value))

    def fmt(value: Any, spec: str) -> str:
        return "—" if value is None else format(value, spec)

    def fmt_wdl(row: dict[str, Any]) -> str:
        if row["wins"] is None:
            return "—"
        return f"{row['wins']:.2f}/{row['draws']:.2f}/{row['losses']:.2f}"

    standings_html = "\n".join(
        f"<tr><td>{esc(r['bot'])}</td><td>{r['games']}</td><td>{r['wins']}</td><td>{r['draws']}</td>"
        f"<td>{r['losses']}</td><td>{r['points']:.1f}</td><td>{r['score_pct']}%</td>"
        f"<td>{r['white']}/{r['black']}</td></tr>"
        for r in rows
    )
    h2h_html = "\n".join(
        f"<tr><td>{esc(r['bot'])}</td><td>{esc(r['opponent'])}</td><td>{r['games']}</td>"
        f"<td>{r['wins']}-{r['draws']}-{r['losses']}</td><td>{r['score_pct']}%</td></tr>"
        for r in pairs
    )
    games_html = "\n".join(
        f"<tr><td><code>{esc(g['id'])}</code></td><td>{esc(g['white_bot_id'])}</td>"
        f"<td>{esc(g['black_bot_id'])}</td><td>{esc(g['opening_id'])}</td>"
        f"<td>{esc(g['result'])}</td><td>{esc(g['termination'])}</td><td>{g['ply_count']}</td></tr>"
        for g in games[:200]
    )
    trials_html = "\n".join(
        f"<tr><td>{esc(t['bot'])}</td><td>{esc(t['instance'])}</td><td>{esc(t['elo'])}</td>"
        f"<td>{t['wins']}/{t['draws']}/{t['losses']}</td><td>{t['spare_plies']}</td>"
        f"<td>{t['duration_s']}</td></tr>"
        for t in trials
    )
    rankings_html = "\n".join(
        f"<tr><td>{'—' if r['rank'] is None else r['rank']}</td><td>{esc(r['bot'])}</td>"
        f"<td>{r['trials']}</td><td>{fmt(r['mean_elo'], '.2f')}</td>"
        f"<td>{esc(r['public_elo'])}</td>"
        f"<td>{fmt(100 * r['plays'] if r['plays'] is not None else None, '.1f')}{'%' if r['plays'] is not None else ''}</td>"
        f"<td>{fmt_wdl(r)}</td>"
        f"<td>{fmt(r['spare_plies'], '.1f')}</td></tr>"
        for r in rankings
    )
    hypothesis = esc(exp["hypothesis"]) if exp else ""
    document = f"""<!doctype html>
<html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{esc(title)}</title>
<style>
:root {{ color-scheme: dark; --bg:#101318; --panel:#171b22; --line:#2a3039; --ink:#e7e4dc; --dim:#9aa3ad; --accent:#d8b25a; }}
body {{ margin:0; background:var(--bg); color:var(--ink); font:15px/1.5 ui-sans-serif, system-ui, sans-serif; }}
main {{ max-width:1100px; margin:0 auto; padding:32px 20px 64px; }}
h1 {{ font-size:24px; margin:0 0 4px; letter-spacing:-0.02em; }}
.sub {{ color:var(--dim); margin-bottom:28px; }}
h2 {{ font-size:15px; text-transform:uppercase; letter-spacing:.12em; color:var(--accent); margin:34px 0 10px; }}
table {{ width:100%; border-collapse:collapse; background:var(--panel); border:1px solid var(--line); }}
th, td {{ text-align:left; padding:7px 10px; border-bottom:1px solid var(--line); font-variant-numeric:tabular-nums; }}
th {{ color:var(--dim); font-weight:600; font-size:12px; text-transform:uppercase; letter-spacing:.06em; }}
tr:last-child td {{ border-bottom:none; }}
.note {{ color:var(--dim); font-size:13px; margin-top:8px; }}
code {{ color:#c8d3e0; }}
</style></head><body><main>
<h1>{esc(title)}</h1>
<div class="sub">{stamp} · {len(games)} games · {len(rows)} bots</div>
{f'<p class="note">Hypothesis: {hypothesis}</p>' if hypothesis else ''}
<h2>Standings</h2>
<table><thead><tr><th>Bot</th><th>Games</th><th>W</th><th>D</th><th>L</th><th>Points</th><th>Score</th><th>White/Black</th></tr></thead>
<tbody>{standings_html}</tbody></table>
<h2>Head to head</h2>
<table><thead><tr><th>Bot</th><th>Opponent</th><th>Games</th><th>W-D-L</th><th>Score</th></tr></thead>
<tbody>{h2h_html}</tbody></table>
<h2>Kit-style leaderboard</h2>
<table><thead><tr><th>Rank</th><th>Bot</th><th>Scored trials</th><th>Mean Elo</th><th>Public Elo</th><th>Plays</th><th>Mean W/D/L</th><th>Mean spare plies</th></tr></thead>
<tbody>{rankings_html or '<tr><td colspan="8">no scored trial results</td></tr>'}</tbody></table>
<p class="note">This averages saved trial results by bot and ranks on exact mean Elo. Local games receive this scale only when scored with explicit opponent anchors; the arena does not calibrate local engines to the house.</p>
<h2>Official practice trials</h2>
<table><thead><tr><th>Bot</th><th>Instance</th><th>Elo</th><th>W/D/L</th><th>Spare plies</th><th>Seconds</th></tr></thead>
<tbody>{trials_html or '<tr><td colspan="6">none yet</td></tr>'}</tbody></table>
<h2>Games (first 200)</h2>
<table><thead><tr><th>Id</th><th>White</th><th>Black</th><th>Opening</th><th>Result</th><th>Termination</th><th>Plies</th></tr></thead>
<tbody>{games_html or '<tr><td colspan="7">none yet</td></tr>'}</tbody></table>
<p class="note">Elo here is the contest's anchored performance rating where anchors apply; it is not an FIDE or OTB rating.
Paired-opening A/B claims need the paired bootstrap interval, not the raw score.</p>
</main></body></html>"""
    target = Path(out) if out else Path("artifacts") / "reports" / f"{experiment_id or 'all'}.html"
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(document, encoding="utf-8")
    return target


__all__ = ["build_report"]
