//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Sun2
{
    // ── Sun-2 family members as their own catalogue machines ──────────────────
    //
    // Same unsealed-base plus thin-sealed-subclass pattern as the Sun-4c and Sun-4m variants.
    // Sun2Machine itself is the Sun-2/120 entry (id "sun2"). The subclass below pins the Sun-2/50
    // and passes it to the base constructor, which loads the VME boot PROM (Sun2_vme_bootrom.bin).
    //
    // The /50 does not boot: it stalls early in POST (TODO.md, README.md "Sun-2/50 - not working,
    // deprioritised"). It is in the catalogue so it can be started and looked at, and its name and
    // description say it does not boot.
    //
    // [Machine] is not inherited, so the subclass declares it. The [MediaDirectory] folders are
    // inherited, so both models share the "Sun2" folder.

    /// <summary>
    /// Sun-2/50: MC68010 at 10 MHz, VMEbus desktop. Does not boot yet.
    /// </summary>
    [Machine(
        // The Sun abort key, shown in a host's window title (text kept beside the key mapping).
        KeyHints = new[] { RetroCore.Chips.Sun.SunKeyboardMapper.AbortKeyHint },
        // F11 is the Sun L1 (Stop) key: a host window gives it to the machine and keeps it off full screen.
        ClaimedHostKeys = new[] { RetroCore.Abstractions.Input.HostKey.F11 },
        CpuClockHz = 10_000_000,
        FolderName = "Sun2",
        WindowTitle = "Sun-2/50 Workstation Emulator (does not boot)",
        Description = "Sun-2/50, VMEbus desktop: MC68010 at 10 MHz, Sun-2 MMU, bwtwo console. DOES NOT BOOT: stalls early in POST; deprioritised, see the Sun-2 TODO.md. Needs Sun2_vme_bootrom.bin.",
        Id = "sun2-50",
        DisplayName = "Sun-2/50 (does not boot)",
        Family = "MC68K",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-2", "mc68010", "workstation", "vmebus", "sun2-50" })]
    public sealed class Sun2Model50Machine : Sun2Machine
    {
        /// <summary>
        /// Constructs a Sun-2/50.
        /// </summary>
        public Sun2Model50Machine() : base(Sun2MachineVariant.Sun2_50) { }
    }
}
