using Godot;

namespace CaissaGame;

/// <summary>
/// Minimal RIFF/WAVE reader for the speech service. Chatterbox writes 16-bit PCM
/// mono WAV, so the game only needs to find the fmt/data chunks and copy the samples.
/// </summary>
public static class WavPcm
{
    /// <summary>
    /// Build a playable <see cref="AudioStreamWav"/>.
    /// </summary>
    /// <exception cref="InvalidDataException">Not a 16-bit PCM RIFF/WAVE file.</exception>
    public static AudioStreamWav ToStream(byte[] bytes)
    {
        if (bytes.Length < 44 ||
            bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F' ||
            bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E')
        {
            throw new InvalidDataException("not a RIFF/WAVE file");
        }

        var channels = 1;
        var sampleRate = 24_000;
        var bits = 16;
        var dataOffset = -1;
        var dataLength = 0;

        var cursor = 12;
        while (cursor + 8 <= bytes.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(bytes, cursor, 4);
            var size = BitConverter.ToInt32(bytes, cursor + 4);
            var body = cursor + 8;

            if (id == "fmt " && body + 16 <= bytes.Length)
            {
                channels = BitConverter.ToInt16(bytes, body + 2);
                sampleRate = BitConverter.ToInt32(bytes, body + 4);
                bits = BitConverter.ToInt16(bytes, body + 14);
            }
            else if (id == "data")
            {
                dataOffset = body;
                dataLength = Math.Min(size, bytes.Length - body);
                break;
            }

            if (size < 0)
            {
                break;
            }

            cursor = body + size + (size % 2);
        }

        if (dataOffset < 0 || dataLength <= 0)
        {
            throw new InvalidDataException("WAV has no data chunk");
        }

        if (bits != 16)
        {
            throw new InvalidDataException($"expected 16-bit PCM, got {bits}-bit");
        }

        var pcm = new byte[dataLength];
        Array.Copy(bytes, dataOffset, pcm, 0, dataLength);

        return new AudioStreamWav
        {
            Data = pcm,
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = sampleRate,
            Stereo = channels == 2,
        };
    }
}
