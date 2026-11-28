using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Caissa.Core.Dialogue;
using Caissa.Core.Chess;
using Caissa.Core.Zero;
using CaissaGame.Presentation.Characters;

namespace CaissaGame.Interaction;

/// <summary>A provider response reduced to values the presentation layer may use.</summary>
public sealed record ValidatedCharacterResponse(
    string Speech,
    PresentationCue Cue,
    string? PoseId,
    IReadOnlyList<string> Notes);

/// <summary>Validation result; a rejected response never reaches the scene.</summary>
public sealed record CharacterResponseValidation(
    bool Ok,
    ValidatedCharacterResponse? Value,
    string? Error);

/// <summary>
/// The boundary between untrusted provider output and the character scene. The
/// checker reuses the existing dialogue sanitiser, then rejects any pose id or
/// semantic tag outside the loaded registry. It never reads or changes game state.
/// </summary>
public static class CharacterResponseValidator
{
    private static readonly Regex ResultClaim = new(
        @"(?:\bgame\s+over\b|\bgame\s+is\s+over\b|" +
        @"\byou(?:'ve|\s+have|\s+just|\s+are|'re)?\s*(?:just\s+)?(?:lost|won|resigned|checkmated)" +
        @"(?:\s+(?:twice|three\s+times|again|the\s+game|this\s+game|so\s+far|in\s+a\s+row|" +
        @"\d+\s+(?:games?|times)))?(?:\s+in\s+a\s+row)?\b(?=\s*(?:[.!?,;:]|$))|" +
        @"\byou(?:'re|\s+are)\s+checkmated\b|\bthat(?:'s|\s+is)\s+checkmate\b|" +
        @"\bthe\s+result\s+is\s+recorded\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex WinClaim = new(
        @"\byou(?:'ve|\s+have|\s+just|\s+are|'re)?\s*(?:just\s+)?(?:won|win)" +
        @"(?:\s+(?:twice|three\s+times|again|the\s+game|this\s+game|so\s+far|in\s+a\s+row|" +
        @"\d+\s+(?:games?|times)))?(?:\s+in\s+a\s+row)?\b(?=\s*(?:[.!?,;:]|$))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex LossClaim = new(
        @"\byou(?:'ve|\s+have|\s+just|\s+are|'re)?\s*(?:just\s+)?(?:lost|lose|resigned|checkmated)" +
        @"(?:\s+(?:twice|three\s+times|again|the\s+game|this\s+game|so\s+far|in\s+a\s+row|" +
        @"\d+\s+(?:games?|times)))?(?:\s+in\s+a\s+row)?\b(?=\s*(?:[.!?,;:]|$))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex InCheckClaim = new(
        @"\byou(?:'re|\s+are)\s+(?:now\s+)?in\s+check\b|" +
        @"\byour\s+king\s+is\s+in\s+check\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex EvaluationNumberClaim = new(
        @"[+-]?\d+\.\d+\s*(?:pawns?|points?)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex MateClaim = new(
        @"\bmate\s+in\s+\d+\b|\bforced\s+mate\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex TacticClaim = new(
        @"\bthere(?:'s|\s+is)\s+(?:a|an)\s+(fork|pin|skewer|discovered\s+attack)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex MaterialClaim = new(
        @"\byou(?:'re|\s+are)\s+(up|down)\s+(?:a|an|one|two|three|four|five|\d+)?\s*" +
        @"(pawn|knight|bishop|rook|queen)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex MoveClaim = new(
        @"\b(?:play|try|consider|recommend|move|best\s+move\s+is)\s+(?:the\s+)?" +
        @"([KQRBN]?[a-h]?[1-8]?x?[a-h][1-8](?:=[QRBN])?[+#]?)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex PlayedClaim = new(
        @"\byou\s+played\s+(?:the\s+)?([KQRBN]?[a-h]?[1-8]?x?[a-h][1-8](?:=[QRBN])?[+#]?)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SquareToken = new(
        @"\b[a-h][1-8]\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex MoveNotation = new(
        @"\b(?:[KQRBN][a-h]?[1-8]?x?[a-h][1-8](?:=[QRBN])?[+#]?|" +
        @"[a-h][1-8]x[a-h][1-8](?:=[QRBN])?[+#]?|[a-h][1-8]=[QRBN][+#]?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex TacticWord = new(
        @"\b(?:fork|forked|pin|pinned|skewer|skewered|discovered\s+attack|hanging|sacrifice)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex GeneralTacticQuestion = new(
        @"^\s*(?:what\s+(?:is|does)|define|explain)\s+(?:a\s+|an\s+|the\s+)?(?:fork|pin|skewer|discovered\s+attack|sacrifice)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex PositionReference = new(
        @"\b(?:your|yours|you|this|here|current|position|now)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex NotationAdvice = new(
        @"\b(?:here|in\s+(?:this|the\s+current)\s+position|you\s+should|you\s+could\s+play|(?:good|great|strong|best)\s+move)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static CharacterResponseValidation Validate(
        CharacterDialogueResponse? response,
        CharacterDialogueRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (response is null)
        {
            return new CharacterResponseValidation(false, null, "no-response");
        }

        var speech = DialogueClient.Sanitise(
            response.Speech,
            request.MaxSpeechCharacters);
        if (speech is null)
        {
            return new CharacterResponseValidation(
                false,
                null,
                $"unusable-speech:{response.Source}");
        }

        var facts = request.Facts;
        var resultClaim = ResultClaim.Match(speech);
        if (facts.Result is null && resultClaim.Success)
        {
            return Rejected($"unsupported-result-claim:{resultClaim.Value}");
        }

        if (facts.Result is not null)
        {
            var claimsWin = WinClaim.IsMatch(speech);
            var claimsLoss = LossClaim.IsMatch(speech);
            if ((claimsWin && facts.PlayerWon != true) ||
                (claimsLoss && facts.PlayerWon != false))
            {
                return Rejected("contradictory-result-claim");
            }
        }

        if (!facts.PlayerInCheck && InCheckClaim.IsMatch(speech))
        {
            return Rejected("contradictory-check-claim");
        }

        var disclosureLevel = request.AssistanceLevel;
        // A player can ask what a notation token they supplied means. This does
        // not authorize suggesting moves or introducing other squares.
        var notationExplanation = request.QuestionKind == CharacterQuestionKind.Freeform &&
            PlainLanguageMove.AnswerNotationQuestion(request.PlayerQuestion) is not null;
        if (notationExplanation && NotationAdvice.IsMatch(speech)) return Rejected("notation-position-advice");
        bool RequestedToken(string value) => notationExplanation &&
            request.PlayerQuestion.Contains(value, StringComparison.OrdinalIgnoreCase);
        // Permit a narrowly identified definition, while all position-specific
        // claims and assistance checks below remain in force.
        var generalDefinition = request.QuestionKind == CharacterQuestionKind.Freeform &&
            GeneralTacticQuestion.IsMatch(request.PlayerQuestion) &&
            !PositionReference.IsMatch(speech) && !SquareToken.IsMatch(speech) &&
            !MoveNotation.IsMatch(speech) && !TacticClaim.IsMatch(speech);
        if (response.FromModel &&
            (EvaluationNumberClaim.IsMatch(speech) || MateClaim.IsMatch(speech) ||
                (TacticWord.IsMatch(speech) && !generalDefinition) ||
                speech.Contains("Stockfish", StringComparison.OrdinalIgnoreCase)))
        {
            return Rejected("model-position-claim");
        }

        if (!ZeroTeachingPolicy.AllowsEvaluationNumber(disclosureLevel) &&
            (EvaluationNumberClaim.IsMatch(speech) || MateClaim.IsMatch(speech)))
        {
            return Rejected("assistance-evaluation-disclosure");
        }

        if (!ZeroTeachingPolicy.AllowsNamedSquare(disclosureLevel) &&
            SquareToken.Matches(speech).Any(match =>
                !IsPlayedMove(match.Value, facts) && !RequestedToken(match.Value)))
        {
            return Rejected("assistance-square-disclosure");
        }

        if (!ZeroTeachingPolicy.AllowsLegalMove(disclosureLevel))
        {
            if (MoveClaim.Match(speech) is { Success: true } recommendation)
            {
                return Rejected(
                    $"assistance-move-disclosure:{recommendation.Groups[1].Value}");
            }

            var unplayed = MoveNotation.Matches(speech)
                .Cast<Match>()
                .FirstOrDefault(match => !IsPlayedMove(match.Value, facts) && !RequestedToken(match.Value));
            if (unplayed is not null)
            {
                return Rejected($"assistance-move-disclosure:{unplayed.Value}");
            }
        }

        // Authored lesson beats are curated catalog content, not model replies.
        // The exemption is granted only when the context names a live catalog
        // beat; a forged context or substituted text remains subject to the
        // model-facing tactic gate. Other disclosure gates always apply.
        var authoredLesson = request.ProviderContext is AuthoredLessonContext lesson &&
            ZeroConceptCatalog.Get(lesson.ConceptId) is { } authoredConcept &&
            authoredConcept.Beats.Any(beat =>
                string.Equals(beat.BeatId, lesson.Beat.BeatId, StringComparison.Ordinal) &&
                string.Equals(beat.Text, lesson.Beat.Text, StringComparison.Ordinal));
        if (!authoredLesson &&
            !ZeroTeachingPolicy.AllowsTacticName(disclosureLevel) &&
            TacticWord.IsMatch(speech) && !generalDefinition)
        {
            return Rejected("assistance-tactic-disclosure");
        }

        if (facts.Evaluation is null)
        {
            if (EvaluationNumberClaim.IsMatch(speech) ||
                MateClaim.IsMatch(speech) ||
                speech.Contains("Stockfish", StringComparison.OrdinalIgnoreCase))
            {
                return Rejected("unsupported-engine-claim");
            }
        }
        else
        {
            foreach (Match match in EvaluationNumberClaim.Matches(speech))
            {
                if (!facts.Evaluation.Contains(match.Value, StringComparison.Ordinal) &&
                    facts.Hint?.Contains(match.Value, StringComparison.Ordinal) != true)
                {
                    return Rejected($"unsupported-evaluation:{match.Value}");
                }
            }

            var mate = MateClaim.Match(speech);
            if (mate.Success &&
                !facts.Evaluation.Contains(mate.Value, StringComparison.OrdinalIgnoreCase) &&
                facts.Hint?.Contains(mate.Value, StringComparison.OrdinalIgnoreCase) != true)
            {
                return Rejected($"unsupported-mate-claim:{mate.Value}");
            }
        }

        var tactic = TacticClaim.Match(speech);
        if (!authoredLesson && tactic.Success)
        {
            return Rejected($"unsupported-tactic-claim:{tactic.Groups[1].Value}");
        }

        var material = MaterialClaim.Match(speech);
        if (material.Success &&
            ((material.Groups[1].Value.Equals("up", StringComparison.OrdinalIgnoreCase) &&
                facts.MaterialBalancePlayerPawns <= 0) ||
                (material.Groups[1].Value.Equals("down", StringComparison.OrdinalIgnoreCase) &&
                    facts.MaterialBalancePlayerPawns >= 0)))
        {
            return Rejected($"contradictory-material-claim:{material.Value}");
        }

        var played = PlayedClaim.Match(speech);
        if (played.Success)
        {
            var claimed = NormaliseMove(played.Groups[1].Value);
            var playerMove = NormaliseMove(facts.PlayerMove ?? string.Empty);
            var lastMove = NormaliseMove(facts.LastMove ?? string.Empty);
            if (!string.Equals(claimed, playerMove, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(claimed, lastMove, StringComparison.OrdinalIgnoreCase))
            {
                return Rejected($"contradictory-last-move:{claimed}");
            }
        }

        if (disclosureLevel == ZeroAssistanceLevel.RecommendedMove)
        {
            var recommended = string.IsNullOrWhiteSpace(facts.Hint)
                ? Array.Empty<string>()
                : MoveNotation.Matches(facts.Hint)
                    .Select(match => NormaliseMove(match.Value))
                    .Append(NormaliseMove(facts.Hint))
                    .Where(value => value.Length > 0)
                    .ToArray();
            foreach (Match move in MoveNotation.Matches(speech).Cast<Match>()
                .Concat(MoveClaim.Matches(speech).Cast<Match>()))
            {
                var normalized = NormaliseMove(move.Groups.Count > 1
                    ? move.Groups[1].Value
                    : move.Value);
                if (!recommended.Any(value =>
                    value.Contains(normalized, StringComparison.OrdinalIgnoreCase)))
                {
                    return Rejected(
                        $"assistance-unrecommended-move:{normalized}");
                }
            }
        }

        if (facts.LegalMoves is { Count: > 0 } legalMoves)
        {
            var allowed = legalMoves
                .Select(NormaliseMove)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (Match move in MoveClaim.Matches(speech))
            {
                if (!allowed.Contains(NormaliseMove(move.Groups[1].Value)))
                {
                    return Rejected($"illegal-move-claim:{move.Groups[1].Value}");
                }
            }
        }

        var notes = new List<string>();
        var emotion = Normalise(response.Emotion);
        var intent = Normalise(response.Intent);
        if (emotion.Length > 0 &&
            request.AllowedEmotionTags.Count > 0 &&
            !request.AllowedEmotionTags.Contains(emotion))
        {
            notes.Add($"emotion-not-registered:{emotion}");
            emotion = string.Empty;
        }

        if (intent.Length > 0 &&
            request.AllowedIntentTags.Count > 0 &&
            !request.AllowedIntentTags.Contains(intent))
        {
            notes.Add($"intent-not-registered:{intent}");
            intent = string.Empty;
        }

        string? poseId = null;
        var requestedPose = Normalise(response.PoseId);
        if (requestedPose.Length > 0)
        {
            if (request.AllowedPoseIds.Contains(requestedPose))
            {
                poseId = requestedPose;
            }
            else
            {
                notes.Add($"pose-not-registered:{requestedPose}");
            }
        }

        return new CharacterResponseValidation(
            true,
            new ValidatedCharacterResponse(
                speech,
                new PresentationCue(emotion, intent),
                poseId,
                notes),
            null);
    }

    private static CharacterResponseValidation Rejected(string error) =>
        new(false, null, error);

    private static bool IsPlayedMove(string token, CharacterDialogueFacts facts)
    {
        var normalized = NormaliseMove(token);
        bool Matches(string? played)
        {
            var move = NormaliseMove(played ?? string.Empty);
            if (string.Equals(normalized, move, StringComparison.OrdinalIgnoreCase)) return true;
            // A beginner-friendly description may name the destination of a
            // verified piece move (Nf3 -> f3), without revealing a new square.
            var destination = Regex.Match(move, @"([a-h][1-8])(?:=[QRBN])?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return destination.Success && string.Equals(normalized, destination.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
        }
        return Matches(facts.PlayerMove) || Matches(facts.LastMove);
    }

    private static string NormaliseMove(string move) =>
        (move ?? string.Empty).Trim().TrimEnd('+', '#', '!', '?');

    private static string Normalise(string? value) =>
        (value ?? string.Empty).Trim().ToLowerInvariant();
}
