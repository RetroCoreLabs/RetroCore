//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References, all by Tormod Volden, who made the board:
//   [forum]  "The MOOH memory & SPI board", World of Dragon forum, 14 September 2017 (topic 5629)
//   [fuzix]  FUZIX, Kernel/platform/platform-dragon-mooh: README, crt0.s, mem-mooh.s, dragon.s, config.h;
//            Kernel/platform/platform-dragon-nx32/mem-nx32-mooh.s
//   [sdboot] SDBOOT boot loader, gitlab.com/tormod/sdboot, branch mooh: standalone.s
//   [level2] NitrOS-9 Level 2 for the MOOH, gitlab.com/tormod/level2mooh: modules/rel.asm, modules/kernel/krn.asm
//   [multi]  Multi-ROM menu, gitlab.com/mooh-board/multi-rom: runmenu.asm
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// The registers of the MOOH memory mapping, as offsets from $FF90.
    /// </summary>
    public enum MoohDatRegister
    {
        /// <summary>
        /// $FF90: mapping on or off, constant page on or off.
        /// </summary>
        [Description("Mapping on or off, constant page on or off. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(MoohInit0Bits))]
        Init0 = 0x00,

        /// <summary>
        /// $FF91: which of the two sets of task registers is used.
        /// </summary>
        [Description("Which set of task registers is used. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(MoohInit1Bits))]
        Init1 = 0x01,

        /// <summary>
        /// $FFA0: the block at $0000-$1FFF in task 0.
        /// </summary>
        [Description("Block at $0000-$1FFF in task 0")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment0 = 0x10,

        /// <summary>
        /// $FFA1: the block at $2000-$3FFF in task 0.
        /// </summary>
        [Description("Block at $2000-$3FFF in task 0")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment1 = 0x11,

        /// <summary>
        /// $FFA2: the block at $4000-$5FFF in task 0.
        /// </summary>
        [Description("Block at $4000-$5FFF in task 0")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment2 = 0x12,

        /// <summary>
        /// $FFA3: the block at $6000-$7FFF in task 0.
        /// </summary>
        [Description("Block at $6000-$7FFF in task 0")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment3 = 0x13,

        /// <summary>
        /// $FFA4: the block at $8000-$9FFF in task 0.
        /// </summary>
        [Description("Block at $8000-$9FFF in task 0")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment4 = 0x14,

        /// <summary>
        /// $FFA5: the block at $A000-$BFFF in task 0.
        /// </summary>
        [Description("Block at $A000-$BFFF in task 0")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment5 = 0x15,

        /// <summary>
        /// $FFA6: the block at $C000-$DFFF in task 0.
        /// </summary>
        [Description("Block at $C000-$DFFF in task 0")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment6 = 0x16,

        /// <summary>
        /// $FFA7: the block at $E000-$FEFF in task 0.
        /// </summary>
        [Description("Block at $E000-$FEFF in task 0")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment7 = 0x17,

        /// <summary>
        /// $FFA8: the block at $0000-$1FFF in task 1.
        /// </summary>
        [Description("Block at $0000-$1FFF in task 1")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment0 = 0x18,

        /// <summary>
        /// $FFA9: the block at $2000-$3FFF in task 1.
        /// </summary>
        [Description("Block at $2000-$3FFF in task 1")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment1 = 0x19,

        /// <summary>
        /// $FFAA: the block at $4000-$5FFF in task 1.
        /// </summary>
        [Description("Block at $4000-$5FFF in task 1")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment2 = 0x1A,

        /// <summary>
        /// $FFAB: the block at $6000-$7FFF in task 1.
        /// </summary>
        [Description("Block at $6000-$7FFF in task 1")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment3 = 0x1B,

        /// <summary>
        /// $FFAC: the block at $8000-$9FFF in task 1.
        /// </summary>
        [Description("Block at $8000-$9FFF in task 1")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment4 = 0x1C,

        /// <summary>
        /// $FFAD: the block at $A000-$BFFF in task 1.
        /// </summary>
        [Description("Block at $A000-$BFFF in task 1")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment5 = 0x1D,

        /// <summary>
        /// $FFAE: the block at $C000-$DFFF in task 1.
        /// </summary>
        [Description("Block at $C000-$DFFF in task 1")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment6 = 0x1E,

        /// <summary>
        /// $FFAF: the block at $E000-$FEFF in task 1.
        /// </summary>
        [Description("Block at $E000-$FEFF in task 1")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment7 = 0x1F,
    }

    /// <summary>
    /// $FF90 of the MOOH.
    /// </summary>
    [Flags]
    public enum MoohInit0Bits : byte
    {
        /// <summary>
        /// The constant page is on: one page of RAM stays at $FE00-$FEFF and its top 16 bytes show at $FFF0-$FFFF.
        /// </summary>
        [Description("1 = constant page of RAM at $FE00-$FEFF, its top 16 bytes also at $FFF0-$FFFF")]
        Crm = 1 << 3,

        /// <summary>
        /// The memory mapping is on.
        /// </summary>
        [Description("1 = memory mapping on")]
        DatEnable = 1 << 6,
    }

    /// <summary>
    /// The memory of the MOOH cartridge: 512 KB in 64 blocks of 8 KB, and the address translator in front of it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The translator works as the one in the Tandy CoCo 3 ([forum]). The address space is eight segments of 8 KB.
    /// Each has a register with the number of the block that shows there, and there are two sets of eight registers,
    /// task 0 at $FFA0-$FFA7 and task 1 at $FFA8-$FFAF. $FF90 bit 6 turns the mapping on, $FF90 bit 3 turns the
    /// constant page on and $FF91 bit 0 chooses the task.
    /// </para>
    /// <para>
    /// Block 63 is special: it can only be mapped at $E000 ([fuzix] README). In any other segment it means that the
    /// cartridge stays away and the memory of the computer shows: the BASIC ROMs ([multi], [sdboot]), the cartridge
    /// ROM ([fuzix] dragon.s, _cart_hash) or the video memory ([level2]).
    /// </para>
    /// <para>
    /// $FF00-$FFFF is always I/O ([fuzix] README). With the constant page on, $FFF0-$FFFF shows the top 16 bytes of
    /// that page, so that a program can set its own interrupt vectors ([forum]).
    /// </para>
    /// <para>
    /// The maker's pages do not tell these, and what is done here is a choice: what $FF90 and $FF91 give when read
    /// (not answered), the high two bits of a task register when read (0), the constant page while the mapping is off
    /// (none), a write at $FFF0-$FFFF while the constant page is on (it goes to the page), the state of the task 1
    /// registers after a reset (as task 0), and the place of the constant page in the RAM, see
    /// <see cref="ConstantPage"/>.
    /// </para>
    /// </remarks>
    [Chip(894886,
        Name = "MOOH DAT",
        Description = "MOOH cartridge memory: 512 KB in 8 KB blocks behind an address translator with two tasks",
        Manufacturer = "Tormod Volden",
        PartNumber = "MOOH",
        Year = 2017)]
    [ChipRegisterMap(typeof(MoohDatRegister))]
    public sealed class MoohDat : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// The first register address.
        /// </summary>
        public const uint WindowStart = 0xFF90;

        /// <summary>
        /// The last register address.
        /// </summary>
        public const uint WindowEnd = 0xFFAF;

        /// <summary>
        /// The number of blocks.
        /// </summary>
        public const int BlockCount = 64;

        /// <summary>
        /// The bytes in a block.
        /// </summary>
        public const int BlockSize = 0x2000;

        /// <summary>
        /// The block that only shows at $E000. In the other segments it leaves the memory of the computer visible.
        /// </summary>
        public const int LastBlock = BlockCount - 1;

        private const uint Init0Address = 0xFF90;
        private const uint Init1Address = 0xFF91;
        private const uint TaskRegisters = 0xFFA0;
        private const int TaskRegisterCount = 16;
        private const int Segments = 8;
        private const int SegmentShift = 13;
        private const int NotMapped = -1;
        private const uint ConstantPageStart = 0xFE00;
        private const uint IoPageStart = 0xFF00;
        private const uint VectorStart = 0xFFF0;

        /// <summary>
        /// Where the constant page is in the RAM: the last 256 bytes of block 63.
        /// </summary>
        /// <remarks>
        /// ASSUMPTION. The maker's pages say that the page is fixed and that the translator works as the one of the
        /// CoCo 3, where it is in block 63, but not at which address of the RAM it is. The CoCo 3 has it 256 bytes
        /// lower. A program only sees the difference when it writes the page through segment 7 and then turns the
        /// constant page on.
        /// </remarks>
        private const int ConstantPage = (LastBlock * BlockSize) + 0x1F00;

        private readonly byte[] _ram = new byte[BlockCount * BlockSize];
        private readonly byte[] _blocks = new byte[TaskRegisterCount];

        // Where each segment of the chosen task starts in the RAM, or NotMapped.
        private readonly int[] _segmentStart = new int[Segments];
        private byte _init0;
        private byte _init1;
        private bool _datOn;
        private bool _pageOn;
        private ushort _memoryType;

        /// <summary>
        /// Creates the memory, all zero, with the mapping off.
        /// </summary>
        public MoohDat()
        {
            Name = "MOOH DAT";
            Reset();
        }

        /// <summary>
        /// Gets the 512 KB, block after block.
        /// </summary>
        public byte[] Ram => _ram;

        /// <summary>
        /// Gets a value indicating whether the mapping is on ($FF90 bit 6).
        /// </summary>
        public bool DatEnabled => _datOn;

        /// <summary>
        /// Gets a value indicating whether the constant page is asked for ($FF90 bit 3).
        /// </summary>
        public bool CrmEnabled => (_init0 & (byte)MoohInit0Bits.Crm) != 0;

        /// <summary>
        /// Gets the chosen task, 0 or 1 ($FF91 bit 0).
        /// </summary>
        public int Task => _init1 & (byte)MoohInit1Bits.Task1;

        /// <inheritdoc/>
        public uint StartAddress => WindowStart;

        /// <inheritdoc/>
        public uint EndAddress => WindowEnd;

        /// <inheritdoc/>
        public uint Size => WindowEnd - WindowStart + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
            => address - TaskRegisters < TaskRegisterCount || address == Init0Address || address == Init1Address;

        /// <summary>
        /// A reset of the computer: mapping off, task 0, block 63 in every register. The RAM keeps its contents.
        /// </summary>
        /// <remarks>
        /// The boot ROM and BASIC must show after a reset, so the mapping is off. Block 63 is what the restart code of
        /// FUZIX puts in the registers to "reset MMU config" before it goes back to BASIC ([fuzix] dragon.s,
        /// _plt_reboot).
        /// </remarks>
        public override void Reset()
        {
            _init0 = 0;
            _init1 = 0;
            Array.Fill(_blocks, (byte)LastBlock);
            UpdateMap();
        }

        /// <summary>
        /// Gets a task register.
        /// </summary>
        /// <param name="task">
        /// The task, 0 or 1.
        /// </param>
        /// <param name="segment">
        /// The segment of 8 KB, 0 to 7.
        /// </param>
        /// <returns>
        /// The number of the block, 0 to 63.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// There is no such task or segment.
        /// </exception>
        public int GetTaskRegister(int task, int segment)
        {
            if (task is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(task));
            if (segment is < 0 or >= Segments) throw new ArgumentOutOfRangeException(nameof(segment));
            return _blocks[(task * Segments) + segment];
        }

        /// <summary>
        /// Reads a register, if the board answers there.
        /// </summary>
        /// <remarks>
        /// The task registers can be read: programs save them and put them back ([fuzix] mem-mooh.s, copybank;
        /// [sdboot] _dputs).
        /// </remarks>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="value">
        /// The register, or $FF when the board does not answer.
        /// </param>
        /// <returns>
        /// True when the board answers.
        /// </returns>
        public bool TryReadRegister(uint address, out byte value)
        {
            uint register = address - TaskRegisters;
            if (register < TaskRegisterCount)
            {
                value = _blocks[register];
                return true;
            }

            value = 0xFF;
            return false;
        }

        /// <summary>
        /// Writes a register, if there is one.
        /// </summary>
        /// <remarks>
        /// A task register has six bits, enough for the 64 blocks. A higher number comes round again: the memory test
        /// of the NitrOS-9 kernel counts on it ([level2] krn.asm, "did it ghost to block 0").
        /// </remarks>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <returns>
        /// True when there is a register.
        /// </returns>
        public bool TryWriteRegister(uint address, byte value)
        {
            uint register = address - TaskRegisters;
            if (register < TaskRegisterCount) _blocks[register] = (byte)(value & (byte)MoohBlockBits.Block);
            else if (address == Init0Address) _init0 = value;
            else if (address == Init1Address) _init1 = value;
            else return false;

            UpdateMap();
            return true;
        }

        /// <summary>
        /// Finds the byte of the RAM that shows at an address.
        /// </summary>
        /// <param name="address">
        /// The address of the processor.
        /// </param>
        /// <returns>
        /// The place in <see cref="Ram"/>, or -1 when the cartridge RAM does not show there.
        /// </returns>
        public int Translate(uint address)
        {
            if (!_datOn || address > 0xFFFF) return NotMapped;

            if (address >= ConstantPageStart)
            {
                if (address < IoPageStart)
                {
                    if (_pageOn) return ConstantPage + (int)(address & 0xFF);
                }
                else
                {
                    return _pageOn && address >= VectorStart ? ConstantPage + (int)(address & 0xFF) : NotMapped;
                }
            }

            int start = _segmentStart[address >> SegmentShift];
            return start < 0 ? NotMapped : start + (int)(address & (BlockSize - 1));
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            TryReadRegister(address, out byte value);
            return value;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// $FF90 and $FF91 show what was written to them, which a program cannot read.
        /// </remarks>
        public override byte PeekByte(uint address)
        {
            if (address == Init0Address) return _init0;
            return address == Init1Address ? _init1 : ReadByte(address);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => TryWriteRegister(address, value);

        private void UpdateMap()
        {
            _datOn = (_init0 & (byte)MoohInit0Bits.DatEnable) != 0;
            _pageOn = _datOn && CrmEnabled;
            int first = Task * Segments;
            for (int segment = 0; segment < Segments; segment++)
            {
                int block = _blocks[first + segment];
                _segmentStart[segment] = block == LastBlock && segment != Segments - 1 ? NotMapped : block * BlockSize;
            }
        }
    }
}
