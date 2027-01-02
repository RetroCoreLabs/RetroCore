//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// Called when an input of the board's A20 line changes inside the chipset (index 09h bits
    /// 4 and 5, or the keyboard GATEA20 flip-flop), so the board drives the CPU's A20 line again.
    /// </summary>
    public delegate void Cs4031A20InputsChanged();

    /// <summary>
    /// The chipset's emulated 8042 KBRST# asks for a soft reset of the CPU (index 1Ch bit 4).
    /// </summary>
    public delegate void Cs4031SoftResetRequested();

    /// <summary>
    /// The depth of the DRAM chips on a SIMM in one of the four banks of a CS4031 board, as the
    /// DRAM configuration registers 12h and 13h name them.
    /// </summary>
    public enum Cs4031DramDepth
    {
        /// <summary>
        /// No SIMM in the bank.
        /// </summary>
        None = 0,

        /// <summary>
        /// 256K deep chips: 9 row and 9 column address lines, 1 MB for a 32-bit bank.
        /// </summary>
        Deep256K = 1,

        /// <summary>
        /// 1M deep chips: 10 row and 10 column address lines, 4 MB for a 32-bit bank.
        /// </summary>
        Deep1M = 2,

        /// <summary>
        /// 4M deep chips with 11 row and 11 column address lines, 16 MB for a 32-bit bank.
        /// </summary>
        Deep4M = 3,
    }

    /// <summary>
    /// The configuration registers of the Chips and Technologies CS4031 chipset (84031 and
    /// 84035), reached through index port 22h and data port 23h.
    /// </summary>
    /// <remarks>
    /// Each value is the register's index (CS4031 data sheet, summary table p.27). The registers
    /// are reached through the index and data ports, not at a port of their own, so the chipset
    /// lists them as an indirect register file (<see cref="ChipIndirectRegisterMapAttribute"/>);
    /// a read of one by the chip browser does not use or change the index port.
    /// </remarks>
    public enum Cs4031Register
    {
        /// <summary>
        /// 84035: DMA wait states and DMA clock select.
        /// </summary>
        [Description("DMA wait states and clock (84035)")]
        [ChipRegisterBits(typeof(Cs4031DmaWaitBits), Access = RegisterAccess.ReadWrite)]
        DmaWaitStates = 0x01,

        /// <summary>
        /// 84031: ISA-bus command delays.
        /// </summary>
        [Description("ISA bus command delays, starts as 05h (84031)")]
        [ChipRegisterBits(typeof(Cs4031CommandDelayBits), Access = RegisterAccess.ReadWrite)]
        IsaCommandDelays = 0x05,

        /// <summary>
        /// 84031: ISA-bus wait states and address hold.
        /// </summary>
        [Description("ISA bus wait states and address hold (84031)")]
        [ChipRegisterBits(typeof(Cs4031IsaWaitBits), Access = RegisterAccess.ReadWrite)]
        IsaWaitStates = 0x06,

        /// <summary>
        /// 84031: ISA-bus clock selection.
        /// </summary>
        [Description("ISA bus clock (84031)")]
        [ChipRegisterBits(typeof(Cs4031IsaClockBits), Access = RegisterAccess.ReadWrite)]
        IsaClock = 0x07,

        /// <summary>
        /// 84035: performance control (CPU hold after each refresh).
        /// </summary>
        [Description("Performance control: slows the CPU after each refresh (84035)")]
        [ChipRegisterBits(typeof(Cs4031PerformanceBits), Access = RegisterAccess.ReadWrite)]
        Performance = 0x08,

        /// <summary>
        /// 84035: miscellaneous control (deturbo, refresh, A20M# pin, 8042 emulation, FPU mode).
        /// </summary>
        [Description("Miscellaneous control (84035)")]
        [ChipRegisterBits(typeof(Cs4031MiscellaneousBits), Access = RegisterAccess.ReadWrite)]
        Miscellaneous = 0x09,

        /// <summary>
        /// 84035: DMA clock selection and RTC disable.
        /// </summary>
        [Description("DMA clock and clock chip disable (84035)")]
        [ChipRegisterBits(typeof(Cs4031DmaClockBits), Access = RegisterAccess.ReadWrite)]
        DmaClock = 0x0A,

        /// <summary>
        /// 84031: DRAM timing.
        /// </summary>
        [Description("DRAM timing (84031)")]
        [ChipRegisterBits(typeof(Cs4031DramTimingBits), Access = RegisterAccess.ReadWrite)]
        DramTiming = 0x10,

        /// <summary>
        /// 84031: DRAM setup (parity, interleave per bank).
        /// </summary>
        [Description("DRAM setup: interleave and parity (84031)")]
        [ChipRegisterBits(typeof(Cs4031DramSetupBits), Access = RegisterAccess.ReadWrite)]
        DramSetup = 0x11,

        /// <summary>
        /// 84031: DRAM type of blocks 0 and 1.
        /// </summary>
        [Description("DRAM type of blocks 0 and 1 (84031)")]
        [ChipRegisterBits(typeof(Cs4031DramConfig01Bits), Access = RegisterAccess.ReadWrite)]
        DramConfig01 = 0x12,

        /// <summary>
        /// 84031: DRAM type of blocks 2 and 3.
        /// </summary>
        [Description("DRAM type of blocks 2 and 3 (84031)")]
        [ChipRegisterBits(typeof(Cs4031DramConfig23Bits), Access = RegisterAccess.ReadWrite)]
        DramConfig23 = 0x13,

        /// <summary>
        /// 84031: starting address A26-A20 of block 0.
        /// </summary>
        [Description("Start address of DRAM block 0 (84031)")]
        [ChipRegisterBits(typeof(Cs4031BlockStartBits), Access = RegisterAccess.ReadWrite)]
        Block0Start = 0x14,

        /// <summary>
        /// 84031: starting address A26-A20 of block 1.
        /// </summary>
        [Description("Start address of DRAM block 1 (84031)")]
        [ChipRegisterBits(typeof(Cs4031BlockStartBits), Access = RegisterAccess.ReadWrite)]
        Block1Start = 0x15,

        /// <summary>
        /// 84031: starting address A26-A20 of block 2.
        /// </summary>
        [Description("Start address of DRAM block 2 (84031)")]
        [ChipRegisterBits(typeof(Cs4031BlockStartBits), Access = RegisterAccess.ReadWrite)]
        Block2Start = 0x16,

        /// <summary>
        /// 84031: starting address A26-A20 of block 3.
        /// </summary>
        [Description("Start address of DRAM block 3 (84031)")]
        [ChipRegisterBits(typeof(Cs4031BlockStartBits), Access = RegisterAccess.ReadWrite)]
        Block3Start = 0x17,

        /// <summary>
        /// 84031: video area shadow (A0000, B0000) and local bus control.
        /// </summary>
        [Description("Video area shadow and local bus control (84031)")]
        [ChipRegisterBits(typeof(Cs4031VideoShadowBits), Access = RegisterAccess.ReadWrite)]
        VideoShadow = 0x18,

        /// <summary>
        /// 84031: DRAM shadow read enable, C0000-FFFFF.
        /// </summary>
        [Description("Reads from C0000-FFFFF that go to DRAM (84031)")]
        [ChipRegisterBits(typeof(Cs4031ShadowBits), Access = RegisterAccess.ReadWrite)]
        ShadowRead = 0x19,

        /// <summary>
        /// 84031: DRAM shadow write enable, C0000-FFFFF.
        /// </summary>
        [Description("Writes to C0000-FFFFF that go to DRAM (84031)")]
        [ChipRegisterBits(typeof(Cs4031ShadowBits), Access = RegisterAccess.ReadWrite)]
        ShadowWrite = 0x1A,

        /// <summary>
        /// 84031: ROMCS# enable per range, and on writes.
        /// </summary>
        [Description("Ranges that select the BIOS ROM, starts as 60h (84031)")]
        [ChipRegisterBits(typeof(Cs4031RomSelectBits), Access = RegisterAccess.ReadWrite)]
        RomcsEnable = 0x1B,

        /// <summary>
        /// 84031: soft reset and GATEA20 (8042 emulation).
        /// </summary>
        [Description("Soft reset and A20 gate (84031)")]
        [ChipRegisterBits(typeof(Cs4031SoftResetBits), Access = RegisterAccess.ReadWrite)]
        SoftResetGateA20 = 0x1C,
    }

    /// <summary>
    /// The Chips and Technologies CS4031 486 chipset (84031 system controller and 84035
    /// peripheral controller): its configuration registers, the DRAM controller that builds the
    /// memory map from them, shadow RAM, the BIOS ROM chip select and the board's A20 gate.
    /// </summary>
    /// <remarks>
    /// <para>Source: CS4031 CHIPSet data sheet, Revision 1.0, Advance Product Information, May
    /// 1993 (Chips and Technologies; bitsavers components/chipsAndTech). Page numbers below are
    /// that document's.</para>
    /// <para><b>Configuration registers (p.28, p.38)</b></para>
    /// Port 22h is write only and holds the index; port 23h reads or writes the register it
    /// names. Port 22h "must be written before each access to port 23", and "a second access to
    /// port 23 without writing in between to port 22 will be ignored". Both chips see the index
    /// write; the 84031 owns 05h-07h and 10h-1Ch, the 84035 owns 01h and 08h-0Ah (summary
    /// table, p.27).
    /// <para><b>Memory map (p.57-62)</b></para>
    /// At power-up the DRAM is disabled and does not appear in the memory map; the BIOS builds
    /// the map. Each of the four banks has a DRAM type (256K, 1M or 4M deep chips, registers
    /// 12h/13h), a starting address A26-A20 (14h-17h) and an interleave bit (11h). A bank decodes
    /// a block of its programmed size (1, 4 or 16 MB; doubled when interleaved, and then only the
    /// even or odd 2K or 4K pages, by A11 or A12). Within the bank the CPU address is split into
    /// a row and a column address as the "Address Multiplexing" table (p.65) gives it; the chips
    /// use only as many address lines as they have, which is how a BIOS sizes memory: a bank
    /// programmed deeper than its chips shows the same cells more than once. The shadow
    /// registers (18h-1Ah) let the DRAM decode through between 640K and 1M; elsewhere the cycle
    /// goes to the ISA bus, where ROMCS# (1Bh, and always at FFFF0000-FFFFFFFF) selects the BIOS
    /// ROM.
    /// <para><b>A20 (p.47, p.44, p.57)</b></para>
    /// A20M# is the OR of port 92h bit 1 and the keyboard GATEA20 flip-flop (which powers up
    /// high). The pin floats, and an external pull-up holds it high, until index 09h bit 4 is
    /// set; index 09h bit 5 decides whether the keyboard source takes part.
    /// <para><b>What is taken as given (ASSUMPTION or INFERRED, each named where it is used)</b></para>
    ///  - The 84031 has address inputs A26-A2 and A31 but not A27-A30 (pin list, p.18-19), so the
    ///    DRAM decode repeats every 128 MB. That DRAM answers only with A31 low is INFERRED from
    ///    the ROM select that must win at FFFF0000-FFFFFFFF after a soft reset.
    ///  - A reserved bit reads back what was written; the data sheet says "unpredictable".
    ///  - A read of port 23h with no index, or of an index no chip owns, gives FFh (no chip
    ///    drives the bus).
    ///  - The 4M deep chips have 11 row and 11 column lines; the data sheet also allows 12/10.
    ///  - Two banks that decode the same address on a read make two sets of chips drive the bus
    ///    at once. That outcome is not modelled: such a read throws, so it is seen.
    /// <para><b>8042 emulation (index 1Ch, p.36, p.57)</b></para>
    /// The chipset decodes ports 60h and 64h in front of the keyboard controller
    /// (<see cref="KeyboardPorts"/>). With bit 5 set it follows the AAh, D1h and Fxh commands into
    /// the keyboard GATEA20 flip-flop and ignores the 8042's own pin; with bit 4 set the same
    /// commands' KBRST# resets the CPU (<see cref="OnSoftResetRequested"/>); with bit 7 set it holds
    /// those writes back from the 8042, by the three rules of p.57.
    /// <para><b>Not modelled (fails loudly if a guest asks for it)</b></para>
    ///  - Index 0Ah bit 7, which disables the internal RTC.
    /// <para><b>Timing</b></para>
    /// Registers 05h, 06h and 07h time every CPU I/O access, which is an ISA bus cycle
    /// (<see cref="IsaIoAccessClocks"/>, charged to the CPU by <see cref="Cs4031IoBusTiming"/>);
    /// 07h also times the port 92h reset (<see cref="Port92ResetDelayCpuClocks"/>).
    /// 10h times the CPU's DRAM cycles (<see cref="Cs4031MemoryBusTiming"/>). The other timing
    /// registers (01h, 08h, 0Ah bits 3-0) are kept and read back but change nothing: ISA memory cycles
    /// and DMA timing are not modelled (BUGS.md, "PC/AT 486 CS4031 board: ISA memory cycles and
    /// interrupt acknowledge take no time").
    /// </remarks>
    [Chip(0,
        Name = "CS4031",
        Description = "Chips and Technologies CS4031 486 chipset (84031 system controller + 84035 peripheral controller): configuration registers at 22h/23h, DRAM controller, shadow RAM, ROM chip select, A20 gate",
        Manufacturer = "Chips and Technologies",
        PartNumber = "CS4031 (F84031 + F84035)",
        Year = 1993)]
    // The registers sit behind the index port, so the map is indirect. There is no flat map of
    // ports 22h and 23h: the chip is also the memory decoder, and the chip browser reads a chip
    // that answers memory by memory address, so a flat map would read DRAM, not the ports.
    [ChipIndirectRegisterMap(typeof(Cs4031Register))]
    public sealed class Cs4031Chipset : ChipBase, IIODevice, IWordBusDevice, IIndirectRegisterFile
    {
        private readonly byte[] _registers = new byte[256];
        private readonly Cs4031DramDepth[] _installed = new Cs4031DramDepth[BankCount];
        private readonly byte[][] _bankCells = new byte[BankCount][];

        // The decode of every 2 KB page of A26-A11 (A27-A30 are not decoded, see the remarks),
        // rebuilt when a register that shapes the map is written. A read page has one DRAM
        // source or none; a write page can reach two banks when two decode the same address.
        private readonly byte[]?[] _readCells = new byte[]?[PageCount];
        private readonly int[] _readBase = new int[PageCount];
        private readonly bool[] _readConflict = new bool[PageCount];
        private readonly byte[]?[] _writeCells = new byte[]?[PageCount];
        private readonly int[] _writeBase = new int[PageCount];
        private readonly byte[]?[] _writeCells2 = new byte[]?[PageCount];
        private readonly int[] _writeBase2 = new int[PageCount];

        // A bank that decodes an address but has no SIMM in it: the controller takes the cycle
        // and nothing drives the data lines. ASSUMPTION: they read FFh. Writes are lost.
        private readonly byte[] _floatingCells = new byte[1 << PageShift];
        private readonly byte[] _lostWrites = new byte[1 << PageShift];

        // The DRAM page of each 2 KB page, for the clocks of a memory cycle (Cs4031MemoryBusTiming):
        // see DramPage. Rebuilt with the map.
        private readonly int[] _dramPages = new int[PageCount];

        private byte[] _rom = Array.Empty<byte>();
        private IMemoryDevice? _isaVideo;
        private byte[] _isaRom = Array.Empty<byte>();
        private uint _isaRomBase;

        private int _index = -1;
        private bool _keyboardGateA20 = true;

        // The 8042 command watcher of index 1Ch (p.57): a D1 command was written and its data
        // byte has not come yet; and the last port-60 write was held back, so a following FF
        // command is held back too.
        private bool _d1Pending;
        private bool _ffBlockPending;
        private IIODevice? _keyboardController;
        private readonly Cs4031KeyboardPorts _keyboardPorts;

        /// <summary>
        /// Number of DRAM banks (RAS0#-RAS3#).
        /// </summary>
        public const int BankCount = 4;

        private const int PageShift = 11;
        private const int PageCount = 1 << (27 - PageShift);
        private const uint PageMask = (1u << PageShift) - 1;

        /// <summary>
        /// Stands for "not in DRAM" where a DRAM page is asked for.
        /// </summary>
        internal const int NoDramPage = -1;

        /// <summary>
        /// Raised when index 09h or the keyboard GATEA20 flip-flop changes.
        /// </summary>
        public event Cs4031A20InputsChanged? OnA20InputsChanged;

        /// <summary>
        /// Raised when the emulated 8042 KBRST# resets the CPU: index 1Ch bit 4 is set and a
        /// keyboard controller command pulls KBRST# low (p.36, p.57).
        /// </summary>
        public event Cs4031SoftResetRequested? OnSoftResetRequested;

        /// <summary>
        /// Build the chipset with the SIMMs installed in its four banks.
        /// </summary>
        /// <param name="banks">
        /// The chip depth of the SIMM in each bank, bank 0 first; up to <see cref="BankCount"/>.
        /// </param>
        /// <param name="name">
        /// The device name.
        /// </param>
        public Cs4031Chipset(Cs4031DramDepth[] banks, string name = "CS4031 chipset")
        {
            Name = name;
            Array.Fill(_floatingCells, (byte)0xFF);
            _keyboardPorts = new Cs4031KeyboardPorts(this);
            InstallSimms(banks);
        }

        /// <summary>
        /// First I/O port: the index port 22h.
        /// </summary>
        public uint StartPort => 0x22;

        /// <summary>
        /// Last I/O port: the data port 23h.
        /// </summary>
        public uint EndPort => 0x23;

        /// <summary>
        /// The memory decoder answers the whole 4 GB space: every cycle goes to DRAM or the ISA bus.
        /// </summary>
        public uint StartAddress => 0;

        /// <summary>
        /// The last address of the space.
        /// </summary>
        public uint EndAddress => 0xFFFFFFFF;

        /// <summary>
        /// 0: the 4 GB size does not fit the type; see <see cref="StartAddress"/> and <see cref="EndAddress"/>.
        /// </summary>
        public uint Size => 0;

        /// <summary>
        /// Memory type tag for the bus.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// The installed DRAM in bytes, the sum of the four banks.
        /// </summary>
        public long InstalledBytes
        {
            get
            {
                long total = 0;
                for (int b = 0; b < BankCount; b++)
                {
                    total += _bankCells[b].Length;
                }
                return total;
            }
        }

        /// <summary>
        /// The SIMMs of the AMI board for a total amount of DRAM: one or two banks of one chip
        /// size (1, 4 or 16 MB a bank), bank 0 first.
        /// </summary>
        /// <remarks>
        /// <para>The chipset has four bank selects (RAS0# to RAS3#), but the board's AMI BIOS
        /// (11/11/92) sizes and enables only banks 0 and 1, so the board is taken to have SIMM
        /// sockets for two banks. Measured 2026-11-09 by logging every write to the DRAM
        /// registers during POST: index 13h (the type of banks 2 and 3) is only ever written 00;
        /// with SIMMs in all four banks the BIOS counts the first two (16 MB of 1M chips gave
        /// "007808 KB OK", 64 MB of 4M chips gave "032384 KB OK"), with two banks it counts all
        /// (32 MB gave "032384 KB OK").</para>
        /// <para>Before 2026-11-09 16 MB was four banks of 1M chips and 64 MB four banks of 4M
        /// chips; the BIOS saw 8 MB and 32 MB of them, and the QNX 4 demo stopped at "Not enough
        /// memory (7808K detected)".</para>
        /// </remarks>
        /// <param name="megabytes">
        /// 1, 2, 4, 8, 16 or 32.
        /// </param>
        /// <returns>
        /// The chip depth in each bank, bank 0 first.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="megabytes"/> is not one of the sizes two banks can make.
        /// </exception>
        public static Cs4031DramDepth[] BanksForMegabytes(int megabytes)
        {
            switch (megabytes)
            {
                case 1:
                    return new[] { Cs4031DramDepth.Deep256K };
                case 2:
                    return new[] { Cs4031DramDepth.Deep256K, Cs4031DramDepth.Deep256K };
                case 4:
                    return new[] { Cs4031DramDepth.Deep1M };
                case 8:
                    return new[] { Cs4031DramDepth.Deep1M, Cs4031DramDepth.Deep1M };
                case 16:
                    return new[] { Cs4031DramDepth.Deep4M };
                case 32:
                    return new[] { Cs4031DramDepth.Deep4M, Cs4031DramDepth.Deep4M };
                default:
                    throw new ArgumentException($"The CS4031 board takes 1, 2, 4, 8, 16 or 32 MB, not {megabytes}.", nameof(megabytes));
            }
        }

        /// <summary>
        /// The memory above 1 MB, in KB, that these SIMMs give a BIOS: the total less the first
        /// megabyte (640 KB below A0000 and the 384 KB under the video and ROM area).
        /// </summary>
        /// <param name="banks">
        /// The chip depth in each bank.
        /// </param>
        /// <returns>
        /// The size in KB, 0 or more.
        /// </returns>
        public static int ExtendedKb(Cs4031DramDepth[] banks)
        {
            long total = 0;
            for (int b = 0; b < banks.Length; b++)
            {
                if (banks[b] != Cs4031DramDepth.None)
                {
                    total += BankBytes(banks[b]);
                }
            }
            long kb = total / 1024 - 1024;
            return kb < 0 ? 0 : (int)kb;
        }

        /// <summary>
        /// Put new SIMMs in the banks (the machine is switched off for it): fresh, zeroed cells,
        /// and the registers back at their power-on values.
        /// </summary>
        /// <param name="banks">
        /// The chip depth of the SIMM in each bank, bank 0 first; up to <see cref="BankCount"/>.
        /// </param>
        public void InstallSimms(Cs4031DramDepth[] banks)
        {
            for (int b = 0; b < BankCount; b++)
            {
                Cs4031DramDepth depth = b < banks.Length ? banks[b] : Cs4031DramDepth.None;
                _installed[b] = depth;
                _bankCells[b] = depth == Cs4031DramDepth.None ? Array.Empty<byte>() : new byte[BankBytes(depth)];
            }
            Reset();
        }

        /// <summary>
        /// Map the BIOS ROM, selected by ROMCS#.
        /// </summary>
        /// <param name="rom">
        /// The ROM image; a power-of-two size, the ROM's address lines are the low bits.
        /// </param>
        public void SetBiosRom(byte[] rom)
        {
            _rom = rom ?? Array.Empty<byte>();
        }

        /// <summary>
        /// Name the devices on the ISA bus's memory side: the video card's memory aperture and
        /// the ROM on the video card.
        /// </summary>
        /// <param name="video">
        /// The card's memory device (A0000-BFFFF), or null.
        /// </param>
        /// <param name="cardRom">
        /// The card's own ROM, or an empty array.
        /// </param>
        /// <param name="cardRomBase">
        /// The ISA address of the card ROM's first byte.
        /// </param>
        public void SetIsaMemory(IMemoryDevice? video, byte[] cardRom, uint cardRomBase)
        {
            _isaVideo = video;
            _isaRom = cardRom ?? Array.Empty<byte>();
            _isaRomBase = cardRomBase;
        }

        /// <summary>
        /// The board's A20 line, from the chipset and the two other sources.
        /// </summary>
        /// <param name="port92GateA20">
        /// Port 92h bit 1 (in the 84035).
        /// </param>
        /// <returns>
        /// True when address bit 20 passes to the CPU's bus.
        /// </returns>
        /// <remarks>
        /// Until index 09h bit 4 is set the A20M# pin floats and the pull-up holds it high, so A20
        /// passes (p.44, p.57). Then A20M# is port 92h bit 1, ORed with the keyboard GATEA20
        /// flip-flop when index 09h bit 5 is set ("0: A20M# is controlled only by port 92h
        /// GATEA20").
        /// </remarks>
        public bool A20LineHigh(bool port92GateA20)
        {
            byte misc = _registers[(int)Cs4031Register.Miscellaneous];
            if ((misc & 0x10) == 0)
            {
                return true;
            }
            bool keyboard = (misc & 0x20) != 0 && _keyboardGateA20;
            return port92GateA20 || keyboard;
        }

        /// <summary>
        /// The 8042's GATEA20 output changed; the 84031 sends it across the control link to the
        /// keyboard GATEA20 flip-flop (p.57).
        /// </summary>
        /// <param name="high">
        /// The 8042 output-port bit 1.
        /// </param>
        public void OnKeyboardControllerGateA20(bool high)
        {
            // While 1Ch bit 5 is set the emulation owns the flip-flop and the pin is ignored
            // ("They will be ignored when the function is emulated", p.57).
            if ((_registers[(int)Cs4031Register.SoftResetGateA20] & 0x20) != 0)
            {
                return;
            }
            if (_keyboardGateA20 == high)
            {
                return;
            }
            _keyboardGateA20 = high;
            OnA20InputsChanged?.Invoke();
        }

        /// <summary>
        /// Read a configuration register without touching the index protocol, for the debugger.
        /// </summary>
        /// <param name="index">
        /// The register index.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        public byte PeekRegister(int index) => _registers[index & 0xFF];

        /// <summary>
        /// The chipset's decode of the 8042 ports 60h and 64h, which sits in front of the
        /// keyboard controller: it watches the commands and holds back the ones index 1Ch says to.
        /// </summary>
        public Cs4031KeyboardPorts KeyboardPorts => _keyboardPorts;

        /// <summary>
        /// True while index 1Ch bit 4 is set: the emulated KBRST# resets the CPU and the 8042's
        /// own KBRST# pin is ignored (p.36, p.57).
        /// </summary>
        public bool KeyboardResetEmulated => (_registers[(int)Cs4031Register.SoftResetGateA20] & 0x10) != 0;

        /// <summary>
        /// CPU clocks from a port 92h bit 0 rise (0 to 1) to the CPU reset it requests.
        /// </summary>
        /// <remarks>
        /// <para>Data sheet p.55: "When bit 0 makes a 0 to 1 transition a CPU reset is requested at
        /// about 16 BUSCLKs later. This delay allows the CPU to execute a HALT instruction."</para>
        /// <para>BUSCLK is CLK2, twice the CPU clock, divided by index 07h bits 3-0 (p.32):
        /// 0000 /20, 0001 /16, 0010 /12, 1000 /10, 1001 /8, 1010 /6, 1011 /5, 1100 /4, 1101 /3.
        /// One BUSCLK is therefore N/2 CPU clocks and 16 BUSCLKs are 8N. The data sheet says
        /// "about", so the count is the nominal one.</para>
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when index 07h holds a divider the data sheet marks reserved (0011-0111, 1110,
        /// 1111): the bus clock is then not defined.
        /// </exception>
        public int Port92ResetDelayCpuClocks => 8 * BusClockDivider();

        /// <summary>
        /// Put the keyboard controller behind the chipset's port 60h and 64h decode.
        /// </summary>
        /// <param name="controller">
        /// The 8042 that the writes the chipset does not hold back go on to, and every read.
        /// </param>
        public void SetKeyboardController(IIODevice controller)
        {
            _keyboardController = controller;
        }

        /// <summary>
        /// The CPU clocks a CPU I/O access to the ISA bus takes beyond the processor's own
        /// zero wait state bus cycle, from index registers 05h, 06h and 07h.
        /// </summary>
        /// <remarks>
        /// <para><b>Every port is an ISA cycle.</b> p.73, I/O Addressing: "All I/O accesses go
        /// the ISA-bus except for cycles claimed by local bus slaves. All accesses to the 84031
        /// or 84035 I/O ports are ISA-bus cycles." The board has no local bus I/O slave, so this
        /// holds for every port, the chipset's own 22h and 23h included.</para>
        /// <para><b>The cycle</b>, from the "CPU/LBM Access to ISA-Bus Timing Diagram" (p.70)
        /// and its text (p.69, p.71), which draws an 8-bit access turned into two cycles:</para>
        ///  - A, the end of the processor's T2: LDEV# is sampled high and the cycle goes to the
        ///    ISA bus. A to B, "variable synchronization time ... a minimum of 0 CLK2 cycles":
        ///    the 84031 waits for the next falling edge of BUSCLK.
        ///  - B to C, one BUSCLK; C to D, BALE high for half a BUSCLK (as drawn).
        ///  - D to E, the command delay of index 05h (bits 1:0 for I/O): 0, 0.5, 1 or 1.5
        ///    BUSCLK (p.31).
        ///  - E to H, the command, as long as the wait states of index 06h make it (p.32): bits
        ///    3:2 for an 8-bit cycle (5, 4, 3 or 2), bits 5:4 for a 16-bit one (3, 2, 1 or 0).
        ///    The note of p.32 fixes the length: "ISA wait states are defined as BUSCLK cycles in
        ///    excess of two. Thus, 4 ISA wait states represents 6 BUSCLKs total including the ALE
        ///    cycle"; less BALE, the default 0.5 BUSCLK delay and the 0.5 BUSCLK gap below, that
        ///    leaves a command of wait states + 0.5 BUSCLK, which is what the diagram draws (2.5
        ///    BUSCLKs, in a cycle of 4 BUSCLKs from C to I).
        ///  - H to I, "The delay from the end of the first cycle to the beginning of the next
        ///    cycle is fixed at 0.5 BUSCLK" (p.71), before each further cycle of the same access.
        ///  - L, the end of the last command, to M, a resynchronisation to SCLK "with a minimum
        ///    of 0 SCLK cycles"; M to N, one SCLK; RDY# is low from N and the processor samples
        ///    it at the next rising edge, P, where the access ends.
        /// <para>BUSCLK is CLK2 divided as index 07h says (p.32), and CLK2 is twice the CPU
        /// clock, so one BUSCLK is N/2 CPU clocks; the sum is kept in quarters of a CPU clock
        /// (half a CLK2), where every edge above falls on a whole number.</para>
        /// <para><b>Taken as given (ASSUMPTION):</b> BUSCLK's falling edges fall on whole
        /// multiples of its period counted from CPU clock 0; the data sheet says nothing of the
        /// divider's phase. No card drives 0WS# (which ends a command early) or IOCHRDY (which
        /// holds it longer): none of the cards fitted is documented to.</para>
        /// </remarks>
        /// <param name="cycles">
        /// The number of ISA cycles the access takes: one per byte for an 8-bit port, one per
        /// two bytes when the device pulls IOCS16# low.
        /// </param>
        /// <param name="sixteenBit">
        /// True when the device pulls IOCS16# low.
        /// </param>
        /// <param name="startCpuClock">
        /// The CPU clock of point A.
        /// </param>
        /// <returns>
        /// The CPU clocks from A to P.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when index 07h holds a divider the data sheet marks reserved.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// Thrown when index 06h bit 7, the address hold, is set: "Ready delayed by an extra clock
        /// after the AT command goes inactive" (p.32) does not say which clock.
        /// </exception>
        public int IsaIoAccessClocks(int cycles, bool sixteenBit, long startCpuClock)
        {
            byte waitRegister = _registers[(int)Cs4031Register.IsaWaitStates];
            if ((waitRegister & 0x80) != 0)
            {
                throw new NotSupportedException("CS4031 index 06h bit 7 (ISA address hold) is set: the data sheet (p.32) delays ready \"by an extra clock\" without saying which clock, so the I/O cycle length is not known; not modelled.");
            }
            // Quarters of a CPU clock: half a BUSCLK is "divider" quarters, a CPU clock is 4.
            long half = BusClockDivider();
            long busClock = 2 * half;
            int waitStates = sixteenBit
                ? 3 - ((waitRegister >> 4) & 0x03)
                : 5 - ((waitRegister >> 2) & 0x03);
            int delayHalves = _registers[(int)Cs4031Register.IsaCommandDelays] & 0x03;

            long a = startCpuClock * 4;
            long b = (a + busClock - 1) / busClock * busClock;   // A to B: the next BUSCLK fall
            long t = b + busClock;                               // B to C
            for (int i = 0; i < cycles; i++)
            {
                t += half;                                       // C to D, BALE
                t += delayHalves * half;                         // D to E, index 05h
                t += (2 * waitStates + 1) * half;                // E to H, index 06h
                if (i + 1 < cycles)
                {
                    t += half;                                   // H to I
                }
            }
            long m = (t + 3) / 4 * 4;                            // L to M: the next SCLK rise
            long p = m + 8;                                      // M to N, N to P
            return (int)((p - a) / 4);
        }

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port == 0x22 || port == 0x23;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of port 23h uses up the index: a second access without a new index write is
        /// ignored (p.28).
        /// </remarks>
        public byte ReadPort(uint port) => ReadPortImpl(port, peek: false);

        /// <inheritdoc/>
        /// <remarks>
        /// The same byte <see cref="ReadPort"/> would return, without using up the index.
        /// </remarks>
        public override byte PeekPort(uint port) => ReadPortImpl(port, peek: true);

        /// <summary>
        /// Read a configuration register by its index, without touching the index port, for the
        /// debugger and the chip browser.
        /// </summary>
        /// <param name="channel">
        /// Always 0: the chipset has one register file.
        /// </param>
        /// <param name="registerIndex">
        /// The register index (a <see cref="Cs4031Register"/> value).
        /// </param>
        /// <returns>
        /// The register, or FFh for an index no chip owns, as a port-23h read of that index gives.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex < 0 || registerIndex > 0xFF)
            {
                return 0;
            }
            return ReadIndexedRegister(registerIndex);
        }

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            if (port == 0x22)
            {
                _index = value;
                return;
            }
            int index = _index;
            _index = -1;
            if (index < 0 || !IsOwnedIndex(index))
            {
                return;
            }
            WriteRegister(index, value);
        }

        /// <summary>
        /// The DRAM page a CPU read goes to.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <param name="cacheable">
        /// The chipset's KEN# signal: false for DRAM that is write protected (a shadow range that is read
        /// from DRAM and written to the ISA bus) unless index 18h bit 7 is set (p.35).
        /// </param>
        /// <returns>
        /// The page's number, the same for all addresses in it, or <see cref="NoDramPage"/> when the read
        /// goes to the ISA bus.
        /// </returns>
        internal int DramPageOfRead(uint address, out bool cacheable)
        {
            int page = (int)((address & 0x07FFFFFFu) >> PageShift);
            if ((address & 0x80000000u) != 0 || _readCells[page] == null)
            {
                cacheable = false;
                return NoDramPage;
            }
            cacheable = _writeCells[page] != null || (_registers[(int)Cs4031Register.VideoShadow] & 0x80) != 0;
            return _dramPages[page];
        }

        /// <summary>
        /// The DRAM page a CPU write goes to.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <returns>
        /// The page's number, or <see cref="NoDramPage"/> when the write goes to the ISA bus.
        /// </returns>
        internal int DramPageOfWrite(uint address)
        {
            int page = (int)((address & 0x07FFFFFFu) >> PageShift);
            return (address & 0x80000000u) != 0 || _writeCells[page] == null ? NoDramPage : _dramPages[page];
        }

        /// <summary>
        /// Which half of the CAS lines a DRAM page's bank is on: CAS3-0# for banks 0 and 2, CAS7-4# for banks
        /// 1 and 3 (p.20).
        /// </summary>
        /// <param name="dramPage">
        /// A page number of <see cref="DramPageOfRead"/>.
        /// </param>
        /// <returns>
        /// 0 or 1.
        /// </returns>
        internal static int CasGroupOfPage(int dramPage) => dramPage & 1;

        // The number of the DRAM page of bank b that holds the address: 2 KB on 256K chips, 4 KB on the
        // others (p.65), with the bank's CAS lines in bit 0.
        private int DramPage(int b, uint address)
        {
            int type = (_registers[b < 2 ? 0x12 : 0x13] >> ((b & 1) * 4)) & 0x07;
            int pageBits = (Cs4031DramDepth)type == Cs4031DramDepth.Deep256K ? 11 : 12;
            return (int)((address >> pageBits) << 1) | (b & 1);
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => true;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            if ((address & 0x80000000u) == 0)
            {
                int page = (int)((address & 0x07FFFFFFu) >> PageShift);
                byte[]? cells = _readCells[page];
                if (cells != null)
                {
                    if (_readConflict[page])
                    {
                        throw new InvalidOperationException(
                            $"CS4031: two DRAM banks decode address 0x{address:X8} on a read; both sets of chips would drive the bus (not modelled).");
                    }
                    return cells[_readBase[page] + (int)(address & PageMask)];
                }
            }
            return ReadIsa(address);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The DRAM is 32 bits wide, so an aligned word lies in one bank and is one access. The ISA side
        /// is answered byte by byte, as before.
        /// </remarks>
        public ushort Read16(uint address, bool bigEndian)
        {
            if ((address & 0x80000001u) == 0)
            {
                int page = (int)((address & 0x07FFFFFFu) >> PageShift);
                byte[]? cells = _readCells[page];
                if (cells != null && !_readConflict[page])
                {
                    ReadOnlySpan<byte> word = cells.AsSpan(_readBase[page] + (int)(address & PageMask), 2);
                    return bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(word) : BinaryPrimitives.ReadUInt16LittleEndian(word);
                }
            }
            byte first = ReadByte(address);
            byte second = ReadByte(address + 1);
            return bigEndian ? (ushort)((first << 8) | second) : (ushort)((second << 8) | first);
        }

        /// <inheritdoc/>
        public void Write16(uint address, ushort value, bool bigEndian)
        {
            if ((address & 0x80000001u) == 0)
            {
                int page = (int)((address & 0x07FFFFFFu) >> PageShift);
                byte[]? cells = _writeCells[page];
                if (cells != null && _writeCells2[page] == null)
                {
                    Span<byte> word = cells.AsSpan(_writeBase[page] + (int)(address & PageMask), 2);
                    if (bigEndian) BinaryPrimitives.WriteUInt16BigEndian(word, value);
                    else BinaryPrimitives.WriteUInt16LittleEndian(word, value);
                    return;
                }
            }
            WriteByte(address, (byte)(bigEndian ? value >> 8 : value));
            WriteByte(address + 1, (byte)(bigEndian ? value : value >> 8));
        }

        /// <summary>
        /// The DRAM is 32 bits wide.
        /// </summary>
        public bool TakesLongs => true;

        /// <inheritdoc/>
        public uint Read32(uint address, bool bigEndian)
        {
            if ((address & 0x80000003u) == 0)
            {
                int page = (int)((address & 0x07FFFFFFu) >> PageShift);
                byte[]? cells = _readCells[page];
                if (cells != null && !_readConflict[page])
                {
                    ReadOnlySpan<byte> bytes = cells.AsSpan(_readBase[page] + (int)(address & PageMask), 4);
                    return bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : BinaryPrimitives.ReadUInt32LittleEndian(bytes);
                }
            }
            uint first = Read16(address, bigEndian);
            uint second = Read16(address + 2, bigEndian);
            return bigEndian ? (first << 16) | second : (second << 16) | first;
        }

        /// <inheritdoc/>
        public void Write32(uint address, uint value, bool bigEndian)
        {
            if ((address & 0x80000003u) == 0)
            {
                int page = (int)((address & 0x07FFFFFFu) >> PageShift);
                byte[]? cells = _writeCells[page];
                if (cells != null && _writeCells2[page] == null)
                {
                    Span<byte> bytes = cells.AsSpan(_writeBase[page] + (int)(address & PageMask), 4);
                    if (bigEndian) BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
                    else BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
                    return;
                }
            }
            Write16(address, (ushort)(bigEndian ? value >> 16 : value), bigEndian);
            Write16(address + 2, (ushort)(bigEndian ? value : value >> 16), bigEndian);
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            if ((address & 0x80000000u) == 0)
            {
                int page = (int)((address & 0x07FFFFFFu) >> PageShift);
                byte[]? cells = _readCells[page];
                if (cells != null)
                {
                    return cells[_readBase[page] + (int)(address & PageMask)];
                }
            }
            if (IsRomSelected(address, write: false))
            {
                return _rom[address & (uint)(_rom.Length - 1)];
            }
            uint isa = address & 0x00FFFFFFu;
            if (_isaVideo != null && _isaVideo.IsMappedAddress(isa))
            {
                return _isaVideo.PeekByte(isa);
            }
            return ReadIsaRom(isa);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if ((address & 0x80000000u) == 0)
            {
                int page = (int)((address & 0x07FFFFFFu) >> PageShift);
                byte[]? cells = _writeCells[page];
                if (cells != null)
                {
                    int offset = (int)(address & PageMask);
                    cells[_writeBase[page] + offset] = value;
                    byte[]? second = _writeCells2[page];
                    if (second != null)
                    {
                        second[_writeBase2[page] + offset] = value;
                    }
                    return;
                }
            }
            WriteIsa(address, value);
        }

        /// <summary>
        /// Power-on state: every register at its default, the DRAM disabled, the keyboard
        /// GATEA20 flip-flop high, no index written.
        /// </summary>
        public override void Reset()
        {
            Array.Clear(_registers);
            _registers[(int)Cs4031Register.IsaCommandDelays] = 0x05;
            _registers[(int)Cs4031Register.RomcsEnable] = 0x60;
            _index = -1;
            _keyboardGateA20 = true;
            _d1Pending = false;
            _ffBlockPending = false;
            RebuildMemoryMap();
        }

        // The size of a bank of the given chip depth: a 32-bit wide bank, four bytes per cell.
        private static int BankBytes(Cs4031DramDepth depth)
        {
            int lines = AddressLines(depth);
            return 4 << (2 * lines);
        }

        // Row and column address lines of the chips (the same count for both, see the remarks).
        private static int AddressLines(Cs4031DramDepth depth)
        {
            switch (depth)
            {
                case Cs4031DramDepth.Deep256K:
                    return 9;
                case Cs4031DramDepth.Deep1M:
                    return 10;
                case Cs4031DramDepth.Deep4M:
                    return 11;
                default:
                    return 0;
            }
        }

        // CLK2 periods per BUSCLK, from index 07h bits 3:0 (p.32): 0000 /20, 0001 /16,
        // 0010 /12, 1000 /10, 1001 /8, 1010 /6, 1011 /5, 1100 /4, 1101 /3. The register's
        // default is 00 (/20); the BUSCLK section (p.53) says "The power-up default is divide by
        // 10", which the register table does not; the register table is followed.
        private int BusClockDivider()
        {
            int select = _registers[(int)Cs4031Register.IsaClock] & 0x0F;
            switch (select)
            {
                case 0x0: return 20;
                case 0x1: return 16;
                case 0x2: return 12;
                case 0x8: return 10;
                case 0x9: return 8;
                case 0xA: return 6;
                case 0xB: return 5;
                case 0xC: return 4;
                case 0xD: return 3;
                default:
                    throw new InvalidOperationException("CS4031 index 07h ISA clock select " + select.ToString("X1") + "h is reserved in the data sheet (p.32); the bus clock is not defined");
            }
        }

        // One read path for ReadPort and PeekPort. With peek set, the byte is the same but the
        // index is not used up.
        private byte ReadPortImpl(uint port, bool peek)
        {
            if (port == 0x22)
            {
                // Write only (p.28): nothing drives the bus. ASSUMPTION: FFh.
                return 0xFF;
            }
            int index = _index;
            if (!peek)
            {
                _index = -1;
            }
            return ReadIndexedRegister(index);
        }

        // The byte a port-23h read gives for an index: FFh when no index is set or no chip owns
        // it (see the class remarks), else the register.
        private byte ReadIndexedRegister(int index)
        {
            if (index < 0 || !IsOwnedIndex(index))
            {
                return 0xFF;
            }
            return _registers[index];
        }

        // The indexes a chip answers (summary table, p.27).
        private static bool IsOwnedIndex(int index)
        {
            switch (index)
            {
                case 0x01:
                case 0x05:
                case 0x06:
                case 0x07:
                case 0x08:
                case 0x09:
                case 0x0A:
                    return true;
                default:
                    return index >= 0x10 && index <= 0x1C;
            }
        }

        // The CPU address bit each multiplexed address line MA0-MA10 carries in the row address
        // (p.65, "Address Multiplexing"), for the programmed chip depth and interleave.
        private static int RowBit(Cs4031DramDepth programmed, bool interleaved, int ma)
        {
            if (ma >= 2 && ma <= 8)
            {
                return ma + 11;          // MA2-MA8: A13-A19 in every column of the table
            }
            if (programmed == Cs4031DramDepth.Deep256K)
            {
                switch (ma)
                {
                    case 0:
                        return interleaved ? 20 : 11;
                    case 1:
                        return 12;
                    case 9:
                        return 20;
                    default:
                        return -1;       // MA10: "x"
                }
            }
            switch (ma)
            {
                case 0:
                    return 20;
                case 1:
                    return interleaved ? 21 : 12;
                case 9:
                    return interleaved ? 22 : 21;
                default:
                    return interleaved ? 24 : 22;   // MA10
            }
        }

        // The CPU address bit in the column address on MA0-MA10, the same for every
        // configuration (p.65): A2-A11 on MA0-MA9, A23 on MA10.
        private static int ColumnBit(int ma) => ma <= 9 ? ma + 2 : 23;

        private void WriteRegister(int index, byte value)
        {
            if (index == (int)Cs4031Register.DmaClock && (value & 0x80) != 0)
            {
                throw new NotSupportedException(
                    $"CS4031: index 0Ah written with 0x{value:X2}; disabling the internal RTC (bit 7) is not modelled.");
            }
            byte old = _registers[index];
            _registers[index] = value;
            if (index >= 0x11 && index <= 0x1B)
            {
                RebuildMemoryMap();
            }
            if (index == (int)Cs4031Register.Miscellaneous && ((old ^ value) & 0x30) != 0)
            {
                OnA20InputsChanged?.Invoke();
            }
        }

        /// <summary>
        /// A write to port 60h or 64h. The emulated GATEA20 and KBRST# follow the command
        /// (index 1Ch bits 5 and 4); the write goes on to the 8042 unless bit 7 holds it back.
        /// </summary>
        /// <param name="port">
        /// 60h (data) or 64h (command).
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        internal void KeyboardControllerWrite(uint port, byte value)
        {
            byte control = _registers[(int)Cs4031Register.SoftResetGateA20];
            bool block = (control & 0x80) != 0;
            bool emulateGate = (control & 0x20) != 0;
            bool emulateReset = (control & 0x10) != 0;
            bool heldBack = false;
            bool ffBlock = _ffBlockPending;
            // "if the FF command ... occurs as the NEXT write to the keyboard controller": any
            // write ends that chance (p.57).
            _ffBlockPending = false;
            if (port == 0x64)
            {
                // Any other command before the data byte: the next port-60 write is not blocked.
                _d1Pending = false;
                if (value == 0xD1)
                {
                    // Write output port: the next byte to port 60 is the data. Rule 1: blocked.
                    _d1Pending = true;
                    heldBack = block;
                }
                else if (value == 0xAA)
                {
                    // Self test: "KBRST# and GATEA20 go high".
                    if (emulateGate)
                    {
                        SetKeyboardGateA20(true);
                    }
                }
                else if (value >= 0xF0)
                {
                    // Pulse output port: "F0, F1, F4, F5, F8, F9, FC, and FD pushes GATEA20 high"
                    // (the codes with bit 1 clear) and "All even command codes cause KBRST#".
                    if (emulateGate && (value & 0x02) == 0)
                    {
                        SetKeyboardGateA20(true);
                    }
                    if (emulateReset && (value & 0x01) == 0)
                    {
                        OnSoftResetRequested?.Invoke();
                    }
                    // F0, F1, F2, F4, F5, F6, F8, F9, FA, FC, FD and FE are blocked; FF only right
                    // after a blocked port-60 write (rule 3).
                    heldBack = block && ((value & 0x03) != 0x03 || (value == 0xFF && ffBlock));
                }
            }
            else
            {
                if (_d1Pending)
                {
                    // The output-port data: bit 0 = KBRST#, bit 1 = GATEA20. Rule 2: blocked.
                    _d1Pending = false;
                    if (emulateGate)
                    {
                        SetKeyboardGateA20((value & 0x02) != 0);
                    }
                    if (emulateReset && (value & 0x01) == 0)
                    {
                        OnSoftResetRequested?.Invoke();
                    }
                    heldBack = block;
                    _ffBlockPending = heldBack;
                }
            }
            if (!heldBack && _keyboardController != null)
            {
                _keyboardController.WritePort(port, value);
            }
        }

        /// <summary>
        /// A read of port 60h or 64h: reads always go to the 8042.
        /// </summary>
        /// <param name="port">
        /// 60h or 64h.
        /// </param>
        /// <param name="peek">
        /// True for a debugger read that must not change the 8042.
        /// </param>
        /// <returns>
        /// The 8042's byte, or FFh with no 8042 behind the decode.
        /// </returns>
        internal byte KeyboardControllerRead(uint port, bool peek)
        {
            if (_keyboardController == null)
            {
                return 0xFF;
            }
            return peek ? _keyboardController.PeekPort(port) : _keyboardController.ReadPort(port);
        }

        // Set the keyboard GATEA20 flip-flop from the emulated 8042 logic.
        private void SetKeyboardGateA20(bool high)
        {
            if (_keyboardGateA20 == high)
            {
                return;
            }
            _keyboardGateA20 = high;
            OnA20InputsChanged?.Invoke();
        }

        // Rebuild the decode of every 2 KB page from the DRAM and shadow registers.
        private void RebuildMemoryMap()
        {
            for (int page = 0; page < PageCount; page++)
            {
                uint address = (uint)page << PageShift;
                byte[]? read = null;
                int readBase = 0;
                bool conflict = false;
                byte[]? write = null;
                int writeBase = 0;
                byte[]? write2 = null;
                int writeBase2 = 0;
                int dramPage = NoDramPage;
                bool readAllowed = ShadowAllows(address, write: false);
                bool writeAllowed = ShadowAllows(address, write: true);
                for (int b = 0; b < BankCount && (readAllowed || writeAllowed); b++)
                {
                    if (!BankDecodes(b, address, out int cellBase))
                    {
                        continue;
                    }
                    dramPage = DramPage(b, address);
                    // A bank that decodes the address but has no chips in it: RAS goes out and
                    // nothing answers. The cycle is still the DRAM controller's, not the ISA
                    // bus's (p.58: the ISA logic ignores a cycle the DRAM decode claims).
                    byte[] cells = _bankCells[b];
                    if (cells.Length == 0)
                    {
                        if (readAllowed && read == null)
                        {
                            read = _floatingCells;
                            readBase = 0;
                        }
                        if (writeAllowed && write == null)
                        {
                            write = _lostWrites;
                            writeBase = 0;
                        }
                        continue;
                    }
                    if (readAllowed)
                    {
                        if (read == null || read == _floatingCells)
                        {
                            read = cells;
                            readBase = cellBase;
                        }
                        else
                        {
                            conflict = true;
                        }
                    }
                    if (writeAllowed)
                    {
                        if (write == null || write == _lostWrites)
                        {
                            write = cells;
                            writeBase = cellBase;
                        }
                        else
                        {
                            write2 = cells;
                            writeBase2 = cellBase;
                        }
                    }
                }
                _dramPages[page] = dramPage;
                _readCells[page] = read;
                _readBase[page] = readBase;
                _readConflict[page] = conflict;
                _writeCells[page] = write;
                _writeBase[page] = writeBase;
                _writeCells2[page] = write2;
                _writeBase2[page] = writeBase2;
            }
        }

        // Does bank b decode this (page-aligned) address, and at which byte of its cells does
        // the 2 KB page start?
        private bool BankDecodes(int b, uint address, out int cellBase)
        {
            cellBase = 0;
            int config = _registers[b < 2 ? 0x12 : 0x13];
            int type = ((b & 1) == 0 ? config : config >> 4) & 0x07;
            if (type == 0 || type > 3)
            {
                // 000: bank disabled; 1xx: reserved (p.34). ASSUMPTION: a reserved type decodes nothing.
                return false;
            }
            Cs4031DramDepth programmed = (Cs4031DramDepth)type;
            bool interleaved = ((_registers[(int)Cs4031Register.DramSetup] >> b) & 1) != 0;
            int sizeBits = 2 * AddressLines(programmed) + 2 + (interleaved ? 1 : 0);
            uint start = (uint)(_registers[0x14 + b] & 0x7F) << 20;
            uint compare = 0x07FFFFFFu & ~((1u << sizeBits) - 1);
            if (((address ^ start) & compare) != 0)
            {
                return false;
            }
            if (interleaved)
            {
                // Banks 0 and 2 take the even pages, 1 and 3 the odd ones; the interleave bit is
                // A11 for 256K parts and A12 for 1M and 4M parts (p.59-60, p.65).
                int interleaveBit = programmed == Cs4031DramDepth.Deep256K ? 11 : 12;
                if (((address >> interleaveBit) & 1) != (uint)(b & 1))
                {
                    return false;
                }
            }
            int lines = AddressLines(_installed[b]);
            int row = 0;
            int column = 0;
            for (int ma = 0; ma < lines; ma++)
            {
                int rowBit = RowBit(programmed, interleaved, ma);
                if (rowBit >= 0)
                {
                    row |= (int)((address >> rowBit) & 1) << ma;
                }
                // The page base has A10-A2 at 0; those column bits come from the offset in the page.
                column |= (int)((address >> ColumnBit(ma)) & 1) << ma;
            }
            cellBase = ((row << lines) | column) << 2;
            return true;
        }

        // The shadow registers decide whether DRAM may take a cycle between 640K and 1M (p.58).
        // INFERRED: they look at the same address lines as the bank decode (A26-A20 zero), so
        // the 128 MB repeats of that range are shadowed alike.
        private bool ShadowAllows(uint address, bool write)
        {
            uint low = address & 0x07FFFFFFu;
            if (low < 0xA0000 || low > 0xFFFFF)
            {
                return true;
            }
            if (low < 0xC0000)
            {
                int bit = low < 0xB0000 ? 0 : 1;
                return ((_registers[(int)Cs4031Register.VideoShadow] >> bit) & 1) != 0;
            }
            int range = RangeBit(low);
            byte control = _registers[write ? (int)Cs4031Register.ShadowWrite : (int)Cs4031Register.ShadowRead];
            return ((control >> range) & 1) != 0;
        }

        // The bit of registers 19h, 1Ah and 1Bh for an address in C0000-FFFFF: 16 KB ranges in
        // C0000-CFFFF, 64 KB ranges above (p.36-37).
        private static int RangeBit(uint low)
        {
            if (low < 0xD0000)
            {
                return (int)((low - 0xC0000) >> 14);
            }
            return (int)((low - 0xD0000) >> 16) + 4;
        }

        // ROMCS#: the ranges of index 1Bh (on writes only with bit 7), and always the top 64 KB of
        // the space (p.58). INFERRED: the top 64 KB is A31 high with A26-A16 high (A27-A30 are not
        // inputs), and the 1Bh ranges are A31 low with A26-A20 zero.
        private bool IsRomSelected(uint address, bool write)
        {
            if (_rom.Length == 0)
            {
                return false;
            }
            byte romcs = _registers[(int)Cs4031Register.RomcsEnable];
            if (write && (romcs & 0x80) == 0)
            {
                return false;
            }
            if ((address & 0x80000000u) != 0)
            {
                return (address & 0x07FF0000u) == 0x07FF0000u;
            }
            uint low = address & 0x07FFFFFFu;
            if (low < 0xC0000 || low > 0xFFFFF)
            {
                return false;
            }
            return ((romcs >> RangeBit(low)) & 1) != 0;
        }

        // A read the DRAM did not take goes to the ISA bus, which carries A23-A0 (LA23-LA17, SA19-SA0).
        private byte ReadIsa(uint address)
        {
            if (IsRomSelected(address, write: false))
            {
                return _rom[address & (uint)(_rom.Length - 1)];
            }
            uint isa = address & 0x00FFFFFFu;
            if (_isaVideo != null && _isaVideo.IsMappedAddress(isa))
            {
                return _isaVideo.ReadByte(isa);
            }
            return ReadIsaRom(isa);
        }

        private byte ReadIsaRom(uint isa)
        {
            uint offset = isa - _isaRomBase;
            if (offset < (uint)_isaRom.Length)
            {
                return _isaRom[offset];
            }
            // Nothing on the ISA bus answers: the data lines float high.
            return 0xFF;
        }

        private void WriteIsa(uint address, byte value)
        {
            if (IsRomSelected(address, write: true))
            {
                // ROMCS# on a write goes to a flash part; the board's ROM is a plain EPROM,
                // which ignores it.
                return;
            }
            uint isa = address & 0x00FFFFFFu;
            if (_isaVideo != null && _isaVideo.IsMappedAddress(isa))
            {
                _isaVideo.WriteByte(isa, value);
            }
        }
    }
}
