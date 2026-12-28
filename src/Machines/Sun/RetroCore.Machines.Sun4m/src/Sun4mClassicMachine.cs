//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// Sun SPARCclassic, run from the real Sun boot PROM: the microSPARC board without on-board cards built yet.
    /// </summary>
    /// <remarks>
    /// The board, from the SPARCclassic Engine OEM Technical Manual 801-3137-10, Part One, April 1993:
    ///  - the LX's microSPARC, 89C100, 89C105, memory banks and address map (chapters 4 and 5, Figures 6-2 to 6-4).
    ///  - SBus slots 0 and 1 take a card, slot 2 is not used (Table 5-1).
    ///  - NOT BUILT: the CG3 video in slot 3 (Table 5-1), 1 MB, 1152 x 900. <c>SunCgThree</c> does not have the real
    ///    card's registers (BUGS.md), so the slot is empty and the console is ttya.
    ///  - NOT BUILT: the Am79C30A audio chip at <c>0x71300000</c> (page 4-3 and Figure 6-3). The manual does not
    ///    say which interrupt it uses.
    /// There is no dump of its boot PROM (<c>classic.bin</c>) here, so nothing has run on this model.
    /// </remarks>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 50_000_000,
        FolderName = "Sun4m",
        WindowTitle = "SPARCclassic Emulator (WIP)",
        Description = "Sun SPARCclassic, Sun-4m: 50 MHz microSPARC-I with its own MMU, 32 MB RAM. Needs the real Sun boot PROM (classic.bin), which has not been found yet; without it the machine shows the missing-ROM notice. WORK IN PROGRESS: no screen yet, the console is ttya. See TODO.md.",
        Id = "sun4m-classic",
        DisplayName = "Sun SPARCclassic (WIP)",
        Family = "SPARC",
        Vendor = "Sun Microsystems",
        Tags = new[] { "sun", "sun-4m", "sparc", "v8", "microsparc", "workstation", "sparcclassic", "classic", "wip" },
        Mouse = MouseType.SunMouseSystems)]
    [MachineRom("prom", Required = true,
        Description = "SPARCclassic boot PROM (256 KB).",
        Files = new[] { "classic.bin" })]
    public sealed class Sun4mClassicMachine : Sun4mMicroSparcMachine
    {
        /// <summary>
        /// Builds a SPARCclassic with an empty (all 0xFF) PROM, for a host that loads <c>classic.bin</c> afterwards.
        /// </summary>
        public Sun4mClassicMachine() : base(Sun4mMachineVariant.Classic, PlugCards)
        {
        }

        /// <summary>
        /// Builds a SPARCclassic from a boot PROM image.
        /// </summary>
        /// <param name="promImage">
        /// The raw PROM image; it is placed at physical address <c>0x70000000</c>.
        /// </param>
        public Sun4mClassicMachine(byte[] promImage) : base(Sun4mMachineVariant.Classic, promImage, PlugCards)
        {
        }

        // Slot 3 stays empty until the CG3 is built; slot 2 is not used on this board.
        private static void PlugCards(Sun4mSbus sbus)
        {
        }
    }
}
