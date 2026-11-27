using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace CaissaGame.Presentation.Characters;

/// <summary>
/// One approved pose plus the semantic data used to select it. The texture,
/// canvas and anchor are read from the approved package manifest; this type only
/// adds selection metadata.
/// </summary>
public sealed class CharacterPoseDefinition
{
    public string PoseId { get; init; } = string.Empty;

    public string TexturePath { get; init; } = string.Empty;

    public Texture2D Texture { get; init; } = null!;

    public IReadOnlyList<string> EmotionTags { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> IntentTags { get; init; } = Array.Empty<string>();

    public bool IdleCompatible { get; init; }

    public bool SpeakingCompatible { get; init; }

    public float Weight { get; init; }

    public double HoldMinSeconds { get; init; }

    public double HoldMaxSeconds { get; init; }

    public string? FallbackPose { get; init; }

    public bool HasEmotion(string tag) =>
        EmotionTags.Contains(tag, StringComparer.Ordinal);

    public bool HasIntent(string tag) =>
        IntentTags.Contains(tag, StringComparer.Ordinal);
}

/// <summary>
/// Read-only semantic registry for one character's approved pose package. It
/// joins the existing manifest (textures, canvas, anchor, scale) with the
/// authored selection data in <c>registry.json</c>. Loading validates that the
/// two files describe exactly the same set of stable pose ids.
/// </summary>
/// <remarks>
/// No clock, network or random source is used while loading or resolving. The
/// controller owns weighted selection and no-repeat policy; this class only
/// returns deterministic candidate sets and fallback chains.
/// </remarks>
public sealed class CharacterPoseRegistry
{
    public const string RegistrySchema = "caissa/character-pose-registry/v1";
    public const string ManifestSchema = "caissa/character-pose-manifest/v1";

    private readonly Dictionary<string, CharacterPoseDefinition> _byId;

    private CharacterPoseRegistry(
        string characterId,
        string defaultPoseId,
        int selectionSeed,
        Vector2I canvasSize,
        float pixelsPerMeter,
        float anchorPixelY,
        IReadOnlyList<CharacterPoseDefinition> poses)
    {
        CharacterId = characterId;
        DefaultPoseId = defaultPoseId;
        SelectionSeed = selectionSeed;
        CanvasSize = canvasSize;
        PixelsPerMeter = pixelsPerMeter;
        AnchorPixelY = anchorPixelY;
        Poses = poses;
        _byId = poses.ToDictionary(pose => pose.PoseId, StringComparer.Ordinal);
        EmotionTags = poses
            .SelectMany(pose => pose.EmotionTags)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(tag => tag, StringComparer.Ordinal)
            .ToArray();
        IntentTags = poses
            .SelectMany(pose => pose.IntentTags)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(tag => tag, StringComparer.Ordinal)
            .ToArray();
    }

    public string CharacterId { get; }

    public string DefaultPoseId { get; }

    public int SelectionSeed { get; }

    public Vector2I CanvasSize { get; }

    public float PixelsPerMeter { get; }

    public float AnchorPixelY { get; }

    public IReadOnlyList<CharacterPoseDefinition> Poses { get; }

    public IReadOnlyList<string> EmotionTags { get; }

    public IReadOnlyList<string> IntentTags { get; }

    /// <summary>Look up a stable pose id, case-insensitively.</summary>
    public bool TryGet(string? poseId, out CharacterPoseDefinition definition)
    {
        definition = null!;
        if (string.IsNullOrWhiteSpace(poseId))
        {
            return false;
        }

        return _byId.TryGetValue(poseId.Trim().ToLowerInvariant(), out definition!);
    }

    /// <summary>
    /// Return the authored fallback pose for a registered id, then the package
    /// default, then the first registered pose. The fallback is one authored
    /// step, not a walk to the end of every fallback: eureka intentionally falls
    /// back to neutral_2. The result is always one of the registered poses.
    /// </summary>
    public CharacterPoseDefinition ResolveFallback(string? poseId)
    {
        if (TryGet(poseId, out var definition) &&
            !string.IsNullOrEmpty(definition.FallbackPose) &&
            TryGet(definition.FallbackPose, out var fallback))
        {
            return fallback;
        }

        return TryGet(DefaultPoseId, out var defaultPose) ? defaultPose : Poses[0];
    }

