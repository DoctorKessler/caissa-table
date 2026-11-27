using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Caissa.Core.Zero;

/// <summary>Stable schema ids for Zero contracts and persisted state.</summary>
public static class ZeroSchemas
{
    public const string Observation = "caissa/zero-observation/v1";
    public const string CommentaryOpportunity = "caissa/zero-opportunity/v1";
    public const string Lore = "caissa/zero-lore/v1";
    public const string TrainingState = "caissa/zero-training/v3";
    public const string FinalAssessment = "caissa/zero-final-assessment/v1";
    public const string TrainingStateV2 = "caissa/zero-training/v2";
    public const string TrainingStateV1 = "caissa/zero-training/v1";
}

/// <summary>
/// One serializer for every Zero contract. JSON is snake_case, enums are strings,
/// nulls are omitted when writing, and unknown properties are ignored so an older
/// reader can inspect a newer observation without crashing.
/// </summary>
public static class ZeroJson
{
    /// <summary>Shared options. Treat as read-only; do not mutate after first use.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(
            new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
        return options;
    }

    /// <summary>Deserialize one contract from JSON.</summary>
    /// <exception cref="InvalidDataException">The JSON is empty, malformed, or not this contract.</exception>
    public static T Deserialize<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException($"{typeof(T).Name} JSON is empty");
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, Options)
                ?? throw new InvalidDataException($"{typeof(T).Name} JSON produced null");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException(
                $"{typeof(T).Name} JSON is invalid: {error.Message}", error);
        }
    }

    /// <summary>Serialize one contract to its canonical JSON form.</summary>
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
}

/// <summary>One or more contract violations, each naming the field and the fix.</summary>
public sealed class ZeroContractException : Exception
{
    public ZeroContractException(string contract, IReadOnlyList<string> errors)
        : base($"{contract} is invalid: {string.Join("; ", errors)}")
    {
        Contract = contract;
        Errors = errors;
    }

    public string Contract { get; }

    public IReadOnlyList<string> Errors { get; }
}

/// <summary>Small shared checks. Errors are collected, never thrown, so callers see all of them.</summary>
internal static class ZeroCheck
{
    public const string PoseIdPattern = "^[a-z][a-z0-9_]{0,31}$";
    public const string SnakeCasePattern = "^[a-z][a-z0-9_]{0,63}$";

    private static readonly Regex StableIdPattern = new(
        "^[a-z0-9][a-z0-9_-]{0,63}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SnakeCase = new(
        SnakeCasePattern,
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PoseId = new(
        PoseIdPattern,
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SquareName = new(
        "^[a-h][1-8]$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static void Schema(
        List<string> errors,
        string contract,
        string? actual,
        string expected)
    {
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            errors.Add($"{contract}.schema must be '{expected}', not '{actual ?? "<null>"}'");
        }
    }

    public static void StableId(List<string> errors, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !StableIdPattern.IsMatch(value))
        {
            errors.Add($"{field} must match [a-z0-9][a-z0-9_-]{{0,63}}, not '{value ?? "<null>"}'");
        }
    }

    public static void SnakeCaseName(List<string> errors, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !SnakeCase.IsMatch(value))
        {
            errors.Add($"{field} must match {SnakeCasePattern}, not '{value ?? "<null>"}'");
        }
    }

    public static void Pose(List<string> errors, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !PoseId.IsMatch(value))
        {
            errors.Add($"{field} must match {PoseIdPattern}, not '{value ?? "<null>"}'");
        }
    }

    public static void Square(List<string> errors, string field, string? value)
    {
        if (value is not null && !SquareName.IsMatch(value))
        {
            errors.Add($"{field} must be a square like e4, not '{value}'");
        }
    }

    public static void NotBlank(List<string> errors, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{field} is required");
        }
    }

    public static void NonNegative(List<string> errors, string field, long value)
    {
        if (value < 0)
        {
            errors.Add($"{field} must be >= 0, not {value}");
        }
    }

    public static bool AllUnique(IReadOnlyList<string> values) =>
        values.Count == values.Distinct(StringComparer.Ordinal).Count();
}
