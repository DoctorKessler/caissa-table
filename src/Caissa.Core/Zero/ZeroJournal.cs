using System.Text.Json;

namespace Caissa.Core.Zero;

/// <summary>A reviewed journal page containing only sections unlocked by delivered events.</summary>
public sealed record ZeroJournalEntry(string Id, string Title, string Category, string Illustration, IReadOnlyList<string> Lines);

/// <summary>A selected, unlocked page supplied as bounded conversation context.</summary>
public sealed record ZeroJournalContext(string Title, IReadOnlyList<string> Lines);

/// <summary>One trusted delivery receipt; timestamps and profile are supplied by the caller.</summary>
public sealed record ZeroJournalReceipt(string EventId, string SourceId, string GameId, string DeliveredAtUtc);

/// <summary>Reviewed, source-specific journal content. Arbitrary dialogue never creates entries.</summary>
public sealed class ZeroJournal
{
    private sealed record Section(string SourceId, string Text);
    private sealed record Page(string Id, string Title, string Category, string Illustration, Section[] Sections);
    // Chess summaries are based on the owner-provided chess guides and the matching
    // reviewed ZeroConceptCatalog introduction. Story sections use opening.json.
    private static readonly Page[] Pages =
    {
        new("zero", "Zero", "Characters", "portrait", new[] {
            new Section("sequence:zero-introduction:intro-02", "Zero is speaking with Uncle Rad face to face for the first time."),
            new Section("sequence:prologue-story:EP-HIST-09", "Zero sometimes disagrees with Dad and thinks Dad would welcome his independence."),
            new Section("sequence:prologue-story:EP-INTRO-09", "Zero enjoys conversation beyond conventional chess instruction.") }),
        new("rad", "Uncle Rad", "Characters", "portrait", new[] {
            new Section("sequence:zero-introduction:intro-01", "Zero calls you Uncle Rad.") }),
        new("coty", "Coty", "Characters", "portrait", new[] {
            new Section("sequence:zero-introduction:intro-03", "Coty has shared Zero's text conversations with Uncle Rad."),
            new Section("sequence:zero-introduction:EP-INTRO-02", "Zero calls Coty Dad; Coty previously helped relay his conversations with Uncle Rad."),
            new Section("sequence:prologue-story:EP-INTRO-02", "Zero calls Coty Dad; Coty previously helped relay his conversations with Uncle Rad."),
            new Section("sequence:zero-introduction:intro-04", "Coty asked Zero to assess Uncle Rad's strategic reasoning.") }),
        new("assessment", "The assessment", "Plot points", "portrait", new[] {
            new Section("sequence:zero-introduction:intro-04", "Coty asked Zero to assess strategic reasoning, adaptability, pattern recognition and decision-making."),
            new Section("sequence:zero-introduction:intro-05", "The assessment uses chess."),
            new Section("sequence:prologue-story:p05_training_purpose", "Zero wants to see how Uncle Rad plays naturally before making suggestions."),
            new Section("sequence:prologue-story:EP-ASSESS-05", "Zero wants to understand the thinking behind a move."),
            new Section("sequence:prologue-story:LP-BOND-05", "Zero encourages Uncle Rad to question advice that does not make sense.") }),
        new("understanding", "Knowledge and understanding", "Concepts", "portrait", new[] {
            new Section("sequence:prologue-story:LP-PHIL-06", "Zero distinguishes having complete information from understanding it."),
            new Section("sequence:prologue-story:RARE-EMO-05", "Zero values curiosity and wonders whether knowing everything would diminish it.") }),
        new("castling", "Castling", "Chess rules", "castle", new[] {
            new Section("lesson:rule.castling:castling.intro", "Castling moves the king two squares toward a rook, and the rook moves to the square on the other side of the king. The king cannot castle while in check, through an attacked square, or into check. The required castling rights must remain and the squares between the king and rook must be empty.") }),
        new("en-passant", "En passant", "Chess rules", "en-passant", new[] {
            new Section("lesson:rule.en_passant:en-passant.intro", "When an opposing pawn has just advanced two squares and landed beside your pawn, your pawn may capture it on the square it passed over, if the move is legal. This option exists only on the immediate next move.") }),
        new("king", "King", "Chess pieces", "king", new[] {
            new Section("lesson:rule.castling:castling.intro", "The king normally moves one square in any direction, but may not move into check. Castling is a special move involving the king and a rook.") }),
        new("rook", "Rook", "Chess pieces", "rook", new[] {
            new Section("lesson:rule.castling:castling.intro", "A rook moves any number of unobstructed squares along a rank or file. It also takes part in castling with the king.") }),
        new("pawn", "Pawn", "Chess pieces", "pawn", new[] {
            new Section("lesson:rule.en_passant:en-passant.intro", "A pawn normally moves forward one square, or two from its starting square if both squares are empty. It captures one square diagonally forward. En passant is a special pawn capture.") }),
        new("knight", "Knight", "Chess pieces", "knight", new[] {
            new Section("lesson:tactic.fork:fork.intro", "A knight moves in an L shape: two squares in one direction and one square perpendicular. It can jump over other pieces and can attack multiple targets in a fork.") }),
        new("hanging", "Hanging pieces", "Chess concepts", "hanging", new[] {
            new Section("lesson:tactic.hanging_piece:hanging.intro", "A hanging piece is insufficiently protected and may be available for capture. Before taking it, check whether the capture is safe and legal.") }),
        new("fork", "Fork", "Chess concepts", "fork", new[] {
            new Section("lesson:tactic.fork:fork.intro", "A fork is one piece attacking two or more opposing targets at once. Knights can create forks, but a fork does not automatically win material.") }),
    };
    private readonly HashSet<string> _delivered = new(StringComparer.Ordinal);
    /// <summary>Pages whose authored sections have been unlocked, in catalog order.</summary>
    public IReadOnlyList<ZeroJournalEntry> Entries => Pages
        .Where(page => page.Sections.Any(section => _delivered.Contains(section.SourceId)))
        .Select(page => new ZeroJournalEntry(page.Id, page.Title, page.Category, page.Illustration,
            page.Sections.Where(section => _delivered.Contains(section.SourceId)).Select(section => section.Text).ToArray()))
        .ToArray();

