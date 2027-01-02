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
    /// A 1992-93 486 VL-bus motherboard built on the Chips and Technologies CS4031 chipset, with
    /// its AMI BIOS: an Intel 80486 over the AT peripherals, where the chipset owns the memory
    /// map (see <see cref="Cs4031Chipset"/>).
    /// </summary>
    /// <remarks>
    /// <para>Why this board (decided 2026-11-08): the 486 needs a real 486 board BIOS. The
    /// LGPL Bochs BIOS of <see cref="PcAt486Machine"/> never sets the floppy data rate and has no
    /// fixed-disk table. Of the 486 boards whose BIOS can be had, the CS4031 is the one whose
    /// chipset has a full register description (CS4031 CHIPSet data sheet, May 1993, 97
    /// pages); boards on the ALi M1429 and OPTi 495SX had no data sheet to be found, and the SiS
    /// 85C471 adds a cache controller and power management.</para>
    /// <para>The BIOS is AMIBIOS 11/11/92 for a CS4031 board (ID string
    /// 40-0101-428029-00101111-111192-CT4031), 64 KB. It sizes the DRAM itself through the
    /// chipset, so the memory is set by the SIMMs (option <c>ram</c>, in MB), not by a size in
    /// CMOS; the CMOS extended-memory field is written to match them.</para>
    /// <para>The clock is 25 MHz. No document found for the clock of the board this BIOS came
    /// from; 25 MHz is one of the processor clocks the CS4031 data sheet has settings for (the
    /// ISA-bus clock register, index 06h: 16, 20, 25 and 33 MHz). It is a
    /// real clock in Hz since the chips move by CPU cycles (2026-11-09).</para>
    /// </remarks>
    [Machine(
        CpuClockHz = 25_000_000,
        FolderName = "PCAT",
        WindowTitle = "PC/AT 486 (CS4031 board) Emulator",
        Description = "486 VL-bus motherboard on the Chips and Technologies CS4031 chipset with its AMI BIOS (11/11/92): Intel 80486, the chipset's DRAM controller, shadow RAM and ROM chip select, AT peripherals (8259 x2, 8254, 8237 x2, 8042, MC146818, VGA, uPD765 floppy, IDE).",
        ScreenWidth = 720,
        ScreenHeight = 400,
        XFactor = 1,
        YFactor = 1,
        Id = "pcat486-cs4031",
        DisplayName = "486 board, C&T CS4031 + AMI BIOS",
        Family = "x86",
        Vendor = "IBM-compatible",
        Mouse = MouseType.MicrosoftSerial,
        Tags = new[] { "pc", "at", "80486", "486", "x86", "1993", "cs4031", "ami" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "System BIOS ROM (AT BIOS image)")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images (.img, .ima, .dsk)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images (.img, .vhd)")]
    [MediaDirectory(MachineMediaType.OpticalDisks, "CD", "CD-ROM images (.iso, .cue)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "DOS programs (.com, .exe, .bat)")]
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "mouse", Default = MouseCom1, RequiresReset = false,
        Values = MouseOptionValues, ValueLabels = MouseOptionLabels, ValueDescriptions = MouseOptionDescriptions,
        Description = MouseOptionHelp + " This board, the Windows machine, comes with the mouse on COM1.")]
    [MachineOption(Name = "ram", Default = "16", Kind = MachineOptionKind.Enum, Values = "1|2|4|8|16|32",
        Description = "DRAM on the board's SIMMs, in MB, in one or two banks (1 and 2 MB on 256K chips, 4 and 8 MB on 1M chips, 16 and 32 MB on 4M chips). Changing it resets the machine.")]
    [MachineOption(Name = "fpu", Default = "false", Kind = MachineOptionKind.Bool,
        Description = FpuOptionHelp)]
    [MachineRom("bios",
        Required = true,
        Description = "The board's own AMI BIOS for the CS4031 chipset, of 11 November 1992.",
        Files = new[] { "CHIPS_1.AMI", "ami486-cs4031.rom" },
        Sizes = new[] { 65536 },
        TestedMd5 = "58661a6bdbaf22f3e4c2e27b146bc56d")]
    [MachineRom("vgabios",
        Required = false,
        Description = "VGA option-ROM (INT 10h provider) on the VGA card at 0xC0000-0xC7FFF. IBM's own VGA BIOS (IBM-VGA.rom, the PS/2 Display Adapter ROM of 1986-10-27, 24 KB) is used when present; the LGPL VGABIOS (VGABIOS-lgpl-latest.bin) otherwise.",
        Files = new[] { "IBM-VGA.rom", "VGABIOS-lgpl-latest.bin", "vgabios.bin", "vga.rom" },
        Sizes = new[] { 24576, 32768, 40960 },
        TestedMd5 = "2c8a4e1db93d2cbe148b66122747e4f2")]
    [MachineFreeRom("vgabios", PcAtFreeRoms.VgaName,
        License = PcAtFreeRoms.License,
        ProjectUrl = PcAtFreeRoms.ProjectUrl,
        Url = PcAtFreeRoms.VgaUrl,
        FileName = PcAtFreeRoms.VgaFileName,
        Size = PcAtFreeRoms.VgaSize,
        Sha256 = PcAtFreeRoms.VgaSha256)]
    [MachineHelp("Pcat", "Pc")]
    public sealed class PcAt486Cs4031Machine : PcAtMachineBase
    {
        /// <summary>
        /// The CPU clock, 25 MHz (see the class remarks).
        /// </summary>
        private const int Cpu486ClockHz = 25_000_000;

        /// <summary>
        /// Default DRAM, 16 MB: one bank of 4M deep chips (see Cs4031Chipset.BanksForMegabytes).
        /// </summary>
        private const int DefaultRamMb = 16;

        /// <summary>
        /// The top of the 486's 32-bit address space.
        /// </summary>
        private const uint ResetAliasTop486 = 0xFFFFFFFF;

        /// <summary>
        /// Parameterless constructor required by reflection-based machine discovery.
        /// </summary>
        public PcAt486Cs4031Machine()
            : base(CpuLevel.Intel80486, Cpu486ClockHz, ResetAliasTop486, Cs4031Chipset.BanksForMegabytes(DefaultRamMb))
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
