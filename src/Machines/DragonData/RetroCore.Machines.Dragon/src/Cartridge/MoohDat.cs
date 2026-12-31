//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// The DAT (dynamic address translator, the MMU) of the MOOH cartridge and its 512 KB of RAM.
    /// </summary>
    /// <remarks>
    /// Sources, in order of weight:
    ///
    /// 1. Tormod Volden, the board's designer, in the forum thread "The MOOH memory and SPI board"
    ///    (archive.worldofdragon.org, phpBB3 viewtopic f=5 t=5629, 14 September 2017): "The DAT/MMU is exactly like
    ///    the one in the GIME in that it has 2 tasks, the task registers are at $FFA0-$FFAF, the DAT is enabled at
    ///    $FF90 bit 6, the CRM at bit 3, the task is selected at $FF91 bit 0. One small difference is that when the
    ///    CRM is enabled, its upper 16 bytes are also seen at FFFx". CRM is the constant page at $FE00-$FEFF that
    ///    stays put whatever the task registers say.
    /// 2. tormod.me/mooh.html: 512 KB of RAM handled by a DAT "mostly software compatible with the DAT in the Tandy
    ///    CoCo 3".
    /// 3. XRoar 0.36.2 src/mooh.c (Tormod Volden and Ciaran Anscomb), read for the details the two above leave out.
    ///    The details taken from it, and only these: 64 blocks of 8 KB, 6-bit task registers; at reset both tasks
    ///    hold block 63 in all eight segments, the DAT and the CRM are off and task 0 is selected; the task registers
    ///    read back, while $FF90 and $FF91 are write-only ("not implemented in MOOH fw 1"); block 63 in segments 0-6
    ///    means "not mapped" so the computer's own RAM or ROM answers, but in segment 7 ($E000-$FEFF) it is cartridge
    ///    block 63; the CRM page is block 63 at offset $1F00-$1FFF, and $FFF0-$FFFF with the CRM on is the top 16
    ///    bytes of that page.
    ///
    /// The DAT translates nothing at $FF00-$FFEF (the I/O page), nor at $FFF0-$FFFF unless the CRM is on.
    ///
    /// This class holds the registers and the RAM and answers the question "where does this CPU address land".
    /// The cartridge (<see cref="MoohCartridge"/>) puts it in front of the bus. The chip browser sees the register
    /// window $FF90-$FFAF; the CPU reaches the registers through the cartridge.
    /// </remarks>
    [Chip(894_886,
        Name = "MOOH DAT",
        Description = "MOOH cartridge DAT (MMU): 2 tasks x 8 segments of 8 KB over 512 KB RAM, constant RAM page at $FE00",
        Manufacturer = "Tormod Volden",
        PartNumber = "MOOH",
        Year = 2017)]
    [ChipRegisterMap(typeof(MoohDatRegister))]
    public sealed class MoohDat : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// Address of the first register, Init0 ($FF90).
        /// </summary>
        public const uint WindowStart = 0xFF90;

        /// <summary>
        /// Address of the last task register ($FFAF).
        /// </summary>
        public const uint WindowEnd = 0xFFAF;

        /// <summary>
        /// Number of 8 KB blocks of cartridge RAM.
        /// </summary>
        public const int BlockCount = 64;

        /// <summary>
        /// Size of one block.
        /// </summary>
        public const int BlockSize = 0x2000;

        /// <summary>
        /// The block that means "not mapped" in segments 0-6 and that holds the constant page.
        /// </summary>
        public const int LastBlock = BlockCount - 1;

        private const byte TaskRegisterMask = 0x3F; // 6-bit task registers (64 blocks)

        private readonly byte[] _ram = new byte[BlockCount * BlockSize];
        private readonly byte[] _taskRegisters = new byte[16]; // $FFA0 + task * 8 + segment
        private ushort _memoryType;
        private bool _datEnabled;
        private bool _crmEnabled;
        private int _task;

        /// <summary>
        /// Creates the DAT with its RAM.
        /// </summary>
        public MoohDat()
        {
            Name = "MOOH DAT";
            Reset();
        }

        /// <summary>
        /// The 512 KB of cartridge RAM.
        /// </summary>
        public byte[] Ram => _ram;

        /// <summary>
        /// True when $FF90 bit 6 has turned the DAT on.
        /// </summary>
        public bool DatEnabled => _datEnabled;

        /// <summary>
        /// True when $FF90 bit 3 has turned the constant RAM page on.
        /// </summary>
        public bool CrmEnabled => _crmEnabled;

        /// <summary>
        /// The task selected by $FF91 bit 0.
        /// </summary>
        public int Task => _task;

        /// <inheritdoc/>
        public uint StartAddress => WindowStart;

        /// <inheritdoc/>
        public uint EndAddress => WindowEnd;

        /// <inheritdoc/>
        public uint Size => WindowEnd - WindowStart + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address == 0xFF90 || address == 0xFF91 || (address >= 0xFFA0 && address <= WindowEnd);

        /// <summary>
        /// Back to the reset state: DAT and CRM off, task 0, every task register block 63. RAM keeps its contents.
        /// </summary>
        public override void Reset()
        {
            _datEnabled = false;
            _crmEnabled = false;
            _task = 0;
            for (int i = 0; i < _taskRegisters.Length; i++)
            {
                _taskRegisters[i] = LastBlock;
            }
        }

        /// <summary>
        /// Returns a task register.
        /// </summary>
        /// <param name="task">
        /// Task 0 or 1.
        /// </param>
        /// <param name="segment">
        /// Segment 0 to 7 (CPU address bits 15-13).
        /// </param>
        /// <returns>
        /// The block number in that register.
        /// </returns>
        public int GetTaskRegister(int task, int segment) => _taskRegisters[(task & 1) * 8 + (segment & 7)];

        /// <summary>
        /// Reads a register the CPU can read: only the task registers.
        /// </summary>
        /// <param name="address">
        /// The CPU address.
        /// </param>
        /// <param name="value">
        /// The register value.
        /// </param>
        /// <returns>
        /// True when the address is a task register, false when the DAT does not drive the bus there.
        /// </returns>
        public bool TryReadRegister(uint address, out byte value)
        {
            if (address >= 0xFFA0 && address <= WindowEnd)
            {
                value = _taskRegisters[address - 0xFFA0];
                return true;
            }

            value = 0;
            return false;
        }

        /// <summary>
        /// Writes a DAT register.
        /// </summary>
        /// <param name="address">
        /// The CPU address.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        /// <returns>
        /// True when the address is a DAT register.
        /// </returns>
        public bool TryWriteRegister(uint address, byte value)
        {
            if (address >= 0xFFA0 && address <= WindowEnd)
            {
                _taskRegisters[address - 0xFFA0] = (byte)(value & TaskRegisterMask);
                return true;
            }

            if (address == 0xFF90)
            {
                // Init0: bit 6 DAT enable, bit 3 CRM enable; the other bits are not used by the MOOH.
                _datEnabled = (value & 0x40) != 0;
                _crmEnabled = (value & 0x08) != 0;
                return true;
            }

            if (address == 0xFF91)
            {
                // Init1: bit 0 task select.
                _task = value & 1;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Translates a CPU address to an offset in cartridge RAM.
        /// </summary>
        /// <param name="address">
        /// The CPU address.
        /// </param>
        /// <returns>
        /// The offset in <see cref="Ram"/>, or -1 when the cartridge does not answer at that address and the computer's
        /// own memory does.
        /// </returns>
        public int Translate(uint address)
        {
            if (!_datEnabled)
            {
                return -1;
            }

            if (address >= 0xFF00)
            {
                if (_crmEnabled && address >= 0xFFF0)
                {
                    // The top 16 bytes of the constant page show again at the vectors.
                    return LastBlock * BlockSize + (int)(address & 0x1FFF);
                }

                return -1;
            }

            if (_crmEnabled && (address & 0xFF00) == 0xFE00)
            {
                // Constant page: block 63, offset $1F00-$1FFF, whatever the task registers say.
                return LastBlock * BlockSize + 0x1F00 + (int)(address & 0xFF);
            }

            int segment = (int)(address >> 13);
            int block = _taskRegisters[_task * 8 + segment];
            if (block == LastBlock && segment != 7)
            {
                return -1;
            }

            return block * BlockSize + (int)(address & 0x1FFF);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// $FF90 and $FF91 are write-only; the browser shows them through their write-only access flag, and this
        /// returns $FF for them without inventing a read-back value.
        /// </remarks>
        public byte ReadByte(uint address)
        {
            byte value;
            return TryReadRegister(address, out value) ? value : (byte)0xFF;
        }

        /// <summary>
        /// A register for the chip tools. The two write-only ones, which a program reads as $FF, show what was written to
        /// them: the bits the cartridge has.
        /// </summary>
        /// <param name="address">
        /// The CPU address, $FF90 to $FFAF.
        /// </param>
        /// <returns>
        /// The value of the register.
        /// </returns>
        public byte PeekByte(uint address)
        {
            if (address == WindowStart + (uint)MoohDatRegister.Init0)
            {
                return (byte)((_datEnabled ? MoohInit0Bits.DatEnable : 0) | (_crmEnabled ? MoohInit0Bits.Crm : 0));
            }
            return address == WindowStart + (uint)MoohDatRegister.Init1 ? (byte)_task : ReadByte(address);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            TryWriteRegister(address, value);
        }
    }

    /// <summary>
    /// The MOOH DAT registers as offsets from $FF90.
    /// </summary>
    public enum MoohDatRegister
    {
        /// <summary>
        /// Init0 ($FF90): bit 6 DAT enable, bit 3 CRM enable. Write-only.
        /// </summary>
        [System.ComponentModel.Description("Init0 ($FF90): bit 6 DAT enable, bit 3 constant RAM page enable. Write-only on the MOOH; shows what was written")]
        [ChipRegisterBits(typeof(MoohInit0Bits))]
        Init0 = 0x00,

        /// <summary>
        /// Init1 ($FF91): bit 0 task select. Write-only.
        /// </summary>
        [System.ComponentModel.Description("Init1 ($FF91): bit 0 selects task 0 or task 1. Write-only on the MOOH; shows what was written")]
        [ChipRegisterBits(typeof(MoohInit1Bits))]
        Init1 = 0x01,

        /// <summary>
        /// Task 0, segment 0 ($FFA0, CPU $0000-$1FFF).
        /// </summary>
        [System.ComponentModel.Description("Task 0 block for $0000-$1FFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment0 = 0x10,

        /// <summary>
        /// Task 0, segment 1 ($FFA1, CPU $2000-$3FFF).
        /// </summary>
        [System.ComponentModel.Description("Task 0 block for $2000-$3FFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment1 = 0x11,

        /// <summary>
        /// Task 0, segment 2 ($FFA2, CPU $4000-$5FFF).
        /// </summary>
        [System.ComponentModel.Description("Task 0 block for $4000-$5FFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment2 = 0x12,

        /// <summary>
        /// Task 0, segment 3 ($FFA3, CPU $6000-$7FFF).
        /// </summary>
        [System.ComponentModel.Description("Task 0 block for $6000-$7FFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment3 = 0x13,

        /// <summary>
        /// Task 0, segment 4 ($FFA4, CPU $8000-$9FFF).
        /// </summary>
        [System.ComponentModel.Description("Task 0 block for $8000-$9FFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment4 = 0x14,

        /// <summary>
        /// Task 0, segment 5 ($FFA5, CPU $A000-$BFFF).
        /// </summary>
        [System.ComponentModel.Description("Task 0 block for $A000-$BFFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment5 = 0x15,

        /// <summary>
        /// Task 0, segment 6 ($FFA6, CPU $C000-$DFFF).
        /// </summary>
        [System.ComponentModel.Description("Task 0 block for $C000-$DFFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment6 = 0x16,

        /// <summary>
        /// Task 0, segment 7 ($FFA7, CPU $E000-$FEFF).
        /// </summary>
        [System.ComponentModel.Description("Task 0 block for $E000-$FEFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task0Segment7 = 0x17,

        /// <summary>
        /// Task 1, segment 0 ($FFA8).
        /// </summary>
        [System.ComponentModel.Description("Task 1 block for $0000-$1FFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment0 = 0x18,

        /// <summary>
        /// Task 1, segment 1 ($FFA9).
        /// </summary>
        [System.ComponentModel.Description("Task 1 block for $2000-$3FFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment1 = 0x19,

        /// <summary>
        /// Task 1, segment 2 ($FFAA).
        /// </summary>
        [System.ComponentModel.Description("Task 1 block for $4000-$5FFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment2 = 0x1A,

        /// <summary>
        /// Task 1, segment 3 ($FFAB).
        /// </summary>
        [System.ComponentModel.Description("Task 1 block for $6000-$7FFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment3 = 0x1B,

        /// <summary>
        /// Task 1, segment 4 ($FFAC).
        /// </summary>
        [System.ComponentModel.Description("Task 1 block for $8000-$9FFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment4 = 0x1C,

        /// <summary>
        /// Task 1, segment 5 ($FFAD).
        /// </summary>
        [System.ComponentModel.Description("Task 1 block for $A000-$BFFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment5 = 0x1D,

        /// <summary>
        /// Task 1, segment 6 ($FFAE).
        /// </summary>
        [System.ComponentModel.Description("Task 1 block for $C000-$DFFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment6 = 0x1E,

        /// <summary>
        /// Task 1, segment 7 ($FFAF).
        /// </summary>
        [System.ComponentModel.Description("Task 1 block for $E000-$FEFF")]
        [ChipRegisterBits(typeof(MoohBlockBits), Access = RegisterAccess.ReadWrite)]
        Task1Segment7 = 0x1F,
    }

    /// <summary>
    /// Bits of the MOOH Init0 register ($FF90) that the cartridge decodes.
    /// </summary>
    [Flags]
    public enum MoohInit0Bits : byte
    {
        /// <summary>
        /// Bit 3: constant RAM page at $FE00-$FEFF (and its top 16 bytes at $FFF0-$FFFF).
        /// </summary>
        [System.ComponentModel.Description("CRM: constant RAM page at $FE00-$FEFF, top 16 bytes also at $FFF0-$FFFF")]
        Crm = 1 << 3,

        /// <summary>
        /// Bit 6: DAT (MMU) enable.
        /// </summary>
        [System.ComponentModel.Description("DAT enable: CPU addresses go through the task registers")]
        DatEnable = 1 << 6,
    }
}
