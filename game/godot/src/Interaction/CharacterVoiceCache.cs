using System;
using System.Collections.Generic;
using System.Text;

namespace CaissaGame.Interaction;

/// <summary>
/// Bounded, in-memory voice cache. It never writes player text to disk. Keys
/// include the normalized line, character/voice identity and the model/config
/// version so a changed TTS configuration cannot reuse stale audio.
/// </summary>
public sealed class CharacterVoiceCache
{
    private sealed class Entry
    {
        public required VoicePreparedAudio Audio { get; init; }
        public required long Bytes { get; init; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _lru = new();
    private readonly int _maxEntries;
    private readonly long _maxBytes;
    private long _bytes;
    private long _hits;
    private long _misses;

    public CharacterVoiceCache(int maxEntries = 24, long maxBytes = 24L * 1024 * 1024)
    {
        _maxEntries = Math.Max(1, maxEntries);
        _maxBytes = Math.Max(64 * 1024, maxBytes);
    }

    public long Hits
    {
        get
        {
            lock (_gate)
            {
                return _hits;
            }
        }
    }

    public long Misses
    {
        get
        {
            lock (_gate)
            {
                return _misses;
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public long Bytes
    {
        get
        {
            lock (_gate)
            {
                return _bytes;
            }
        }
    }

    /// <summary>
    /// Only non-question gameplay lines are cacheable by default. A free-form
    /// player question can contain private text, so it is deliberately omitted
    /// even from this in-memory cache.
    /// </summary>
    public static bool IsCacheable(DialogueTrigger trigger) =>
        trigger is DialogueTrigger.SessionStart or
            DialogueTrigger.PlayerMove or
            DialogueTrigger.MatchCompletion or
            DialogueTrigger.Inactivity;

    /// <summary>Stable key for one synthesized line and one voice configuration.</summary>
    public static string Key(
        string characterId,
        string voiceId,
        string providerId,
        string modelId,
        string voiceConfig,
        string speech)
    {
        var normalized = Normalize(speech);
        var builder = new StringBuilder(normalized.Length + 96);
        builder.Append("caissa/voice-cache/v1\u001f")
            .Append(characterId).Append('\u001f')
            .Append(voiceId).Append('\u001f')
            .Append(providerId).Append('\u001f')
            .Append(modelId).Append('\u001f')
            .Append(voiceConfig).Append('\u001f')
            .Append(normalized);
        return builder.ToString();
    }

    public bool TryGet(string key, out VoicePreparedAudio audio)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry))
            {
                _misses++;
                audio = null!;
                return false;
            }

            _hits++;
            _lru.Remove(key);
            _lru.AddFirst(key);
            audio = entry.Audio;
            return true;
        }
    }

    /// <summary>Insert/replace an entry and evict by entry and byte limits.</summary>
    public void Put(string key, VoicePreparedAudio audio)
    {
        if (string.IsNullOrWhiteSpace(key) || !audio.HasAudio || audio.Wav is null)
        {
            return;
        }

        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var previous))
            {
                _bytes -= previous.Bytes;
                _entries.Remove(key);
                _lru.Remove(key);
            }

            var bytes = audio.Wav.LongLength;
            _entries[key] = new Entry { Audio = audio, Bytes = bytes };
            _lru.AddFirst(key);
            _bytes += bytes;

            while ((_entries.Count > _maxEntries || _bytes > _maxBytes) &&
                   _lru.Last is { } oldest)
            {
                var evicted = oldest.Value;
                _lru.RemoveLast();
                if (_entries.Remove(evicted, out var entry))
                {
                    _bytes -= entry.Bytes;
                }
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _lru.Clear();
            _bytes = 0;
        }
    }

    private static string Normalize(string text) =>
        string.Join(
            ' ',
            (text ?? string.Empty)
                .Trim()
                .ToLowerInvariant()
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
