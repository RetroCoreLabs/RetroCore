//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.BBCMicro
{
    // ── BBC Micro family members as unique catalogue machines ──────────────────
    //
    // Each member of the family is its own [Machine] entry, following the same
    // unsealed-base + thin-sealed-subclass pattern ZX Spectrum and CoCo use. The
    // base class BBCMicroMachine is itself the Model B entry (id "bbcmicro"); the
    // subclasses below pin the other ids and pass their variant id to the base
    // constructor, which does all the wiring.
    //
    //   bbcmicro          Model B        — fully wired (the base class, 32 KB)
    //   bbcmicroa         Model A        — fully wired (16 KB, derived from Model B)
    //   bbcmicrobplus64   Model B+ 64K   — fully wired (shadow + private RAM paging)
    //   bbcmicrobplus128  Model B+ 128K  — fully wired (+ 4 sideways-RAM banks)
    //   bbcmaster128      Master 128     — fully wired (CMOS 65C02 + ACCCON + CMOS/RTC)
    //
    // Every variant boots its real ROMs: the B+ models the B+ MOS ("Acorn OS 64K"),
    // the Master MOS 3.20 ("Acorn MOS"). The distinguishing hardware lives in
    // BbcBPlusMemory (B+ shadow + private + sideways RAM) and BbcMasterMemory +
    // BbcMasterCmosRtc (Master ACCCON shadow/Hazel paging + HD146818 CMOS/RTC). ROMs +
    // media folders are shared via the "BBCMicro" folder.

    /// <summary>
    /// Acorn BBC Micro Model A (1981) — the entry-level machine: 16 KB RAM and no
    /// user-port VIA. Fully wired (derived from Model B with the smaller RAM).
    /// </summary>
    [Machine(
        CpuClockHz = 2_000_000,
        Id = "bbcmicroa",
        DisplayName = "BBC Micro Model A",
        FolderName = "BBCMicro",
        WindowTitle = "BBC Micro Model A Emulator",
        Description = "Acorn BBC Micro Model A (1981). MOS6502 @ 2 MHz, 16 KB RAM, MODE 7 teletext, 16 sideways ROM slots. The cut-down sibling of the Model B.",
        Family = "6502",
        Vendor = "Acorn Computers",
        ScreenWidth = 640, ScreenHeight = 500,
        XFactor = 1, YFactor = 1,
        Tags = new[] { "acorn", "bbc", "mos6502", "8-bit", "british", "mode7", "model-a" })]
    // The same ROMs as the Model B; [MachineRom] is Inherited=false.
    [MachineRom("os", Required = true,
        Description = "BBC Micro OS ROM (16 KB) — OS 1.20.",
        Files = new[] { "os12.rom", "OS12.ROM", "os-1.20.rom", "bbc_os.rom", "OS120.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "0a59a5ba15fe8557b5f7fee32bbd393a")]
    [MachineRom("basic", Required = true,
        Description = "BBC BASIC ROM (16 KB) — BASIC II. Loaded into the highest-priority language slot.",
        Files = new[] { "basic2.rom", "BASIC2.ROM", "basic.rom", "Basic2.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "2cc67be4624df4dc66617742571a8e3d")]
    [MachineRom("dfs", Required = false,
        Description = "Acorn 1770 DFS ROM (16 KB) — DFS 2.x for the WD1770 disc interface.",
        Files = new[] { "dfs.rom", "DFS.ROM", "dfs226.rom", "DNFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "f083f49d6fe66344c650d7e74249cb96")]
    [MachineRom("adfs", Required = false,
        Description = "Acorn ADFS ROM (16 KB) — Advanced Disc Filing System.",
        Files = new[] { "adfs.rom", "ADFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "ca5b3d96db9756f70f06e69401f286f5")]
    [MachineRom("anfs", Required = false,
        Description = "Acorn ANFS ROM (16 KB) — Advanced Network Filing System. NOTE: ANFS 4.x is a Master-128-era ROM and de-registers itself on a Model B; use the 'nfs' slot (DNFS) for Model B Econet.",
        Files = new[] { "anfs421.rom", "ANFS421.ROM", "anfs.rom", "ANFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "03371d224a8f048c129335682434d025")]
    [MachineRom("nfs", Required = false,
        Description = "Acorn DNFS / NFS ROM (16 KB) — the Model B Econet client (DFS + NET, *NET / *I AM).",
        Files = new[] { "dnfs.rom", "DNFS.rom", "DNFS_8271_reference.rom", "nfs.rom", "NFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "5daed103918277e2065dd7e8d23e57a5")]
    [MachineHelp("Bbc")]
    public sealed class BbcModelAMachine : BBCMicroMachine
    {
        /// <summary>
        /// Constructs a Model A BBC Micro.
        /// </summary>
        public BbcModelAMachine() : base("a") { }
    }

    /// <summary>
    /// Acorn BBC Micro Model B+ 64K (1985) — 64 KB with shadow-screen paging.
    /// </summary>
    /// <remarks>
    /// The B+ runs the B+ MOS (<c>bpos.rom</c>) and adds 20 KB of paged RAM over the
    /// Model B: a 12 KB shadow screen bank (selected by the <c>$FE34</c> shadow bit)
    /// and 12 KB of private filing-system RAM at <c>$8000-$AFFF</c> (selected by
    /// ROMSEL bit 7). The paging lives in <see cref="BbcBPlusMemory"/>.
    /// [MachineRom] is Inherited=false, so the B+ re-declares its own ROM set here
    /// (B+ MOS instead of OS 1.20); [MediaDirectory] is Inherited=true.
    /// </remarks>
    [Machine(
        CpuClockHz = 2_000_000,
        Id = "bbcmicrobplus64",
        DisplayName = "BBC Micro Model B+ 64K",
        FolderName = "BBCMicro",
        WindowTitle = "BBC Micro Model B+ 64K Emulator",
        Description = "Acorn BBC Micro Model B+ 64K (1985) — Model B plus 12 KB of shadow screen RAM and 12 KB of private RAM, paged by the $FE34 shadow control and ROMSEL bit 7. Runs the B+ MOS.",
        Family = "6502",
        Vendor = "Acorn Computers",
        ScreenWidth = 640, ScreenHeight = 500,
        XFactor = 1, YFactor = 1,
        Tags = new[] { "acorn", "bbc", "mos6502", "8-bit", "british", "mode7", "model-b-plus" })]
    [MachineRom("os", Required = true,
        Description = "BBC Micro B+ MOS ROM (16 KB) — the Model B+ operating system (OS 2.x).",
        Files = new[] { "bpos.rom", "B+MOS.rom", "bplus_mos.rom", "BPOS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "978370cc7ab8589a137ada34388a6e32")]
    [MachineRom("basic", Required = true,
        Description = "BBC BASIC ROM (16 KB) — BASIC II. Loaded into the highest-priority language slot.",
        Files = new[] { "basic2.rom", "BASIC2.ROM", "basic.rom", "Basic2.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "2cc67be4624df4dc66617742571a8e3d")]
    [MachineRom("dfs", Required = false,
        Description = "Acorn 1770 DFS ROM (16 KB) — the B+ uses WDFS / DFS 2.26 for the WD1770 disc interface.",
        Files = new[] { "dfs226_bplus.rom", "wdfs_1770_dfs.rom", "wdfs.rom", "dfs.rom", "DFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "f083f49d6fe66344c650d7e74249cb96")]
    [MachineRom("adfs", Required = false,
        Description = "Acorn ADFS ROM (16 KB) — Advanced Disc Filing System (ADFS 1.30 on the B+).",
        Files = new[] { "adfs130_bplus.rom", "adfs.rom", "ADFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "831ee90ac5d49ba5507252faf0c12536")]
    [MachineHelp("Bbc")]
    public sealed class BbcModelBPlus64Machine : BBCMicroMachine
    {
        /// <summary>
        /// Constructs a Model B+ 64K BBC Micro.
        /// </summary>
        public BbcModelBPlus64Machine() : base("b+64") { }
    }

    /// <summary>
    /// Acorn BBC Micro Model B+ 128K (1985) — the B+ 64K plus 64 KB of sideways RAM.
    /// </summary>
    /// <remarks>
    /// Everything the B+ 64K has (shadow + private RAM paging via
    /// <see cref="BbcBPlusMemory"/>) plus four writable 16 KB sideways-RAM banks at
    /// ROM numbers 0, 1, 12 and 13 (Acorn Application Note 030, page 3), selectable through ROMSEL and
    /// loadable with <c>*SRLOAD</c>. Shares the B+ MOS ROM set.
    /// </remarks>
    [Machine(
        CpuClockHz = 2_000_000,
        Id = "bbcmicrobplus128",
        DisplayName = "BBC Micro Model B+ 128K",
        FolderName = "BBCMicro",
        WindowTitle = "BBC Micro Model B+ 128K Emulator",
        Description = "Acorn BBC Micro Model B+ 128K (1985) — the B+ 64K plus four writable 16 KB sideways-RAM banks (sockets 0, 1, 12, 13), selectable via ROMSEL and loadable with *SRLOAD. Runs the B+ MOS.",
        Family = "6502",
        Vendor = "Acorn Computers",
        ScreenWidth = 640, ScreenHeight = 500,
        XFactor = 1, YFactor = 1,
        Tags = new[] { "acorn", "bbc", "mos6502", "8-bit", "british", "mode7", "model-b-plus", "sideways-ram" })]
    [MachineRom("os", Required = true,
        Description = "BBC Micro B+ MOS ROM (16 KB) — the Model B+ operating system (OS 2.x).",
        Files = new[] { "bpos.rom", "B+MOS.rom", "bplus_mos.rom", "BPOS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "978370cc7ab8589a137ada34388a6e32")]
    [MachineRom("basic", Required = true,
        Description = "BBC BASIC ROM (16 KB) — BASIC II. Loaded into the highest-priority language slot.",
        Files = new[] { "basic2.rom", "BASIC2.ROM", "basic.rom", "Basic2.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "2cc67be4624df4dc66617742571a8e3d")]
    [MachineRom("dfs", Required = false,
        Description = "Acorn 1770 DFS ROM (16 KB) — the B+ uses WDFS / DFS 2.26 for the WD1770 disc interface.",
        Files = new[] { "dfs226_bplus.rom", "wdfs_1770_dfs.rom", "wdfs.rom", "dfs.rom", "DFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "f083f49d6fe66344c650d7e74249cb96")]
    [MachineRom("adfs", Required = false,
        Description = "Acorn ADFS ROM (16 KB) — Advanced Disc Filing System (ADFS 1.30 on the B+).",
        Files = new[] { "adfs130_bplus.rom", "adfs.rom", "ADFS.ROM" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "831ee90ac5d49ba5507252faf0c12536")]
    [MachineHelp("Bbc")]
    public sealed class BbcModelBPlus128Machine : BBCMicroMachine
    {
        /// <summary>
        /// Constructs a Model B+ 128K BBC Micro.
        /// </summary>
        public BbcModelBPlus128Machine() : base("b+128") { }
    }

    /// <summary>
    /// Acorn BBC Master 128 (1986) — 65C02, 128 KB, MOS 3.20, ACCCON paging, integral
    /// ADFS + Terminal/Edit/View ROMs, battery-backed CMOS RAM + real-time clock.
    /// </summary>
    /// <remarks>
    /// Boots the real MOS 3.20 to the "Acorn MOS" MODE 7 banner. Uses the CMOS 65C02,
    /// the integral ROM set at the Acorn bank layout (Terminal 15 / View 14 / ADFS 13 /
    /// BASIC IV 12 / Edit 11 / ViewSheet 10 / DFS 9 / ANFS 8, sideways RAM 4-7), the
    /// Master memory map (<see cref="BbcMasterMemory"/>: ACCCON shadow + Hazel
    /// filing-system RAM + ANDY private RAM), and the HD146818 CMOS/RTC
    /// (<see cref="BbcMasterCmosRtc"/>) bit-banged through the system VIA for the
    /// *CONFIGURE defaults. The start-up settings the user can choose are RetroCore's:
    /// DFS, small letters with SHIFT, a loud bell and the parallel printer, where Acorn
    /// delivered ADFS, CAPS, a quiet bell and no printer (<see cref="BbcMasterStartSettings"/>).
    /// </remarks>
    [Machine(
        CpuClockHz = 2_000_000,
        Id = "bbcmaster128",
        DisplayName = "BBC Master 128",
        FolderName = "BBCMicro",
        WindowTitle = "BBC Master 128 Emulator",
        Description = "Acorn BBC Master 128 (1986) — 65C02 @ 2 MHz, 128 KB, MOS 3.20, ACCCON shadow + Hazel paging, integral ADFS + View/Edit/Terminal ROMs, battery-backed CMOS RAM + RTC. Boots MOS 3.20 + BASIC IV to the 'Acorn MOS' banner.",
        Family = "6502",
        Vendor = "Acorn Computers",
        ScreenWidth = 640, ScreenHeight = 500,
        XFactor = 1, YFactor = 1,
        Tags = new[] { "acorn", "bbc", "master", "mos65c02", "8-bit", "british", "mode7", "128k" })]
    [MachineRom("os", Required = true,
        Description = "BBC Master 128 MOS ROM (16 KB) — MOS 3.20.",
        Files = new[] { "mos320_master.rom", "mos320.rom", "MOS.rom", "mos.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "9087f772447038a00178488b3591347b")]
    [MachineRom("basic", Required = true,
        Description = "BBC BASIC IV ROM (16 KB) — the Master's integral language.",
        Files = new[] { "basic4_master.rom", "basic4.rom", "BASIC4.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "63a6f43cbf491533cb03ceca2d2728d4")]
    [MachineRom("dfs", Required = false,
        Description = "Acorn 1770 DFS ROM (16 KB) — the Master's integral DFS (accesses the 1770 at $FE24/$FE28).",
        Files = new[] { "dfs_master.rom", "DFS.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "865a0f7a5d6f10f48798801bf514d761")]
    [MachineRom("adfs", Required = false,
        Description = "Acorn ADFS ROM (16 KB) — the Master's integral Advanced Disc Filing System.",
        Files = new[] { "adfs_master.rom", "ADFS.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "10f08b255d6a6e3e888631946b628f1a")]
    [MachineRom("terminal", Required = false,
        Description = "Acorn Terminal ROM (16 KB) — the Master's integral serial-terminal emulator (sideways bank 15).",
        Files = new[] { "terminal_master.rom", "Terminal.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "7e053353b78b4631c274280931d96f02")]
    [MachineRom("view", Required = false,
        Description = "Acornsoft View ROM (16 KB) — the Master's integral word processor (sideways bank 14).",
        Files = new[] { "view_master.rom", "View.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "178d09285727d596f8863f94a2fc8dad")]
    [MachineRom("edit", Required = false,
        Description = "Acornsoft Edit ROM (16 KB) — the Master's integral text editor (sideways bank 11).",
        Files = new[] { "edit_master.rom", "Edit.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "cb3d762eaab6130d1360e1ac575589de")]
    [MachineRom("viewsheet", Required = false,
        Description = "Acornsoft ViewSheet ROM (16 KB) — the Master's integral spreadsheet (sideways bank 10).",
        Files = new[] { "viewsheet_master.rom", "ViewSheet.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "7d5a80a8ce929d0a0f6ca8626cb9f436")]
    [MachineRom("anfs", Required = false,
        Description = "Acorn ANFS ROM (16 KB) — the Master's Advanced Network Filing System (sideways bank 8).",
        Files = new[] { "anfs425_master.rom", "anfs421.rom", "ANFS.rom" },
        Sizes = new[] { 0x4000 },
        TestedMd5 = "306cb8ff6622dbfc79dc487ac4e407e1")]
    // The start-up settings, kept in the battery memory. BbcMasterStartSettings has their places, the
    // defaults Acorn chose, and what happens to a change made with *CONFIGURE.
    [MachineOption(Tab = MachineOptionTab.Media, Name = BbcMasterStartSettings.DiskSystem, Default = "dfs",
        Values = BbcMasterStartSettings.DiskSystemValues, ValueLabels = "dfs=DFS|adfs=ADFS",
        ValueDescriptions = "dfs=The simple one. Most game disks need it (.ssd and .dsd files).|adfs=The one with folders (.adf and .adl files).",
        Description = "The disk system the machine starts with. Typing *DISC or *ADFS changes it until the next start.")]
    [MachineOption(Tab = MachineOptionTab.Media, Name = BbcMasterStartSettings.StartFromDisk, Kind = MachineOptionKind.Bool, Default = "off",
        Values = BbcMasterStartSettings.OnOffValues,
        Description = "Run the start file (!BOOT) of the disk in the drive when the machine starts.")]
    [MachineOption(Name = BbcMasterStartSettings.Capitals, Default = "shift-small",
        Values = BbcMasterStartSettings.CapitalsValues,
        ValueLabels = "shift-small=Capitals, small letters with SHIFT|on=Capitals only|off=Small letters, capitals with SHIFT",
        Description = "What the letter keys give when the machine starts. BASIC needs capitals. The CAPS LOCK key changes it.")]
    [MachineOption(Name = BbcMasterStartSettings.Bell, Default = "loud",
        Values = BbcMasterStartSettings.BellValues, ValueLabels = "loud=Loud|quiet=Quiet",
        Description = "How loud the beep of the machine is.")]
    [MachineOption(Name = BbcMasterStartSettings.ScreenMode, Default = "7",
        Values = BbcMasterStartSettings.ScreenModeValues,
        ValueLabels = "0=0: 80 x 32 text, 2 colours|1=1: 40 x 32 text, 4 colours|2=2: 20 x 32 text, 16 colours|3=3: 80 x 25 text, 2 colours"
            + "|4=4: 40 x 32 text, 2 colours|5=5: 20 x 32 text, 4 colours|6=6: 40 x 25 text, 2 colours|7=7: 40 x 25 teletext"
            + "|128=128: as 0, more memory free|129=129: as 1, more memory free|130=130: as 2, more memory free|131=131: as 3, more memory free"
            + "|132=132: as 4, more memory free|133=133: as 5, more memory free|134=134: as 6, more memory free|135=135: as 7, more memory free",
        Description = "The screen mode the machine starts in. The modes from 128 keep the picture in a memory of its own, which leaves more for programs.")]
    [MachineOption(Name = BbcMasterStartSettings.Interlace, Kind = MachineOptionKind.Bool, Default = "on",
        Values = BbcMasterStartSettings.OnOffValues,
        Description = "Send the picture as two half pictures with the lines of one between those of the other, as television does.")]
    [MachineOption(Name = BbcMasterStartSettings.SecondProcessor, Kind = MachineOptionKind.Bool, Default = "on",
        Values = BbcMasterStartSettings.OnOffValues,
        Description = "Use a second processor when there is one. RetroCore has none for this machine, so it starts the same with on and off.")]
    [MachineOption(Tab = MachineOptionTab.Printers, Name = BbcMasterStartSettings.Printer, Default = "parallel",
        Values = BbcMasterStartSettings.PrinterValues,
        ValueLabels = "none=No printer|parallel=Parallel port|serial=Serial port|user=A program of your own|network=Network printer",
        ValueDescriptions = "none=What is printed is thrown away.|parallel=The printer set up on this page.|serial=RetroCore has nothing on this port."
            + "|user=For a printer driver you load yourself.|network=A printer on the Econet network.",
        Description = "Where the machine sends what it prints.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = BbcMasterStartSettings.SerialSpeed, Default = "1200",
        Values = BbcMasterStartSettings.SerialSpeedValues,
        Description = "The speed of the serial port, in bits per second. RetroCore has nothing on this port yet.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = BbcMasterStartSettings.SerialFormat, Default = "8n1",
        Values = BbcMasterStartSettings.SerialFormatValues,
        ValueLabels = "7e2=7 bits, even parity, 2 stop bits|7o2=7 bits, odd parity, 2 stop bits|7e1=7 bits, even parity, 1 stop bit|7o1=7 bits, odd parity, 1 stop bit"
            + "|8n2=8 bits, no parity, 2 stop bits|8n1=8 bits, no parity, 1 stop bit|8e1=8 bits, even parity, 1 stop bit|8o1=8 bits, odd parity, 1 stop bit",
        Description = "How the serial port sends a character. RetroCore has nothing on this port yet.")]
    [MachineHelp("Bbc")]
    public sealed class BbcMaster128Machine : BBCMicroMachine
    {
        /// <summary>
        /// Constructs a Master 128 BBC Micro (best-effort until the Master hardware lands).
        /// </summary>
        public BbcMaster128Machine() : base("master") { }
    }
}
