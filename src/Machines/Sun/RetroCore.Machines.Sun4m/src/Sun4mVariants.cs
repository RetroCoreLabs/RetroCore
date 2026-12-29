//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Sun4m
{
    // ── Sun-4m family members as their own catalogue machines ─────────────────
    //
    // Sun4mMachine itself is the OpenBIOS entry (id "sun4m"). The models here pass themselves to
    // their base class, which builds the board from Sun4mMachineConfig:
    //
    //   sun4m-ss4      SPARCstation 4     ss4.bin, on Sun4mMicroSparc2Machine
    //   sun4m-ss10     SPARCstation 10    ss10_v2.25_rom, ss10.bin, ss10-rom.bin (no OpenBIOS)
    //   sun4m-ss20     SPARCstation 20    ss20_v2.25_rom, ss20.bin, ss20-rom.bin (no OpenBIOS)
    //
    // The SS10 and SS20 need the real Sun PROM: their slot is Required and lists no OpenBIOS, so
    // without it the host shows the missing-ROM notice (Ronny's decision of 2026-11-17,
    // Sun4mMachine.PromSlotReport).
    //
    // [Machine] and [MachineRom] are not inherited, so each subclass declares both. The
    // [MediaDirectory] folders are inherited, so every model shares the "Sun4m" folder.

    /// <summary>
    /// Sun SPARCstation 4: microSPARC II at 110 MHz, one SBus slot, TCX frame buffer.
    /// </summary>
    /// <remarks>
    /// Built on <see cref="Sun4mMicroSparc2Machine"/>: the SS4 has the SS5's microSPARC-II, and runs its own
    /// Sun PROM (<c>ss4.bin</c>, 512 KB, "SPARCstation 4" in its banner text), with the board's own
    /// screen, the TCX. The PROM numbers the SBus slots from 0 at 0x30000000, one lower than the
    /// SS5's; the device tree of a real SS4 has the TCX in slot 2, at 0x50000000.
    /// </remarks>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 110_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 4 Emulator",
        Description = "Sun SPARCstation 4, Sun-4m: microSPARC II at 110 MHz, run from the real Sun boot PROM (ss4.bin), with the board's own TCX screen. SunOS 4.1.4 starts from its disk to a login. The first start with empty settings tries the network: press Stop-A and type setenv diag-switch? false once.",
        Id = "sun4m-ss4",
        DisplayName = "Sun SPARCstation 4",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcstation", "ss4" })]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 4 boot PROM (512 KB).",
        Files = new[] { "ss4.bin" })]
    public sealed class Sun4mSS4Machine : Sun4mMicroSparc2Machine, IGraphicsMachine
    {
        private const int TcxSlot = 2;

        private readonly SunTcx _tcx;

        /// <summary>
        /// Constructs a SPARCstation 4 with an empty PROM, for a host that loads <c>ss4.bin</c> afterwards.
        /// </summary>
        public Sun4mSS4Machine() : base(Sun4mMachineVariant.SS4, PlugCards)
        {
            _tcx = ((Sun4mTcxCard)Sbus.Slot(TcxSlot).Card!).Tcx;
        }

        /// <summary>
        /// Constructs a SPARCstation 4 from a boot PROM image.
        /// </summary>
        /// <param name="promImage">
        /// The raw PROM image (<c>ss4.bin</c>); it is placed at physical address <c>0x70000000</c>.
        /// </param>
        public Sun4mSS4Machine(byte[] promImage) : base(Sun4mMachineVariant.SS4, promImage, PlugCards)
        {
            _tcx = ((Sun4mTcxCard)Sbus.Slot(TcxSlot).Card!).Tcx;
        }

        /// <summary>
        /// The screen: the TCX.
        /// </summary>
        public IDisplayChip Display => _tcx;

        private static void PlugCards(Sun4mSbus sbus)
        {
            sbus.Slot(TcxSlot).Plug(new Sun4mTcxCard(Sun4mSbus.SlotBase(TcxSlot), "TCX"));
        }
    }

    /// <summary>
    /// Sun SPARCstation 10: SuperSPARC, up to four CPUs on the MBus, cgfourteen frame buffer (not built).
    /// </summary>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 40_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 10 Emulator",
        Description = "Sun SPARCstation 10, Sun-4m: SuperSPARC at 40 MHz, SRMMU, IOMMU and SLAVIO, 64 MB RAM. Needs the real Sun PROM (ss10_v2.25_rom); without it the machine shows the missing-ROM notice. SunOS 4.1.4 starts from its disk to a login. The board's own screen is not built, so the machine shows its text on Terminal 1 (ttya); type in the Display tab. The first start with empty settings tries the network: press Stop-A and type setenv diag-switch? false once.",
        Id = "sun4m-ss10",
        DisplayName = "Sun SPARCstation 10",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1024,
        ScreenHeight = 768,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcstation", "ss10" })]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 10 PROM (Sun OBP 2.25, ss10_v2.25_rom or ss10.bin).",
        Files = new[] { "ss10_v2.25_rom", "ss10.bin", "ss10-rom.bin" })]
    public sealed class Sun4mSS10Machine : Sun4mMachine
    {
        /// <summary>
        /// Constructs a SPARCstation 10.
        /// </summary>
        public Sun4mSS10Machine() : base(Sun4mMachineVariant.SS10) { }
    }

    /// <summary>
    /// Sun SPARCstation 20: SuperSPARC II, up to four CPUs on the MBus, cgfourteen frame buffer (not built).
    /// </summary>
    /// <remarks>
    /// About the real machine:
    /// https://oldcomputer.info/pc/sun20/index.htm
    /// </remarks>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 50_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation 20 Emulator",
        Description = "Sun SPARCstation 20, Sun-4m: SuperSPARC II at 50 MHz, SRMMU, IOMMU and SLAVIO, 64 MB RAM. Needs the real Sun PROM (ss20_v2.25_rom); without it the machine shows the missing-ROM notice. SunOS 4.1.4 starts from its disk to a login. The board's own screen is not built, so the machine shows its text on Terminal 1 (ttya); type in the Display tab. The first start with empty settings tries the network: press Stop-A and type setenv diag-switch? false once. About the real machine: https://oldcomputer.info/pc/sun20/index.htm",
        Id = "sun4m-ss20",
        DisplayName = "Sun SPARCstation 20",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1024,
        ScreenHeight = 768,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "workstation", "sparcstation", "ss20" })]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation 20 PROM (Sun OBP 2.25, ss20_v2.25_rom or ss20.bin).",
        Files = new[] { "ss20_v2.25_rom", "ss20.bin", "ss20-rom.bin" })]
    public sealed class Sun4mSS20Machine : Sun4mMachine
    {
        /// <summary>
        /// Constructs a SPARCstation 20.
        /// </summary>
        public Sun4mSS20Machine() : base(Sun4mMachineVariant.SS20) { }
    }
}
