//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.MMU.MOS8722
{
    /// <summary>
    /// Raised when an MMU register that affects the visible memory map is written.
    /// The owning C128 machine re-evaluates its banking overlays in response.
    /// </summary>
    public delegate void MmuConfigurationChanged();

    /// <summary>
    /// The MOS 8722 MMU (Memory Management Unit) — the cornerstone of the
    /// Commodore 128 banking system. It decides which processor (8502 or Z80) is
    /// in control, whether the machine runs in 128 or 64 mode, and which of the
    /// 128's memory resources are visible in the 64 KB address space.
    /// </summary>
    /// <remarks>
    /// The MMU does not itself rewire memory — it holds the configuration and
    /// exposes it through accessor methods (<see cref="ConfigurationRegister"/>,
    /// <see cref="RAMConfigurationRegister"/>, the page pointers); the machine
    /// reads those to apply its banking overlays, just as the C64 reads the PLA.
    ///
    /// The 17 registers live in two groups:
    ///  - 12 in the I/O block at <c>$D500-$D50B</c> (visible only when I/O is banked in).
    ///  - 5 "load configuration" registers at <c>$FF00-$FF04</c> that are visible
    ///    in every configuration (there is no way, in 128 mode, to see anything
    ///    else at those addresses).
    ///
    /// The configuration register is a single register that appears at both
    /// <c>$D500</c> and <c>$FF00</c>. Storing to a load-configuration register
    /// <c>$FF01-$FF04</c> copies the matching preconfiguration register
    /// <c>$D501-$D504</c> into the configuration register (the stored value is
    /// irrelevant — it is the store that triggers the transfer).
    ///
    /// The owning machine attaches this chip over both windows and listens to
    /// <see cref="OnConfigurationChanged"/>. Reference: Commodore 128
    /// Programmer's Reference Guide; http://www.oxyron.de/html/registers_mmu.html.
    /// </remarks>
    [Chip(0,
        Name = "MOS 8722 MMU",
        Description = "Memory Management Unit (MMU) — C128 banking, processor + mode select",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS8722",
        Year = 1985)]
    [ChipRegisterMap(typeof(MmuRegister), RegionName = "MMU I/O-block registers ($D500-$D50B)")]
    public sealed class MOS8722 : ChipBase, IMemoryDevice, IBankController, IPageTranslator, IIoVisibilityController, IRamBankController
    {
        // ── Banking region names the C128 machine declares against this MMU ──
        // (kept here so the chip and the machine agree on the decode tags).

        /// <summary>Region tag for the $4000-$7FFF BASIC-LO ROM-or-RAM region (configuration bit 1).</summary>
        public const string RegionBasicLo = "BASIC_LO";

        /// <summary>Region tag for the $8000-$BFFF BASIC-HI ROM-or-RAM region (configuration bits 2-3).</summary>
        public const string RegionBasicHi = "BASIC_HI";

        /// <summary>Region tag for the $C000-$FFFF KERNAL ROM-or-RAM region (configuration bits 4-5).</summary>
        public const string RegionKernal = "KERNAL";

        /// <summary>Region tag for the $D000-$DFFF I/O window (configuration bit 0).</summary>
        public const string RegionIo = "IO";

        /// <summary>Region tag for the relocatable CPU page 0 (zero page, $0000-$00FF).</summary>
        public const string RegionPage0 = "PAGE0";

        /// <summary>Region tag for the relocatable CPU page 1 (stack, $0100-$01FF).</summary>
        public const string RegionPage1 = "PAGE1";

        /// <summary>
        /// Number of registers in the I/O block.
        /// </summary>
        public const int RegisterCount = 12;

        // I/O-block register window.
        private const uint IoBlockStart = 0xD500;
        private const uint IoBlockEnd = 0xD5FF;

        // Always-visible "load configuration" window.
        private const uint LoadConfigStart = 0xFF00;
        private const uint LoadConfigEnd = 0xFF04;

        // The first 12 registers appear in the I/O block at $D500-$D50B; the
        // configuration register (index 0) is mirrored at $FF00. Index 11 (the
        // version register) is computed, not stored.
        private readonly byte[] _registers = new byte[12];

        // Number of installed 64 KB RAM banks. 128 default = 2 (128 KB); 256 KB = 4.
        private byte _memoryBanks = 2;

        // 40/80-column DISPLAY key: true = released (40-column), false = pressed (80-column).
        private bool _column4080Key = true;

        // P0H / P1H latches — committed only when the matching P0L / P1L is written.
        private byte _p0hLatch;
        private byte _p1hLatch;

        // Expansion-port GAME / EXROM line state: true = a cartridge is pulling the line LOW.
        private bool _gameLineLow;
        private bool _exromLineLow;

        private ushort _memoryType;

        /// <summary>Raised when a register affecting the memory map changes.</summary>
        public event MmuConfigurationChanged? OnConfigurationChanged;

        /// <summary>
        /// Construct the MMU. The chip is attached over both its register windows
        /// by the owning machine.
        /// </summary>
        /// <param name="name">Diagnostic name.</param>
        public MOS8722(string name = "MOS8722")
        {
            Name = name;
        }

        // ── Configuration inputs from the machine ──

        /// <summary>Set how many 64 KB RAM banks are installed (2 = 128 KB, 4 = 256 KB).</summary>
        /// <param name="banks">Installed bank count.</param>
        public void SetMemBanks(byte banks) => _memoryBanks = banks;

        /// <summary>Set the 40/80-column DISPLAY key state.</summary>
        /// <param name="released">True = released (40-column), false = pressed (80-column).</param>
        public void SetColumn4080Key(bool released) => _column4080Key = released;

        /// <summary>Get the 40/80-column DISPLAY key state (true = released / 40-column).</summary>
        /// <returns>The key state.</returns>
        public bool GetColumn4080Key() => _column4080Key;

        /// <summary>Set the expansion-port GAME line state.</summary>
        /// <param name="pulledLow">True = a cartridge is pulling GAME low.</param>
        public void SetGameLine(bool pulledLow) => _gameLineLow = pulledLow;

        /// <summary>Set the expansion-port EXROM line state.</summary>
        /// <param name="pulledLow">True = a cartridge is pulling EXROM low.</param>
        public void SetExromLine(bool pulledLow) => _exromLineLow = pulledLow;

        /// <summary>Get the GAME line state (true = pulled low).</summary>
        /// <returns>The GAME line state.</returns>
        public bool GetGameLine() => _gameLineLow;

        /// <summary>Get the EXROM line state (true = pulled low).</summary>
        /// <returns>The EXROM line state.</returns>
        public bool GetExromLine() => _exromLineLow;

        // ── IMemoryDevice ──

        /// <inheritdoc/>
        public uint StartAddress => IoBlockStart;

        /// <inheritdoc/>
        public uint EndAddress => IoBlockEnd;

        /// <inheritdoc/>
        public uint Size => IoBlockEnd - IoBlockStart + 1;

        /// <summary>
        /// True for both MMU windows — the I/O-block registers (<c>$D500-$D5FF</c>)
        /// and the always-visible load-configuration registers
        /// (<c>$FF00-$FF04</c>). The machine routes both to this chip.
        /// </summary>
        /// <param name="address">Address to test.</param>
        /// <returns>Whether the MMU answers for the address.</returns>
        public bool IsMappedAddress(uint address)
            => (address >= IoBlockStart && address <= IoBlockEnd) ||
               (address >= LoadConfigStart && address <= LoadConfigEnd);

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address);

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => Write(address, value);

        /// <summary>
        /// Read an MMU register. Handles both the I/O-block window and the
        /// load-configuration window; unmapped locations in either page read as
        /// <c>$FF</c>.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>The register value.</returns>
        public byte Read(uint address)
        {
            if (address >= 0xD500 && address <= 0xD50A)
            {
                int regIndex = (int)(address - 0xD500);

                // P0H ($D508) and P1H ($D50A): bits 4-7 always read as 1.
                if (regIndex == (int)MmuRegister.P0H || regIndex == (int)MmuRegister.P1H)
                {
                    return (byte)(_registers[regIndex] | 0xF0);
                }

                // MCR ($D505): merge the live hardware input lines.
                if (regIndex == (int)MmuRegister.MCR)
                {
                    return BuildModeConfigurationRead();
                }

                return _registers[regIndex];
            }

            if (address == 0xD50B)
            {
                return VersionRegister();
            }

            if (address >= 0xD50C && address <= 0xD5FF)
            {
                // Unused MMU I/O-block locations: read returns $FF.
                return 0xFF;
            }

            if (address >= 0xFF00 && address <= 0xFF04)
            {
                // $FF00 = configuration register; $FF01-$FF04 read back the
                // matching preconfiguration register (the stored load value has
                // no effect on the read).
                return _registers[address - 0xFF00];
            }

            // Anything else in the upper window ($FF05-$FFFF) is unused.
            return 0xFF;
        }

        /// <summary>
        /// Write an MMU register. Handles the P0H/P1H commit-on-P0L/P1L latch, the
        /// load-configuration transfers, and fires <see cref="OnConfigurationChanged"/>
        /// when the visible memory map could change.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <param name="value">Value to write.</param>
        public void Write(uint address, byte value)
        {
            if (address >= 0xD500 && address <= 0xD50B)
            {
                int regIndex = (int)(address - 0xD500);

                switch ((MmuRegister)regIndex)
                {
                    case MmuRegister.P0H:
                        // Latch P0H — do not commit until P0L is written.
                        _p0hLatch = value;
                        return;

                    case MmuRegister.P1H:
                        // Latch P1H — do not commit until P1L is written.
                        _p1hLatch = value;
                        return;

                    case MmuRegister.P0L:
                        // Commit the latched P0H first, then store P0L.
                        _registers[(int)MmuRegister.P0H] = _p0hLatch;
                        _registers[(int)MmuRegister.P0L] = value;
                        break;

                    case MmuRegister.P1L:
                        // Commit the latched P1H first, then store P1L.
                        _registers[(int)MmuRegister.P1H] = _p1hLatch;
                        _registers[(int)MmuRegister.P1L] = value;
                        break;

                    case MmuRegister.VER:
                        // Version register is read-only; ignore writes.
                        return;

                    default:
                        _registers[regIndex] = value;
                        break;
                }

                RaiseConfigurationChanged();
                return;
            }

            if (address >= 0xFF00 && address <= 0xFF04)
            {
                // A store here transfers a preconfiguration register into the
                // configuration register (or, for $FF00, writes it directly). The
                // stored value is irrelevant for $FF01-$FF04.
                switch (address)
                {
                    case 0xFF00:
                        _registers[(int)MmuRegister.CR] = value;
                        break;
                    case 0xFF01:
                        _registers[(int)MmuRegister.CR] = _registers[(int)MmuRegister.PRE_A];
                        break;
                    case 0xFF02:
                        _registers[(int)MmuRegister.CR] = _registers[(int)MmuRegister.PRE_B];
                        break;
                    case 0xFF03:
                        _registers[(int)MmuRegister.CR] = _registers[(int)MmuRegister.PRE_C];
                        break;
                    case 0xFF04:
                        _registers[(int)MmuRegister.CR] = _registers[(int)MmuRegister.PRE_D];
                        break;
                }

                RaiseConfigurationChanged();
                return;
            }

            // $D50C-$D5FF and $FF05-$FFFF are unused — writes have no effect.
        }

        // ── ChipBase ──

        /// <inheritdoc/>
        public override void Reset()
        {
            // Clear registers 0-10 to 0.
            for (int i = 0; i < 11; i++)
            {
                _registers[i] = 0;
            }
            // Page 1 page pointer defaults to page 1 ($0100), per the Kernal RESET routine.
            _registers[(int)MmuRegister.P1L] = 1;

            _p0hLatch = 0;
            _p1hLatch = 0;

            // No cartridge after reset.
            _gameLineLow = false;
            _exromLineLow = false;

            RaiseConfigurationChanged();
        }

        // ── Configuration accessors (read by the machine to apply banking) ──

        /// <summary>
        /// The configuration register (MMUCR, $D500/$FF00) — selects which memory
        /// resources are visible. Bit 0: I/O vs bits 4-5 at $D000-$DFFF. Bit 1:
        /// BASIC-low vs RAM at $4000-$7FFF. Bits 2-3: $8000-$BFFF source. Bits 4-5:
        /// $C000-$FFFF source. Bits 6-7: RAM block (bit 7 ignored on a 2-bank 128).
        /// </summary>
        /// <returns>The effective configuration value.</returns>
        public byte ConfigurationRegister()
        {
            if (_memoryBanks < 4)
            {
                // Only two RAM banks → bit 7 (block high bit) is meaningless.
                return (byte)(_registers[(int)MmuRegister.CR] & 0x7F);
            }
            return _registers[(int)MmuRegister.CR];
        }

        /// <summary>
        /// The mode configuration register (MMUMCR, $D505) — processor select
        /// (bit 0), 128/64 ROM (bit 6), GAME/EXROM (bits 4-5), FSDIR (bit 3),
        /// 40/80 key (bit 7). Returns the stored value; the live-line merge is in
        /// the bus read.
        /// </summary>
        /// <returns>The stored mode configuration value.</returns>
        public byte ModeConfigurationRegister() => _registers[(int)MmuRegister.MCR];

        /// <summary>
        /// The RAM configuration register (MMURCR, $D506) — common-RAM size/location
        /// (bits 0-3) and the VIC video RAM block (bits 6-7).
        /// </summary>
        /// <returns>The RAM configuration value.</returns>
        public byte RAMConfigurationRegister() => _registers[(int)MmuRegister.RCR];

        /// <summary>The page-0 page pointer (MMUP0L, $D507) — relocates zero page.</summary>
        /// <returns>The page-0 page pointer.</returns>
        public byte Page0PagePointer() => _registers[(int)MmuRegister.P0L];

        /// <summary>The page-0 block pointer (MMUP0H, $D508) — RAM block for zero page (bit 0).</summary>
        /// <returns>The page-0 block pointer.</returns>
        public byte Page0BlockPointer() => _registers[(int)MmuRegister.P0H];

        /// <summary>The page-1 page pointer (MMUP1L, $D509) — relocates the stack page.</summary>
        /// <returns>The page-1 page pointer.</returns>
        public byte Page1PagePointer() => _registers[(int)MmuRegister.P1L];

        /// <summary>The page-1 block pointer (MMUP1H, $D50A) — RAM block for page 1 (bit 0).</summary>
        /// <returns>The page-1 block pointer.</returns>
        public byte Page1BlockPointer() => _registers[(int)MmuRegister.P1H];

        /// <summary>
        /// The version register (MMUVER, $D50B) — bits 0-3 the MMU version (0),
        /// bits 4-7 the number of installed 64 KB RAM blocks.
        /// </summary>
        /// <returns>The version register value.</returns>
        public byte VersionRegister() => (byte)(_memoryBanks << 4);

        // ── IBankController (ROM-or-RAM region decode) ──

        /// <summary>
        /// Decode the active bank for a ROM-or-RAM region from the configuration
        /// register: bank 0 = ROM body, bank 1 = transparent RAM-passthrough.
        /// </summary>
        /// <remarks>
        /// Mirrors the C64 PLA decode but driven by the 8722 configuration register
        /// (MMUCR, $D500/$FF00) rather than the 6510 port:
        /// <list type="bullet">
        ///   <item><description><see cref="RegionBasicLo"/> ($4000-$7FFF): bit 1 = 0 → ROM.</description></item>
        ///   <item><description><see cref="RegionBasicHi"/> ($8000-$BFFF): bits 2-3 = 00 → ROM.</description></item>
        ///   <item><description><see cref="RegionKernal"/> ($C000-$FFFF): bits 4-5 = 00 → ROM.</description></item>
        /// </list>
        /// Any non-ROM source (RAM / internal / external function ROM) is treated as
        /// the transparent RAM bank in this native-mode model.
        /// </remarks>
        /// <param name="regionName">The region tag (one of the <c>Region*</c> constants).</param>
        /// <returns>0 for ROM, 1 for transparent RAM.</returns>
        public int GetActiveBankForRegion(string regionName)
        {
            byte cr = ConfigurationRegister();
            switch (regionName)
            {
                case RegionBasicLo:
                    // bit 1 = 0 → BASIC-LO ROM, else RAM.
                    return (cr & 0x02) == 0 ? 0 : 1;
                case RegionBasicHi:
                    // bits 2-3 = 00 → BASIC-HI ROM, else RAM.
                    return (cr & 0x0C) == 0 ? 0 : 1;
                case RegionKernal:
                    // bits 4-5 = 00 → KERNAL ROM, else RAM.
                    return (cr & 0x30) == 0 ? 0 : 1;
                default:
                    // Unknown region — default to the transparent RAM bank.
                    return 1;
            }
        }

        /// <summary>
        /// Debugger override: force a region's bank by writing the matching
        /// configuration-register bit(s). Bank 0 selects ROM, bank 1 selects RAM.
        /// </summary>
        /// <param name="regionName">The region tag (one of the <c>Region*</c> constants).</param>
        /// <param name="bankId">0 = ROM, anything else = RAM.</param>
        public void SetActiveBankForRegion(string regionName, int bankId)
        {
            byte cr = _registers[(int)MmuRegister.CR];
            bool rom = bankId == 0;
            switch (regionName)
            {
                case RegionBasicLo:
                    cr = (byte)(rom ? (cr & ~0x02) : (cr | 0x02));
                    break;
                case RegionBasicHi:
                    cr = (byte)(rom ? (cr & ~0x0C) : (cr | 0x04));
                    break;
                case RegionKernal:
                    cr = (byte)(rom ? (cr & ~0x30) : (cr | 0x10));
                    break;
                default:
                    return;
            }
            _registers[(int)MmuRegister.CR] = cr;
            RaiseConfigurationChanged();
        }

        // ── IIoVisibilityController ($D000-$DFFF I/O gating) ──

        /// <summary>
        /// The $D000-$DFFF I/O window is visible when configuration-register bit 0 is
        /// clear. When bit 0 is set the window is the character ROM (if the high ROM
        /// is banked in) or plain RAM — both of which fall through to the lower
        /// paging tiers, so the I/O device simply yields.
        /// </summary>
        /// <param name="regionName">The region tag (<see cref="RegionIo"/>).</param>
        /// <returns>True when the I/O chips are banked in.</returns>
        public bool IsIoVisible(string regionName)
        {
            if (regionName == RegionIo)
            {
                // bit 0 = 0 → I/O visible.
                return (ConfigurationRegister() & 0x01) == 0;
            }
            return false;
        }

        // ── IPageTranslator (zero-page / stack relocation) ──

        /// <summary>
        /// Gives the RAM address of an access to page 0 or page 1 when the page pointers have
        /// moved that page.
        /// </summary>
        /// <remarks>
        /// PRG is the "Commodore 128 Programmer's Reference Guide" (1986), MAPPING is "Mapping the
        /// Commodore 128" (Ottis Cowper, Compute! Books 1986). Rules:
        ///  - The low pointer takes the place of address lines A8-A15, the high pointer chooses the
        ///    block (PRG p.470).
        ///  - <c>$0000</c> and <c>$0001</c> are the processor's own port and never move (PRG p.470,
        ///    MAPPING p.420).
        ///  - With a common area at the bottom the block pointer does nothing: the page is in block
        ///    0, and can still be moved inside it (MAPPING p.420, p.422).
        ///  - A page moved into a common area at the top is in block 0 too: there is "no way for the
        ///    processor to access the RAM in block 1 which is covered by the common area" (MAPPING
        ///    p.414). That this holds for a moved page is a choice.
        ///
        /// The way back, from the page a pointer names to page 0 or 1, is in
        /// <see cref="MapRamAddress"/>.
        /// </remarks>
        /// <param name="regionName">
        /// <see cref="RegionPage0"/> or <see cref="RegionPage1"/>.
        /// </param>
        /// <param name="cpuAddress">
        /// The processor's address.
        /// </param>
        /// <param name="physicalAddress">
        /// The place in the RAM, all blocks end to end; the address as it came when it is not moved.
        /// </param>
        /// <returns>
        /// True when the access goes to another place than <paramref name="cpuAddress"/>.
        /// </returns>
        public bool TryTranslatePage(string regionName, uint cpuAddress, out uint physicalAddress)
        {
            physicalAddress = cpuAddress;
            if (cpuAddress <= 0x0001)
            {
                return false;
            }

            byte page;
            byte block;
            if (regionName == RegionPage0)
            {
                page = _registers[(int)MmuRegister.P0L];
                block = _registers[(int)MmuRegister.P0H];
            }
            else if (regionName == RegionPage1)
            {
                page = _registers[(int)MmuRegister.P1L];
                block = _registers[(int)MmuRegister.P1H];
            }
            else
            {
                return false;
            }

            uint moved = ((uint)page << 8) | (cpuAddress & 0xFF);
            if (!HasCommonBottom() && !IsCommon(moved))
            {
                moved |= InstalledBlock(block) << 16;
            }
            physicalAddress = moved;
            return moved != cpuAddress;
        }

        // Bit 0 of a block number counts with two blocks fitted (PRG p.470), bits 0 and 1 with four.
        private uint InstalledBlock(byte block) => (uint)(block & (_memoryBanks >= 4 ? 0x3 : 0x1));

        // ── IRamBankController (CR bit 6-7 RAM-bank select + RCR common RAM) ──

        /// <summary>
        /// The RAM bank currently selected by the configuration register bits 6-7,
        /// masked to the number of installed 64 KB banks. On a 2-bank 128 KB machine
        /// only bit 6 is meaningful (bank 0 or 1); a 256 KB machine also uses bit 7
        /// (banks 0-3).
        /// </summary>
        /// <returns>The active RAM-bank index (0-1 on a 128, 0-3 on a 256).</returns>
        public int ActiveRamBank()
        {
            // 2 banks → bit 6 only; 4 banks → bits 6-7.
            int bankMask = _memoryBanks >= 4 ? 0x3 : 0x1;
            return (_registers[(int)MmuRegister.CR] >> 6) & bankMask;
        }

        /// <summary>
        /// Gives the RAM address of a processor access outside pages 0 and 1: in the block the
        /// configuration register chooses, or in block 0 for a common area.
        /// </summary>
        /// <remarks>
        /// PRG and MAPPING are the two books named at <see cref="TryTranslatePage"/>. Rules:
        ///  - Bits 2 and 3 of <c>$D506</c> make the bottom and the top of the memory common, bits 0
        ///    and 1 give the size for both: 1, 4, 8 or 16 KB; common RAM is always that of block 0
        ///    (PRG p.469, MAPPING p.414-416).
        ///  - The page a pointer names and the page it moves change places: the chip compares the
        ///    address with the pointer and puts page 0 or 1 in its place (PRG p.566, MAPPING p.420).
        ///  - The block pointer takes part in that compare. MAPPING p.421: with a common area at the
        ///    bottom and block 1 in the pointer, the moved page lies in block 0 but "that page is not
        ///    swapped with zero page".
        ///
        /// Choices, no document says it: the page that comes back lies in the block of the access
        /// (block 0 with a common area at the bottom), and when both pointers name one page it
        /// becomes page 0. With a common area at the bottom and block 1 in the pointer, an access to
        /// that page in block 1 itself still goes back, as the compare is the same one.
        /// </remarks>
        /// <param name="cpuAddress">
        /// The processor's address, <c>$0000-$FFFF</c>.
        /// </param>
        /// <returns>
        /// The place in the RAM, all blocks end to end.
        /// </returns>
        public uint MapRamAddress(uint cpuAddress)
        {
            // The highest register first: one check of the array's length is then enough for all.
            byte[] registers = _registers;
            uint page = cpuAddress >> 8;
            if (page == registers[(int)MmuRegister.P1L] || page == registers[(int)MmuRegister.P0L])
            {
                return MapNamedPage(cpuAddress);
            }

            uint block = InstalledBlock((byte)(registers[(int)MmuRegister.CR] >> 6));
            if (block == 0 || IsCommon(cpuAddress))
            {
                return cpuAddress;
            }
            return (block << 16) | cpuAddress;
        }

        // The RAM address of an access to a page one of the two pointers names.
        private uint MapNamedPage(uint cpuAddress)
        {
            uint block = IsCommon(cpuAddress) ? 0 : (uint)ActiveRamBank();
            uint page = cpuAddress >> 8;
            uint back = page;

            // Pages 0 and 1 have their own way through the pointers. After a reset the pointers name
            // those two pages themselves, and they stay where they are.
            if (page > 1)
            {
                if (page == _registers[(int)MmuRegister.P0L] && block == InstalledBlock(_registers[(int)MmuRegister.P0H]))
                {
                    back = 0;
                }
                else if (page == _registers[(int)MmuRegister.P1L] && block == InstalledBlock(_registers[(int)MmuRegister.P1H]))
                {
                    back = 1;
                }
                if (back != page && HasCommonBottom())
                {
                    block = 0;
                }
            }
            return (block << 16) | (back << 8) | (cpuAddress & 0xFF);
        }

        // $D506 bit 2: the bottom of the memory is common.
        private bool HasCommonBottom() => (_registers[(int)MmuRegister.RCR] & (byte)MmuRamConfigurationBits.SharedAtBottom) != 0;

        // True for an address in a common area: $D506 bits 0-3.
        private bool IsCommon(uint address)
        {
            byte rcr = _registers[(int)MmuRegister.RCR];
            int sizeBits = rcr & (byte)MmuRamConfigurationBits.SharedSize;
            uint size = sizeBits == 0 ? 0x0400u : 0x0800u << sizeBits;
            return ((rcr & (byte)MmuRamConfigurationBits.SharedAtBottom) != 0 && address < size)
                || ((rcr & (byte)MmuRamConfigurationBits.SharedAtTop) != 0 && address >= 0x10000 - size);
        }

        // ── Video / DMA RAM block (RAM configuration register $D506 bits 6-7) ──

        /// <summary>
        /// The 64 KB RAM block that the VIC chip, and every other device that reads or writes
        /// memory by DMA (a RAM expansion unit on the expansion port), sees: bits 6-7 of the RAM
        /// configuration register <c>$D506</c>, masked to the number of installed blocks.
        /// </summary>
        /// <remarks>
        /// This is NOT the block the processor uses (<see cref="ActiveRamBank"/>, configuration
        /// register bits 6-7). The two are set apart from each other: GEOS 128 runs the processor
        /// in block 0 or 1 as it likes while <c>$D506</c> = %01000000 keeps the 40-column screen
        /// in block 1 (GEOS 128 source, <c>kernal/start/start128.s</c>: <c>LoadB mmu+6, %01000000</c>).
        ///
        /// Sources:
        ///  - "Mapping the Commodore 128" (Ottis Cowper, Compute! Books 1986), p.418: "Bits 6-7:
        ///    These bits determine which 64K block of RAM the VIC video bank is located in."
        ///  - Same book, p.419: "These bits actually determine the RAM block for all DMA (direct
        ///    memory access) operations, not just for the VIC chip ... These bits, rather than bits
        ///    6-7 of the configuration register, determine which block of 128 system RAM is
        ///    affected by REC transfer operations."
        ///  - Same book, p.415: "the common area setting does not affect the RAM block from which
        ///    the VIC chip sees its video bank ... all RAM in the VIC bank is seen in the block
        ///    specified in those bits without regard for the common area specification." So the
        ///    common-RAM windows of <see cref="MapRamAddress"/> are NOT applied here.
        ///  - "Commodore 128 Programmer's Reference Guide" (1986), p.469: "Bits 6 and 7 in the RCR
        ///    operate as a RAM bank pointer to tell the VIC chip which portion of RAM to use. At
        ///    the present time, bit 7 is ignored." That is why bit 7 is masked off on a machine
        ///    with two blocks (128 KB), the same masking <see cref="ActiveRamBank"/> does.
        /// </remarks>
        /// <returns>The block index: 0-1 with two blocks installed, 0-3 with four.</returns>
        public int VideoRamBlock()
        {
            int blockMask = _memoryBanks >= 4 ? 0x3 : 0x1;
            return (_registers[(int)MmuRegister.RCR] >> 6) & blockMask;
        }

        /// <summary>
        /// Turns a 16-bit address as the VIC or a DMA device names it into the place in the
        /// machine's RAM (all blocks laid end to end, block 0 first): the address inside the block
        /// from <see cref="VideoRamBlock"/>. No ROM banking, no I/O and no common RAM is applied;
        /// the sources are listed on <see cref="VideoRamBlock"/>.
        /// </summary>
        /// <param name="address">The address on the 16 address lines; bits above 15 are ignored.</param>
        /// <returns>The index into the whole RAM.</returns>
        public uint MapVideoRamAddress(uint address)
        {
            return ((uint)VideoRamBlock() << 16) | (address & 0xFFFF);
        }

        // ── Helpers ──

        private byte BuildModeConfigurationRead()
        {
            // Start from the register's own low nibble (processor select / FSDIR).
            byte mcr = (byte)(_registers[(int)MmuRegister.MCR] & 0x0F);

            // Bit 4 GAME: high only if the register bit is 1 AND no cartridge pulls it low.
            if ((_registers[(int)MmuRegister.MCR] & 0x10) != 0 && !_gameLineLow)
            {
                mcr |= 0x10;
            }

            // Bit 5 EXROM: high only if the register bit is 1 AND no cartridge pulls it low.
            if ((_registers[(int)MmuRegister.MCR] & 0x20) != 0 && !_exromLineLow)
            {
                mcr |= 0x20;
            }

            // Bit 6: C64-mode ROM select, straight from the register.
            mcr |= (byte)(_registers[(int)MmuRegister.MCR] & 0x40);

            // Bit 7: 40/80 key — 1 = up (40-column), 0 = down (80-column).
            if (_column4080Key)
            {
                mcr |= 0x80;
            }

            return mcr;
        }

        private void RaiseConfigurationChanged() => OnConfigurationChanged?.Invoke();
    }
}
