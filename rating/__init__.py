"""In-game Glicko-2 player rating service.

Public surface: ``glicko2`` (pure maths), ``domain`` (typed records),
``service`` (verified match -> period -> rating), ``store`` (SQLite ledger),
``pools`` (measured opponent configurations). See ``docs/rating-system.md``.

The game and other agents should use ``python -m rating.cli`` (JSON in, JSON
out) instead of importing these modules; the CLI is the stable contract.
"""

from .domain import OpponentCalibration, PlayerSnapshot, RatedMatchEvent, RatingPool
from .glicko2 import OpponentResult, Rating, Settings, update_period
from .service import PeriodCloseResult, RatedMatchResult, RatingService, RecordReceipt
from .store import RatingStore

__all__ = [
    "OpponentCalibration", "OpponentResult", "PlayerSnapshot", "RatedMatchEvent",
    "Rating", "RatingPool", "RatingService", "RatingStore", "RatedMatchResult",
    "RecordReceipt", "Settings", "PeriodCloseResult", "update_period",
]
