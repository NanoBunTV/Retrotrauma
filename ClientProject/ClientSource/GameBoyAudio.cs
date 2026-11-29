using System;
using Barotrauma;
using Barotrauma.Sounds;
using Microsoft.Xna.Framework;
using Retrotrauma.Emulator;

namespace Retrotrauma;

/// <summary>
/// Streams the emulated sound hardware into Barotrauma's own sound system, the same way
/// the game streams video soundtracks. It plays in the "default" category, so the game's
/// sound effects volume applies on top of the mod's own volume, and it is non-positional:
/// only the player holding the Game Boy hears it.
///
/// Barotrauma's streaming thread pulls from the APU's ring buffer; the main thread fills
/// it by running the emulator. Each pull hands over only what is buffered (plus a short
/// fade when starved) so latency stays at a few frames rather than a whole stream buffer.
/// </summary>
internal sealed class GameBoyAudio : Sound
{
    public const int OutputRate = 48000;

    private const int AlFormatStereo16 = 0x1103;

    /// <summary>Longest single hand-over, in stereo frames (~43 ms).</summary>
    private const int MaxFramesPerFill = 2048;

    /// <summary>When starved, hand over this much decaying tail instead of nothing (~5 ms).</summary>
    private const int StarvedFrames = 256;

    private readonly object _mutex = new object();
    private float[] _scratch = new float[MaxFramesPerFill * 2];

    private Apu? _apu;
    private SoundChannel? _channel;
    private bool _stopping;

    public override double? DurationSeconds => null;

    public GameBoyAudio(SoundManager owner) : base(owner, "Retrotrauma.GameBoy", stream: true, streamsReliably: false, getFullPath: false)
    {
        ALFormat = AlFormatStereo16;
        SampleRate = OutputRate;
    }

    /// <summary>Starts (or restarts) playback from <paramref name="apu"/>.</summary>
    public void Start(Apu apu, float gain)
    {
        lock (_mutex)
        {
            _apu = apu;
            _stopping = false;
            _channel?.Dispose();
            _channel = null;
        }

        var channel = new SoundChannel(this, gain, null, 1.0f, 1.0f, 1.0f, SoundManager.SoundCategoryDefault, muffle: false);
        lock (_mutex) { _channel = channel; }
    }

    public void SetGain(float gain)
    {
        lock (_mutex)
        {
            if (_channel != null) _channel.Gain = gain;
        }
    }

    public void Stop()
    {
        lock (_mutex)
        {
            _stopping = true;
            _channel?.Dispose();
            _channel = null;
            _apu = null;
        }
    }

    public bool IsRunning
    {
        get { lock (_mutex) { return _channel != null; } }
    }

    public override bool IsPlaying() => IsRunning;

    public override SoundChannel Play(float gain, float range, Vector2 position, bool muffle = false) => throw new InvalidOperationException();
    public override SoundChannel Play(Vector3? position, float gain, float freqMult = 1.0f, bool muffle = false) => throw new InvalidOperationException();
    public override SoundChannel Play(float gain) => throw new InvalidOperationException();
    public override SoundChannel Play() => throw new InvalidOperationException();

    public override float GetAmplitudeAtPlaybackPos(int playbackPos) => 0f;

    /// <summary>Called on Barotrauma's audio thread. Returns shorts written, or -1 to end the stream.</summary>
    public override int FillStreamBuffer(int samplePos, short[] buffer)
    {
        Apu? apu;
        lock (_mutex)
        {
            if (_stopping) return -1;
            apu = _apu;
        }
        if (apu == null) return 0;

        int frames = apu.BufferedFrames;
        if (frames <= 0) frames = StarvedFrames;
        frames = Math.Min(frames, Math.Min(MaxFramesPerFill, buffer.Length / 2));

        int samples = frames * 2;
        if (_scratch.Length != samples) _scratch = new float[samples];
        apu.ReadSamples(_scratch, 2);

        for (int i = 0; i < samples; i++)
        {
            float v = _scratch[i];
            if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
            buffer[i] = (short)(v * short.MaxValue);
        }
        return samples;
    }

    public override void Dispose()
    {
        Stop();
        base.Dispose();
    }
}
