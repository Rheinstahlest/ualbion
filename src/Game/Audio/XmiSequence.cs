using System;
using System.Collections.Generic;

namespace UAlbion.Game.Audio;

/// <summary>
/// A minimal player for the XMI files that hold the background noises. They only consist of a few notes, each
/// of which starts a recorded sample, so it is enough to know when to start and stop which instrument.
/// </summary>
public sealed class XmiSequence
{
    public const int TicksPerSecond = 120; // Fixed for the XMI format

    readonly byte[] _data;
    readonly int _start;
    readonly int _end;
    readonly int[] _program = new int[16];
    readonly int[] _volume = new int[16];
    readonly int[] _expression = new int[16];
    readonly List<(long Tick, int Channel, int Note)> _pending = [];
    readonly Stack<(int Position, int Count)> _loops = new();
    int _position;
    long _tick;
    long _nextEvent;

    /// <summary>Channel, instrument, note, velocity (1..127)</summary>
    public event Action<int, int, int, int> NoteOn;

    /// <summary>Channel, note</summary>
    public event Action<int, int> NoteOff;

    /// <summary>Channel, volume (0..127). Also affects the running notes: this is how the noises fade in and out.</summary>
    public event Action<int, int> VolumeChanged;

    public XmiSequence(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;

        // Skip the directory / timbre chunks and find the event data
        for (int i = 0; i + 8 <= data.Length; i++)
        {
            if (data[i] != 'E' || data[i + 1] != 'V' || data[i + 2] != 'N' || data[i + 3] != 'T')
                continue;

            int length = (data[i + 4] << 24) | (data[i + 5] << 16) | (data[i + 6] << 8) | data[i + 7];
            _start = i + 8;
            _end = Math.Min(data.Length, _start + Math.Max(0, length));
            break;
        }

        Restart();
    }

    void Restart()
    {
        _position = _start;
        _loops.Clear();
        Array.Fill(_volume, 127);
        Array.Fill(_expression, 127);
    }

    public void Tick()
    {
        if (_start >= _end)
            return;

        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            var (tick, channel, note) = _pending[i];
            if (tick > _tick)
                continue;

            _pending.RemoveAt(i);
            NoteOff?.Invoke(channel, note);
        }

        bool restarted = false;
        for (int i = 0; _nextEvent <= _tick; i++)
        {
            if (i > 10000) // Broken data, a loop without any delay
            {
                _nextEvent = _tick + 1;
                break;
            }

            if (_position >= _end)
            {
                if (restarted) // An empty sequence, don't hang.
                {
                    _nextEvent = _tick + 1;
                    break;
                }

                Restart();
                restarted = true;
            }

            ReadEvent();
        }

        _tick++;
    }

    int Next() => _position < _end ? _data[_position++] : 0;

    int NextVariableLength()
    {
        int result = 0;
        for (int i = 0; i < 4; i++)
        {
            int b = Next();
            result = (result << 7) | (b & 0x7f);
            if ((b & 0x80) == 0)
                break;
        }

        return result;
    }

    void ReadEvent()
    {
        int status = Next();
        if (status < 0x80) // Delay
        {
            _nextEvent += status;
            return;
        }

        int channel = status & 0xf;
        switch (status & 0xf0)
        {
            case 0x90:
                {
                    int note = Next();
                    int velocity = Next();
                    int duration = NextVariableLength();
                    if (velocity > 0)
                        NoteOn?.Invoke(channel, _program[channel], note, velocity);
                    _pending.Add((_tick + Math.Max(1, duration), channel, note));
                    break;
                }

            case 0xB0:
                Controller(channel, Next(), Next());
                break;

            case 0xC0:
                _program[channel] = Next();
                break;

            case 0xD0:
                Next();
                break;

            case 0xF0:
                if (status == 0xff && Next() == 0x2f) // End of track
                    _position = _end;
                else
                    _position += NextVariableLength();
                break;

            default: // 80, A0, E0
                Next();
                Next();
                break;
        }
    }

    void Controller(int channel, int controller, int value)
    {
        switch (controller)
        {
            case 7:
                _volume[channel] = value;
                VolumeChanged?.Invoke(channel, _volume[channel] * _expression[channel] / 127);
                break;

            case 11:
                _expression[channel] = value;
                VolumeChanged?.Invoke(channel, _volume[channel] * _expression[channel] / 127);
                break;

            case 116: _loops.Push((_position, value)); break; // Start of a loop, 0 = endless
            case 117: // End of a loop
                if (_loops.Count == 0)
                    break;

                var (position, count) = _loops.Pop();
                if (value < 64 || count == 1)
                    break;

                _loops.Push((position, count == 0 ? 0 : count - 1));
                _position = position;
                break;
        }
    }
}