    /// <summary>
    /// Return the state-compatible poses for a cue and report which matching
    /// level produced the set. Relaxation is deterministic, in this order:
    /// emotion + intent, emotion, intent, state default. State compatibility is
    /// never relaxed: idle/listening require idle poses and speaking requires a
    /// pose whose package data allows talking.
    /// </summary>
    public IReadOnlyList<CharacterPoseDefinition> Candidates(
        PresentationState state,
        PresentationCue cue,
        out string match)
    {
        cue = cue.Normalized();
        var compatible = Poses
            .Where(pose => IsCompatible(pose, state))
            .ToList();
        if (compatible.Count == 0)
        {
            match = "none";
            return Array.Empty<CharacterPoseDefinition>();
        }

        if (cue.Emotion.Length > 0 && cue.Intent.Length > 0)
        {
            var exact = compatible
                .Where(pose => pose.HasEmotion(cue.Emotion) && pose.HasIntent(cue.Intent))
                .ToList();
            if (exact.Count > 0)
            {
                match = "emotion+intent";
                return exact;
            }
        }

        if (cue.Emotion.Length > 0)
        {
            var byEmotion = compatible
                .Where(pose => pose.HasEmotion(cue.Emotion))
                .ToList();
            if (byEmotion.Count > 0)
            {
                match = "emotion";
                return byEmotion;
            }
        }

        if (cue.Intent.Length > 0)
        {
            var byIntent = compatible
                .Where(pose => pose.HasIntent(cue.Intent))
                .ToList();
            if (byIntent.Count > 0)
            {
                match = "intent";
                return byIntent;
            }
        }

        var preferred = state switch
        {
            PresentationState.Processing => compatible
                .Where(pose => pose.HasIntent("process"))
                .ToList(),
            PresentationState.Listening => compatible
                .Where(pose => pose.HasIntent("listen"))
                .ToList(),
            _ => new List<CharacterPoseDefinition>(),
        };
        if (preferred.Count > 0)
        {
            match = "state";
            return preferred;
        }

        match = "fallback";
        return compatible;
    }

    /// <summary>True when the pose may be used in the given state.</summary>
    public static bool IsCompatible(
        CharacterPoseDefinition pose,
        PresentationState state) => state switch
    {
        PresentationState.Idle or PresentationState.Listening => pose.IdleCompatible,
        PresentationState.Speaking => pose.SpeakingCompatible,
        PresentationState.Processing => true,
        _ => true,
    };

