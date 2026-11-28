using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Caissa.Core.Zero;
using Godot;

namespace CaissaGame.Interaction;

/// <summary>
/// Reuses <see cref="ZeroChatClient"/> instead of starting a second inference
/// stack. The caller supplies the already-built <see cref="ZeroChatRequest"/> as
/// <see cref="CharacterDialogueRequest.ProviderContext"/>; this provider does not
/// know chess rules, engine analysis or the scene tree.
/// </summary>
public sealed class LocalLlmDialogueProvider : ICharacterDialogueProvider
{
    private readonly ZeroChatClient _client;
    private readonly Func<string, string, CancellationToken, Task<ZeroSemanticRecall?>>? _recall;

    public LocalLlmDialogueProvider(ZeroChatClient client,
        Func<string, string, CancellationToken, Task<ZeroSemanticRecall?>>? recall = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _recall = recall;
    }

    public string ProviderId => "local-llm";

    public async Task<CharacterDialogueResponse> GenerateAsync(
        CharacterDialogueRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ProviderContext is not ZeroChatRequest zeroRequest)
        {
            return CharacterDialogueResponse.Failed(
                "local-llm requires a prepared ZeroChatRequest in ProviderContext");
        }

        try
        {
            if (request.QuestionKind == CharacterQuestionKind.Freeform)
            {
                var semantic = _recall is null ? null : await _recall(
                    zeroRequest.PlayerQuestion, request.SessionId, cancellationToken).ConfigureAwait(false);
                if (OS.IsDebugBuild()) GD.Print(semantic is null
                    ? "zero-memory: using fallback retrieval"
                    : $"zero-memory: semantic statements={semantic.PlayerStatements.Count} chess={semantic.ChessPassages.Count}");
                IReadOnlyList<ZeroConversationTurn>? recalled = semantic?.PlayerStatements;
                if (semantic is { ChessPassages.Count: > 0 })
                    zeroRequest = zeroRequest with { ChessKnowledge = semantic.ChessPassages };
                if (recalled is null && zeroRequest.MemoryCandidates is { Count: > 0 } candidates)
                    recalled = await _client.SelectMemoriesAsync(
                    zeroRequest.PlayerQuestion, candidates,
                    zeroRequest.ConversationMemory ?? Array.Empty<ZeroConversationTurn>(), cancellationToken)
                    .ConfigureAwait(false);
                if (recalled is not null) zeroRequest = zeroRequest with { ConversationMemory = recalled };
            }
            var reply = await _client
                .GeneratePlanAsync(zeroRequest, cancellationToken)
                .ConfigureAwait(false);
            var line = reply.Line;
            if (!line.FromModel)
            {
                GD.Print(
                    $"local-llm: fallback source={line.Source} " +
                    $"question={request.PlayerQuestion}");
            }
            var poseId = reply.Plan?.Beats.FirstOrDefault()?.PoseId ?? line.PoseId;
            return new CharacterDialogueResponse(
                line.Speech,
                line.Expression,
                line.Delivery,
                poseId,
                line.FromModel,
                line.Source,
                null,
                line.FromModel ? reply.Plan : null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            return CharacterDialogueResponse.Failed(
                $"local-llm: {error.GetType().Name}: {error.Message}");
        }
    }
}
