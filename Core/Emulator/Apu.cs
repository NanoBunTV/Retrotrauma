#nullable disable
using System;

namespace Retrotrauma.Emulator
{
    /// <summary>
    /// The four-channel DMG sound unit: two pulse channels (one with a frequency sweep),
    /// a 4-bit wave channel and an LFSR noise channel, mixed down into a lock-guarded
    /// ring buffer that the host audio thread drains.
    /// </summary>
    public sealed class Apu
    {
        private const int CpuClock = 4194304;

        private static readonly byte[][] DutyPatterns =
        {
            new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 }, // 12.5%
            new byte[] { 1, 0, 0, 0, 0, 0, 0, 1 }, // 25%
            new byte[] { 1, 0, 0, 0, 0, 1, 1, 1 }, // 50%
            new byte[] { 0, 1, 1, 1, 1, 1, 1, 0 }  // 75%
        };

        private static readonly int[] NoiseDivisors = { 8, 16, 32, 48, 64, 80, 96, 112 };

        // ---- Ring buffer shared with the audio thread ---------------------

        /// <summary>Per-frame decay applied while starved; ~5 ms to silence at 48 kHz.</summary>
        private const float UnderrunDecay = 0.9995f;

        private readonly object _bufferLock = new object();
        private readonly float[] _ring;
        private int _writePos;
        private int _readPos;
        private int _available;

        // Held across an underrun so the output can decay instead of snapping to zero.
        private float _lastLeft;
        private float _lastRight;
        private int _underrunFrames;

        // Models the capacitor on the console's headphone output, which is what stops a
        // resting DAC's -1 level reaching the speaker as a DC pedestal. Without it the
        // signal sits well off centre, wasting headroom and thumping whenever a channel's
        // DAC is switched.
        private float _capacitorLeft;
        private float _capacitorRight;
        private float _capacitorCharge;

        private double _cyclesPerSample;
        private double _sampleAccumulator;

        // ---- Frame sequencer ---------------------------------------------

        private int _sequencerCounter;
        private int _sequencerStep;

        private bool _powered = true;

        // ---- Channel state ------------------------------------------------

        private sealed class PulseChannel
        {
            public bool Enabled;
            public bool DacEnabled;
            public int Duty;
            public int DutyPosition;
            public int Frequency;
            public int FrequencyTimer;

            public int LengthCounter;
            public bool LengthEnabled;

            public int Volume;
            public int EnvelopeInitial;
            public bool EnvelopeIncrease;
            public int EnvelopePeriod;
            public int EnvelopeTimer;

            // Channel 1 only
            public int SweepPeriod;
            public bool SweepNegate;
            public int SweepShift;
            public int SweepTimer;
            public int SweepShadow;
            public bool SweepEnabled;

            public byte Nrx0, Nrx1, Nrx2, Nrx3, Nrx4;
        }

        private sealed class WaveChannel
        {
            public bool Enabled;
            public bool DacEnabled;
            public int Frequency;
            public int FrequencyTimer;
            public int Position;
            public int LengthCounter;
            public bool LengthEnabled;
            public int VolumeShift = 4;
            public byte Nr30, Nr31, Nr32, Nr33, Nr34;
        }

        private sealed class NoiseChannel
        {
            public bool Enabled;
            public bool DacEnabled;
            public int FrequencyTimer;
            public int Lfsr = 0x7FFF;
            public bool WidthMode;
            public int Shift;
            public int Divisor;

            public int LengthCounter;
            public bool LengthEnabled;

            public int Volume;
            public int EnvelopeInitial;
            public bool EnvelopeIncrease;
            public int EnvelopePeriod;
            public int EnvelopeTimer;

            public byte Nr41, Nr42, Nr43, Nr44;
        }

        private readonly PulseChannel _ch1 = new PulseChannel();
        private readonly PulseChannel _ch2 = new PulseChannel();
        private readonly WaveChannel _ch3 = new WaveChannel();
        private readonly NoiseChannel _ch4 = new NoiseChannel();

