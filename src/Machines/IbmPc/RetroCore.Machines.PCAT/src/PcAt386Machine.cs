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
    /// IBM PC/AT-class (386-class) machine — an Intel 80386 (16 MHz class) over the AT
    /// motherboard chip set. See <see cref="PcAtMachineBase"/> for the wiring.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is a faithful 386: no <c>CPUID</c>. The LGPL Bochs rombios executes <c>CPUID</c>
    /// unconditionally and therefore cannot POST here (measured 2026-09-06: it stops at
    /// <c>0F A2</c> at 0010:000E2ADC with #UD). That BIOS belongs to <see cref="PcAt486Machine"/>.
    /// The 386 pairs with a real/clone 386 AT BIOS supplied by the user (see the ROM list).
    /// </para>
    /// <para>
    /// The clock is the 16 MHz crystal of a 386DX AT board. Since 2026-11-09 the run loop
    /// moves the chips by each instruction's clock count (see <c>PcAtMachineBase.Run</c>), so
    /// this is a real clock in Hz. Until then the loop gave one tick per instruction and this
    /// figure was an instruction pace of 4,000,000: with 16,000,000 the PIT got one clock per
    /// 13.4 instructions and the DTK 386 BIOS "8254 ERROR" test failed, because it writes a
    /// count, latches it 20 instructions later and expects at least one decrement (traced
    /// 2026-09-06, <c>Trace_386_dtk_pit_accesses</c>). By cycles those 20 instructions are a
    /// few hundred clocks, many PIT clocks. Left at 4,000,000 under cycle pacing the CPU ran
    /// about 0.24 million instructions a second, too slow to catch the next floppy sector:
    /// MINIX then needed a whole disk turn per sector (measured 2026-11-09,
    /// <c>Diagnose_Minix_RamDiskLoadStop</c>). No document found for the clock of the DTK
    /// board; 16 MHz is the crystal this class was always described with.
    /// </para>
    /// </remarks>
    [Machine(
        CpuClockHz = 16_000_000,
        FolderName = "PCAT",
        WindowTitle = "PC/AT (80386) Emulator",
        Description = "IBM PC/AT-class machine — Intel 80386 CPU, AT peripheral topology (dual cascaded 8259 PIC, 8254 PIT, VGA, uPD765 floppy, IDE, PC speaker, POST). Needs a real/clone 386 AT BIOS (no CPUID — the Bochs rombios belongs to pcat486). External BIOS via RomManager.",
        ScreenWidth = 720,
        ScreenHeight = 400,
        XFactor = 1,
        YFactor = 1,
        Id = "pcat386",
        DisplayName = "IBM PC/AT (80386)",
        Family = "x86",
        Vendor = "IBM-compatible",
        Mouse = MouseType.MicrosoftSerial,
        Tags = new[] { "pc", "at", "80386", "386", "x86", "1985" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "System BIOS ROM (AT BIOS image)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images (.img, .ima, .dsk)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images (.img, .vhd)")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "CD-ROM images (.iso, .cue)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "DOS programs (.com, .exe, .bat)")]
    [MachineOption(Name = "ext-ram", Default = "4096", Kind = MachineOptionKind.Int, Min = 0, Max = 65535,
        Description = "Memory above 1 MB, in KB (0 to 65535, the size the CMOS memory field can hold). Changing it resets the machine.")]
    // ── ROM manifest (resolved by the generic RomManager at construction) ──
    // A real/clone 386 AT BIOS, supplied by the user (copyrighted — never redistributed).
    // The names below are the single-file 64 KB images of discrete (non-chipset) 386 boards
    // from the 86Box ROM library ($PCAT_ROM_LIBRARY\<board>\): copy one
    // into PCAT\ROMs. Chipset-bound BIOSes (ACC 2036, OPTi 291) expect registers this bare AT
    // does not model — see src\docs\pcat386-boot-plan.md §5 for the measured sweep.
    // The Bochs rombios is deliberately NOT listed: it needs CPUID (486+), see the class remarks.
    [MachineRom("bios",
        Required = false,
        Description = "BIOS of a 386 AT board, such as DTK, ASUS or Micronics. BIOS-bochs-latest.rom does not work here: it needs a 486.",
        Files = new[] { "3cto001.bin", "dtk386.rom", "ASUS_ISA-386C_BIOS.bin", "asus386.rom", "award386.rom", "ami386.rom", "bios386.rom" },
        Sizes = new[] { 32768, 65536, 131072 },
        TestedMd5 = "9db3481d8fb338e9e79ec0b743a832e3")]
    [MachineRom("vgabios",
        Required = false,
        Description = "BIOS of the VGA card. The free one of the LGPL VGABIOS project works.",
        Files = new[] { "VGABIOS-lgpl-latest.bin", "vgabios.bin", "vga.rom" },
        Sizes = new[] { 32768, 40960 },
        TestedMd5 = "dbccba2bc33e19f917ea94cab6a54141")]
    [MachineFreeRom("vgabios", PcAtFreeRoms.VgaName,
        License = PcAtFreeRoms.License,
        ProjectUrl = PcAtFreeRoms.ProjectUrl,
        Url = PcAtFreeRoms.VgaUrl,
        FileName = PcAtFreeRoms.VgaFileName,
        Size = PcAtFreeRoms.VgaSize,
        Sha256 = PcAtFreeRoms.VgaSha256)]
    [MachineHelp("Pcat", "Pc")]
    public sealed class PcAt386Machine : PcAtMachineBase
    {
        /// <summary>
        /// The 386 AT's CPU clock, 16 MHz (see the class remarks).
        /// </summary>
        private const int Cpu386ClockHz = 16_000_000;

        /// <summary>Default extended RAM above 1 MB — 4096 KB (4 MB, a typical early 386 config).</summary>
        private const int Ext386RamKb = 4096;

        /// <summary>Reset-vector alias top for the 386 — the top of the 32-bit (4 GB) space.</summary>
        private const uint ResetAliasTop386 = 0xFFFFFFFF;

        /// <summary>
        /// Parameterless constructor required by reflection-based machine discovery.
        /// Builds an 80386 AT.
        /// </summary>
        public PcAt386Machine()
            : base(CpuLevel.Intel80386, Cpu386ClockHz, Ext386RamKb, ResetAliasTop386)
        {
            // The keyboard is the IBM 101/102-key Enhanced keyboard. Its commands are in
            // the IBM PC AT Technical Reference 6183355 (March 1986), chapter 4, pages 4-39 to
            // 4-47. No board document says which keyboard came in the box, so this is a
            // choice: by the time 386 and 486 boards were sold the 101-key Enhanced
            // keyboard was the standard one (IBM's own 1986 AT reference already describes
            // it beside the 84-key one), and software for them expects it - COHERENT 4.0.1's
            // "U.S. 101-key AT keyboard" kernel sends Set Key Type (FD) at start-up.
            KeyboardController.KeyboardModel = AtKeyboardModel.Enhanced101Key;
        }
    }
}
