//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// The memory of the BBC Master 128 from 0000 to DFFF: 64 KB of RAM and the ROMs it can lie over.
    /// </summary>
    /// <remarks>
    /// Sources. MRM: Acorn, BBC Microcomputer System Master Series Reference Manual, Part 1 (0443,001,
    /// March 1986), section F.2. ARM: Advanced Reference Manual for the BBC Master Series (Watford
    /// Electronics), pages 27 to 30.
    ///
    /// The RAM is one block of 64 KB. The parts beside main memory have names (MRM page F.2-4, ARM page 28):
    ///  - main memory, 32 KB, seen at 0000 to 7FFF
    ///  - ANDY, 4 KB, seen at 8000 to 8FFF over the sideways ROM
    ///  - HAZEL, 8 KB, seen at C000 to DFFF over the operating system ROM
    ///  - LYNNE, 20 KB, seen at 3000 to 7FFF in place of main memory
    ///
    /// Bit 7 of ROMSEL (FE30) switches ANDY on. Four bits of ACCCON (FE34) switch the rest (MRM page F.2-3):
    ///  - bit 0, D: the screen shows LYNNE
    ///  - bit 1, E: op codes that stand at C000 to DFFF use LYNNE
    ///  - bit 2, X: all op codes use LYNNE
    ///  - bit 3, Y: HAZEL is on
    ///
    /// Every switch works on whole pages of 4 KB. So each change of a register works out a table of 16
    /// pages, and an access is one look in that table. There are two tables, because of bit E: one for
    /// op codes at C000 to DFFF and one for all others.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // LYNNE of 20 KB, HAZEL of 8 KB at C000 to DFFF and ANDY at 8000 to 8FFF: Advanced Reference Manual for the BBC Master
    // Series, pages 28 to 30. ROMSEL at FE30 and ACCCON at FE34: Master Series Reference Manual, Part 1, section F.2.
    [Chip(0,
        Name = "Memory $0000-$DFFF (Master 128)",
        Description = "The 64 KB of RAM of the BBC Master 128 with its parts ANDY, HAZEL and LYNNE, and the ROMs they lie over, switched by ROMSEL ($FE30) and ACCCON ($FE34).")]
    public sealed class BbcMasterMemory : ChipBase, IMemoryDevice
    {
        // Where each part starts in the 64 KB of RAM (ARM page 28).
        private const int AndyOffset = 0x8000;
        private const int HazelOffset = 0x9000;
        private const int LynneOffset = 0xB000;
        private const int RamSize = 0x10000;

        private const int PageShift = 12;
        private const int PageMask = 0x0FFF;

        // The first page of each area of the map.
        private const int LynneFirstPage = 0x3;
        private const int SidewaysFirstPage = 0x8;
        private const int MosRomFirstPage = 0xC;
        private const int PageCount = 0x10;

        // What a page entry holds when the page is not RAM. RAM pages hold their place in the 64 KB.
        private const int SidewaysPage = -1;
        private const int MosRomPage = -2;

        // ACCCON, FE34 (MRM page F.2-3). Bits 4 to 7 (ITU, IFJ, TST, IRR) do not act on this memory.
        private const byte DisplayBit = 0x01;
        private const byte DriverBit = 0x02;
        private const byte AllBit = 0x04;
        private const byte HazelBit = 0x08;

        // An op code counts for bit E when the top three bits of its address are 110: C000 to DFFF.
        private const int DriverAreaMask = 0xE000;
        private const int DriverArea = 0xC000;

        /// <summary>
        /// The first address of the device.
        /// </summary>
        public const uint WindowStart = 0x0000;

        /// <summary>
        /// The last address of the device.
        /// </summary>
        public const uint WindowEnd = 0xDFFF;

        /// <summary>
        /// Size of main memory in bytes.
        /// </summary>
        public const int MainRamSize = 32 * 1024;

        /// <summary>
        /// Size in bytes of the RAM at 8000, which Acorn calls ANDY.
        /// </summary>
        public const int PrivateRamSize = 4 * 1024;

        /// <summary>
        /// Size in bytes of the RAM at C000, which Acorn calls HAZEL.
        /// </summary>
        public const int HazelRamSize = 8 * 1024;

        private readonly SidewaysRomBank _sideways;
        private readonly byte[] _mosRom;
        private readonly byte[] _ram = new byte[RamSize];
        private readonly int[] _pages = new int[PageCount];
        private readonly int[] _driverPages = new int[PageCount];

        // The table for the op code that runs now: one of the two above.
        private int[] _currentPages;

        // What is added to a screen address from 3000 up: 0 for main memory, or the way to LYNNE.
        private int _displayOffset;
        private bool _privateRamSelect;
        private ushort _currentInstructionAddress;
        private ushort _memoryType;

        /// <summary>
        /// Makes the memory with everything switched off and the RAM filled with zeros.
        /// </summary>
        /// <param name="sideways">
        /// The sideways ROMs and RAM at 8000 to BFFF.
        /// </param>
        /// <param name="mosRomCToD">
        /// The 8 KB of the operating system ROM that stand at C000 to DFFF.
        /// </param>
        /// <param name="name">
        /// Name for logs and for the debugger.
        /// </param>
        public BbcMasterMemory(SidewaysRomBank sideways, byte[] mosRomCToD, string name = "MasterMemory")
        {
            ArgumentNullException.ThrowIfNull(sideways);
            ArgumentNullException.ThrowIfNull(mosRomCToD);
            Name = name;
            _sideways = sideways;
            _mosRom = mosRomCToD;
            _currentPages = _pages;
            BuildPages();
        }

        /// <summary>
        /// Bit D of ACCCON: the screen shows LYNNE.
        /// </summary>
        public bool ShadowDisplay { get; private set; }

        /// <summary>
        /// Bit E of ACCCON: op codes at C000 to DFFF use LYNNE.
        /// </summary>
        public bool ShadowCpuE { get; private set; }

        /// <summary>
        /// Bit X of ACCCON: all op codes use LYNNE.
        /// </summary>
        public bool ShadowCpuX { get; private set; }

        /// <summary>
        /// Bit Y of ACCCON: HAZEL is on.
        /// </summary>
        public bool FsRamSelect { get; private set; }

        /// <summary>
        /// Bit 7 of ROMSEL: ANDY is on. The machine sets it at each write to FE30.
        /// </summary>
        public bool PrivateRamSelect
        {
            get => _privateRamSelect;
            set
            {
                if (_privateRamSelect == value) return;
                _privateRamSelect = value;
                BuildPages();
            }
        }

        /// <summary>
        /// The address of the op code that runs now. The machine sets it before each instruction.
        /// </summary>
        /// <remarks>
        /// Bit E goes by this address alone (MRM page F.2-3). HAZEL being on makes no difference.
        /// </remarks>
        public ushort CurrentInstructionAddress
        {
            get => _currentInstructionAddress;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                _currentInstructionAddress = value;
                _currentPages = (value & DriverAreaMask) == DriverArea ? _driverPages : _pages;
            }
        }

        /// <summary>
        /// ACCCON as last written, all eight bits.
        /// </summary>
        public byte Acccon { get; private set; }

        /// <inheritdoc/>
        public uint StartAddress => WindowStart;

        /// <inheritdoc/>
        public uint EndAddress => WindowEnd;

        /// <inheritdoc/>
        public uint Size => WindowEnd - WindowStart + 1;

        /// <inheritdoc/>
        public ushort MemoryType
        {
            get => _memoryType;
            set => _memoryType = value;
        }

        /// <summary>
        /// Switches everything off: ACCCON and bit 7 of ROMSEL are 0. The RAM keeps its bytes.
        /// </summary>
        /// <remarks>
        /// The manuals do not say what ACCCON holds after the reset key. All bits 0 is what the machine
        /// needs to start: the operating system ROM must be at C000.
        /// </remarks>
        public override void Reset()
        {
            _privateRamSelect = false;
            CurrentInstructionAddress = 0;
            SetAcccon(0);
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address <= WindowEnd;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadByte(uint address)
        {
            int page = _currentPages[address >> PageShift];
            if (page >= 0) return _ram[page + (int)(address & PageMask)];
            if (page == SidewaysPage) return _sideways.ReadByte(address);
            return _mosRom[address - DriverArea];
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        /// <remarks>
        /// A write to the operating system ROM is lost. The sideways bank decides for itself: it takes
        /// the byte when it holds RAM.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteByte(uint address, byte value)
        {
            int page = _currentPages[address >> PageShift];
            if (page >= 0) _ram[page + (int)(address & PageMask)] = value;
            else if (page == SidewaysPage) _sideways.WriteByte(address, value);
        }

        /// <summary>
        /// Reads a byte for the screen. Bit D chooses between main memory and LYNNE from 3000 up; below that there is main memory only (MRM page F.2-3).
        /// </summary>
        /// <param name="address">
        /// Screen address. The screen has 15 address lines, so only the low 15 bits count.
        /// </param>
        /// <returns>
        /// The byte the screen shows.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadDisplayByte(uint address)
        {
            int place = (int)(address & (MainRamSize - 1));
            return _ram[place >= LynneFirstPage << PageShift ? place + _displayOffset : place];
        }

        /// <summary>
        /// Takes a write to ACCCON (FE34).
        /// </summary>
        /// <param name="value">
        /// The byte the program wrote.
        /// </param>
        public void SetAcccon(byte value)
        {
            Acccon = value;
            ShadowDisplay = (value & DisplayBit) != 0;
            ShadowCpuE = (value & DriverBit) != 0;
            ShadowCpuX = (value & AllBit) != 0;
            FsRamSelect = (value & HazelBit) != 0;
            BuildPages();
        }

        // Works out both page tables and the place of the screen from the switches.
        private void BuildPages()
        {
            FillPages(_pages, ShadowCpuX);
            FillPages(_driverPages, ShadowCpuX || ShadowCpuE);
            _displayOffset = ShadowDisplay ? LynnePlace(LynneFirstPage) - (LynneFirstPage << PageShift) : 0;
        }

        private void FillPages(int[] pages, bool lynne)
        {
            for (int page = 0; page < SidewaysFirstPage; page++)
            {
                pages[page] = lynne && page >= LynneFirstPage ? LynnePlace(page) : page << PageShift;
            }

            for (int page = SidewaysFirstPage; page < MosRomFirstPage; page++) pages[page] = SidewaysPage;
            for (int page = MosRomFirstPage; page < PageCount; page++) pages[page] = MosRomPage;

            // ANDY is one page: the sideways ROM goes on from 9000 (MRM page F.2-2).
            if (_privateRamSelect) pages[SidewaysFirstPage] = AndyOffset;
            if (FsRamSelect)
            {
                pages[MosRomFirstPage] = HazelOffset;
                pages[MosRomFirstPage + 1] = HazelOffset + PageMask + 1;
            }
        }

        private static int LynnePlace(int page) => LynneOffset + ((page - LynneFirstPage) << PageShift);
    }
}
