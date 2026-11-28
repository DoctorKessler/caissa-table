using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Caissa.Core.Zero;
using CaissaGame.Interaction;
using Godot;

namespace CaissaGame;

public partial class GameRoot
{
    private readonly ZeroJournal _journal = new();
    private bool _journalLoaded;
    private ZeroJournalStore? _journalStore;
    private bool _journalUnavailable;
    private Control? _recentMoveCard;
    private readonly Queue<string> _recentMoveRows = new();
    private PanelContainer? _journalPanel;
    private ItemList? _journalList;
    private Label? _journalTitle;
    private RichTextLabel? _journalBody;
    private Label? _journalIllustrationLabel;
    private JournalIllustration? _journalBoard;
    private RichTextLabel? _journalChat;
    private LineEdit? _journalInput;
    private CheckButton? _journalReadToggle;
    private Label? _journalVoiceStatus;
    private AudioStreamPlayer? _journalAudio;
    private CancellationTokenSource? _journalSpeech;
    private string? _journalSelected;
    private bool? _layoutConversation;

    private void BuildJournal(Control parent)
    {
        _journalPanel = OverlayPanel("Journal");
        _journalPanel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _journalPanel.OffsetLeft = 42; _journalPanel.OffsetRight = -42;
        _journalPanel.OffsetTop = 68; _journalPanel.OffsetBottom = -45;
        _journalPanel.Visible = false;
        parent.AddChild(_journalPanel);
        var root = new VBoxContainer(); root.AddThemeConstantOverride("separation", 8); _journalPanel.AddChild(root);
        var header = new HBoxContainer(); root.AddChild(header);
        var title = Text("JOURNAL", 20, Gold); title.SizeFlagsHorizontal = SizeFlags.ExpandFill; header.AddChild(title);
        var close = TextButton("Close", new Color("#2f2822"), new Color(Ink));
        close.SizeFlagsHorizontal = SizeFlags.ShrinkEnd; close.Pressed += ToggleJournal; header.AddChild(close);
        var columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill }; columns.AddThemeConstantOverride("separation", 14); root.AddChild(columns);
        _journalList = new ItemList { CustomMinimumSize = new Vector2(205, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
        _journalList.ItemSelected += index => { var id = _journalList.GetItemMetadata((int)index).AsString(); if (id.Length > 0) SelectJournalEntry(id); };
        columns.AddChild(_journalList);
        var page = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddChild(page);
        _journalTitle = Text("Choose an entry", 18, Ink); page.AddChild(_journalTitle);
        var details = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill }; details.AddThemeConstantOverride("separation", 12); page.AddChild(details);
        var picture = new VBoxContainer { CustomMinimumSize = new Vector2(210, 0) }; details.AddChild(picture);
        _journalBoard = new JournalIllustration { CustomMinimumSize = new Vector2(200, 200), Visible = false }; picture.AddChild(_journalBoard);
        _journalIllustrationLabel = Text("Character illustration placeholder", 12, Muted);
        _journalIllustrationLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart; picture.AddChild(_journalIllustrationLabel);
        _journalBody = new RichTextLabel { FitContent = false, ScrollFollowing = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        _journalBody.AddThemeFontSizeOverride("normal_font_size", 15); _journalBody.AddThemeColorOverride("default_color", new Color(Ink)); details.AddChild(_journalBody);
        var voice = new HBoxContainer(); page.AddChild(voice);
        _journalReadToggle = new CheckButton { Text = "Zero reads this entry" }; _journalReadToggle.Toggled += OnJournalReadToggled; voice.AddChild(_journalReadToggle);
        _journalVoiceStatus = Text("", 12, Muted); voice.AddChild(_journalVoiceStatus);
        var chat = new VBoxContainer { CustomMinimumSize = new Vector2(0, 110) }; page.AddChild(chat);
        chat.AddChild(Text("ASK ZERO", 11, Gold));
        _journalChat = new RichTextLabel { CustomMinimumSize = new Vector2(0, 50), ScrollFollowing = true, BbcodeEnabled = false, SizeFlagsVertical = SizeFlags.ExpandFill }; chat.AddChild(_journalChat);
        var row = new HBoxContainer(); chat.AddChild(row);
        _journalInput = new LineEdit { PlaceholderText = "Ask about this entry…", MaxLength = 280, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _journalInput.TextSubmitted += _ => SubmitJournalQuestion(); row.AddChild(_journalInput);
        var send = TextButton("Ask", new Color(Gold), new Color("#1a1613")); send.SizeFlagsHorizontal = SizeFlags.ShrinkEnd; send.Pressed += SubmitJournalQuestion; row.AddChild(send);
        _journalAudio = new AudioStreamPlayer { Name = "JournalVoice" }; AddChild(_journalAudio);
        EnsureJournalLoaded(); RefreshJournalList();
    }

    private void EnsureJournalLoaded()
    {
        if (_journalLoaded) return;
        _journalLoaded = true;
        try
        {
            var path = ProjectSettings.GlobalizePath("user://zero/journal-receipts-v1.json");
            _journalStore = new ZeroJournalStore(path, _catalog.PlayerId);
            foreach (var receipt in _journalStore.Receipts) _journal.ObserveDelivery(receipt.SourceId);
            // The old transcript has no delivery status or trustworthy profile
            // provenance. Only completed, profile-owned lesson receipts migrate.
            if (_conceptLedger is not null && !_educationDebugProfileActive &&
                _conceptLedger.PlayerProfileId == _catalog.PlayerId)
            {
                var trustedGames = _conceptLedger.Concepts.Select(concept => concept.IntroducedGameId)
                    .Where(id => id is not null && IsTrustedJournalGame(id))
                    .Select(id => id!).ToHashSet(StringComparer.Ordinal);
                foreach (var receipt in ZeroJournal.LegacyLessonReceipts(_conceptLedger.Concepts, trustedGames))
                {
                    if (_journalStore.Receipts.Any(existing => existing.SourceId == receipt.SourceId)) continue;
                    _journalStore.Record(receipt);
                    _journal.ObserveDelivery(receipt.SourceId);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            _journalUnavailable = true;
            _journalStore = null;
            GD.PushWarning($"Journal receipts could not be loaded or saved; existing files were retained: {error.Message}");
            if (_journalBody is not null) _journalBody.Text = "Journal progress is unavailable. Your saved history was kept.";
        }
    }

    private bool IsTrustedJournalGame(string gameId)
    {
        if (!Regex.IsMatch(gameId, @"^game-[a-zA-Z0-9-]+$", RegexOptions.CultureInvariant)) return false;
        try
        {
            var checkpoint = new Caissa.Core.Chess.ActiveMatchCheckpointStore(Path.Combine(StoryDataDirectory, "active-match.json")).Load();
            if (checkpoint is not null && checkpoint.MatchId == gameId && checkpoint.PlayerId == _catalog.PlayerId) return true;
        }
        catch (Exception error)
        {
            GD.PushWarning($"Journal migration could not verify the active match: {error.Message}");
        }
        try
        {
            var directory = OS.HasFeature("editor") ? Path.Combine(Caissa.Core.Engines.EngineLocator.RepositoryRoot, "data", "games") : ProjectSettings.GlobalizePath("user://matches");
            var metadataPath = Path.Combine(directory, gameId + ".json");
            var pgnPath = Path.Combine(directory, gameId + ".pgn");
            if (!File.Exists(metadataPath) || !File.Exists(pgnPath)) return false;
            using var json = JsonDocument.Parse(File.ReadAllText(metadataPath));
            var root = json.RootElement;
            if (!root.TryGetProperty("schema", out var schema) || schema.GetString() != "caissa/match/v1" ||
                !root.TryGetProperty("match_id", out var id) || id.GetString() != gameId ||
                !root.TryGetProperty("player_id", out var player) || player.GetString() != _catalog.PlayerId ||
                !root.TryGetProperty("pgn_sha256", out var digest)) return false;
            var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(pgnPath)));
            return string.Equals(actual, digest.GetString(), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        {
            GD.PushWarning($"Journal migration skipped an unverifiable match: {error.Message}");
            return false;
        }
    }

    /// <summary>Persist and announce reviewed sections only after their authored delivery finishes.</summary>
    private void RecordJournalDelivery(CharacterInteractionResult result)
    {
        if (!result.Completed || result.SessionId != _matchId || result.AuthoredSourceId is not { } source ||
            !ZeroJournal.IsKnownSource(source) || !_activeMatchSaveAvailable || _educationDebugProfileActive) return;
        EnsureJournalLoaded();
        if (_journalUnavailable || _journalStore is null || _journalStore.Receipts.Any(receipt => receipt.SourceId == source)) return;
        try
        {
            _journalStore.Record(new ZeroJournalReceipt($"delivery-{Guid.NewGuid():N}", source, result.SessionId, DateTimeOffset.UtcNow.ToString("O")));
            var updated = _journal.ObserveDelivery(source);
            RefreshJournalList();
            foreach (var entry in updated)
            {
                _zeroLog.AppendText($"\n[color=#75cfff][url={entry.Id}]Journal updated: {Escape(entry.Title)}[/url][/color]");
                AppendJournalNotice($"Journal updated: {entry.Title}.");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            _journalUnavailable = true;
            GD.PushWarning($"Journal receipt could not be saved: {error.Message}");
            AppendZeroNotice("The journal could not save this update. Your existing history was kept.");
        }
    }

    private void AppendJournalConversation(string who, string text)
    {
        if (_journalChat is null) return;
        _journalChat.AppendText($"\n{who}: {text}");
    }

    private void AppendJournalNotice(string text)
    {
        _journalChat?.AppendText($"\n{text}");
    }

    private void ToggleJournal()
    {
        if (_journalPanel is null) return;
        _journalPanel.Visible = !_journalPanel.Visible;
        if (!_journalPanel.Visible) StopJournalSpeech();
        else { EnsureJournalLoaded(); RefreshJournalList(); }
    }

    private void OpenJournalEntry(string id)
    {
        if (_journalPanel is null) return;
        _journalPanel.Visible = true;
        RefreshJournalList(); SelectJournalEntry(id);
    }

    private void RefreshJournalList()
    {
        if (_journalList is null) return;
        _journalList.Clear();
        foreach (var group in _journal.Entries.GroupBy(entry => entry.Category))
        {
            _journalList.AddItem(group.Key.ToUpperInvariant());
            _journalList.SetItemDisabled(_journalList.ItemCount - 1, true);
            foreach (var entry in group)
            {
                _journalList.AddItem(entry.Title); _journalList.SetItemMetadata(_journalList.ItemCount - 1, entry.Id);
            }
        }
        if (_journal.Entries.Count == 0)
        {
            _journalList.AddItem(_journalUnavailable ? "Journal unavailable" : "Complete a lesson or introduction to discover entries.");
            _journalList.SetItemDisabled(_journalList.ItemCount - 1, true);
        }
    }

    private void SelectJournalEntry(string id)
    {
        var entry = _journal.Entries.FirstOrDefault(item => item.Id == id);
        if (entry is null || _journalTitle is null || _journalBody is null || _journalBoard is null || _journalIllustrationLabel is null) return;
        StopJournalSpeech(); _journalSelected = id; _journalTitle.Text = entry.Title;
        _journalBody.Text = string.Join("\n\n", entry.Lines);
        var chess = entry.Illustration is not ("portrait" or "hanging");
        _journalBoard.Visible = chess; _journalBoard.Topic = entry.Illustration; _journalBoard.QueueRedraw();
        _journalIllustrationLabel.Text = entry.Illustration switch
        {
            "en-passant" => "Example: hover to see all three steps. Only the relevant pawns are shown.",
            "castle" => "Example: hover to see the king and rook castle. Only relevant pieces are shown.",
            "promotion" => "Example: hover to see a pawn promote to a queen. Only the pawn is shown.",
            "fork" or "pin" or "check" or "checkmate" => "Example position: only relevant pieces are shown.",
            "hanging" => "Chess illustration placeholder.",
            "sicilian" => "Example position: 1. e4 c5.",
            "italian" => "Example position: 1. e4 e5 2. Nf3 Nc6 3. Bc4.",
            "queens-gambit" => "Example position: 1. d4 d5 2. c4.",
            "london" => "Example position: 1. d4 d5 2. Bf4.",
            "portrait" => "Illustration placeholder",
            _ => "Starting position (illustration, not the current game).",
        };
        if (_journalInput is not null) _journalInput.PlaceholderText = $"Ask Zero about {entry.Title}…";
    }

    private ZeroJournalContext? CurrentJournalContext()
    {
        if (_journalPanel?.Visible != true) return null;
        var entry = _journal.Entries.FirstOrDefault(item => item.Id == _journalSelected);
        return entry is null ? null : new ZeroJournalContext(entry.Title, entry.Lines);
    }

    private void SubmitJournalQuestion()
    {
        if (_journalInput is null || string.IsNullOrWhiteSpace(_journalInput.Text) || _zeroInput is null || !_zeroInput.Editable) return;
        StopJournalSpeech(); _zeroInput.Text = _journalInput.Text; _journalInput.Clear(); OnZeroChatSubmitted();
    }

    private void UpdateConversationLayout()
    {
        var conversation = _stageView?.Stage?.CurrentPov == StagePov.SeatedTrainer;
        if (_recentMoveCard is not null) _recentMoveCard.Visible = conversation;
        if (_chatPanel is null || _layoutConversation == conversation) return;
        _layoutConversation = conversation;
        if (conversation)
        {
            _chatPanel.Visible = true;
            _chatPanel.AnchorLeft = .5f; _chatPanel.AnchorRight = .5f;
            _chatPanel.OffsetLeft = -260; _chatPanel.OffsetRight = 260;
            _chatPanel.OffsetTop = -270; _chatPanel.OffsetBottom = -18;
        }
        else
        {
            _chatPanel.AnchorLeft = 1f; _chatPanel.AnchorRight = 1f;
            _chatPanel.OffsetLeft = -342; _chatPanel.OffsetRight = -22;
            _chatPanel.OffsetTop = -224; _chatPanel.OffsetBottom = -18;
        }
    }

    private void TrackRecentMove(string who, Caissa.Core.Chess.MoveOutcome move)
    {
        var number = (move.Ply + 1) / 2;
        _recentMoveRows.Enqueue($"{number}{(move.Ply % 2 == 1 ? "." : "...")} {who}: {move.San}");
        while (_recentMoveRows.Count > 4) _recentMoveRows.Dequeue();
        _recentMoveView?.SetText(string.Join("  ·  ", _recentMoveRows) + "\n" + FormatRecentMove(who, move));
    }

    private void OnJournalReadToggled(bool enabled)
    {
        if (!enabled) { StopJournalSpeech(); return; }
        _ = ReadJournalEntryAsync();
    }

    private void StopJournalSpeech()
    {
        _journalSpeech?.Cancel(); _journalSpeech = null; _journalAudio?.Stop();
        if (_journalReadToggle is { ButtonPressed: true }) _journalReadToggle.SetPressedNoSignal(false);
    }

    private async Task ReadJournalEntryAsync()
    {
        var entry = _journal.Entries.FirstOrDefault(item => item.Id == _journalSelected);
        if (entry is null || _tts is null || _journalAudio is null || _interactions?.HasActive == true)
        { if (_journalVoiceStatus is not null) _journalVoiceStatus.Text = "Select an entry and wait for Zero to finish speaking."; StopJournalSpeech(); return; }
        var cancel = new CancellationTokenSource(); _journalSpeech = cancel;
        try
        {
            if (_journalVoiceStatus is not null) _journalVoiceStatus.Text = "Preparing voice…";
            if (!await EnsureTtsStartedAsync(cancel.Token)) throw new InvalidOperationException("Voice service unavailable");
            for (var attempts = 0; attempts < 30 && !await _tts.IsReadyAsync(cancel.Token); attempts++)
                await Task.Delay(1000, cancel.Token);
            foreach (var line in entry.Lines)
            {
                foreach (var part in SplitJournalSpeech(line))
                {
                    var audio = await _tts.SynthesizeAsync(part, _zeroVoiceId, cancel.Token);
                    cancel.Token.ThrowIfCancellationRequested();
                    if (!audio.Ok) throw new InvalidOperationException(audio.Error ?? "Voice unavailable");
                    _journalAudio.Stream = WavPcm.ToStream(audio.Wav!);
                    var finished = new TaskCompletionSource<bool>();
                    void OnFinished() => finished.TrySetResult(true);
                    _journalAudio.Finished += OnFinished;
                    using var registration = cancel.Token.Register(() => finished.TrySetCanceled());
                    try { _journalAudio.Play(); if (_journalVoiceStatus is not null) _journalVoiceStatus.Text = "Reading…"; await finished.Task; }
                    finally { _journalAudio.Finished -= OnFinished; }
                }
            }
            if (_journalVoiceStatus is not null) _journalVoiceStatus.Text = "";
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (_journalVoiceStatus is not null) _journalVoiceStatus.Text = "Voice unavailable: " + error.Message; }
        finally { if (ReferenceEquals(_journalSpeech, cancel)) StopJournalSpeech(); cancel.Dispose(); }
    }

    private static IEnumerable<string> SplitJournalSpeech(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries); var line = new StringBuilder();
        foreach (var word in words)
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > 240) { yield return line.ToString(); line.Clear(); }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) yield return line.ToString();
    }
}
