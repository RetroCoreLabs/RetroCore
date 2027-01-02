//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.GeneralInstruments.YM2149
{
    /// <summary>
    /// Told when a program writes register 14, the latch of I/O port A.
    /// </summary>
    /// <param name="value">
    /// The byte written.
    /// </param>
    public delegate void YM2149PortAWritten(byte value);

    /// <summary>
    /// Told when a program writes register 15, the latch of I/O port B.
    /// </summary>
    /// <param name="value">
    /// The byte written.
    /// </param>
    public delegate void YM2149PortBWritten(byte value);

    /// <summary>
    /// Told when a program writes register 7. Bits 6 and 7 of it turn the two ports round.
    /// </summary>
    /// <param name="value">
    /// The byte written.
    /// </param>
    public delegate void YM2149MixerWritten(byte value);

    /// <summary>
    /// The Yamaha YM2149 sound generator with its two 8-bit ports, on the bus the way the Atari ST has it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written from these documents, named in the comments by the words in front:
    /// </para>
    ///  - Yamaha: "YM2149 Software-Controlled Sound Generator (SSG)", catalog LSI-2121492, September 1992.
    ///  - GI: General Instrument, "AY-3-8910/8912 Programmable Sound Generator Data Manual", February 1979. Yamaha's
    ///    page 1 calls the YM2149 pin compatible with that chip, and GI's text is longer.
    ///  - Atari: "Engineering Hardware Specification" of the ST, 7 January 1986.
    ///  - Drawing: Atari's circuit drawing of the Mega ST 4, C100166 revision 9, 1987.
    /// <para>
    /// This file holds the registers and the ports. The sound is in YM2149.Sound.cs, and what the scheduler needs
    /// is in YM2149.Sleep.cs.
    /// </para>
    /// <para><b>Where the documents are silent</b></para>
    ///  - Whether the unused bits of a register read back is not said. All eight bits are kept and read back.
    ///  - The Atari specification gives $FF8800 for reading and says nothing about reading $FF8802. Both give the
    ///    selected register here.
    /// </remarks>
    [Chip(2_000_000,
        Name = "YM2149",
        Manufacturer = "Yamaha",
        Description = "Programmable Sound Generator (PSG) — 3 tone + noise + envelope + 2 I/O ports",
        PartNumber = "YM2149",
        Year = 1983,
        Channels = 3,
        HasNoiseGenerator = true,
        HasEnvelopeGenerator = true)]
    [ChipIndirectRegisterMap(typeof(AY38910Register))]
    public sealed partial class YM2149 : ChipBase, IMemoryDevice, ISoundChip, IIndirectRegisterFile
    {
        // The register numbers (Yamaha page 5, Table 3).
        private const int RegisterCount = 16;
        private const int NoisePeriod = 6;
        private const int Mixer = 7;
        private const int LevelA = 8;
        private const int EnvelopeFine = 11;
        private const int EnvelopeRough = 12;
        private const int EnvelopeShape = 13;
        private const int PortALatch = 14;
        private const int PortBLatch = 15;

        // Register 7: "Input is selected when 0 is written" (Yamaha page 6).
        private const byte PortAIsOutput = 0x40;
        private const byte PortBIsOutput = 0x80;

        // Nothing drives the data bus, or a port pin that is an input. The port pins have pull-up resistors
        // (Yamaha page 4, item 8).
        private const byte NothingDriven = 0xFF;

        // The address latch when the last address was not one of this chip.
        private const int NotSelected = -1;

        private readonly byte[] _registers = new byte[RegisterCount];
        private readonly uint _startAddress;
        private readonly uint _length;
        private int _selected;
        private ushort _memoryType;

        /// <summary>
        /// Raised after each write to register 14, also while port A is an input.
        /// </summary>
        public event YM2149PortAWritten? OnPortAWrite;

        /// <summary>
        /// Raised after each write to register 15, also while port B is an input.
        /// </summary>
        public event YM2149PortBWritten? OnPortBWrite;

        /// <summary>
        /// Raised after each write to register 7.
        /// </summary>
        public event YM2149MixerWritten? OnMixerWrite;

        /// <summary>
        /// Puts the chip on a range of addresses.
        /// </summary>
        /// <param name="start_address">
        /// The first address.
        /// </param>
        /// <param name="length">
        /// The number of addresses. The select and data ports repeat every four of them.
        /// </param>
        /// <param name="name">
        /// The name shown in logs and chip lists.
        /// </param>
        public YM2149(uint start_address, uint length, string name = "YM2149")
        {
            _startAddress = start_address;
            _length = length;
            Name = name;
            _board = new YM2149AtariOutput(_sampleRate);
            SoundState.OutputFilter = _board;
            Reset();
        }

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _length - 1;

        /// <inheritdoc/>
        public uint Size => _length;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// The byte last written to register 14. It is on the port A pins while register 7 bit 6 is 1.
        /// </summary>
        public byte PortA => _registers[PortALatch];

        /// <summary>
        /// The byte last written to register 15. It is on the port B pins while register 7 bit 7 is 1.
        /// </summary>
        public byte PortB => _registers[PortBLatch];

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address - _startAddress < _length;

        /// <summary>
        /// The RESET pin: "the contents of all registers in the array are reset to 0" (Yamaha page 3, item 3).
        /// </summary>
        /// <remarks>
        /// That makes both ports inputs, so registers 14 and 15 then read as $FF from their pull-up resistors.
        /// Neither manual says what the address latch holds afterwards; register 0 is selected here.
        /// </remarks>
        public override void Reset()
        {
            _wake?.Invoke();
            for (int i = 0; i < RegisterCount; i++) _registers[i] = 0;
            _selected = 0;
            ResetSound();
        }

        /// <summary>
        /// Reads the selected register. "The CPU can read the contents of the internal registers with no effect on
        /// sound" (Yamaha page 4), so nothing changes.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The register, or $FF where the chip does not drive the bus.
        /// </returns>
        public byte ReadByte(uint address)
        {
            // DA7-DA0 are on D15-D8 (Drawing, sheet 2), the half of the bus with the even addresses.
            if (!IsMappedAddress(address) || (address & 1) != 0) return NothingDriven;

            // "When the value set in the upper addresses is different from the program value, the bidirectional bus
            // ... is driven to high impedance" (Yamaha page 5).
            return _selected == NotSelected ? NothingDriven : GetRegister(_selected);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <summary>
        /// Writes one byte: to the address latch where A1 is 0, to the selected register where A1 is 1.
        /// </summary>
        /// <remarks>
        /// $FF8800 is "PSG Register Select" and $FF8802 "PSG Write Data" (Atari, the register list). The 68000 puts the
        /// byte of a byte write on both halves of its data bus, so an odd address reaches the chip as well; A0 is
        /// therefore not looked at.
        /// </remarks>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            if (!IsMappedAddress(address)) return;

            if ((address & 2) == 0)
            {
                // The upper four bits choose the chip, and this one answers to 0000 (Yamaha page 5, the table of
                // the register array).
                _selected = (value & 0xF0) == 0 ? value : NotSelected;
                return;
            }

            if (_selected != NotSelected) WriteRegister(_selected, value);
        }

        /// <summary>
        /// Reads a word in one bus cycle: the chip gives the high byte, and nothing drives the low one.
        /// </summary>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the high byte.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        public ushort Read16(uint address, bool bigEndian)
        {
            byte first = ReadByte(address);
            byte second = ReadByte(address + 1);
            return bigEndian ? (ushort)((first << 8) | second) : (ushort)((second << 8) | first);
        }

        /// <summary>
        /// Writes a word in one bus cycle.
        /// </summary>
        /// <remarks>
        /// The chip is wired to D15-D8 only (Drawing, sheet 2) and sees the high byte. Taken as two byte writes, the
        /// low byte would go into the address latch as well.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the high byte.
        /// </param>
        public void Write16(uint address, ushort value, bool bigEndian)
        {
            byte first = bigEndian ? (byte)(value >> 8) : (byte)value;
            byte second = bigEndian ? (byte)value : (byte)(value >> 8);
            WriteByte(address, first);

            // A word at an odd address is no single cycle of a 68000; its two bytes stay two writes.
            if ((address & 1) != 0) WriteByte(address + 1, second);
        }

        /// <summary>
        /// Writes a long as the two word cycles a 68000 makes of it, the lower address first: one long can select a
        /// register and write it.
        /// </summary>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="value">
        /// The long.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the most significant byte.
        /// </param>
        public void Write32(uint address, uint value, bool bigEndian)
        {
            ushort high = (ushort)(value >> 16);
            ushort low = (ushort)value;
            Write16(address, bigEndian ? high : low, bigEndian);
            Write16(address + 2, bigEndian ? low : high, bigEndian);
        }

        /// <summary>
        /// A register as a program reads it.
        /// </summary>
        /// <remarks>
        /// "When in the input mode, the contents of registers R16 and/or R17 will follow the signals applied to the I/O
        /// ports" (GI page 28; R16 and R17 are octal for 14 and 15). Nothing is applied to them here, so the pull-up
        /// resistors give $FF.
        /// </remarks>
        /// <param name="index">
        /// The register number, 0 to 15.
        /// </param>
        /// <returns>
        /// The register; 0 for a number the chip does not have.
        /// </returns>
        public byte GetRegister(int index)
        {
            if ((uint)index >= RegisterCount) return 0;
            if (index == PortALatch && (_registers[Mixer] & PortAIsOutput) == 0) return NothingDriven;
            if (index == PortBLatch && (_registers[Mixer] & PortBIsOutput) == 0) return NothingDriven;
            return _registers[index];
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => channel == 0 ? GetRegister(registerIndex) : (byte)0;

        private void WriteRegister(int index, byte value)
        {
            // The sound up to now was made with the old value. The two port latches have no part in the sound.
            if (index < PortALatch) _wake?.Invoke();
            _registers[index] = value;

            switch (index)
            {
                case Mixer:
                    OnMixerWrite?.Invoke(value);
                    break;
                case EnvelopeShape:
                    StartEnvelope();
                    break;
                case PortALatch:
                    OnPortAWrite?.Invoke(value);
                    break;
                case PortBLatch:
                    OnPortBWrite?.Invoke(value);
                    break;
            }
        }
    }
}
