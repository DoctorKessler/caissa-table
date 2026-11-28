using System.Text.RegularExpressions;

namespace Caissa.Core.Chess;

/// <summary>Explain referee-provided standard algebraic notation in beginner-friendly language.</summary>
public static class PlainLanguageMove
{
    private static readonly Regex Pattern = new(@"^(?<piece>[KQRBN])?(?<origin>[a-h1-8]{0,2})(?<capture>x)?(?<target>[a-h][1-8])(?:=(?<promotion>[QRBN]))?(?<check>[+#])?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Question = new(@"\b(?:what\s+(?:does|is)|explain|meaning\s+of|how\s+(?:do\s+i\s+)?(?:read|interpret))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex QuestionBeforeToken = new(@"\b(?:what\s+(?:does|is)|explain|meaning\s+of|how\s+(?:do\s+i\s+)?(?:read|interpret))(?:\s+the)?\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CurrentPosition = new(@"\b(?:here|this\s+(?:position|board|move)|current|my\s+(?:position|move)|on\s+the\s+board)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Token = new(@"(?<![A-Za-z0-9])(?:O-O-O|O-O|[KQRBN]?[a-h1-8]{0,2}x?[a-h][1-8](?:=[QRBN])?)[+#]?(?![A-Za-z0-9])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Explain an explicitly requested notation token; return null for position-specific or ambiguous questions.</summary>
    public static string? AnswerNotationQuestion(string question)
    {
        if (string.IsNullOrWhiteSpace(question) || !Question.IsMatch(question) || CurrentPosition.IsMatch(question)) return null;
        var matches = Token.Matches(question);
        if (matches.Count != 1 || !QuestionBeforeToken.IsMatch(question[..matches[0].Index])) return null;
        var san = matches[0].Value;
        var description = Describe(san);
        return description == san ? null : description.StartsWith("castles", StringComparison.Ordinal)
            ? $"{san} means the king {description}." : $"{san} means the {description}.";
    }

    /// <summary>Describe SAN without inferring tactics; unrecognized notation is returned unchanged.</summary>
    public static string Describe(string san)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(san);
        var text = san.Trim();
        var suffix = text.EndsWith('#') ? ", delivering checkmate" : text.EndsWith('+') ? ", giving check" : "";
        var castle = text.TrimEnd('+', '#');
        if (castle is "O-O" or "0-0") return "castles on the king's side" + suffix;
        if (castle is "O-O-O" or "0-0-0") return "castles on the queen's side" + suffix;
        var match = Pattern.Match(text);
        if (!match.Success) return text;
        var piece = Piece(match.Groups["piece"].Value);
        var origin = match.Groups["origin"].Value;
        var captures = match.Groups["capture"].Success;
        var promotes = match.Groups["promotion"].Success;
        var target = match.Groups["target"].Value;
        if (piece == "pawn" && ((!captures && origin.Length != 0) ||
            (captures && (origin.Length != 1 || origin[0] is < 'a' or > 'h')))) return text;
        if (promotes && (piece != "pawn" || target[1] is not ('1' or '8'))) return text;
        var from = origin.Length switch
        {
            1 when char.IsLetter(origin[0]) => $" from the {origin}-file",
            1 => $" from rank {origin}",
            2 => $" from {origin}",
            _ => "",
        };
        var verb = captures ? " captures on " : " moves to ";
        var promotion = promotes ? $" and promotes to a {Piece(match.Groups["promotion"].Value)}" : "";
        return $"{piece}{from}{verb}{target}{promotion}{suffix}";
    }

    private static string Piece(string value) => value switch
    {
        "K" => "king", "Q" => "queen", "R" => "rook", "B" => "bishop", "N" => "knight", _ => "pawn",
    };
}