    /// <summary>
    /// Load and validate the manifest and registry. The manifest supplies the
    /// approved texture set, 500x700 canvas, 280 px/m scale and anchor row 616;
    /// the registry must not add an asset the manifest does not contain.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Either file is missing, malformed, has a schema mismatch, or the two pose
    /// sets disagree. The message lists every validation error it found.
    /// </exception>
    public static CharacterPoseRegistry Load(string manifestPath, string registryPath)
    {
        if (string.IsNullOrWhiteSpace(manifestPath))
        {
            throw new ArgumentException("manifest path is required", nameof(manifestPath));
        }

        if (string.IsNullOrWhiteSpace(registryPath))
        {
            throw new ArgumentException("registry path is required", nameof(registryPath));
        }

        var errors = new List<string>();
        var manifestText = Godot.FileAccess.GetFileAsString(manifestPath);
        if (string.IsNullOrWhiteSpace(manifestText))
        {
            throw new InvalidOperationException($"Could not read pose manifest {manifestPath}");
        }

        var registryText = Godot.FileAccess.GetFileAsString(registryPath);
        if (string.IsNullOrWhiteSpace(registryText))
        {
            throw new InvalidOperationException($"Could not read pose registry {registryPath}");
        }

        JsonDocument manifest;
        JsonDocument registry;
        try
        {
            manifest = JsonDocument.Parse(manifestText);
            registry = JsonDocument.Parse(registryText);
        }
        catch (JsonException error)
        {
            throw new InvalidOperationException(
                $"Invalid pose JSON: {error.Message}", error);
        }

        using (manifest)
        using (registry)
        {
            var manifestRoot = manifest.RootElement;
            var registryRoot = registry.RootElement;

            var manifestSchema = manifestRoot.TryGetProperty("schema", out var manifestSchemaElement)
                ? manifestSchemaElement.GetString()
                : null;
            if (!string.Equals(manifestSchema, ManifestSchema, StringComparison.Ordinal))
            {
                errors.Add(
                    $"manifest schema must be {ManifestSchema}, not '{manifestSchema ?? "<missing>"}'");
            }

            var registrySchema = registryRoot.TryGetProperty("schema", out var registrySchemaElement)
                ? registrySchemaElement.GetString()
                : null;
            if (!string.Equals(registrySchema, RegistrySchema, StringComparison.Ordinal))
            {
                errors.Add(
                    $"registry schema must be {RegistrySchema}, not '{registrySchema ?? "<missing>"}'");
            }

            var manifestCharacter = manifestRoot.TryGetProperty("character_id", out var mc)
                ? mc.GetString()
                : null;
            var registryCharacter = registryRoot.TryGetProperty("character_id", out var rc)
                ? rc.GetString()
                : null;
            if (!string.Equals(manifestCharacter, registryCharacter, StringComparison.Ordinal))
            {
                errors.Add(
                    $"character_id mismatch: manifest '{manifestCharacter ?? "<missing>"}' vs " +
                    $"registry '{registryCharacter ?? "<missing>"}'");
            }

            var canvasSize = new Vector2I(500, 700);
            var pixelsPerMeter = 280f;
            var anchorPixelY = 616f;
            try
            {
                var canvas = manifestRoot.GetProperty("canvas");
                canvasSize = new Vector2I(
                    canvas.GetProperty("width").GetInt32(),
                    canvas.GetProperty("height").GetInt32());
                var anchor = manifestRoot.GetProperty("anchor");
                pixelsPerMeter = anchor.GetProperty("pixels_per_meter").GetSingle();
                anchorPixelY = anchor.GetProperty("pixel")[1].GetSingle();
            }
            catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException)
            {
                errors.Add($"manifest canvas/anchor block is incomplete: {error.Message}");
            }

            if (canvasSize.X <= 0 || canvasSize.Y <= 0)
            {
                errors.Add($"manifest canvas must be positive, not {canvasSize}");
            }

            if (!float.IsFinite(pixelsPerMeter) || pixelsPerMeter <= 0)
            {
                errors.Add($"manifest pixels_per_meter must be positive, not {pixelsPerMeter}");
            }

            if (!float.IsFinite(anchorPixelY))
            {
                errors.Add("manifest anchor pixel row must be finite");
            }

            var manifestPoses = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                foreach (var element in manifestRoot.GetProperty("poses").EnumerateArray())
                {
                    var id = element.GetProperty("id").GetString()?.Trim().ToLowerInvariant();
                    var texture = element.GetProperty("texture").GetString()?.Trim();
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(texture))
                    {
                        errors.Add("manifest contains a pose with a blank id or texture");
                        continue;
                    }

                    if (!manifestPoses.TryAdd(id, texture))
                    {
                        errors.Add($"manifest duplicates pose id '{id}'");
                    }
                }
            }
            catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException)
            {
                errors.Add($"manifest poses block is incomplete: {error.Message}");
            }

            var defaultPoseId = registryRoot.TryGetProperty("default_pose_id", out var defaultElement)
                ? defaultElement.GetString()?.Trim().ToLowerInvariant() ?? string.Empty
                : string.Empty;
            if (defaultPoseId.Length == 0)
            {
                errors.Add("registry default_pose_id is required");
            }

            var selectionSeed = registryRoot.TryGetProperty("selection_seed", out var seedElement)
                ? seedElement.GetInt32()
                : 0;
            if (selectionSeed == 0)
            {
                errors.Add("registry selection_seed must be a non-zero deterministic seed");
            }

            var definitions = new List<CharacterPoseDefinition>();
            var registryIds = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (var element in registryRoot.GetProperty("poses").EnumerateArray())
                {
                    var id = element.TryGetProperty("pose_id", out var idElement)
                        ? idElement.GetString()?.Trim().ToLowerInvariant() ?? string.Empty
                        : string.Empty;
                    if (id.Length == 0)
                    {
                        errors.Add("registry contains a pose with a blank pose_id");
                        continue;
                    }

                    if (!registryIds.Add(id))
                    {
                        errors.Add($"registry duplicates pose id '{id}'");
                        continue;
                    }

                    if (!manifestPoses.TryGetValue(id, out var texturePath))
                    {
                        errors.Add($"registry pose '{id}' is not present in the manifest");
                        continue;
                    }

                    var emotionTags = ReadTags(element, "emotion_tags", id, errors);
                    var intentTags = ReadTags(element, "intent_tags", id, errors);
                    var idle = element.TryGetProperty("idle", out var idleElement) &&
                        idleElement.ValueKind == JsonValueKind.True;
                    var speaking = element.TryGetProperty("speaking", out var speakingElement) &&
                        speakingElement.ValueKind == JsonValueKind.True;
                    var weight = ReadFloat(element, "weight", 0f, id, errors);
                    var holdMin = ReadDouble(element, "hold_min_seconds", 0, id, errors);
                    var holdMax = ReadDouble(element, "hold_max_seconds", 0, id, errors);
                    var fallback = element.TryGetProperty("fallback_pose", out var fallbackElement) &&
                        fallbackElement.ValueKind == JsonValueKind.String
                        ? fallbackElement.GetString()?.Trim().ToLowerInvariant()
                        : null;

                    if (!float.IsFinite(weight) || weight <= 0)
                    {
                        errors.Add($"pose '{id}' weight must be positive, not {weight}");
                    }

                    if (!double.IsFinite(holdMin) || holdMin <= 0)
                    {
                        errors.Add($"pose '{id}' hold_min_seconds must be positive");
                    }

                    if (!double.IsFinite(holdMax) || holdMax < holdMin)
                    {
                        errors.Add($"pose '{id}' hold_max_seconds must be at least its minimum");
                    }

                    var fullTexturePath = ManifestDirectory(manifestPath) + texturePath;
                    var texture = GD.Load<Texture2D>(fullTexturePath);
                    if (texture is null)
                    {
                        errors.Add($"pose '{id}' texture could not be loaded: {fullTexturePath}");
                    }
                    else if (texture.GetWidth() != canvasSize.X ||
                        texture.GetHeight() != canvasSize.Y)
                    {
                        errors.Add(
                            $"pose '{id}' texture is {texture.GetWidth()}x{texture.GetHeight()}, " +
                            $"expected {canvasSize.X}x{canvasSize.Y}");
                    }

                    definitions.Add(new CharacterPoseDefinition
                    {
                        PoseId = id,
                        TexturePath = fullTexturePath,
                        Texture = texture!,
                        EmotionTags = emotionTags,
                        IntentTags = intentTags,
                        IdleCompatible = idle,
                        SpeakingCompatible = speaking,
                        Weight = weight,
                        HoldMinSeconds = holdMin,
                        HoldMaxSeconds = holdMax,
                        FallbackPose = string.IsNullOrEmpty(fallback) ? null : fallback,
                    });
                }
            }
            catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException)
            {
                errors.Add($"registry poses block is incomplete: {error.Message}");
            }

            foreach (var id in manifestPoses.Keys)
            {
                if (!registryIds.Contains(id))
                {
                    errors.Add($"manifest pose '{id}' has no semantic registry entry");
                }
            }

            if (defaultPoseId.Length > 0)
            {
                var defaultDefinition = definitions.FirstOrDefault(
                    pose => pose.PoseId == defaultPoseId);
                if (defaultDefinition is null)
                {
                    errors.Add($"default_pose_id '{defaultPoseId}' is not registered");
                }
                else if (!defaultDefinition.IdleCompatible)
                {
                    errors.Add(
                        $"default_pose_id '{defaultPoseId}' must be idle-compatible");
                }
            }

            foreach (var definition in definitions)
            {
                if (definition.FallbackPose is not null &&
                    !registryIds.Contains(definition.FallbackPose))
                {
                    errors.Add(
                        $"pose '{definition.PoseId}' fallback_pose " +
                        $"'{definition.FallbackPose}' is not registered");
                }
            }

            if (!definitions.Any(pose => pose.IdleCompatible))
            {
                errors.Add("registry has no idle-compatible pose");
            }

            if (!definitions.Any(pose => pose.SpeakingCompatible))
            {
                errors.Add("registry has no speaking-compatible pose");
            }

            if (errors.Count > 0)
            {
                throw new InvalidOperationException(
                    "Invalid character pose registry: " + string.Join("; ", errors));
            }

            return new CharacterPoseRegistry(
                registryCharacter ?? string.Empty,
                defaultPoseId,
                selectionSeed,
                canvasSize,
                pixelsPerMeter,
                anchorPixelY,
                definitions);
        }
    }

    private static List<string> ReadTags(
        JsonElement element,
        string property,
        string poseId,
        List<string> errors)
    {
        var tags = new List<string>();
        if (!element.TryGetProperty(property, out var array) ||
            array.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"pose '{poseId}' {property} must be an array");
            return tags;
        }

        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                errors.Add($"pose '{poseId}' {property} must contain strings");
                continue;
            }

            var tag = item.GetString()?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(tag))
            {
                errors.Add($"pose '{poseId}' {property} must not contain blank tags");
                continue;
            }

            if (!tags.Contains(tag, StringComparer.Ordinal))
            {
                tags.Add(tag);
            }
        }

        return tags;
    }

    private static float ReadFloat(
        JsonElement element,
        string property,
        float fallback,
        string poseId,
        List<string> errors)
    {
        if (!element.TryGetProperty(property, out var value) ||
            value.ValueKind != JsonValueKind.Number)
        {
            errors.Add($"pose '{poseId}' {property} must be a number");
            return fallback;
        }

        return value.GetSingle();
    }

    private static double ReadDouble(
        JsonElement element,
        string property,
        double fallback,
        string poseId,
        List<string> errors)
    {
        if (!element.TryGetProperty(property, out var value) ||
            value.ValueKind != JsonValueKind.Number)
        {
            errors.Add($"pose '{poseId}' {property} must be a number");
            return fallback;
        }

        return value.GetDouble();
    }

    private static string ManifestDirectory(string manifestPath)
    {
        var separator = manifestPath.LastIndexOf('/');
        return separator >= 0 ? manifestPath[..(separator + 1)] : "res://";
    }
}
