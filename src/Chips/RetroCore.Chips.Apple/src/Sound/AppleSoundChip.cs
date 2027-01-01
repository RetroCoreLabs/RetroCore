//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/sound/asc.cpp
//   license:BSD-3-Clause, copyright-holders:R. Belmont, Tim Douglas
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Apple.Sound
{
    /// <summary>
    /// Active-high IRQ output delegate for the Apple Sound Chip.
    /// </summary>
    /// <param name="asserted">True when the ASC asserts its IRQ line.</param>
    public delegate void AscInterruptChanged(bool asserted);

    /// <summary>
    /// Apple Sound Chip control/status registers. Values are the BYTE offset
    /// from the chip's base address: the control register bank sits at
    /// <c>0x800</c> (the lower <c>0x000..0x7FF</c> window is the two 1 KB FIFO
    /// data buffers, which are not register-mapped). The 4-voice wavetable
    /// phase/increment block lives at <c>0x810..0x82F</c> and is likewise not
    /// enumerated here.
    /// </summary>
    public enum AppleSoundRegister
    {
        /// <summary>Chip version / variant identifier.</summary>
        [System.ComponentModel.Description("Version of the chip; 0x00 is the first ASC")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Version = 0x800,

        /// <summary>Mode register (0=off, 1=FIFO, 2=wavetable).</summary>
        [System.ComponentModel.Description("Mode: off, sample buffers or wavetable; a change of mode empties the buffers")]
        [ChipRegisterBits(typeof(AppleSoundModeBits), Access = RegisterAccess.ReadWrite)]
        Mode = 0x801,

        /// <summary>Control register (analog/PWM, stereo/mono).</summary>
        [System.ComponentModel.Description("Control: analog or pulse-width output, stereo, and the overrun flag")]
        [ChipRegisterBits(typeof(AppleSoundControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x802,

        /// <summary>FIFO mode register (bit 7 clears both FIFOs).</summary>
        [System.ComponentModel.Description("Buffer control; writing bit 7 empties both buffers")]
        [ChipRegisterBits(typeof(AppleSoundFifoModeBits), Access = RegisterAccess.ReadWrite)]
        FifoMode = 0x803,

        /// <summary>FIFO status / IRQ flags. Reading clears all bits and the IRQ.</summary>
        [System.ComponentModel.Description("Buffer status and interrupt cause; reading clears all bits and the interrupt line")]
        [ChipRegisterBits(typeof(AppleSoundFifoStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        FifoStatus = 0x804,

        /// <summary>Wavetable control (per-voice enables).</summary>
        [System.ComponentModel.Description("Wavetable control, one bit for each voice")]
        [ChipRegisterBits(typeof(AppleSoundWavetableBits), Access = RegisterAccess.ReadWrite)]
        WavetableControl = 0x805,

        /// <summary>Volume register.</summary>
        [System.ComponentModel.Description("Volume")]
        [ChipRegisterBits(typeof(AppleSoundVolumeBits), Access = RegisterAccess.ReadWrite)]
        Volume = 0x806,

        /// <summary>Clock rate select.</summary>
        [System.ComponentModel.Description("Sample rate select")]
        [ChipRegisterBits(typeof(AppleSoundClockRateBits), Access = RegisterAccess.ReadWrite)]
        ClockRate = 0x807,

        /// <summary>
        /// Voice 0 phase, 24 bits.
        /// </summary>
        [System.ComponentModel.Description("Voice 0 phase, 24 bits: the place in the 512-byte wavetable")]
        [ChipRegisterBits(typeof(AppleSoundPhaseBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        Voice0Phase = 0x810,

        /// <summary>
        /// Voice 0 increment, 24 bits.
        /// </summary>
        [System.ComponentModel.Description("Voice 0 increment, 24 bits: added to the phase at every sample")]
        [ChipRegisterBits(typeof(AppleSoundPhaseBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        Voice0Increment = 0x814,

        /// <summary>
        /// Voice 1 phase, 24 bits.
        /// </summary>
        [System.ComponentModel.Description("Voice 1 phase, 24 bits")]
        [ChipRegisterBits(typeof(AppleSoundPhaseBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        Voice1Phase = 0x818,

        /// <summary>
        /// Voice 1 increment, 24 bits.
        /// </summary>
        [System.ComponentModel.Description("Voice 1 increment, 24 bits")]
        [ChipRegisterBits(typeof(AppleSoundPhaseBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        Voice1Increment = 0x81C,

        /// <summary>
        /// Voice 2 phase, 24 bits.
        /// </summary>
        [System.ComponentModel.Description("Voice 2 phase, 24 bits")]
        [ChipRegisterBits(typeof(AppleSoundPhaseBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        Voice2Phase = 0x820,

        /// <summary>
        /// Voice 2 increment, 24 bits.
        /// </summary>
        [System.ComponentModel.Description("Voice 2 increment, 24 bits")]
        [ChipRegisterBits(typeof(AppleSoundPhaseBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        Voice2Increment = 0x824,

        /// <summary>
        /// Voice 3 phase, 24 bits.
        /// </summary>
        [System.ComponentModel.Description("Voice 3 phase, 24 bits")]
        [ChipRegisterBits(typeof(AppleSoundPhaseBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        Voice3Phase = 0x828,

        /// <summary>
        /// Voice 3 increment, 24 bits.
        /// </summary>
        [System.ComponentModel.Description("Voice 3 increment, 24 bits")]
        [ChipRegisterBits(typeof(AppleSoundPhaseBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        Voice3Increment = 0x82C,
    }

    /// <summary>
    /// Apple Sound Chip (ASC) — audio controller for Mac II-class machines.
    /// Supports FIFO playback and 4-voice wavetable synthesis.
    /// </summary>
    [Chip(0,
        Name = "Apple Sound Chip",
        Description = "Audio controller for Mac II-class machines. 4-voice wavetable + stereo FIFO playback.",
        Manufacturer = "Apple",
        PartNumber = "344S0053",
        Year = 1987,
        Channels = 4,                  // 4 wavetable voices (FIFO playback adds a 2-channel PCM path)
        HasNoiseGenerator = false,     // ASC has no dedicated noise generator
        HasEnvelopeGenerator = false)] // no hardware envelope generator (the Sound Manager shapes amplitude)
    [ChipRegisterMap(typeof(AppleSoundRegister), ByteOrder = RegisterByteOrder.BigEndian)]
    public class AppleSoundChip : ChipBase, IMemoryDevice, ISoundChip
    {
        #region Fields

        readonly byte[] _fifoA = new byte[0x400]; // 1 KB FIFO for left/mono channel
        readonly byte[] _fifoB = new byte[0x400]; // 1 KB FIFO for right channel
        readonly byte[] _regs = new byte[0x800];  // Registers 0x800-0xFFF mapped as 0x000-0x7FF

        readonly uint[] _phase = new uint[4];     // Wavetable phase accumulators (24-bit)
        readonly uint[] _incr = new uint[4];      // Wavetable phase increments (24-bit)

        // FIFO read/write pointers + counts. The drain side (read pointers) is driven by the audio
        // generator (NextOutputSample) at the chip's sample clock; the write side is fed by the CPU.
        int _fifoAReadPtr;
        int _fifoBReadPtr;
        int _fifoAWritePtr;
        int _fifoBWritePtr;
        int _fifoACount;   // Number of bytes in FIFO A
        int _fifoBCount;   // Number of bytes in FIFO B

        ChipVariant _variant;

        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

        // ── Audio generation (ISoundChip) ────────────────────────────────────
        // Per-chip mixer state (volume / pan / mute / sample rate); pushed into the machine's
        // SoundMixer ring buffer at the output sample rate via PushSample().
        readonly SoundChipState _soundState = new SoundChipState { Volume = 0.7f, Pan = 0.0f };

        // The machine's mixer, bound by RegisterWithSoundMixer(). Null until the chip joins a mixer.
        ISoundMixer? _mixer;

        // Output (mixer) sample rate in Hz — the rate PushSample() must feed at so the mixer reads
        // one sample per output frame. Set by SetSampleRate() when the chip joins the mixer.
        int _outRate = 44100;

        // Native-drain accumulator: counts up by the ASC sample-clock rate each output frame and
        // crosses _outRate when one native sample should be drained (zero-order-hold upsampling from
        // the ASC clock, e.g. 22.257 kHz, to the 44.1 kHz output rate).
        int _drainAcc;

        // Last drained native sample, held between native-sample boundaries (ZOH upsampling).
        float _heldSample;

        // DC-blocking high-pass filter state (analog AC-coupling model) — see NextOutputSample.
        float _dcPrevIn;
        float _dcPrevOut;

        // Current ASC IRQ line level (mirrors the half-empty / empty FIFO status flags). Tracked so
        // the IRQ delegate fires only on a transition, not once per drained sample.
        bool _irqAsserted;

        #endregion Fields

        #region Constants

        /// <summary>FIFO capacity in bytes.</summary>
        const int FifoSize = 0x400; // 1024 bytes

        /// <summary>FIFO half-full threshold.</summary>
        const int FifoHalf = 0x200; // 512 bytes

        // Register offsets (relative to 0x800 base)
        const int RegVersion = 0x000;
        const int RegMode = 0x001;
        const int RegControl = 0x002;
        const int RegFifoMode = 0x003;
        const int RegFifoStat = 0x004;
        const int RegWtControl = 0x005;
        const int RegVolume = 0x006;
        const int RegClockRate = 0x007;

        // Fixed gain of the modelled analog amplifier (the Sony sound chip + speaker amp downstream of
        // the ASC). The ASC digital stream is bit-exact to MAME (modest level, ~0.06 RMS for the boot
        // chord); the real Mac drives it through this amp before the speaker, which is why everything
        // otherwise sounds far away. Applied to ALL sounds (chime, games, beeps) identically, through a
        // SOFT-KNEE limiter (see Tick) so the body comes up to a real loudness while only the rare peaks
        // saturate — a full tanh compressed/distorted the whole signal and wrecked the timbre.
        // NB: the per-app analog VOLUME (ASC 0x806 bits 5-7) is intentionally NOT applied here — MAME
        // ignores it too, and gating on it would mute output when a caller leaves the volume at 0.
        // Honouring 0x806 (so in-app volume works) is a future enhancement with its own test. Tunable by
        // ear; ~3.5 brings the chord to ~0.16 RMS (2.6x the raw level) with the timbre preserved.
        const float AnalogAmpGain = 3.5f;

        #endregion Constants

        #region Events

        /// <summary>Fires when the ASC asserts or clears its IRQ line.</summary>
        public event AscInterruptChanged? OnInterruptChanged;

        #endregion Events

        #region Constructor

        /// <summary>
        /// Create an ASC chip. The chip does not own an address range until the
        /// host machine calls <see cref="SetAddressRange(uint, uint)"/>.
        /// </summary>
        /// <param name="name">Device name for debugging.</param>
        /// <param name="variant">Chip variant (ASC, EASC, V8, etc.).</param>
        public AppleSoundChip(string name = "ASC", ChipVariant variant = ChipVariant.ASC)
        {
            Name = name;
            _variant = variant;
        }

        #endregion Constructor

        #region Properties

        /// <summary>Current chip variant.</summary>
        public ChipVariant Variant => _variant;

        /// <summary>Current mode (0=off, 1=FIFO, 2=wavetable).</summary>
        public byte Mode => (byte)(_regs[RegMode] & 3);

        /// <summary>Number of bytes currently in FIFO A.</summary>
        public int FifoACount => _fifoACount;

        /// <summary>Number of bytes currently in FIFO B.</summary>
        public int FifoBCount => _fifoBCount;

        /// <summary>FIFO IRQ status register.</summary>
        public byte FifoStatus => _regs[RegFifoStat];

        /// <summary>
        /// Current 24-bit phase increment for wavetable voice <paramref name="voice"/> (0..3).
        /// A non-zero increment means the voice is sweeping its table (sounding) — used by audio
        /// diagnostics to detect whether the guest set up a wavetable tone/chord at all.
        /// </summary>
        /// <param name="voice">Wavetable voice index 0..3.</param>
        /// <returns>The voice's phase increment (0 = silent / DC).</returns>
        public uint WavetableIncrement(int voice) => (voice >= 0 && voice < 4) ? _incr[voice] : 0u;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        #endregion Properties

        #region Public methods

        /// <summary>
        /// Configure the address window owned by this chip on the system bus.
        /// </summary>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        #endregion Public methods

        #region IMemoryDevice overrides

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadByte(uint address) => ReadByte(address, peek: false);

        /// <summary>
        /// Debug-safe read used by the Cli chip browser. Returns the same value
        /// <see cref="ReadByte(uint)"/> would, but does NOT clear the FIFO-status
        /// flags or release the IRQ line when the FIFO-status register is read.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register / FIFO byte, side-effect free.</returns>
        public byte PeekByte(uint address) => ReadByte(address, peek: true);

        /// <summary>
        /// Core read shared by <see cref="ReadByte(uint)"/> and
        /// <see cref="PeekByte"/>. When <paramref name="peek"/> is true the
        /// FIFO-status read does not clear the flags or the IRQ.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <param name="peek">True for a side-effect-free debug read.</param>
        /// <returns>Register / FIFO byte.</returns>
        private byte ReadByte(uint address, bool peek)
        {
            uint offset = address - _startAddress;

            // FIFO A: 0x000-0x3FF
            if (offset < 0x400)
                return _fifoA[offset];

            // FIFO B: 0x400-0x7FF
            if (offset < 0x800)
                return _fifoB[offset - 0x400];

            // Registers: 0x800-0xFFF
            if (offset >= 0x1000)
                return 0xFF;

            uint regOffset = offset - 0x800;
            switch (regOffset)
            {
                case RegVersion:
                    return GetVersionByte();

                case RegMode:
                    // Some variants always return 1 for mode
                    if (_variant == ChipVariant.V8 || _variant == ChipVariant.Eagle ||
                        _variant == ChipVariant.Spice || _variant == ChipVariant.VASP ||
                        _variant == ChipVariant.Sonora)
                        return 1;
                    break;

                case RegControl:
                    if (_variant == ChipVariant.V8 || _variant == ChipVariant.Eagle ||
                        _variant == ChipVariant.Spice || _variant == ChipVariant.VASP ||
                        _variant == ChipVariant.Sonora)
                        return 1;
                    break;

                case RegFifoStat:
                {
                    byte rv;
                    if (_variant == ChipVariant.V8 || _variant == ChipVariant.Eagle ||
                        _variant == ChipVariant.Spice || _variant == ChipVariant.VASP)
                        rv = (byte)(_regs[RegFifoStat] & 3); // Only channel A bits
                    else
                        rv = _regs[RegFifoStat];

                    // Reading FIFO status clears all bits and clears IRQ —
                    // suppressed on a peek so a debugger doesn't ack the IRQ.
                    if (!peek)
                    {
                        _regs[RegFifoStat] = 0;
                        if (_irqAsserted)
                        {
                            _irqAsserted = false;
                            OnInterruptChanged?.Invoke(false);
                        }
                    }
                    return rv;
                }
            }

            // Wavetable phase/increment readback (0x810-0x82F → regs 0x010-0x02F).
            // Recompute is a derived-state refresh (no observable side effect).
            if (regOffset >= 0x10 && regOffset <= 0x2F)
                RebuildWavetableRegs();

            return _regs[regOffset];
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _startAddress;

            // FIFO A write: 0x000-0x3FF
            if (offset < 0x400)
            {
                WriteFifoA(offset, value);
                return;
            }

            // FIFO B write: 0x400-0x7FF
            if (offset < 0x800)
            {
                WriteFifoB(offset - 0x400, value);
                return;
            }

            // Registers: 0x800+
            if (offset >= 0x1000)
                return;

            uint regOffset = offset - 0x800;
            switch (regOffset)
            {
                case RegMode:
                    WriteMode(value);
                    break;

                case RegFifoMode:
                    if ((value & 0x80) != 0)
                        ClearFifos();
                    break;

                default:
                    // Wavetable phase/increment writes
                    if (regOffset >= 0x11 && regOffset <= 0x2F)
                        WriteWavetableReg(regOffset, value);
                    break;
            }

            if (regOffset < 0x800)
                _regs[regOffset] = value;
        }

        /// <inheritdoc />
        /// <remarks>
        /// The machine registers the ASC on the device scheduler at the audio output sample rate, so
        /// each <see cref="Tick"/> produces exactly one output frame: it advances the FIFO / wavetable
        /// generator and pushes the resulting mono sample into the bound <see cref="ISoundMixer"/>.
        /// The mixer reads one sample per output frame, so the push rate must equal the mixer rate.
        /// </remarks>
        public override void Tick()
        {
            // ── Digital synthesis (bit-exact to MAME asc.cpp) → analog output stage ──
            // NextOutputSample()/Render() is the pure-digital chip stream the unit tests assert against.
            // The analog stage below (AC-coupling, the 0x806 analog volume, the amplifier, and speaker
            // soft-saturation) models the hardware DOWNSTREAM of the ASC and is applied only on the live
            // push path, identically for EVERY sound (the boot chime, game audio, SysBeep). MAME omits
            // this stage and relies on the host; modelling it makes in-app volume work and brings the
            // modest digital level up to a real listening loudness.
            float ac = DcBlock(NextOutputSample());                  // analog AC-coupling cap (kills DC)
            float sample = SoftClip(ac * AnalogAmpGain);             // analog amp gain + speaker soft-knee limiter
            // DIAG: optional capture of the pushed sample stream for offline audio analysis.
            if (DbgCaptureBuf != null && DbgCapturePos < DbgCaptureBuf.Length)
            {
                DbgCaptureBuf[DbgCapturePos++] = sample;
            }
            _mixer?.PushSample(this, sample);
        }

        /// <summary>DIAG: when non-null, every sample pushed in <see cref="Tick"/> is appended here.</summary>
        public float[]? DbgCaptureBuf;
        /// <summary>DIAG: number of samples written into <see cref="DbgCaptureBuf"/>.</summary>
        public int DbgCapturePos;

        /// <summary>DIAG: read a byte of the 2 KB wavetable sample RAM (0x000-0x3FF = FIFO A, 0x400-0x7FF = FIFO B).</summary>
        public byte DbgSampleRam(int offset)
        {
            if (offset < 0) return 0;
            if (offset < 0x400) return _fifoA[offset];
            if (offset < 0x800) return _fifoB[offset - 0x400];
            return 0;
        }

        /// <summary>DIAG: peak-to-peak variation of voice v's 512-byte wavetable (0 = flat = no tone possible).</summary>
        public int DbgWavetablePkPk(int voice)
        {
            int baseOff = voice * 0x200;
            int min = 255, max = 0;
            for (int i = 0; i < 0x200; i++)
            {
                int b = DbgSampleRam(baseOff + i);
                if (b < min) min = b;
                if (b > max) max = b;
            }
            return max - min;
        }

        /// <inheritdoc />
        public override void Reset()
        {
            Array.Fill(_regs, (byte)0);
            Array.Fill(_fifoA, (byte)0);
            Array.Fill(_fifoB, (byte)0);
            Array.Fill(_phase, 0u);
            Array.Fill(_incr, 0u);

            _fifoAReadPtr = _fifoBReadPtr = 0;
            _fifoAWritePtr = _fifoBWritePtr = 0;
            _fifoACount = _fifoBCount = 0;

            _drainAcc = 0;
            _heldSample = 0f;
            _dcPrevIn = 0f;
            _dcPrevOut = 0f;
            if (_irqAsserted)
            {
                _irqAsserted = false;
                OnInterruptChanged?.Invoke(false);
            }
        }

        #endregion IMemoryDevice overrides

        #region ISoundChip

        /// <inheritdoc/>
        public SoundChipState SoundState => _soundState;

        /// <summary>
        /// Set the output (mixer) sample rate. The mixer calls this when the chip is registered so
        /// the FIFO/wavetable generator upsamples from the ASC sample clock to the host rate.
        /// </summary>
        /// <param name="hz">Output sample rate in Hz.</param>
        public void SetSampleRate(int hz)
        {
            if (hz > 0) _outRate = hz;
        }

        /// <summary>
        /// Bind this chip to a sound mixer. <see cref="Tick"/> pushes one mono sample per output
        /// frame into the mixer's per-chip ring buffer.
        /// </summary>
        /// <param name="mixer">The machine's sound mixer.</param>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _mixer = mixer;
            _soundState.RegisterWithSoundMixer(mixer);
        }

        /// <summary>
        /// Pull-render <paramref name="length"/> interleaved stereo frames into <paramref name="buffer"/>.
        /// </summary>
        /// <remarks>
        /// The machine's <see cref="ISoundMixer"/> uses the push path (<see cref="Tick"/> →
        /// <c>PushSample</c>), so this method is primarily for the <see cref="ISoundChip"/> contract
        /// and for direct unit testing of the generator without the scheduler. It advances the same
        /// generator one output frame per stereo frame and writes the mono sample to both channels
        /// (after volume / pan / mute from <see cref="SoundState"/>).
        /// </remarks>
        /// <param name="buffer">Interleaved L,R output buffer.</param>
        /// <param name="offset">Start index into <paramref name="buffer"/>.</param>
        /// <param name="length">Number of stereo frames to render.</param>
        /// <returns>The number of stereo frames written (always <paramref name="length"/>).</returns>
        public int Render(float[] buffer, int offset, int length)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));

            float pan = _soundState.Pan;
            float leftGain = pan > 0.0f ? 1.0f - pan : 1.0f;
            float rightGain = pan < 0.0f ? 1.0f + pan : 1.0f;
            bool silent = _soundState.Muted || !_soundState.Enabled;

            int end = offset + (length * 2);
            for (int i = offset; i < end; i += 2)
            {
                float mono = NextOutputSample();
                if (silent) mono = 0f;
                float amp = mono * _soundState.Volume;
                buffer[i] = amp * leftGain;
                buffer[i + 1] = amp * rightGain;
            }
            return length;
        }

        #endregion ISoundChip

        #region Private methods

        private byte GetVersionByte()
        {
            switch (_variant)
            {
                case ChipVariant.ASC: return 0x00;
                case ChipVariant.Eagle: return 0xE0;
                case ChipVariant.V8:
                case ChipVariant.Spice:
                case ChipVariant.VASP: return 0xE8;
                case ChipVariant.Sonora: return 0xBC;
                default: return _regs[RegVersion];
            }
        }

        private void WriteMode(byte value)
        {
            byte newMode = (byte)(value & 3);
            byte oldMode = (byte)(_regs[RegMode] & 3);

            if (newMode != oldMode)
            {
                // Mode change resets FIFOs
                _fifoAReadPtr = _fifoBReadPtr = 0;
                _fifoAWritePtr = _fifoBWritePtr = 0;
                _fifoACount = _fifoBCount = 0;
            }

            _regs[RegMode] = newMode;
        }

        private void WriteFifoA(uint offset, byte value)
        {
            if ((_regs[RegMode] & 3) == 1) // FIFO mode: sequential enqueue
            {
                // Guest refills the FIFO in response to the half-empty IRQ. Cap at capacity so a
                // burst write past 1 KB can't corrupt the ring (real hardware ignores overflow).
                if (_fifoACount < FifoSize)
                {
                    _fifoA[_fifoAWritePtr] = value;
                    _fifoAWritePtr = (_fifoAWritePtr + 1) & 0x3FF;
                    _fifoACount++;
                }
                // The half-empty / empty status flags are DRAIN-side events (see UpdateFifoStatus)
                // and are cleared by reading the status register — the write side never sets them.
            }
            else // Direct access (wavetable data loading into the sample RAM)
            {
                _fifoA[offset] = value;
            }
        }

        private void WriteFifoB(uint offset, byte value)
        {
            if ((_regs[RegMode] & 3) == 1) // FIFO mode: sequential enqueue
            {
                if (_fifoBCount < FifoSize)
                {
                    _fifoB[_fifoBWritePtr] = value;
                    _fifoBWritePtr = (_fifoBWritePtr + 1) & 0x3FF;
                    _fifoBCount++;
                }
            }
            else // Direct access (wavetable data loading into the sample RAM)
            {
                _fifoB[offset] = value;
            }
        }

        private void ClearFifos()
        {
            _fifoAReadPtr = _fifoBReadPtr = 0;
            _fifoAWritePtr = _fifoBWritePtr = 0;
            _fifoACount = _fifoBCount = 0;
            _regs[RegFifoStat] |= 0x0A; // Both FIFOs empty (bits 1 + 3)
        }

        /// <summary>Write a byte to one of the wavetable phase/increment registers.</summary>
        private void WriteWavetableReg(uint regOffset, byte value)
        {
            // Phase registers: 0x11-0x13, 0x19-0x1B, 0x21-0x23, 0x29-0x2B
            // Increment registers: 0x15-0x17, 0x1D-0x1F, 0x25-0x27, 0x2D-0x2F
            // Each is a 24-bit big-endian value stored in 3 consecutive bytes

            int voice = (int)((regOffset - 0x11) / 8);
            int byteInGroup = (int)((regOffset - 0x11) % 8);
            bool isIncrement = byteInGroup >= 4;
            int byteIndex = isIncrement ? byteInGroup - 4 : byteInGroup;

            if (voice < 0 || voice > 3 || byteIndex > 2) return;

            uint[] target = isIncrement ? _incr : _phase;
            switch (byteIndex)
            {
                case 0: target[voice] = (target[voice] & 0x00FFFFu) | ((uint)value << 16); break;
                case 1: target[voice] = (target[voice] & 0xFF00FFu) | ((uint)value << 8); break;
                case 2: target[voice] = (target[voice] & 0xFFFF00u) | value; break;
            }
        }

        /// <summary>Rebuild wavetable register bytes from live phase/incr values for readback.</summary>
        private void RebuildWavetableRegs()
        {
            for (int v = 0; v < 4; v++)
            {
                int baseOff = 0x11 + (v * 8);
                _regs[baseOff + 0] = (byte)(_phase[v] >> 16);
                _regs[baseOff + 1] = (byte)(_phase[v] >> 8);
                _regs[baseOff + 2] = (byte)_phase[v];
                _regs[baseOff + 4] = (byte)(_incr[v] >> 16);
                _regs[baseOff + 5] = (byte)(_incr[v] >> 8);
                _regs[baseOff + 6] = (byte)_incr[v];
            }
        }

        // ── Audio generation ────────────────────────────────────────────────

        /// <summary>
        /// Produce one output-rate mono sample. Zero-order-hold upsamples from the ASC sample clock
        /// (e.g. 22.257 kHz) to the output rate: a fresh native sample is drained only when the
        /// accumulator crosses the output rate, otherwise the previous native level is held.
        /// </summary>
        /// <returns>A mono sample in roughly <c>[-1, 1]</c>, scaled by the ASC volume register.</returns>
        private float NextOutputSample()
        {
            // WAVETABLE mode (mode 2): the 4 oscillators run at the chip's FULL output sample rate, NOT
            // the FIFO's native PCM clock. MAME asc.cpp advances m_phase[ch] += m_incr[ch] once per
            // OUTPUT stream sample — there is no native-rate downsampling for the oscillators. Driving
            // the phase at the 22.257 kHz native rate (the FIFO ZOH rate) halved every voice's pitch, so
            // the startup chord played one octave too low (130 Hz vs the real 260 Hz). Advance per
            // output sample here so freq = incr * outRate / 2^24 lands on the real chord frequencies.
            byte mode = (byte)(_regs[RegMode] & 3);
            if (mode == 2)
            {
                _heldSample = WavetableSample();
                return _heldSample;
            }

            // OFF (mode 0): FREEZE the last sample instead of snapping to 0. When the ROM abruptly turns
            // the chip off (it clears the wavetable + mode at the end of the startup chord), snapping the
            // raw stream to 0 is a step from the chord's negative DC offset (~-0.8) up to 0, which the
            // DC-blocking high-pass differentiates into a sharp +0.8 SPIKE (the "hard click / static" at
            // the end). Holding the last raw value means the DC-blocker sees a constant and decays it to
            // silence smoothly over its time constant — the natural AC-coupling fade-out, no click.
            if (mode == 0)
            {
                return _heldSample;
            }

            // FIFO PCM (mode 1): zero-order-hold upsample from the ASC sample clock
            // (e.g. 22.257 kHz) to the output rate — a PCM sample stream genuinely runs at the native
            // clock, so only drain a fresh byte when the accumulator crosses the output rate.
            _drainAcc += NativeSampleRate();
            if (_drainAcc >= _outRate)
            {
                _drainAcc -= _outRate;
                _heldSample = DrainNativeSample();
            }
            return _heldSample;
        }

        /// <summary>
        /// DC-blocking high-pass filter applied to the live mixer output stream — models the analog
        /// AC-coupling capacitor on the ASC's audio output (which MAME relies on downstream).
        /// </summary>
        /// <remarks>
        /// The wavetable / FIFO samples carry a large, table-dependent DC offset (the Mac startup
        /// chord's wavetables are not centred on 0x80), so the raw stream is a DC level with the tone
        /// riding on top — which reads as a buzz, not a chord. <c>y[n] = x[n] - x[n-1] + R*y[n-1]</c>;
        /// R = 0.9995 → ~3.5 Hz cutoff kills the DC + the table-load step transients and passes the
        /// audio band unchanged. Applied only on the push path (<see cref="Tick"/>); the raw
        /// <see cref="Render"/> surface stays unfiltered for deterministic unit testing.
        /// </remarks>
        /// <param name="x">The raw output sample.</param>
        /// <returns>The DC-blocked sample.</returns>
        private float DcBlock(float x)
        {
            float y = x - _dcPrevIn + 0.995f * _dcPrevOut;
            _dcPrevIn = x;
            _dcPrevOut = y;
            return y;
        }

        /// <summary>
        /// Soft-knee limiter modelling the analog amplifier / speaker: linear through the body of the
        /// signal (no distortion) and gently saturating toward ±1 only above the knee, so raising the
        /// amp gain to a real loudness catches the rare peaks without hard-clipping or compressing the
        /// whole waveform (which a full <c>tanh</c> does — it wrecks the timbre at higher gains).
        /// </summary>
        /// <param name="x">The amplified sample.</param>
        /// <returns>The limited sample in roughly <c>[-1, 1]</c>.</returns>
        private static float SoftClip(float x)
        {
            const float knee = 0.7f;
            const float headroom = 1.0f - knee;
            if (x > knee) return knee + headroom * MathF.Tanh((x - knee) / headroom);
            if (x < -knee) return -knee + headroom * MathF.Tanh((x + knee) / headroom);
            return x;
        }

        /// <summary>
        /// The ASC sample-clock rate selected by the Clock-Rate register (0x807).
        /// </summary>
        /// <returns>22257 Hz (default), 22050 Hz, or 44100 Hz.</returns>
        private int NativeSampleRate()
        {
            switch (_regs[RegClockRate] & 3)
            {
                case 3: return 44100; // 44.1 kHz
                case 2: return 22050; // 22.05 kHz
                default: return 22257; // 22.257 kHz (settings 0 and 1)
            }
        }

        /// <summary>
        /// Drain one native sample from the active sound source (FIFO playback or wavetable).
        /// </summary>
        /// <returns>A mono sample scaled by the ASC volume register, or 0 when the chip is off.</returns>
        private float DrainNativeSample()
        {
            byte mode = (byte)(_regs[RegMode] & 3);
            switch (mode)
            {
                case 1: return DrainFifoSample();   // FIFO PCM playback (sampled sounds, boot chime)
                case 2: return WavetableSample();   // 4-voice wavetable synthesis
                default: return 0f;                 // mode 0 = off
            }
        }

        /// <summary>
        /// Drain one PCM byte from each FIFO (A=left, B=right), advance the read pointers, raise the
        /// half-empty / empty IRQ as the level crosses the thresholds, and return the mono mix.
        /// </summary>
        /// <remarks>
        /// ASC FIFO samples are 8-bit offset-binary (0x80 = silence), matching the Sound Manager's
        /// output and MAME's <c>asc.cpp</c>. When only FIFO A holds data (mono playback) the right
        /// channel mirrors the left. The half-empty IRQ is what drives the guest to refill the FIFO,
        /// so a sampled sound keeps playing past the first 1 KB buffer.
        /// </remarks>
        /// <returns>Mono sample in <c>[-1, 1]</c> scaled by the ASC volume register.</returns>
        private float DrainFifoSample()
        {
            float left = 0f;
            float right = 0f;
            bool haveAny = false;

            if (_fifoACount > 0)
            {
                byte a = _fifoA[_fifoAReadPtr];
                _fifoAReadPtr = (_fifoAReadPtr + 1) & 0x3FF;
                _fifoACount--;
                left = (a - 0x80) / 128f;
                haveAny = true;
                UpdateFifoStatus(channelA: true);
            }

            if (_fifoBCount > 0)
            {
                byte b = _fifoB[_fifoBReadPtr];
                _fifoBReadPtr = (_fifoBReadPtr + 1) & 0x3FF;
                _fifoBCount--;
                right = (b - 0x80) / 128f;
                haveAny = true;
                UpdateFifoStatus(channelA: false);
            }
            else
            {
                // Mono playback (only FIFO A fed): mirror left onto right.
                right = left;
            }

            if (!haveAny) return 0f; // both FIFOs empty → silence (underrun)

            // NOTE: the 0x806 volume register is NOT applied here. MAME asc.cpp outputs the FIFO/
            // wavetable samples at full digital scale; the 0x806 register drives the DOWNSTREAM analog
            // volume (the "Sony sound chip" attenuator), not the ASC digital stream. Scaling here by
            // 0x806 bits 2-4 wrongly silenced the startup chord (the ROM plays it with those bits = 0).
            return (left + right) * 0.5f;
        }

        /// <summary>
        /// Set the half-empty (and, at zero, empty) FIFO status flag for the given channel and raise
        /// the IRQ when the level first crosses below half-full.
        /// </summary>
        /// <param name="channelA">True for FIFO A, false for FIFO B.</param>
        private void UpdateFifoStatus(bool channelA)
        {
            int count = channelA ? _fifoACount : _fifoBCount;
            if (count >= FifoHalf) return; // still above half-full — no IRQ yet

            // bit0/bit2 = channel half-empty IRQ; bit1/bit3 = channel empty (underflow).
            byte halfBit = channelA ? (byte)0x01 : (byte)0x04;
            byte emptyBit = channelA ? (byte)0x02 : (byte)0x08;

            _regs[RegFifoStat] |= halfBit;
            if (count == 0) _regs[RegFifoStat] |= emptyBit;

            RaiseIrq();
        }

        /// <summary>Assert the ASC IRQ line if it is not already asserted (edge-triggered delegate).</summary>
        private void RaiseIrq()
        {
            if (!_irqAsserted)
            {
                _irqAsserted = true;
                OnInterruptChanged?.Invoke(true);
            }
        }

        /// <summary>
        /// Synthesise one wavetable sample: advance the four 24-bit phase accumulators by their
        /// per-voice increments and sum all four voices' wavetable bytes.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Matches MAME <c>asc.cpp</c> wavetable mode: all FOUR voices are mixed UNCONDITIONALLY —
        /// the wavetable-control register (0x805) is NOT a per-voice render gate (despite the
        /// "wavetables 0-3 start" name). A voice is silent only because its phase increment is 0, in
        /// which case it holds a constant table[0] DC level; a non-zero increment sweeps its table and
        /// sounds. This is why the IIci startup chord plays: the ROM loads four sine tables + four
        /// chord-frequency increments and lets all four voices ring — gating on 0x805 (which the ROM
        /// writes as 0x80, no low bits) wrongly silenced the whole chord.
        /// </para>
        /// <para>
        /// The 2 KB sample RAM (FIFO A 1 KB + FIFO B 1 KB) holds four 512-byte wavetables: voice 0 =
        /// <c>fifoA[0..0x1FF]</c>, voice 1 = <c>fifoA[0x200..0x3FF]</c>, voice 2 = <c>fifoB[0..0x1FF]</c>,
        /// voice 3 = <c>fifoB[0x200..0x3FF]</c>. The top 9 bits of each phase index the table. Samples
        /// are 8-bit offset-binary (0x80 = silence).
        /// </para>
        /// </remarks>
        /// <returns>Mono sample in <c>[-1, 1]</c> scaled by the ASC volume register.</returns>
        private float WavetableSample()
        {
            int sum = 0;
            for (int v = 0; v < 4; v++)
            {
                _phase[v] = (_phase[v] + _incr[v]) & 0xFFFFFFu;
                int idx = (int)((_phase[v] >> 15) & 0x1FFu); // 9-bit table index 0..511
                int tableOffset = (v * 0x200) + idx;
                byte sample = tableOffset < 0x400 ? _fifoA[tableOffset] : _fifoB[tableOffset - 0x400];
                sum += sample - 0x80;
            }

            // Four voices, each -128..127 → sum -512..508; /512 = full-scale, matching MAME's
            // put_int(..., 32768*4) normalisation. The 0x806 volume register is NOT applied (it drives
            // the downstream analog stage, not the digital stream) — see DrainFifoSample.
            return sum / 512f;
        }

        #endregion Private methods

        #region Nested types

        /// <summary>
        /// ASC chip variant — determines version ID and feature set.
        /// </summary>
        public enum ChipVariant : byte
        {
            /// <summary>Original discrete ASC (344S0053/0063). 4-voice wavetable + stereo FIFO.</summary>
            ASC = 0,

            /// <summary>Enhanced ASC (343S1036). Removes wavetable mode.</summary>
            EASC = 1,

            /// <summary>Subset in V8 ASIC (LC/LCII).</summary>
            V8 = 2,

            /// <summary>Subset in Eagle ASIC (Classic II).</summary>
            Eagle = 3,

            /// <summary>Subset in Spice ASIC (Color Classic).</summary>
            Spice = 4,

            /// <summary>Subset in Sonora ASIC (LCIII).</summary>
            Sonora = 5,

            /// <summary>Subset in VASP ASIC (IIvx/IIvi).</summary>
            VASP = 6,

            /// <summary>Subset in Ardbeg ASIC (LC520).</summary>
            Ardbeg = 7
        }

        /// <summary>
        /// FIFO IRQ status bits (register 0x804).
        /// </summary>
        [Flags]
        public enum FifoStatusBits : byte
        {
            /// <summary>No FIFO events.</summary>
            None = 0,

            /// <summary>Bit 0: FIFO A half-empty.</summary>
            ChannelAHalf = 1 << 0,

            /// <summary>Bit 1: FIFO A empty/full.</summary>
            ChannelAFull = 1 << 1,

            /// <summary>Bit 2: FIFO B half-empty.</summary>
            ChannelBHalf = 1 << 2,

            /// <summary>Bit 3: FIFO B empty/full.</summary>
            ChannelBFull = 1 << 3
        }

        #endregion Nested types
    }
}
