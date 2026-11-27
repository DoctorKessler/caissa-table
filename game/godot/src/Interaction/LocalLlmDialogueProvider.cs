using System;
using System.Linq;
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

    public LocalLlmDialogueProvider(ZeroChatClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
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
