using System;
using System.Threading;
using System.Threading.Tasks;
using Caissa.Core.Zero;
using Caissa.Core.Chess;

namespace CaissaGame.Interaction;

/// <summary>
/// Deterministic, model-free dialogue. It uses only the supplied referee facts,
/// so a full playable match and every interaction type can be validated without
/// llama.cpp or Chatterbox. It is also the production fallback when the local
/// model is unavailable.
/// </summary>
public sealed class ScriptedDialogueProvider : ICharacterDialogueProvider
{
    public string ProviderId => "scripted";

    public Task<CharacterDialogueResponse> GenerateAsync(
        CharacterDialogueRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var facts = request.Facts;

        return Task.FromResult(request.Trigger switch
        {
            DialogueTrigger.SessionStart => new CharacterDialogueResponse(
                facts.Greeting ?? "I'm here, Uncle Rad. Let's begin.",
                "neutral",
                "statement",
                Pose("neutral_1", request),
                false,
                "scripted:session-start",
                null),
            DialogueTrigger.PlayerMove => MoveReaction(facts, request),
            DialogueTrigger.MatchCompletion => MatchLine(facts, request),
            DialogueTrigger.Inactivity => new CharacterDialogueResponse(
                facts.Evaluation is { } evaluation
                    ? $"I'm still here. {evaluation} Take your time."
                    : "I'm still here. Take your time; I will not guess at the position.",
                "calm",
                "wait",
                Pose("neutral_2", request),
                false,
                "scripted:inactivity",
                null),
            DialogueTrigger.DirectQuestion => new CharacterDialogueResponse(
                PlainLanguageMove.AnswerNotationQuestion(request.PlayerQuestion) is { } notation
                    ? notation
                    : request.ProviderContext is ZeroChatRequest zero &&
                    ZeroNarrativeMoments.AnswerLoreQuestion(request.PlayerQuestion, zero.AudibleFacts) is { } lore
                    ? lore
                    : "I can see the board, but I can't answer that from the facts I have. " +
                      "Ask me for an evaluation, a hint, your last move, or your progress.",
                "neutral",
                "explain",
                Pose("talking_1", request),
                false,
                "scripted:direct-question",
                null),
            DialogueTrigger.AssistanceRequest => AssistanceLine(request),
            _ => new CharacterDialogueResponse(
                "I can only use the facts the table has verified.",
                "neutral",
                "statement",
                Pose("neutral_1", request),
                false,
                "scripted:unknown",
                null),
        });
    }

    private static CharacterDialogueResponse MoveReaction(
        CharacterDialogueFacts facts,
        CharacterDialogueRequest request)
    {
        var move = facts.PlayerMove ?? facts.LastMove ?? "your move";
        var material = facts.MaterialBalancePlayerPawns switch
        {
            > 0 => " Your pieces and pawns are worth more by the usual point values.",
            < 0 => " Your pieces and pawns are worth less by the usual point values.",
            _ => string.Empty,
        };
        var check = facts.PlayerInCheck ? " Your king is in check." : string.Empty;
        var description = move == "your move" ? move : PlainLanguageMove.Describe(move);
        var text = move == "your move"
            ? $"Your move is recorded.{material}{check} Look for threats before moving again."
            : $"You played {move}: {description}.{material}{check} Look for threats before moving again.";
        return new CharacterDialogueResponse(
            text,
            facts.PlayerInCheck ? "concerned" : "confident",
            "coach",
            Pose(facts.PlayerInCheck ? "hands_clasped" : "talking_3", request),
            false,
            "scripted:player-move",
            null);
    }

    private static CharacterDialogueResponse MatchLine(
        CharacterDialogueFacts facts,
        CharacterDialogueRequest request)
    {
        var result = string.IsNullOrWhiteSpace(facts.Result) ? "The game is over." : facts.Result;
        var won = facts.PlayerWon == true;
        var text = won
            ? $"{result}. That is the result we wanted. We will look at the decisions, not just the score."
            : $"{result}. The result is recorded. We will look at the decisions, not just the score.";
        var cue = won
            ? ("pleased", "speak", "talking_2")
            : ("concerned", "reassure", "hands_clasped");
        return new CharacterDialogueResponse(
            text,
            cue.Item1,
            cue.Item2,
            Pose(cue.Item3, request),
            false,
            "scripted:match-completion",
            null);
    }

    private static CharacterDialogueResponse AssistanceLine(CharacterDialogueRequest request)
    {
        var facts = request.Facts;
        return request.QuestionKind switch
        {
            CharacterQuestionKind.Evaluation => new CharacterDialogueResponse(
                facts.Evaluation ?? "I do not have a fresh engine evaluation for this position.",
                "measured",
                "explain",
                Pose("talking_3", request),
                false,
                "scripted:evaluation",
                null),
            CharacterQuestionKind.Tactics => new CharacterDialogueResponse(
                facts.Tactics ?? "I don't have enough verified information to describe a tactic here.",
                "measured",
                "explain",
                Pose("talking_3", request),
                false,
                "scripted:tactics",
                null),
            CharacterQuestionKind.Hint => new CharacterDialogueResponse(
                facts.Hint ?? "I do not have a fresh engine hint, and I will not guess a move.",
                "confident",
                "coach",
                Pose("talking_3", request),
                false,
                "scripted:hint",
                null),
            CharacterQuestionKind.LastMove => new CharacterDialogueResponse(
                facts.LastMove is { } last
                    ? $"Your last move was {last}: {PlainLanguageMove.Describe(last)}."
                    : "You have not made a move in this game yet.",
                "neutral",
                "explain",
                Pose("talking_1", request),
                false,
                "scripted:last-move",
                null),
            CharacterQuestionKind.Performance => new CharacterDialogueResponse(
                facts.Performance ??
                    "I do not have enough completed games to assess your performance yet, and I will not invent an assessment.",
                "calm",
                "reassure",
                Pose("hands_clasped", request),
                false,
                "scripted:performance",
                null),
            _ => new CharacterDialogueResponse(
                "Ask me for an evaluation, a hint, your last move, or your progress.",
                "neutral",
                "explain",
                Pose("neutral_1", request),
                false,
                "scripted:assistance",
                null),
        };
    }

    private static string? Pose(string preferred, CharacterDialogueRequest request) =>
        request.AllowedPoseIds.Contains(preferred) ? preferred : null;
}