        private readonly byte[] _waveRam = new byte[16];

        private byte _nr50 = 0x77;
        private byte _nr51 = 0xF3;

        public float MasterVolume { get; set; } = 0.35f;

        /// <summary>Output rate this APU is generating for.</summary>
        public int SampleRate { get; private set; }

        /// <summary>
        /// Retunes to a new output rate. Generating at a rate the host is no longer playing
        /// at would come out at the wrong pitch.
        /// </summary>
        public void SetSampleRate(int sampleRate)
        {
            if (sampleRate <= 0 || sampleRate == SampleRate) return;

            SampleRate = sampleRate;
            _cyclesPerSample = (double)CpuClock / sampleRate;
            _sampleAccumulator = 0;
            _capacitorCharge = ChargeFactor(sampleRate);
            Clear();
        }

        /// <summary>
        /// Per-sample decay of the DMG's output capacitor: 0.999958 per T-cycle, folded up
        /// to one output sample.
        /// </summary>
        private static float ChargeFactor(int sampleRate)
        {
            return (float)Math.Pow(0.999958, (double)CpuClock / sampleRate);
        }

        /// <summary>One-pole high-pass, the digital equivalent of that capacitor.</summary>
        private float HighPass(float input, ref float capacitor)
        {
            float output = input - capacitor;
            capacitor = input - output * _capacitorCharge;
            return output;
        }

        public Apu(int sampleRate, int ringFrames = 16384)
        {
            if (sampleRate <= 0) sampleRate = 48000;
            SampleRate = sampleRate;
            _cyclesPerSample = (double)CpuClock / sampleRate;
            _capacitorCharge = ChargeFactor(sampleRate);
            _ring = new float[ringFrames * 2];
        }

        // ---- Host interface ------------------------------------------------

        /// <summary>
        /// Drains interleaved stereo samples into <paramref name="destination"/>.
        ///
        /// The emulator only produces samples while the game's main thread is running, so
        /// a frame hitch starves this buffer. Rather than emit silence -- a hard step to
        /// zero, which is exactly the click you hear -- an underrun holds the last sample
        /// and decays it smoothly toward zero.
        /// </summary>
        public void ReadSamples(float[] destination, int channels)
        {
            lock (_bufferLock)
            {
                int frames = destination.Length / channels;
                for (int frame = 0; frame < frames; frame++)
                {
                    float left, right;

                    if (_available >= 2)
                    {
                        left = _ring[_readPos];
                        right = _ring[_readPos + 1];
                        _readPos = (_readPos + 2) % _ring.Length;
                        _available -= 2;
                        _lastLeft = left;
                        _lastRight = right;
                        _underrunFrames = 0;
                    }
                    else
                    {
                        // Decay over roughly 5 ms; long enough to be inaudible as a click,
                        // short enough not to smear into a drone on a long stall.
                        _underrunFrames++;
                        _lastLeft *= UnderrunDecay;
                        _lastRight *= UnderrunDecay;
                        left = _lastLeft;
                        right = _lastRight;
                    }

                    for (int channel = 0; channel < channels; channel++)
                        destination[frame * channels + channel] = channel % 2 == 0 ? left : right;
                }
            }
        }

        /// <summary>Stereo frames currently buffered, for the host's pacing decisions.</summary>
        public int BufferedFrames
        {
            get { lock (_bufferLock) { return _available / 2; } }
        }

        /// <summary>Frames the audio thread has had to invent since it last had real data.</summary>
        public int UnderrunFrames
        {
            get { lock (_bufferLock) { return _underrunFrames; } }
        }

        public void Clear()
        {
            lock (_bufferLock)
            {
                _readPos = _writePos = _available = 0;
            }
        }

        // ---- Clocking --------------------------------------------------------

