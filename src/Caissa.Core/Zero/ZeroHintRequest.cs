using System.Text.RegularExpressions;

namespace Caissa.Core.Zero;

/// <summary>Player-selected detail for a position-specific hint.</summary>
public enum ZeroHintRequestKind { None, Guided, SpecificMove }

/// <summary>Recognize clear requests for current-board assistance without invoking a model.</summary>
public static class ZeroHintRequest
{
    /// <summary>Recognize a short acceptance of an immediately preceding hint offer.</summary>
    public static bool IsAffirmative(string? text) => Regex.IsMatch(text ?? string.Empty,
        @"^\s*(?:yes|yeah|yep|sure|please|go ahead|okay|ok)(?:[ ,]+please)?[.!]?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Classify a typed request. Returns None for unrelated, historical, or definitional questions.</summary>
    public static ZeroHintRequestKind Classify(string? text)
    {
        var value = (text ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length == 0 || Regex.IsMatch(value, @"\b(?:coty|lore|story|past|remember|mean|meaning|definition)\b") ||
            Regex.IsMatch(value, @"^what\s+(?:is|are|does)\s+(?:a\s+|the\s+)?(?:hint|tip)\b")) return ZeroHintRequestKind.None;
        if (Regex.IsMatch(value, @"\b(?:best|specific|suggested|recommended|right)\s+move\b|\b(?:which|what)\s+move\b|\bwhat\s+should\s+i\s+play\b|\b(?:show|tell|give)\s+me\s+the\s+move\b"))
            return ZeroHintRequestKind.SpecificMove;
        var asks = value.EndsWith('?') || Regex.IsMatch(value, @"^what\s+should\s+i\s+(?:look|consider|focus)\b") || Regex.IsMatch(value, @"^(?:hint|hints|tips?|help|any|can|could|would|may|please|give|show|tell|i\s+(?:need|want))\b");
        if (asks && Regex.IsMatch(value, @"\b(?:hints?|tips?|suggestions?|clues?)\b|\bwhat\s+should\s+i\s+(?:look|consider|focus)\b|\bhelp\s+me\s+(?:choose|play|decide)\b"))
            return ZeroHintRequestKind.Guided;
        return ZeroHintRequestKind.None;
    }
}
