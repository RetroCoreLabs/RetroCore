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
    /// <summary>
    /// SPARCstation LX (Sun 4/30), run from the real Sun boot PROM: the microSPARC board with the GX and the DBRI on it.
    /// </summary>
    /// <remarks>
    /// Where the two cards answer is in the physical map of <see cref="Sun4mMicroSparcMachine"/>.
    /// </remarks>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 50_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCstation LX Emulator (bring-up)",
        Description = "Sun SPARCstation LX (4/30), Sun-4m: 50 MHz microSPARC-I with its own MMU, run from the real Sun boot PROM (lx.bin). Bring-up: the PROM runs into OpenBoot; the console is ttya. See TODO.md.",
        Id = "sun4m-lx",
        DisplayName = "Sun SPARCstation LX",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "microsparc", "workstation", "sparcstation" },
        // Mouse Systems 5-byte serial mouse on SCC0 channel B, the same keyboard/mouse SCC as the
        // other Sun machines (see Sun4mSlavio).
        Mouse = MouseType.SunMouseSystems)]
    [MachineRom("prom", Required = true,
        Description = "SPARCstation LX boot PROM (256 KB).",
        Files = new[] { "lx.bin" })]
    public sealed class Sun4mLxMachine : Sun4mMicroSparcMachine, IGraphicsMachine
    {
        // The SBus slots of the on-board devices: the GX in slot 3 (0x60000000), the DBRI in slot 2 (0x50000000).
        private const int GxSlot = 3;
        private const int DbriSlot = 2;

        // 2 MB: the LX GX has 1 MB on the board and 1 MB more with the optional VSIMM
        // (SPARCstation LX specification). The VSIMM is fitted, because lx.bin's driver probes
        // for it at slot 3 + 0x900000 and what an empty VSIMM slot answers is not documented.
        private const uint GxVramBytes = 0x0020_0000u;

        private readonly SunCgSix _gx;
        private readonly SunDbri _dbri;

        /// <summary>
        /// Builds an LX with an empty (all 0xFF) PROM, for a host that loads <c>lx.bin</c> afterwards.
        /// </summary>
        public Sun4mLxMachine() : base(Sun4mMachineVariant.LX, PlugCards)
        {
            _gx = ((Sun4mGxCard)Sbus.Slot(GxSlot).Card!).Gx;
            _dbri = ((Sun4mDbriCard)Sbus.Slot(DbriSlot).Card!).Dbri;
        }

        /// <summary>
        /// Builds an LX from a boot PROM image.
        /// </summary>
        /// <param name="promImage">
        /// The raw PROM image; it is placed at physical address <c>0x70000000</c>.
        /// </param>
        public Sun4mLxMachine(byte[] promImage) : base(Sun4mMachineVariant.LX, promImage, PlugCards)
        {
            _gx = ((Sun4mGxCard)Sbus.Slot(GxSlot).Card!).Gx;
            _dbri = ((Sun4mDbriCard)Sbus.Slot(DbriSlot).Card!).Dbri;
        }

        /// <summary>
        /// The on-board GX framebuffer (a cgsix) in SBus slot 3 at <c>0x60000000</c>.
        /// </summary>
        public SunCgSix Gx => _gx;

        /// <summary>
        /// The screen: the on-board GX.
        /// </summary>
        public IDisplayChip Display => _gx;

        /// <summary>
        /// The on-board DBRI in SBus slot 2: registers at <c>0x50010000</c>, ID code at <c>0x50001000</c>.
        /// </summary>
        public SunDbri Dbri => _dbri;

        private static void PlugCards(Sun4mSbus sbus)
        {
            sbus.Slot(GxSlot).Plug(new Sun4mGxCard(Sun4mSbus.SlotBase(GxSlot), GxVramBytes, "On-board GX"));
            sbus.Slot(DbriSlot).Plug(new Sun4mDbriCard(Sun4mSbus.SlotBase(DbriSlot), "On-board DBRI"));
        }
    }
}