        /// <summary>
        /// Advances the sound hardware in chunks rather than one T-cycle at a time.
        ///
        /// Nothing observes the channels between sample points, so their timers can be
        /// advanced arithmetically across a whole chunk instead of counted down cycle by
        /// cycle. Chunks are clipped to the next sample boundary, and split around the
        /// frame-sequencer tick so that ordering within a cycle -- sequencer, then
        /// channels, then sample -- is preserved exactly. The output is bit-identical to
        /// the old per-cycle loop; it just does a few thousand times less work.
        /// </summary>
        public void Step(int cycles)
        {
            while (cycles > 0)
            {
                // Never step past the cycle a sample is due on.
                int untilSample = (int)Math.Ceiling(_cyclesPerSample - _sampleAccumulator);
                if (untilSample < 1) untilSample = 1;

                int chunk = cycles < untilSample ? cycles : untilSample;

                if (_powered)
                {
                    int untilSequencer = 8192 - _sequencerCounter;

                    if (untilSequencer <= chunk)
                    {
                        // Sequencer fires partway through: run up to it, fire, run the rest.
                        AdvanceChannels(untilSequencer - 1);
                        ClockSequencer();
                        AdvanceChannels(chunk - untilSequencer + 1);
                        _sequencerCounter = chunk - untilSequencer;
                    }
                    else
                    {
                        AdvanceChannels(chunk);
                        _sequencerCounter += chunk;
                    }
                }

                _sampleAccumulator += chunk;
                if (_sampleAccumulator >= _cyclesPerSample)
                {
                    _sampleAccumulator -= _cyclesPerSample;
                    EmitSample();
                }

                cycles -= chunk;
            }
        }

        private void AdvanceChannels(int cycles)
        {
            if (cycles <= 0) return;

            AdvancePulse(_ch1, cycles);
            AdvancePulse(_ch2, cycles);
            AdvanceWave(cycles);
            AdvanceNoise(cycles);
        }

        /// <summary>
        /// Square channels only expose their duty position, so N cycles of countdown
        /// collapse into a division.
        /// </summary>
        private static void AdvancePulse(PulseChannel channel, int cycles)
        {
            int period = (2048 - channel.Frequency) * 4;
            if (period <= 0) period = 4;

            if (cycles < channel.FrequencyTimer)
            {
                channel.FrequencyTimer -= cycles;
                return;
            }

            int remaining = cycles - channel.FrequencyTimer;
            int steps = 1 + remaining / period;

            channel.FrequencyTimer = period - remaining % period;
            channel.DutyPosition = (channel.DutyPosition + steps) & 7;
        }

        private void AdvanceWave(int cycles)
        {
            int period = (2048 - _ch3.Frequency) * 2;
            if (period <= 0) period = 2;

            if (cycles < _ch3.FrequencyTimer)
            {
                _ch3.FrequencyTimer -= cycles;
                return;
            }

            int remaining = cycles - _ch3.FrequencyTimer;
            int steps = 1 + remaining / period;

            _ch3.FrequencyTimer = period - remaining % period;
            _ch3.Position = (_ch3.Position + steps) & 31;
        }

        /// <summary>
        /// The noise channel's shift register has to be clocked for real -- its state
        /// depends on every step -- but the period is at least 8 cycles, so the loop is
        /// short.
        /// </summary>
        private void AdvanceNoise(int cycles)
        {
            int period = _ch4.Divisor << _ch4.Shift;
            if (period < 1) period = 1;

            if (cycles < _ch4.FrequencyTimer)
            {
                _ch4.FrequencyTimer -= cycles;
                return;
            }

            int remaining = cycles - _ch4.FrequencyTimer;
            int steps = 1 + remaining / period;

            _ch4.FrequencyTimer = period - remaining % period;

            for (int i = 0; i < steps; i++)
            {
                int bit = ((_ch4.Lfsr & 1) ^ ((_ch4.Lfsr >> 1) & 1)) & 1;
                _ch4.Lfsr = (_ch4.Lfsr >> 1) | (bit << 14);
                if (_ch4.WidthMode)
                    _ch4.Lfsr = (_ch4.Lfsr & ~(1 << 6)) | (bit << 6);
            }
        }

