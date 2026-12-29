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
    // [Machine] and [MachineRom] are not inherited, so the subclass declares both. The
    // [MediaDirectory] folders are inherited, so both models share the "Sun2" folder: the PROMs
    // sit together in its ROMs folder and each model picks its own by name.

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
        Description = "Sun-2/50, VMEbus desktop: 10 MHz MC68010, Sun-2 MMU, black-and-white screen. Does not start: it stops early in the self test of its boot ROM.",
        Id = "sun2-50",
        DisplayName = "Sun-2/50 (does not boot)",
        Family = "MC68K",
        Vendor = "Sun Microsystems",
        ScreenWidth = 1152,
        ScreenHeight = 900,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "sun", "sun-2", "mc68010", "workstation", "vmebus", "sun2-50" })]
    // The boot PROM is REQUIRED and there are no bytes of it in the code. With no good file the
    // PROM is empty, the slot is reported missing in the ROM report, and the host tells the user
    // which file to put where.
    [MachineRom(PromSlot, Required = true,
        Description = "Sun-2/50 VMEbus boot PROM, Rev Q (Sun2_vme_bootrom.bin, 32 KB).",
        Files = new[] { VmePromFilename },
        Sizes = new[] { 32768 },
        Md5 = new[] { "7c3c88f21e215bb41c88abd8b70e2d9e" })]
    // The /50 has no SCSI board here (see the board set-up in Sun2Machine), so nothing can use the disk,
    // tape and CD folders its base class declares.
    [NoMediaDirectory(MachineMediaType.HardDisks)]
    [NoMediaDirectory(MachineMediaType.Tapes)]
    [NoMediaDirectory(MachineMediaType.OpticalDisks)]
    public sealed class Sun2Model50Machine : Sun2Machine
    {
        /// <summary>
        /// Constructs a Sun-2/50.
        /// </summary>
        public Sun2Model50Machine() : base(Sun2MachineVariant.Sun2_50) { }
    }
}
