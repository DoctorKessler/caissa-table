using System.Text.Json;
using Caissa.Core.Engines;
using Caissa.Core.Zero;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ZeroFixtureTests
{
    [Fact]
    public void Curated_phase5_positions_match_their_expected_detectors()
    {
        var path = Path.Combine(
            EngineLocator.RepositoryRoot,
            "tests",
            "fixtures",
            "zero",
            "phase5_positions.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var fixtures = document.RootElement.GetProperty("fixtures");

        foreach (var fixture in fixtures.EnumerateArray())
        {
            var id = fixture.GetProperty("id").GetString()!;
            var player = fixture.GetProperty("player_color").GetString() == "white"
                ? ChessSide.White
                : ChessSide.Black;
            var revision = fixture.GetProperty("revision").GetInt32();
            var legalMoves = fixture.TryGetProperty("legal_moves", out var legal)
                ? legal.EnumerateArray().Select(item => item.GetString()!).ToArray()
                : Array.Empty<string>();
            var previousFen = fixture.TryGetProperty("previous_fen", out var previous)
                ? previous.GetString()
                : null;
            var lastMove = fixture.TryGetProperty("last_move_uci", out var last)
                ? last.GetString()
                : null;
            var lastSan = fixture.TryGetProperty("last_move_san", out var san)
                ? san.GetString()
                : null;
            var observations = ZeroObservationEngine.Observe(new ZeroObservationInput(
                "game-fixture-" + id,
                revision,
                revision,
                fixture.GetProperty("fen").GetString()!,
                player,
                previousFen,
                lastMove,
                lastSan,
                legalMoves,
                ZeroObservationActor.Player));
            var actual = observations.Select(item => Wire(item.Kind)).ToHashSet(StringComparer.Ordinal);
            var expected = fixture.GetProperty("expected");

            if (expected.TryGetProperty("contains_kinds", out var contains))
            {
                foreach (var kind in contains.EnumerateArray())
                {
                    Assert.True(
                        actual.Contains(kind.GetString()!),
                        $"{id}: expected {kind.GetString()} in [{string.Join(", ", actual)}]");
                }
            }

            if (expected.TryGetProperty("absent_kinds", out var absent))
            {
                foreach (var kind in absent.EnumerateArray())
                {
                    Assert.DoesNotContain(kind.GetString()!, actual);
                }
            }

            if (expected.TryGetProperty("geometric_kinds", out var geometric))
            {
                foreach (var kind in geometric.EnumerateArray())
                {
                    Assert.Contains(
                        observations,
                        item => Wire(item.Kind) == kind.GetString() &&
                            item.Status == ZeroObservationStatus.Geometric);
                }
            }

            if (expected.TryGetProperty("assessment_opportunities", out var opportunities))
            {
                var assessment = ZeroAssessmentBuilder.Build(
                    "game-fixture-" + id,
                    revision,
                    observations);
                Assert.Equal(opportunities.GetInt32(), assessment.OpportunityCount);
            }
        }
    }

    private static string Wire(ZeroObservationKind kind) => kind switch
    {
        ZeroObservationKind.MaterialBalance => "material_balance",
        ZeroObservationKind.MaterialChange => "material_change",
        ZeroObservationKind.PieceDevelopment => "piece_development",
        ZeroObservationKind.CentralControl => "central_control",
        ZeroObservationKind.KingSafety => "king_safety",
        ZeroObservationKind.Castling => "castling",
        ZeroObservationKind.AttackedPieces => "attacked_pieces",
        ZeroObservationKind.DefendedPieces => "defended_pieces",
        ZeroObservationKind.CapturablePieces => "capturable_pieces",
        ZeroObservationKind.OpenFiles => "open_files",
        ZeroObservationKind.SemiOpenFiles => "semi_open_files",
        ZeroObservationKind.IsolatedPawns => "isolated_pawns",
        ZeroObservationKind.PassedPawns => "passed_pawns",
        ZeroObservationKind.KnightForkGeometry => "knight_fork_geometry",
        ZeroObservationKind.AbsolutePinGeometry => "absolute_pin_geometry",
        ZeroObservationKind.DiscoveredAttackGeometry => "discovered_attack_geometry",
        ZeroObservationKind.ImmediateThreat => "immediate_threat",
        ZeroObservationKind.MoveQuality => "move_quality",
        _ => "unsupported",
    };
}