        private void ClockSequencer()
        {
            switch (_sequencerStep)
            {
                case 0:
                case 4:
                    ClockLengths();
                    break;
                case 2:
                case 6:
                    ClockLengths();
                    ClockSweep();
                    break;
                case 7:
                    ClockEnvelopes();
                    break;
            }

            _sequencerStep = (_sequencerStep + 1) & 7;
        }

        private void ClockLengths()
        {
            ClockPulseLength(_ch1);
            ClockPulseLength(_ch2);

            if (_ch3.LengthEnabled && _ch3.LengthCounter > 0 && --_ch3.LengthCounter == 0)
                _ch3.Enabled = false;

            if (_ch4.LengthEnabled && _ch4.LengthCounter > 0 && --_ch4.LengthCounter == 0)
                _ch4.Enabled = false;
        }

        private static void ClockPulseLength(PulseChannel channel)
        {
            if (channel.LengthEnabled && channel.LengthCounter > 0 && --channel.LengthCounter == 0)
                channel.Enabled = false;
        }

        private void ClockEnvelopes()
        {
            ClockPulseEnvelope(_ch1);
            ClockPulseEnvelope(_ch2);

            if (_ch4.EnvelopePeriod != 0 && --_ch4.EnvelopeTimer <= 0)
            {
                _ch4.EnvelopeTimer = _ch4.EnvelopePeriod;
                int volume = _ch4.Volume + (_ch4.EnvelopeIncrease ? 1 : -1);
                if (volume >= 0 && volume <= 15) _ch4.Volume = volume;
            }
        }

        private static void ClockPulseEnvelope(PulseChannel channel)
        {
            if (channel.EnvelopePeriod == 0) return;
            if (--channel.EnvelopeTimer > 0) return;

            channel.EnvelopeTimer = channel.EnvelopePeriod;
            int volume = channel.Volume + (channel.EnvelopeIncrease ? 1 : -1);
            if (volume >= 0 && volume <= 15) channel.Volume = volume;
        }

        private void ClockSweep()
        {
            if (!_ch1.SweepEnabled) return;
            if (--_ch1.SweepTimer > 0) return;

            _ch1.SweepTimer = _ch1.SweepPeriod == 0 ? 8 : _ch1.SweepPeriod;
            if (_ch1.SweepPeriod == 0) return;

            int next = CalculateSweep();
            if (next > 2047)
            {
                _ch1.Enabled = false;
                return;
            }

            if (_ch1.SweepShift != 0)
            {
                _ch1.SweepShadow = next;
                _ch1.Frequency = next;
                // A second overflow check happens right after the write-back.
                if (CalculateSweep() > 2047) _ch1.Enabled = false;
            }
        }

        private int CalculateSweep()
        {
            int delta = _ch1.SweepShadow >> _ch1.SweepShift;
            return _ch1.SweepNegate ? _ch1.SweepShadow - delta : _ch1.SweepShadow + delta;
        }

        // ---- Mixing ----------------------------------------------------------

        /// <summary>Marks a channel whose DAC is powered down, as opposed to one outputting zero.</summary>
        private const int DacOff = -1;

        /// <summary>
        /// Converts a channel's digital amplitude to its analogue level.
        ///
        /// The distinction between "DAC off" and "amplitude zero" matters: a powered DAC
        /// fed zero sits at the bottom of its range (-1), which is why games power DACs
        /// down rather than just silencing channels. Treating the two as the same made
        /// every idle channel contribute a full-scale negative offset -- a DC pedestal
        /// that ate most of the headroom and turned every DAC toggle into a click.
        /// </summary>
        private static float Dac(int amplitude)
        {
            return amplitude == DacOff ? 0f : amplitude / 7.5f - 1f;
        }

