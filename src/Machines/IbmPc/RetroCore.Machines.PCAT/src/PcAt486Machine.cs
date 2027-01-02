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
    /// IBM PC/AT-class (486-class) machine — an Intel 80486 over the same AT
    /// motherboard chip set as <see cref="PcAt286Machine"/> and <see cref="PcAt386Machine"/>.
    /// See <see cref="PcAtMachineBase"/> for the wiring.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why a 486 variant exists (2026-09-06): the only clean-licence PC BIOS we ship
    /// against, the LGPL Bochs rombios, executes <c>CPUID</c> (<c>0F A2</c>) unconditionally
    /// in its 32-bit POST stage. <c>CPUID</c> does not exist on an 80386 — a real 386 raises
    /// #UD there, exactly as our CPU does at <c>CpuLevel.Intel80386</c>. The correct answer
    /// is not to fake <c>CPUID</c> on the 386 but to give that BIOS the CPU it was written
    /// for. NOTE (2026-11-10): <c>CpuLevel.Intel80486</c> became the early i486 SX, which has
    /// no <c>CPUID</c>, so the Bochs rombios no longer boots on this model (Nuget/BUGS.md,
    /// "PC/AT 486 with the Bochs BIOS"). Before that, <c>CpuLevel.Intel80486</c> implemented <c>CPUID</c> / <c>BSWAP</c> /
    /// <c>CMPXCHG</c> / <c>XADD</c> in <c>InstructionsX486.cs</c>. The 386 variant stays a
    /// faithful 386 and pairs with real 386 AT BIOSes.
    /// SINCE 2026-12-26 this model's processor is the later 486 DX
    /// (<c>CpuLevel.Intel80486DX</c>, an SL Enhanced Intel486 DX: CPUID, the ID flag, the math
    /// unit always fitted), so the Bochs rombios finds its CPUID again. The early 486 stays on
    /// the CS4031 board (<see cref="PcAt486Cs4031Machine"/>).
    /// </para>
    /// <para>
    /// The clock is 25 MHz, chosen as one of the two clocks the i486 was first sold with
    /// (data sheet 240440-002, November 1989: 25 MHz and 33 MHz). Since
    /// 2026-11-09 the run loop moves the chips by each instruction's clock count (see
    /// <c>PcAtMachineBase.Run</c>), so this is a real clock in Hz; until then it was an
    /// instruction pace of 20,000,000.
    /// </para>
    /// </remarks>
    [Machine(
        CpuClockHz = 25_000_000,
        FolderName = "PCAT",
        WindowTitle = "PC/AT (80486) Emulator",
        Description = "IBM PC/AT-class machine — Intel 80486 CPU, AT peripheral topology (dual cascaded 8259 PIC, 8254 PIT, VGA, uPD765 floppy, IDE, PC speaker, POST). Boots the LGPL Bochs rombios (needs CPUID). External BIOS via RomManager.",
        ScreenWidth = 720,
        ScreenHeight = 400,
        XFactor = 1,
        YFactor = 1,
        Id = "pcat486",
        DisplayName = "IBM PC/AT (80486)",
        Family = "x86",
        Vendor = "IBM-compatible",
        Mouse = MouseType.MicrosoftSerial,
        Tags = new[] { "pc", "at", "80486", "486", "x86", "1989" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "System BIOS ROM (AT BIOS image)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images (.img, .ima, .dsk)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images (.img, .vhd)")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "CD-ROM images (.iso, .cue)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "DOS programs (.com, .exe, .bat)")]
    [MachineOption(Name = "ext-ram", Default = "8192", Kind = MachineOptionKind.Int, Min = 0, Max = 65535,
        Description = "Memory above 1 MB, in KB (0 to 65535, the size the CMOS memory field can hold). Changing it resets the machine.")]
    [MachineOption(Name = "fpu", Default = "true", Kind = MachineOptionKind.Bool,
        Description = FpuAlwaysOptionHelp)]
    // ── ROM manifest (resolved by the generic RomManager at construction) ──
    // The 486 boots the LGPL Bochs rombios (BIOS-bochs-latest, 128 KB) — the legally-clean
    // firmware Bochs uses; it needs a 486+ (CPUID). A real/clone 486 AT BIOS also works.
    //
    // No "bios.rom" in the list: the 286, 386 and 486 share the PCAT ROMs folder, and there
    // bios.rom is the Award 286 BIOS (PCAT README). Listing it let the 486 boot a 286 BIOS
    // without a word when BIOS-bochs-latest.rom was missing. Required, because the 486 cannot
    // POST without a BIOS: a missing one is a missing-ROM report, not a silent black screen.
    [MachineRom("bios",
        Required = true,
        Description = "The free BIOS file BIOS-bochs-latest.rom. bios.rom is not looked at: in the folder all PC/AT machines share, that name is the BIOS of the 286.",
        Files = new[] { "BIOS-bochs-latest.rom", "bios.bin", "seabios.rom", "bios486.rom" },
        Sizes = new[] { 65536, 131072, 262144 },
        TestedMd5 = "90151fc9b854f3072cf68bb5c895533c")]
    [MachineRom("vgabios",
        Required = false,
        Description = "BIOS of the VGA card. The free one of the LGPL VGABIOS project works.",
        Files = new[] { "VGABIOS-lgpl-latest.bin", "vgabios.bin", "vga.rom" },
        Sizes = new[] { 32768, 40960 },
        TestedMd5 = "2702699195a979e7572841b25e7f36ae")]
    [MachineFreeRom("bios", PcAtFreeRoms.BiosName,
        License = PcAtFreeRoms.License,
        ProjectUrl = PcAtFreeRoms.ProjectUrl,
        Url = PcAtFreeRoms.BiosUrl,
        FileName = PcAtFreeRoms.BiosFileName,
        Size = PcAtFreeRoms.BiosSize,
        Sha256 = PcAtFreeRoms.BiosSha256)]
    [MachineFreeRom("vgabios", PcAtFreeRoms.VgaName,
        License = PcAtFreeRoms.License,
        ProjectUrl = PcAtFreeRoms.ProjectUrl,
        Url = PcAtFreeRoms.VgaUrl,
        FileName = PcAtFreeRoms.VgaFileName,
        Size = PcAtFreeRoms.VgaSize,
        Sha256 = PcAtFreeRoms.VgaSha256)]
    [MachineHelp("Pcat", "Pc")]
    public sealed class PcAt486Machine : PcAtMachineBase
    {
        /// <summary>
        /// The 486 AT's CPU clock, 25 MHz (see the class remarks).
        /// </summary>
        private const int Cpu486ClockHz = 25_000_000;

        /// <summary>Default extended RAM above 1 MB — 8192 KB (8 MB, a typical early 486 config).</summary>
        private const int Ext486RamKb = 8192;

        /// <summary>Reset-vector alias top for the 486 — the top of the 32-bit (4 GB) space.</summary>
        private const uint ResetAliasTop486 = 0xFFFFFFFF;

        /// <summary>
        /// Parameterless constructor required by reflection-based machine discovery.
        /// Builds an 80486 AT.
        /// </summary>
        public PcAt486Machine()
            : base(CpuLevel.Intel80486DX, Cpu486ClockHz, Ext486RamKb, ResetAliasTop486)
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
