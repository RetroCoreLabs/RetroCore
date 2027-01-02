//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Commodore.Bus
{
    /// <summary>
    /// Tells that the processor used a custom chip register.
    /// </summary>
    /// <param name="offset">
    /// Register offset from <c>$DFF000</c>.
    /// </param>
    /// <param name="value">
    /// The word written or read.
    /// </param>
    /// <param name="isWrite">
    /// True for a write.
    /// </param>
    public delegate void AmigaRegisterAccessed(int offset, ushort value, bool isWrite);

    /// <summary>
    /// Gives the word the processor fetched last, when it came over the chips' data lines.
    /// </summary>
    /// <param name="word">
    /// The word.
    /// </param>
    /// <returns>
    /// False when the program runs somewhere else, for example in the ROM.
    /// </returns>
    public delegate bool ProcessorWordSource(out ushort word);

    /// <summary>
    /// The window through which the processor sees the custom chip registers, and the path on which
    /// Agnus hands words to the other chips.
    /// </summary>
    /// <remarks>
    /// The chips decode only address lines 1 to 8, so the 256 registers repeat every <c>$200</c>
    /// bytes through every area where the board selects them.
    /// </remarks>
    // Board logic, not a chip with a part number: no maker, part number or year is stated.
    // The registers at $DFF000: Amiga Hardware Reference Manual, third edition, appendix D (the memory map, pages 313 and
    // 314, "Chip registers") and "CUSTOM equ $DFF000" in its example include file.
    // 256 registers of one word: the chips have the eight register address lines RGA8 to RGA1 (the same manual, appendix J,
    // pin lists, pages 379 and 380). That the registers repeat every $200 bytes follows from those eight lines; the manual
    // does not say it.
    [Chip(0,
        Name = "Custom chip registers $DFF000",
        Description = "The window through which the processor reaches the registers of the Amiga custom chips; the 256 registers repeat every $200 bytes.")]
    public sealed class AmigaRegisterBus : IWordBusDevice
    {
        private const uint RegisterMask = 0x1FE;
        private const ushort NothingDriven = 0xFFFF;

        private readonly IAmigaRegisterTarget[] _chips;
        private readonly uint[] _starts;
        private readonly uint[] _ends;

        /// <summary>
        /// Raised after each register access by the processor. Null costs nothing.
        /// </summary>
        public event AmigaRegisterAccessed? OnProcessorAccess;

        /// <summary>
        /// Creates the window.
        /// </summary>
        /// <param name="chips">
        /// The chips that listen, in the order they are asked for a read.
        /// </param>
        /// <param name="ranges">
        /// The address ranges where the board selects the registers, first and last address each.
        /// </param>
        public AmigaRegisterBus(IAmigaRegisterTarget[] chips, params (uint Start, uint End)[] ranges)
        {
            _chips = chips ?? throw new ArgumentNullException(nameof(chips));
            if (ranges == null || ranges.Length == 0) throw new ArgumentException("At least one address range is needed.", nameof(ranges));
            _starts = new uint[ranges.Length];
            _ends = new uint[ranges.Length];
            for (int i = 0; i < ranges.Length; i++)
            {
                _starts[i] = ranges[i].Start;
                _ends[i] = ranges[i].End;
            }
        }

        /// <summary>
        /// The data lines of the chip memory; Agnus has them.
        /// </summary>
        public AmigaDataLines DataLines { get; set; } = new AmigaDataLines();

        /// <summary>
        /// Where the processor's last fetched word comes from; null when there is no processor.
        /// </summary>
        public ProcessorWordSource? ProcessorWord { get; set; }

        /// <inheritdoc/>
        public string Name => "Custom chip registers";

        /// <inheritdoc/>
        public string ChipType => nameof(AmigaRegisterBus);

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartAddress => _starts[0];

        /// <inheritdoc/>
        public uint EndAddress => _ends[0];

        /// <inheritdoc/>
        public uint Size => _ends[0] - _starts[0] + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
        {
            for (int i = 0; i < _starts.Length; i++)
            {
                if (address >= _starts[i] && address <= _ends[i]) return true;
            }
            return false;
        }

        /// <summary>
        /// Does nothing: the window holds no state, and the chips are reset by the machine.
        /// </summary>
        public void Reset()
        {
        }

        /// <inheritdoc/>
        public ushort Read16(uint address, bool bigEndian) => ReadByProcessor(address, isByte: false);

        /// <inheritdoc/>
        public void Write16(uint address, ushort value, bool bigEndian) => WriteByProcessor(address, value);

        /// <summary>
        /// Reads one half of a register. The chips see a normal word read, once.
        /// </summary>
        /// <param name="address">
        /// The address; even gives the high half.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte ReadByte(uint address) => Half(ReadByProcessor(address, isByte: true), address);

        /// <summary>
        /// Writes a byte. The 68000 puts a byte on both halves of its data bus and the chips have no
        /// byte select, so the register gets the byte in both halves (not in the Commodore manuals).
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteByte(uint address, byte value) => WriteByProcessor(address, (ushort)((value << 8) | value));

        /// <inheritdoc/>
        public byte PeekByte(uint address) => Half(TryRead(address, peek: true, out ushort value) ? value : NothingDriven, address);

        /// <summary>
        /// Puts a word on the register bus for a chip: a fetch by Agnus is a write to a data register
        /// of Denise or Paula, and a copper MOVE is a write to any register.
        /// </summary>
        /// <param name="offset">
        /// Register offset from <c>$DFF000</c>.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        public void WriteFromChip(int offset, ushort value)
        {
            for (int i = 0; i < _chips.Length; i++) _chips[i].WriteRegister(offset, value);
        }

        private static byte Half(ushort word, uint address) => (byte)((address & 1) == 0 ? word >> 8 : word);

        private ushort ReadByProcessor(uint address, bool isByte)
        {
            int offset = (int)(address & RegisterMask);
            if (TryRead(address, peek: false, out ushort value)) DataLines.Word = value;
            else value = ReadWriteOnly(offset, isByte);
            OnProcessorAccess?.Invoke(offset, value, false);
            return value;
        }

        private void WriteByProcessor(uint address, ushort value)
        {
            int offset = (int)(address & RegisterMask);
            DataLines.Word = value;
            WriteFromChip(offset, value);
            OnProcessorAccess?.Invoke(offset, value, true);
        }

        private bool TryRead(uint address, bool peek, out ushort value)
        {
            int offset = (int)(address & RegisterMask);
            for (int i = 0; i < _chips.Length; i++)
            {
                if (_chips[i].ReadRegister(offset, peek, out value)) return true;
            }
            value = NothingDriven;
            return false;
        }

        // No chip answers for a write-only register, and all take the access as a write of the word that is
        // still on the data lines. The processor gets that word when a chip used the memory just before;
        // else the lines float high. (Not in the Commodore manuals.) What the processor itself moves to
        // and from chip memory is seen only as far as it is the instruction it fetched last.
        private ushort ReadWriteOnly(int offset, bool isByte)
        {
            bool chip = DataLines.ChipHadSlotBefore;
            if (!chip && ProcessorWord != null && ProcessorWord(out ushort fetched)) DataLines.Word = fetched;
            ushort word = DataLines.Word;
            // For a byte the 68000 has the low half on both halves.
            WriteFromChip(offset, isByte ? (ushort)(((word & 0xFF) << 8) | (word & 0xFF)) : word);
            return chip ? word : NothingDriven;
        }
    }
}