        private static int PulseAmplitude(PulseChannel channel)
        {
            if (!channel.DacEnabled) return DacOff;
            if (!channel.Enabled) return 0;
            return DutyPatterns[channel.Duty][channel.DutyPosition] * channel.Volume;
        }

        private int WaveAmplitude()
        {
            if (!_ch3.DacEnabled) return DacOff;
            if (!_ch3.Enabled) return 0;

            byte pair = _waveRam[_ch3.Position / 2];
            int sample = (_ch3.Position & 1) == 0 ? (pair >> 4) : (pair & 0x0F);
            return _ch3.VolumeShift >= 4 ? 0 : sample >> _ch3.VolumeShift;
        }

        private int NoiseAmplitude()
        {
            if (!_ch4.DacEnabled) return DacOff;
            if (!_ch4.Enabled) return 0;
            return ((~_ch4.Lfsr) & 1) * _ch4.Volume;
        }

        private void EmitSample()
        {
            float left = 0f, right = 0f;

            if (_powered)
            {
                // A powered DAC maps 0..15 onto -1..1; an unpowered one contributes nothing.
                float d1 = Dac(PulseAmplitude(_ch1));
                float d2 = Dac(PulseAmplitude(_ch2));
                float d3 = Dac(WaveAmplitude());
                float d4 = Dac(NoiseAmplitude());

                if ((_nr51 & 0x01) != 0) right += d1;
                if ((_nr51 & 0x02) != 0) right += d2;
                if ((_nr51 & 0x04) != 0) right += d3;
                if ((_nr51 & 0x08) != 0) right += d4;
                if ((_nr51 & 0x10) != 0) left += d1;
                if ((_nr51 & 0x20) != 0) left += d2;
                if ((_nr51 & 0x40) != 0) left += d3;
                if ((_nr51 & 0x80) != 0) left += d4;

                int leftVolume = (_nr50 >> 4) & 7;
                int rightVolume = _nr50 & 7;

                left = left / 4f * ((leftVolume + 1) / 8f);
                right = right / 4f * ((rightVolume + 1) / 8f);
            }

            // Applied even when powered down, so switching the APU off lets the capacitor
            // drain smoothly instead of stepping to zero.
            left = HighPass(left, ref _capacitorLeft);
            right = HighPass(right, ref _capacitorRight);

            left *= MasterVolume;
            right *= MasterVolume;

            lock (_bufferLock)
            {
                if (_available + 2 > _ring.Length)
                {
                    // The consumer has stalled; drop the oldest frame rather than block.
                    _readPos = (_readPos + 2) % _ring.Length;
                    _available -= 2;
                }

                _ring[_writePos] = left;
                _ring[_writePos + 1] = right;
                _writePos = (_writePos + 2) % _ring.Length;
                _available += 2;
            }
        }

        // ---- Register interface ----------------------------------------------

        public byte ReadRegister(ushort addr)
        {
            switch (addr)
            {
                case 0xFF10: return (byte)(_ch1.Nrx0 | 0x80);
                case 0xFF11: return (byte)(_ch1.Nrx1 | 0x3F);
                case 0xFF12: return _ch1.Nrx2;
                case 0xFF13: return 0xFF;
                case 0xFF14: return (byte)(_ch1.Nrx4 | 0xBF);

                case 0xFF16: return (byte)(_ch2.Nrx1 | 0x3F);
                case 0xFF17: return _ch2.Nrx2;
                case 0xFF18: return 0xFF;
                case 0xFF19: return (byte)(_ch2.Nrx4 | 0xBF);

                case 0xFF1A: return (byte)(_ch3.Nr30 | 0x7F);
                case 0xFF1B: return 0xFF;
                case 0xFF1C: return (byte)(_ch3.Nr32 | 0x9F);
                case 0xFF1D: return 0xFF;
                case 0xFF1E: return (byte)(_ch3.Nr34 | 0xBF);

                case 0xFF20: return 0xFF;
                case 0xFF21: return _ch4.Nr42;
                case 0xFF22: return _ch4.Nr43;
                case 0xFF23: return (byte)(_ch4.Nr44 | 0xBF);

                case 0xFF24: return _nr50;
                case 0xFF25: return _nr51;
                case 0xFF26:
                {
                    int status = _powered ? 0x80 : 0x00;
                    if (_ch1.Enabled) status |= 0x01;
                    if (_ch2.Enabled) status |= 0x02;
                    if (_ch3.Enabled) status |= 0x04;
                    if (_ch4.Enabled) status |= 0x08;
                    return (byte)(status | 0x70);
                }
            }

            if (addr >= 0xFF30 && addr <= 0xFF3F) return _waveRam[addr - 0xFF30];
            return 0xFF;
        }

