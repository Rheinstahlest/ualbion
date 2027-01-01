using System;
using System.Collections.Generic;
using System.IO;

namespace UAlbion.Game.Audio;

/// <summary>
/// Plays one of the songs that were recorded with real instruments (mods/RealMusic, see the readme there).
/// The files contain 4 bit ADPCM in blocks, 44.1 kHz stereo. A song starts again at LoopLength, while its echo still
/// fades out: that is the part of the file after LoopLength.
/// </summary>
public sealed class RecordedSong : IDisposable
{
    static readonly int[] Steps = [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130,
        143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282,
        1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630,
        9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767];
    static readonly int[] IndexSteps = [-1, -1, -1, -1, 2, 4, 6, 8];
    const int HeaderSize = 20;
    const int Volume = 80; // Of 256. The files are recorded louder than the music of the original for a better quality

    sealed class Voice(int blockSize)
    {
        public readonly short[] Samples = new short[blockSize * 2];
        public int Position; // In frames
        public int Block = -1; // The one that is in Samples
    }

    readonly FileStream _stream;
    readonly List<Voice> _voices = [];
    readonly byte[] _block;
    readonly int _frameCount;
    readonly int _blockSize;

    public int LoopLength { get; }

    public RecordedSong(string path)
    {
        _stream = File.OpenRead(path);
        var header = new byte[HeaderSize];
        _stream.ReadExactly(header);
        if (header[0] != 'U' || header[1] != 'A' || header[2] != 'M' || header[3] != '1' || BitConverter.ToInt32(header, 4) != 44100)
        {
            _stream.Dispose();
            throw new InvalidDataException($"{path} is not a recorded song");
        }

        _frameCount = BitConverter.ToInt32(header, 8);
        LoopLength = Math.Clamp(BitConverter.ToInt32(header, 12), 1, Math.Max(1, _frameCount));
        _blockSize = BitConverter.ToInt32(header, 16);
        _block = new byte[8 + _blockSize];
        _voices.Add(new Voice(_blockSize));
    }

    /// <param name="buffer">Left and right samples in turn</param>
    public int FillBuffer(Span<short> buffer)
    {
        for (int i = 0; i + 1 < buffer.Length; i += 2)
        {
            int left = 0, right = 0;
            for (int v = _voices.Count - 1; v >= 0; v--)
            {
                var voice = _voices[v];
                if (voice.Position >= _frameCount)
                {
                    _voices.RemoveAt(v);
                    continue;
                }

                int block = voice.Position / _blockSize;
                if (block != voice.Block)
                    Decode(voice, block);

                int offset = voice.Position % _blockSize * 2;
                left += voice.Samples[offset];
                right += voice.Samples[offset + 1];
                voice.Position++;
                if (voice.Position == LoopLength)
                    _voices.Add(new Voice(_blockSize)); // From the start again, this one fades out
            }

            left = left * Volume >> 8;
            right = right * Volume >> 8;
            buffer[i] = (short)Math.Clamp(left, short.MinValue, short.MaxValue);
            buffer[i + 1] = (short)Math.Clamp(right, short.MinValue, short.MaxValue);
        }

        return buffer.Length;
    }

    void Decode(Voice voice, int block)
    {
        voice.Block = block;
        _stream.Position = HeaderSize + (long)block * _block.Length;
        int length = _stream.ReadAtLeast(_block, _block.Length, false);
        Array.Clear(_block, length, _block.Length - length);

        for (int channel = 0; channel < 2; channel++)
        {
            int value = BitConverter.ToInt16(_block, channel * 4);
            int index = Math.Clamp((int)_block[channel * 4 + 2], 0, Steps.Length - 1);
            for (int i = 0; i < _blockSize; i++)
            {
                int code = _block[8 + i] >> (channel * 4) & 0xf;
                int step = Steps[index];
                int difference = step >> 3;
                if ((code & 4) != 0) difference += step;
                if ((code & 2) != 0) difference += step >> 1;
                if ((code & 1) != 0) difference += step >> 2;
                value = Math.Clamp((code & 8) != 0 ? value - difference : value + difference, short.MinValue, short.MaxValue);
                index = Math.Clamp(index + IndexSteps[code & 7], 0, Steps.Length - 1);
                voice.Samples[i * 2 + channel] = (short)value;
            }
        }
    }

    public void Dispose() => _stream.Dispose();
}
