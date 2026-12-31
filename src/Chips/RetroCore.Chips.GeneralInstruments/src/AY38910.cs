//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/ay38910.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.GeneralInstruments
{
    /// <summary>Named delegate for parallel-port write notifications — invoked when software writes to Port A or Port B while the port is configured as output.</summary>
    /// <param name="port">0 = Port A, 1 = Port B.</param>
    /// <param name="value">Byte written by software.</param>
    public delegate void AY38910PortWriteHandler(byte port, byte value);

    /// <summary>Named delegate for parallel-port reads — invoked when software reads from Port A or Port B while the port is configured as input.</summary>
    /// <param name="port">0 = Port A, 1 = Port B.</param>
    /// <returns>Byte to present on the port's data lines.</returns>
    public delegate byte AY38910PortReadHandler(byte port);

    /// <summary>
    /// General Instrument AY-3-8910 / AY-3-8912 / AY-3-8913 Programmable Sound
    /// Generator. Three square-wave tone channels, one LFSR noise generator,
    /// one envelope generator with 16 shapes, 0 / 1 / 2 parallel I/O ports
    /// depending on the chip variant.
    ///
    /// <para>Used by Amstrad CPC, MSX, ZX Spectrum 128+, Oric, Tiki-100,
    /// SAM Coupé. Pin-compatible with the Yamaha YM2149 (which adds an
    /// additional envelope resolution bit — set <see cref="AY38910ChipType"/>
    /// to emulate the subset).</para>
    ///
    /// <para><b>Architecture.</b> Port-mapped I/O device (three byte-wide
    /// registers — address latch, data, sound/clock). The machine calls
    /// <see cref="Tick"/> at the chip's configured rate (typically CPU/2);
    /// each tick advances the internal counters and may produce a new
    /// sample which is pushed into the registered <see cref="ISoundMixer"/>.</para>
    /// </summary>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    //   AY-3-8910 has INDIRECT register access — three bus ports (0 = address
    //   latch, 1 = data, 2 = sound/clock control) gate access to 16 LOGICAL
    //   registers behind the latch. The flat [ChipRegisterMap] (offset =
    //   bus-port-offset from StartPort) cannot reach them, so this chip uses
    //   [ChipIndirectRegisterMap] + IIndirectRegisterFile instead: the Cli
    //   `chip.ireg` command reads any of the 16 logical registers by name via
    //   the side-effect-free peek path below. (chip.read still works on the 3
    //   physical bus ports.) The AY38910Register / AY38910EnableBits /
    //   AY38910EnvShapeBits enums supply the names + bit decode.
    [Chip(
        Name = "AY-3-8910",
        Manufacturer = "General Instrument",
        Description = "Programmable Sound Generator — 3 square-wave tones, 1 LFSR noise, 1 envelope (16 shapes), 0-2 parallel I/O ports",
        PartNumber = "AY-3-8910",
        Year = 1978,
        Frequency = 2_000_000,
        Channels = 3,
        HasNoiseGenerator = true,
        HasEnvelopeGenerator = true)]
    [ChipIndirectRegisterMap(typeof(AY38910Register))]
    public class AY38910 : ChipBase, ISoundChip, IIODevice, IIndirectRegisterFile
    {
        private readonly AY38910State _state;
        private readonly AY38910Description _desc;
        private readonly uint _startPort;
        private readonly uint _endPort;
        private ISoundMixer? _mixer;

        // Register-write bitmasks — chip silicon only latches a subset of bits per register.
        private static readonly byte[] s_regMask = new byte[AY38910Constants.NumRegisters]
        {
            0xFF,  // PeriodAFine
            0x0F,  // PeriodACoarse
            0xFF,  // PeriodBFine
            0x0F,  // PeriodBCoarse
            0xFF,  // PeriodCFine
            0x0F,  // PeriodCCoarse
            0x1F,  // PeriodNoise
            0xFF,  // Enable
            0x1F,  // AmpA (bits 0-3 = volume, bit 4 = use envelope)
            0x1F,  // AmpB
            0x1F,  // AmpC
            0xFF,  // EnvPeriodFine
            0xFF,  // EnvPeriodCoarse
            0x0F,  // EnvShapeCycle
            0xFF,  // IoPortA
            0xFF,  // IoPortB
        };

        /// <summary>Raised when software writes to a parallel I/O port configured as output. Tiki-100 hooks this to route AY Port A writes into the video scroll register.</summary>
        public AY38910PortWriteHandler? OnPortWrite { get; set; }

        /// <summary>Raised when software reads from a parallel I/O port configured as input.</summary>
        public AY38910PortReadHandler? OnPortRead { get; set; }

        /// <summary>Per-chip sound state (volume / pan / mute / mixer binding). Part of the <see cref="ISoundChip"/> contract.</summary>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <summary>Construct an AY-3-8910 / 8912 / 8913.</summary>
        /// <param name="startPort">First I/O port on the host bus. Three consecutive ports are claimed: address latch (port+0), data (port+1), sound/clock (port+2).</param>
        /// <param name="name">Friendly instance name used in logging.</param>
        /// <param name="cpuFrequencyHz">Host CPU clock in Hz. The chip ticks at half this rate.</param>
        /// <param name="audioSampleRateHz">Target audio sample rate (default 44100).</param>
        /// <param name="volume">Output magnitude 0.0..1.0 (default 0.5 — headroom for multi-chip mixing).</param>
        /// <param name="chipType">Chip variant — controls which I/O ports are bonded out.</param>
        public AY38910(uint startPort, string name, float cpuFrequencyHz,
            int audioSampleRateHz = 44100, float volume = 0.5f,
            AY38910ChipType chipType = AY38910ChipType.AY38912)
        {
            Name = name;
            _startPort = startPort;
            _endPort = startPort + 2;
            _state = new AY38910State();
            _desc = new AY38910Description
            {
                Type = chipType,
                TickHz = (int)(cpuFrequencyHz / 2),
                SoundHz = audioSampleRateHz,
                Magnitude = volume
            };
            _state.Init(_desc);
        }

        /// <summary>Advance the chip by one clock tick (machine calls this at the chip's configured <c>TickHz</c>, typically CPU/2). Pushes a mono sample into the mixer whenever the sample counter rolls over.</summary>
        public override void Tick()
        {
            if (_state.DoTick() && _mixer != null)
            {
                _mixer.PushSample(this, _state.Sample);
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _state.Reset();
        }

        /// <summary>Read a chip register by its offset relative to <see cref="StartPort"/> (0 = address latch, 1 = data, 2 = sound/clock).</summary>
        public byte Read(uint address)
        {
            byte retval = 0x00;
            if (address >= AY38910Constants.NumRegisters && address > 2) return retval;

            switch (address)
            {
                case 0x00:
                    return _state.Addr;

                case 0x01:
                    switch ((AY38910Register)_state.Addr)
                    {
                        case AY38910Register.IoPortA:
                            if ((_state.Regs.Enable & (1 << 6)) != 0) retval = RaisePortRead(0);
                            break;
                        case AY38910Register.IoPortB:
                            if ((_state.Regs.Enable & (1 << 7)) != 0) retval = RaisePortRead(1);
                            break;
                        default:
                            return _state.Regs.ReadReg(_state.Addr);
                    }
                    break;

                case 0x02:
                    return 0xFF;
            }
            return retval;
        }

        /// <summary>
        /// Gives what <see cref="Read"/> gives without asking the part on port A or B, as asking could
        /// change that part: the register behind the port shows then (as in <see cref="PeekIndirectRegister"/>).
        /// </summary>
        /// <param name="address">Offset relative to <see cref="StartPort"/>.</param>
        /// <returns>The byte.</returns>
        public byte Peek(uint address)
        {
            AY38910Register selected = (AY38910Register)_state.Addr;
            bool asks = address == 0x01 && OnPortRead != null
                && ((selected == AY38910Register.IoPortA && (_state.Regs.Enable & (1 << 6)) != 0)
                    || (selected == AY38910Register.IoPortB && (_state.Regs.Enable & (1 << 7)) != 0));
            return asks ? _state.Regs.ReadReg(_state.Addr) : Read(address);
        }

        /// <summary>
        /// Read one of the 16 logical registers side-effect free (Cli
        /// <c>chip.ireg</c> / <see cref="IIndirectRegisterFile"/>). Single
        /// channel, so <paramref name="channel"/> must be 0. Returns the stored
        /// register value even for the I/O ports, without raising the
        /// port-read callback.
        /// </summary>
        /// <param name="channel">Must be 0 (single-bank chip).</param>
        /// <param name="registerIndex">Logical register 0..15 (see <see cref="AY38910Register"/>).</param>
        /// <returns>Register value, or 0 for out-of-range indices.</returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex < 0 || registerIndex >= AY38910Constants.NumRegisters)
                return 0;
            return _state.Regs.ReadReg((byte)registerIndex);
        }

        /// <summary>Write to a chip register by its offset relative to <see cref="StartPort"/>.</summary>
        public void Write(uint address, byte value)
        {
            if (address > 2) return;

            switch (address)
            {
                case 0x00:
                    if (value < AY38910Constants.NumRegisters) _state.Addr = value;
                    break;

                case 0x01:
                    _state.Regs.WriteReg(_state.Addr, (byte)(value & s_regMask[_state.Addr]));
                    _state.UpdateValues();
                    switch ((AY38910Register)_state.Addr)
                    {
                        case AY38910Register.EnvShapeCycle:
                            _state.RestartEnvelopeShape();
                            break;
                        case AY38910Register.IoPortA:
                            if ((_state.Regs.Enable & (1 << 6)) != 0) RaisePortWrite(0, value);
                            break;
                        case AY38910Register.IoPortB:
                            if ((_state.Regs.Enable & (1 << 7)) != 0) RaisePortWrite(1, value);
                            break;
                    }
                    break;

                case 0x02:
                    break;
            }
        }

        // ── IIODevice ──────────────────────────────────────────────────────

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => Read(port - _startPort);

        /// <inheritdoc/>
        public byte PeekPort(uint port) => Peek(port - _startPort);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => Write(port - _startPort, value);

        // ── ISoundChip ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            if (hz <= 0) return;
            _desc.SoundHz = hz;
            _state.SamplePeriod = (_desc.TickHz * AY38910Constants.FixedPointScale) / hz;
            _state.SampleCounter = _state.SamplePeriod;
        }

        /// <inheritdoc/>
        public int Render(float[] buffer, int offset, int length)
        {
            if (!SoundState.Enabled || SoundState.Muted || length <= 0) return 0;

            int framesGenerated = 0;
            for (int frame = 0; frame < length; frame++)
            {
                while (!_state.DoTick()) { }
                float sample = _state.Sample * SoundState.Volume;
                int idx = offset + (frame * 2);
                buffer[idx] = sample;
                buffer[idx + 1] = sample;
                framesGenerated++;
            }
            return framesGenerated;
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _mixer = mixer;
            SoundState.RegisterWithSoundMixer(mixer);
        }

        private void RaisePortWrite(byte port, byte value) => OnPortWrite?.Invoke(port, value);

        private byte RaisePortRead(byte port) => OnPortRead?.Invoke(port) ?? 0xFF;
    }
}
