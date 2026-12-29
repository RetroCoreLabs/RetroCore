//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// The DBRI with its CS4215 codec as an SBus device: on the LX it is on the board, in slot 2.
    /// </summary>
    /// <remarks>
    /// <para><b>Slot</b></para>
    /// The ID code is at slot + 0x1000 and the registers at slot + 0x10000 (dbri-prom-pa and
    /// dbri-regs-pa in the slot 2 FCode). The DBRI is an SBus master and interrupts at SBus level 5
    /// (the slot's FCode says "sbus level 5", which the kernel prints at attach).
    /// <para><b>Codec</b></para>
    /// The CS4215 ("mmcodec" in the PROM probe) sits on the DBRI's concentration highway, its time
    /// slot 1 at the first bit time of the frame, and its D/C, RESET and PDN pins hang on the
    /// DBRI's PIO pins. ASSUMPTION, no LX schematic available here: the pins are taken as the audio
    /// drivers use them, PIO3 = D/C (1 data mode, 0 control mode), PIO1 = RESET (0 resets), PIO2 =
    /// PDN of the on-board codec (1 powers it down); PIO0 powers down a speakerbox codec, and the
    /// LX has none.
    /// </remarks>
    public sealed class Sun4mDbriCard : ISbusCard
    {
        private readonly SunDbri _dbri;
        private readonly Cs4215Codec _codec;
        private readonly SoundMixer _mixer = new SoundMixer(sampleRate: 44100, bufferSize: 512);
        private readonly IAudioInputPort[] _inputs;
        private readonly string _name;
        // Where in the slot the register window is.
        private readonly uint _registersOffset;
        private Sun4mSbusSlot? _slot;

        /// <summary>
        /// The ID code's offset in the slot.
        /// </summary>
        public const uint IdCodeOffset = 0x0000_1000u;

        /// <summary>
        /// The register window's offset in the slot.
        /// </summary>
        public const uint RegistersOffset = 0x0001_0000u;

        /// <summary>
        /// The SBus level the DBRI interrupts at.
        /// </summary>
        public const int SbusLevel = 5;

        /// <summary>
        /// Builds the DBRI and its codec for a slot.
        /// </summary>
        /// <param name="slotBase">
        /// The first address of the slot the card goes in; the DBRI decodes its addresses from it.
        /// </param>
        /// <param name="name">
        /// The card's name, which is also the chip's place in the chip list.
        /// </param>
        public Sun4mDbriCard(uint slotBase, string name)
            : this(slotBase, RegistersOffset, IdCodeOffset, name)
        {
        }

        /// <summary>
        /// Builds the DBRI and its codec where a board other than the LX decodes it in a slot.
        /// </summary>
        /// <param name="slotBase">
        /// The first address of the slot the DBRI is in.
        /// </param>
        /// <param name="registersOffset">
        /// Where in the slot REG0 is. The SS10 has its DBRI in slot 15 next to the DMA2 part, its
        /// "SUNW,DBRIe" node reg 0xF.08010000.
        /// </param>
        /// <param name="idCodeOffset">
        /// Where in the slot the first ID code byte is.
        /// </param>
        /// <param name="name">
        /// The card's name, which is also the chip's place in the chip list.
        /// </param>
        public Sun4mDbriCard(uint slotBase, uint registersOffset, uint idCodeOffset, string name)
        {
            _registersOffset = registersOffset;
            _dbri = new SunDbri(slotBase + registersOffset, slotBase + idCodeOffset, "DBRI (on board)");
            _codec = new Cs4215Codec("CS4215 (on board)");
            _dbri.ChiDevice = _codec;
            _mixer.AddChip(_codec);
            _inputs = new IAudioInputPort[] { _codec.MicrophoneInput, _codec.LineInput };
            _dbri.OnPioWrite += OnPioWrite;
            _dbri.OnInterrupt += OnInterrupt;
            _name = name;
        }

        /// <inheritdoc/>
        public string Name => _name;

        /// <summary>
        /// The DBRI.
        /// </summary>
        public SunDbri Dbri => _dbri;

        /// <summary>
        /// The codec on the DBRI's concentration highway.
        /// </summary>
        public Cs4215Codec Codec => _codec;

        /// <summary>
        /// The mixer the codec plays into.
        /// </summary>
        public ISoundMixer Mixer => _mixer;

        /// <summary>
        /// The codec's microphone and line input.
        /// </summary>
        public IReadOnlyList<IAudioInputPort> AudioInputs => _inputs;

        /// <inheritdoc/>
        public void Install(Sun4mSbusSlot slot, SpaceMemoryBuilder space0)
        {
            if (_dbri.StartAddress != slot.Base + _registersOffset)
            {
                throw new System.InvalidOperationException(
                    $"{_name} was built for the slot at 0x{_dbri.StartAddress - _registersOffset:X8} and plugged into slot {slot.Number} at 0x{slot.Base:X8}.");
            }
            _slot = slot;
            _dbri.DvmaReadWord = slot.DvmaReadWord;
            _dbri.DvmaWriteWord = slot.DvmaWriteWord;
            space0
                .Chip(_dbri, _name)
                .Device(_dbri.IdCode, $"{_name} ID code");
        }

        /// <inheritdoc/>
        public void Schedule(MachineBase machine)
        {
            // The DBRI wakes once for each CHI frame: 8 kHz in CHI master mode, the codec's sample rate
            // in slave mode. The codec's own tick keeps the host's sound going without frames.
            machine.RegisterDeviceByFrequency(_dbri, SunDbri.SchedulerClockHz, $"{_name} concentration highway");
            machine.RegisterDeviceByFrequency(_codec, Cs4215Codec.SoundTickHz, $"{_name} codec, sound for the host");
        }

        /// <inheritdoc/>
        public void Reset()
        {
            _dbri.Reset();
            _codec.Reset();
            ApplyCodecPins();
        }

        private void OnInterrupt(bool asserted)
        {
            if (_slot == null)
            {
                throw new System.InvalidOperationException($"{_name}: the DBRI interrupts before the card is installed in a slot.");
            }
            _slot.SetLevel(SbusLevel, asserted);
        }

        // The DBRI's PIO pins drive the codec's D/C, RESET and PDN (see the remarks).
        private void OnPioWrite(uint value) => ApplyCodecPins();

        private void ApplyCodecPins()
        {
            uint pins = _dbri.PioPins;
            _codec.SetPins(dataMode: (pins & 0x8u) != 0, resetLow: (pins & 0x2u) == 0, powerDown: (pins & 0x4u) != 0);
        }
    }
}