        public void WriteRegister(ushort addr, byte value)
        {
            if (addr >= 0xFF30 && addr <= 0xFF3F)
            {
                _waveRam[addr - 0xFF30] = value;
                return;
            }

            // With the APU powered down every register except NR52 ignores writes.
            if (!_powered && addr != 0xFF26) return;

            switch (addr)
            {
                case 0xFF10:
                    _ch1.Nrx0 = value;
                    _ch1.SweepPeriod = (value >> 4) & 7;
                    _ch1.SweepNegate = (value & 0x08) != 0;
                    _ch1.SweepShift = value & 7;
                    break;

                case 0xFF11:
                    _ch1.Nrx1 = value;
                    _ch1.Duty = value >> 6;
                    _ch1.LengthCounter = 64 - (value & 0x3F);
                    break;

                case 0xFF12:
                    _ch1.Nrx2 = value;
                    _ch1.EnvelopeInitial = value >> 4;
                    _ch1.EnvelopeIncrease = (value & 0x08) != 0;
                    _ch1.EnvelopePeriod = value & 7;
                    _ch1.DacEnabled = (value & 0xF8) != 0;
                    if (!_ch1.DacEnabled) _ch1.Enabled = false;
                    break;

                case 0xFF13:
                    _ch1.Nrx3 = value;
                    _ch1.Frequency = (_ch1.Frequency & 0x700) | value;
                    break;

                case 0xFF14:
                    _ch1.Nrx4 = value;
                    _ch1.Frequency = (_ch1.Frequency & 0xFF) | ((value & 7) << 8);
                    _ch1.LengthEnabled = (value & 0x40) != 0;
                    if ((value & 0x80) != 0) TriggerPulse(_ch1, sweep: true);
                    break;

                case 0xFF16:
                    _ch2.Nrx1 = value;
                    _ch2.Duty = value >> 6;
                    _ch2.LengthCounter = 64 - (value & 0x3F);
                    break;

                case 0xFF17:
                    _ch2.Nrx2 = value;
                    _ch2.EnvelopeInitial = value >> 4;
                    _ch2.EnvelopeIncrease = (value & 0x08) != 0;
                    _ch2.EnvelopePeriod = value & 7;
                    _ch2.DacEnabled = (value & 0xF8) != 0;
                    if (!_ch2.DacEnabled) _ch2.Enabled = false;
                    break;

                case 0xFF18:
                    _ch2.Nrx3 = value;
                    _ch2.Frequency = (_ch2.Frequency & 0x700) | value;
                    break;

                case 0xFF19:
                    _ch2.Nrx4 = value;
                    _ch2.Frequency = (_ch2.Frequency & 0xFF) | ((value & 7) << 8);
                    _ch2.LengthEnabled = (value & 0x40) != 0;
                    if ((value & 0x80) != 0) TriggerPulse(_ch2, sweep: false);
                    break;

                case 0xFF1A:
                    _ch3.Nr30 = value;
                    _ch3.DacEnabled = (value & 0x80) != 0;
                    if (!_ch3.DacEnabled) _ch3.Enabled = false;
                    break;

                case 0xFF1B:
                    _ch3.Nr31 = value;
                    _ch3.LengthCounter = 256 - value;
                    break;

                case 0xFF1C:
                {
                    _ch3.Nr32 = value;
                    int level = (value >> 5) & 3;
                    // 0 mutes; 1/2/3 are full, half and quarter volume.
                    _ch3.VolumeShift = level == 0 ? 4 : level - 1;
                    break;
                }

                case 0xFF1D:
                    _ch3.Nr33 = value;
                    _ch3.Frequency = (_ch3.Frequency & 0x700) | value;
                    break;

                case 0xFF1E:
                    _ch3.Nr34 = value;
                    _ch3.Frequency = (_ch3.Frequency & 0xFF) | ((value & 7) << 8);
                    _ch3.LengthEnabled = (value & 0x40) != 0;
                    if ((value & 0x80) != 0)
                    {
                        _ch3.Enabled = _ch3.DacEnabled;
                        if (_ch3.LengthCounter == 0) _ch3.LengthCounter = 256;
                        _ch3.FrequencyTimer = (2048 - _ch3.Frequency) * 2;
                        _ch3.Position = 0;
                    }
                    break;

                case 0xFF20:
                    _ch4.Nr41 = value;
                    _ch4.LengthCounter = 64 - (value & 0x3F);
                    break;

                case 0xFF21:
                    _ch4.Nr42 = value;
                    _ch4.EnvelopeInitial = value >> 4;
                    _ch4.EnvelopeIncrease = (value & 0x08) != 0;
                    _ch4.EnvelopePeriod = value & 7;
                    _ch4.DacEnabled = (value & 0xF8) != 0;
                    if (!_ch4.DacEnabled) _ch4.Enabled = false;
                    break;

                case 0xFF22:
                    _ch4.Nr43 = value;
                    _ch4.Shift = value >> 4;
                    _ch4.WidthMode = (value & 0x08) != 0;
                    _ch4.Divisor = NoiseDivisors[value & 7];
                    break;

                case 0xFF23:
                    _ch4.Nr44 = value;
                    _ch4.LengthEnabled = (value & 0x40) != 0;
                    if ((value & 0x80) != 0)
                    {
                        _ch4.Enabled = _ch4.DacEnabled;
                        if (_ch4.LengthCounter == 0) _ch4.LengthCounter = 64;
                        _ch4.FrequencyTimer = Math.Max(1, _ch4.Divisor << _ch4.Shift);
                        _ch4.Lfsr = 0x7FFF;
                        _ch4.Volume = _ch4.EnvelopeInitial;
                        _ch4.EnvelopeTimer = _ch4.EnvelopePeriod;
                    }
                    break;

                case 0xFF24: _nr50 = value; break;
                case 0xFF25: _nr51 = value; break;

                case 0xFF26:
                    _powered = (value & 0x80) != 0;
                    if (!_powered) PowerOff();
                    break;
            }
        }

        private static void TriggerPulse(PulseChannel channel, bool sweep)
        {
            channel.Enabled = channel.DacEnabled;
            if (channel.LengthCounter == 0) channel.LengthCounter = 64;
            channel.FrequencyTimer = (2048 - channel.Frequency) * 4;
            channel.Volume = channel.EnvelopeInitial;
            channel.EnvelopeTimer = channel.EnvelopePeriod;

            if (!sweep) return;

            channel.SweepShadow = channel.Frequency;
            channel.SweepTimer = channel.SweepPeriod == 0 ? 8 : channel.SweepPeriod;
            channel.SweepEnabled = channel.SweepPeriod != 0 || channel.SweepShift != 0;
        }

        private void PowerOff()
        {
            _ch1.Enabled = _ch2.Enabled = _ch3.Enabled = _ch4.Enabled = false;
            _nr50 = 0;
            _nr51 = 0;
        }
    }
}
