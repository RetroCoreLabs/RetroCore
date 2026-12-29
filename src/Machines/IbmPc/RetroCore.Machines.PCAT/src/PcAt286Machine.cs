//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Intel.Keyboard.I8042;
using RetroCore.CPU.Intelx86;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// IBM PC/AT (286-class) machine — an Intel 80286 at 6 MHz over the AT
    /// motherboard chip set. See <see cref="PcAtMachineBase"/> for the wiring.
    /// </summary>
    [Machine(
        CpuClockHz = 6_000_000,
        FolderName = "PCAT",
        WindowTitle = "PC/AT (80286) Emulator",
        Description = "IBM PC/AT-class machine — Intel 80286 CPU, AT peripheral topology (dual cascaded 8259 PIC, 8254 PIT, 8042 keyboard controller, MC146818 clock/CMOS, VGA card, uPD765 floppy, IDE, PC speaker, POST). External BIOS via RomManager.",
        ScreenWidth = 720,
        ScreenHeight = 400,
        XFactor = 1,
        YFactor = 1,
        Id = "pcat286",
        DisplayName = "IBM PC/AT (80286)",
        Family = "x86",
        Vendor = "IBM-compatible",
        Mouse = MouseType.MicrosoftSerial,
        Tags = new[] { "pc", "at", "80286", "286", "x86", "1984" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "System BIOS ROM (AT BIOS image)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images (.img, .ima, .dsk)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images (.img, .vhd)")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "CD-ROM images (.iso, .cue)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "DOS programs (.com, .exe, .bat)")]
    // Memory above 1 MB. The 80286 has 24 address lines (16 MB in all), so an AT can hold up
    // to 15 MB above 1 MB. Default 4096 KB, so the MINIX 1.44 MB floppy can put its root file
    // system in a RAM disk (decided 2026-11-02; 1024 KB was the earlier default).
    [MachineOption(Name = "ext-ram", Default = "4096", Kind = MachineOptionKind.Int, Min = 0, Max = 15232,
        Description = "Memory above 1 MB, in KB (0 to 15232; the 80286 has 24 address lines and the BIOS copy sits at the top of its 16 MB). Changing it resets the machine.")]
    // ── ROM manifest (resolved by the generic RomManager at construction) ──
    // The BIOS is NOT required: a missing file leaves the BIOS region empty so the
    // machine still constructs + runs (it just does not POST). No embedded BIOS.
    // IMPORTANT: there is NO legally-clean open 286 AT BIOS — SeaBIOS/Bochs BIOS are
    // 386+ only and will NOT POST on a 286 (16-bit CPU faults on 32-bit code). The
    // 286 needs a real/clone AT BIOS (e.g. IBM 5170 / Award / AMI, copyright-encumbered)
    // supplied by the user. Standard AT BIOSes are preferred, the Award 286 first because it
    // POSTs the furthest (all device tests + protected mode + extended memory; it then stops
    // at the CPU processor-exception test — the pending 286 protected-mode work).
    //
    // IMPORTANT: the SysVue / FOSCO ROMs (atbios.rom, openat.rom) are deliberately NOT listed.
    // SysVue is a special diagnostic / PCMCIA-boot BIOS: it fully POSTs but then drops to its
    // own "SysVue)" monitor instead of booting a disk (its boot-sector read is malformed —
    // N=0/EOT=0 — so the 0xAA55 signature never loads). It also can't take a VGA option ROM
    // (see the vgabios note below). It is NOT a general-purpose AT BIOS, so it must not be the
    // auto-resolved default. If you want to run SysVue explicitly, point a roms.override.json
    // "bios" entry at atbios.rom.
    [MachineRom("bios",
        Required = false,
        Description = "BIOS of a 286 AT board (Award, IBM 5170 or AMI). atbios.rom and openat.rom are not looked at: that BIOS starts no disk.",
        Files = new[] { "sweep_award286.rom", "award286.rom", "award.bin", "ibm5170_15NOV85.rom", "ibm5170_10JUN85.rom", "ibm5170.rom", "ami286.rom", "bios.rom", "BIOS.ROM" },
        Sizes = new[] { 8192, 16384, 32768, 65536, 131072 },
        TestedMd5 = "44e1dfa456043bed47a1a2907bd3bfee")]
    // The 286 deliberately does NOT declare a vgabios slot — VERIFIED (2026-06-27,
    // PcAtVgaDiagnosticTests.Diag_286_vgabios_init): installing the VGA option ROM at
    // 0xC0000 broke the (then-default) SysVue POST, and standard AT BIOSes that DO the
    // C0000 video-BIOS handoff derail at 286 protected-mode entry (pending CPU work). So 286
    // VGA *detection* is not achievable today; the VGA card instead powers up
    // CGA-text-compatible (font pre-loaded into plane 2) and the system BIOS drives it as CGA.
    // The VGA BIOS belongs only to the 386 variant.
    [MachineHelp("Pcat", "Pc")]
    public sealed class PcAt286Machine : PcAtMachineBase
    {
        /// <summary>Intel 80286 AT clock — 6 MHz (original IBM 5170).</summary>
        private const int Cpu286ClockHz = 6_000_000;

        /// <summary>Default extended RAM above 1 MB — 4096 KB (4 MB; 640K + 4096K = 4736K). The <c>ext-ram</c> option changes it.</summary>
        private const int Ext286RamKb = 4096;

        /// <summary>Reset-vector alias top for the 286 — the top of the 24-bit (16 MB) space.</summary>
        private const uint ResetAliasTop286 = 0xFFFFFF;

        /// <summary>
        /// Parameterless constructor required by reflection-based machine discovery.
        /// Builds an 80286 AT.
        /// </summary>
        public PcAt286Machine()
            : base(CpuLevel.Intel80286, Cpu286ClockHz, Ext286RamKb, ResetAliasTop286)
        {
            // The keyboard is the IBM 84-key AT keyboard. This is a choice: the machine stands
            // for the IBM AT of 1984-85, whose keyboard was the 84-key one (the 101-key
            // Enhanced keyboard came with the 1986 models; not checked here against an IBM
            // sales document). Its commands are in the IBM PC AT Technical Reference 6183355 (March 1986),
            // chapter 4, "84-Key Keyboard", pages 4-7 to 4-11: F2 (Read ID), F0 and F7-FD
            // are no-operation commands there, answered with ACK only.
            KeyboardController.KeyboardModel = AtKeyboardModel.IbmAt84Key;
            // The 6 MHz 80286 is the IBM AT's own: its port accesses take the AT's wait states
            // (IBM PC AT Technical Reference, March 1984, p.1-7).
            UseIbmAtIoBusTiming();
        }
    }
}