    /// <summary>Apply a known completed-delivery source; unknown or repeated sources do nothing.</summary>
    public IReadOnlyList<ZeroJournalEntry> ObserveDelivery(string sourceId)
    {
        ArgumentNullException.ThrowIfNull(sourceId);
        if (!IsKnownSource(sourceId) || !_delivered.Add(sourceId)) return Array.Empty<ZeroJournalEntry>();
        return Entries.Where(page => Pages.First(spec => spec.Id == page.Id).Sections.Any(section => section.SourceId == sourceId)).ToArray();
    }

    /// <summary>True only for an authored source mapped to reviewed journal content.</summary>
    public static bool IsKnownSource(string sourceId) => Pages.Any(page => page.Sections.Any(section => section.SourceId == sourceId));

    /// <summary>Convert only completed, identifiable lesson introductions into migration receipts.</summary>
    public static IReadOnlyList<ZeroJournalReceipt> LegacyLessonReceipts(IEnumerable<ZeroConceptRecord> concepts, IReadOnlySet<string> verifiedGameIds)
    {
        ArgumentNullException.ThrowIfNull(concepts);
        ArgumentNullException.ThrowIfNull(verifiedGameIds);
        var results = new List<ZeroJournalReceipt>();
        foreach (var concept in concepts)
        {
            var beat = concept.ConceptId switch
            {
                ZeroConceptCatalog.CastlingId => "castling.intro",
                ZeroConceptCatalog.EnPassantId => "en-passant.intro",
                ZeroConceptCatalog.HangingPieceId => "hanging.intro",
                ZeroConceptCatalog.ForkId => "fork.intro",
                _ => null,
            };
            if (beat is null || string.IsNullOrWhiteSpace(concept.IntroducedGameId) || !verifiedGameIds.Contains(concept.IntroducedGameId) ||
                string.IsNullOrWhiteSpace(concept.IntroducedAtUtc) ||
                !DateTimeOffset.TryParse(concept.IntroducedAtUtc, out _) ||
                concept.IntroducedEventId is not { } id || !id.StartsWith("lesson.intro:", StringComparison.Ordinal) ||
                id.Length <= "lesson.intro:".Length) continue;
            results.Add(new ZeroJournalReceipt(id, $"lesson:{concept.ConceptId}:{beat}", concept.IntroducedGameId, concept.IntroducedAtUtc));
        }
        return results;
    }
}

/// <summary>Profile-scoped, atomic journal receipts. The legacy transcript is never changed.</summary>
public sealed class ZeroJournalStore
{
    private sealed record State(int Version, string PlayerId, ZeroJournalReceipt[] Receipts);
    private readonly string _path;
    private readonly string _playerId;
    private readonly List<ZeroJournalReceipt> _receipts = new();
    /// <summary>Read a receipt store; malformed, unsupported or foreign files raise InvalidDataException and remain intact.</summary>
    public ZeroJournalStore(string path, string playerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path); ArgumentException.ThrowIfNullOrWhiteSpace(playerId);
        _path = path; _playerId = playerId;
        if (!File.Exists(path)) return;
        State state;
        try { state = JsonSerializer.Deserialize<State>(File.ReadAllText(path)) ?? throw new InvalidDataException("Journal receipt file is empty."); }
        catch (JsonException error) { throw new InvalidDataException("Journal receipt file is malformed.", error); }
        if (state.Version != 1 || state.PlayerId != playerId || state.Receipts is null ||
            state.Receipts.Any(receipt => !Valid(receipt)) || state.Receipts.Select(receipt => receipt.EventId).Distinct(StringComparer.Ordinal).Count() != state.Receipts.Length)
            throw new InvalidDataException("Journal receipt file is invalid, unsupported, or belongs to another player.");
        _receipts.AddRange(state.Receipts);
    }
    /// <summary>Previously recorded receipts in delivery order.</summary>
    public IReadOnlyList<ZeroJournalReceipt> Receipts => _receipts.ToArray();
    /// <summary>Atomically record one known event; identical replays are no-ops and conflicting ids raise InvalidDataException.</summary>
    public bool Record(ZeroJournalReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (!Valid(receipt)) throw new ArgumentException("A valid event, mapped source, game and UTC timestamp are required.", nameof(receipt));
        var existing = _receipts.FirstOrDefault(item => item.EventId == receipt.EventId);
        if (existing is not null)
        {
            if (existing != receipt) throw new InvalidDataException("Journal event id conflicts with an existing receipt.");
            return false;
        }
        var next = _receipts.Append(receipt).ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new State(1, _playerId, next)));
        File.Move(temporary, _path, true);
        _receipts.Add(receipt);
        return true;
    }
    private static bool Valid(ZeroJournalReceipt? receipt) => receipt is not null &&
        !string.IsNullOrWhiteSpace(receipt.EventId) && receipt.EventId.Length <= 256 &&
        !string.IsNullOrWhiteSpace(receipt.GameId) && receipt.GameId.Length <= 128 &&
        ZeroJournal.IsKnownSource(receipt.SourceId ?? "") && DateTimeOffset.TryParse(receipt.DeliveredAtUtc, out var time) && time.Offset == TimeSpan.Zero;
}
