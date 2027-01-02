//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.Sound.SID
{
    /// <summary>
    /// The MOS 6581 / 8580 SID (Sound Interface Device): three voices with
    /// independent oscillators + ADSR envelopes, ring modulation, hard sync, and
    /// a programmable multimode analog filter. The primary sound chip of the
    /// Commodore 64 and 128.
    /// </summary>
    /// <remarks>
    /// The chip is attached to the system bus by the owning machine (typically at
    /// <c>$D400</c>); register selection uses the low 5 bits of the offset from
    /// <see cref="StartAddress"/> (the SID decodes 5 address lines, so its 25
    /// registers mirror every 32 bytes through the <c>$D400-$D7FF</c> page).
    ///
    /// Audio is delivered push-style: <see cref="Tick"/> advances the engine one
    /// SID clock and pushes a mono sample into the registered
    /// <see cref="ISoundMixer"/> whenever the resampler crosses a sample boundary.
    /// A pull-style <see cref="Render"/> path is also provided for hosts that pull
    /// frames on demand. The waveform / ADSR / filter model is the Cadaver/jsSID
    /// port in <see cref="SidEngine"/>.
    /// </remarks>
    [Chip(985248,
        Name = "MOS 6581 SID",
        Description = "Sound Interface Device (SID) — 3 voices, ADSR, ring mod, sync, multimode filter",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6581",
        Year = 1982,
        Channels = 3,
        HasNoiseGenerator = true,
        HasEnvelopeGenerator = true)]
    [ChipRegisterMap(typeof(SidRegister))]
    public sealed class MOS6581 : ChipBase, IMemoryDevice, ISoundChip, IWakeableDevice
    {
        // Brings the chip up to now. Called before a register is read or written, because the
        // scheduler calls the chip once for each sample and not for each clock.
        private DeviceWake? _wake;

        private SidEngine _engine = new SidEngine();
        private ISoundMixer? _mixer;

        private uint _startAddress;
        private uint _endAddress;
        private ushort _memoryType;

        // ── Paddle (POT) inputs ──

        /// <summary>
        /// What POTX and POTY read with nothing connected ($FF; source on <see cref="SidEngine.PotNotConnected"/>).
        /// </summary>
        public const byte PotNotConnected = SidEngine.PotNotConnected;

        /// <summary>
        /// Construct a SID mapped at <paramref name="startAddress"/> (typically
        /// <c>$D400</c> on the C64). The chip owns a 32-byte register window.
        /// </summary>
        /// <param name="startAddress">
        /// Base address of the register block.
        /// </param>
        /// <param name="name">
        /// Diagnostic name.
        /// </param>
        public MOS6581(uint startAddress = 0xD400, string name = "MOS6581")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + 0x1F;
        }

        /// <summary>
        /// Per-chip sound state (volume / pan / mute / mixer binding).
        /// </summary>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>
        /// CPU clock driving the SID — PAL 985248 Hz, NTSC 1022727 Hz. Affects the
        /// pitch/sample-rate relationship.
        /// </summary>
        public float CpuClockSpeed
        {
            get => _engine.CpuClockSpeed;
            set
            {
                _wake?.Invoke();
                _engine.CpuClockSpeed = value;
            }
        }

        /// <summary>
        /// The value register <c>$19</c> (POTX) reads now.
        /// </summary>
        public byte PotX => _engine.PotX;

        /// <summary>
        /// The value register <c>$1A</c> (POTY) reads now.
        /// </summary>
        public byte PotY => _engine.PotY;

        #region IMemoryDevice

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        #endregion

        /// <summary>
        /// Sets what the two paddle registers read: the machine calls this with the converted
        /// value of whatever is on the chip's POTX and POTY pins (a paddle, a 1351 mouse, or
        /// <see cref="PotNotConnected"/>). The values stay until set again; a reset of the chip
        /// does not change them, because they belong to the outside lines.
        /// </summary>
        /// <remarks>
        /// The real chip takes a new reading every 512 clock cycles (6581 specification,
        /// Programmer's Reference Guide p.469: "The value is always valid and is updated every
        /// 512 (phi-2) clock cycles"). Here a new value shows at once: CHOSEN, simpler, and a
        /// program cannot tell unless it reads within those 512 cycles of a change.
        /// </remarks>
        /// <param name="potX">
        /// Value for register <c>$19</c>.
        /// </param>
        /// <param name="potY">
        /// Value for register <c>$1A</c>.
        /// </param>
        public void SetPotInputs(byte potX, byte potY)
        {
            _engine.PotX = potX;
            _engine.PotY = potY;
        }

        #region IMemoryDevice

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <summary>
        /// Configure the address window owned by this chip on the system bus.
        /// </summary>
        /// <param name="startAddress">
        /// First address (inclusive).
        /// </param>
        /// <param name="endAddress">
        /// Last address (inclusive).
        /// </param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            _wake?.Invoke();
            return _engine.ReadByte((int)((address - _startAddress) & 0x1F));
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            _engine.WriteByte((int)((address - _startAddress) & 0x1F), value);
        }

        /// <summary>
        /// Side-effect-free register read for the debugger / CLI chip browser.
        /// A write-only register shows the value stored in it; a real read
        /// (<see cref="ReadByte"/>) gives the last byte on the chip's data lines instead.
        /// </summary>
        /// <param name="address">
        /// Full bus address.
        /// </param>
        /// <returns>
        /// The stored register value.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            _wake?.Invoke();   // voice 3 can be looked at, and it moves with time
            return _engine.PeekByte((int)((address - _startAddress) & 0x1F));
        }

        #endregion

        // ── ChipBase ──

        /// <summary>
        /// Advance the SID one SID clock and push a finished sample into the mixer
        /// when the resampler produces one.
        /// </summary>
        public override void Tick()
        {
            _engine.Clock(1);
            if (_engine.SampleReady)
            {
                _mixer?.PushSample(this, _engine.LastSample);
                _engine.SampleReady = false;
            }
        }

        /// <summary>
        /// Runs the clocks of one call from the scheduler, handing over each sample on its clock.
        /// </summary>
        /// <param name="tick">
        /// The call; it stands for one clock and those skipped before it.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            for (long clocks = tick.Clocks; clocks > 0; clocks--)
            {
                Tick();
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            _engine.Reset();
        }

        #region IWakeableDevice

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The clocks before the one that hands over the next sample. The voices do move in them, but
        /// nothing outside the chip can tell until a register is read, and that wakes the chip.
        /// </summary>
        /// <returns>
        /// The clocks nobody sees.
        /// </returns>
        public long ClocksUntilWork() => _engine.ClocksUntilSample - 1;

        #endregion

        #region ISoundChip

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            if (hz <= 0)
            {
                return;
            }
            _wake?.Invoke();
            // SoundState.SampleRate is owned by the mixer; we only retune the engine.
            _engine.SampleRate = hz;
        }

        /// <inheritdoc/>
        public int Render(float[] buffer, int offset, int length)
        {
            if (!SoundState.Enabled || SoundState.Muted || length <= 0)
            {
                return 0;
            }

            int framesRendered = 0;
            for (int frame = 0; frame < length; frame++)
            {
                float sample = _engine.GenerateSample() * SoundState.Volume;

                // Equal-power-ish constant stereo pan (matches the legacy SID pan path).
                float left = sample * (1.0f - System.Math.Max(0, SoundState.Pan));
                float right = sample * (1.0f + System.Math.Min(0, SoundState.Pan));

                int index = offset + (frame * 2);
                buffer[index] = left;
                buffer[index + 1] = right;
                framesRendered++;
            }
            return framesRendered;
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _mixer = mixer;
            SoundState.RegisterWithSoundMixer(mixer);
        }

        #endregion
    }
}
