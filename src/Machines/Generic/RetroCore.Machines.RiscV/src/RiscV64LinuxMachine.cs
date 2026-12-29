//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.RiscV
{
    /// <summary>
    /// RV64IMAC with S-mode on the QEMU virt map, booting OpenSBI and then Linux to a BusyBox shell.
    /// </summary>
    /// <remarks>
    /// Both images come from the media root, built by src/eng/scripts/riscv/build-guests.ps1:
    ///  - <c>RiscV\opensbi\fw_jump-rv64.bin</c> (-Only opensbi), loaded at <c>0x8000_0000</c>, where the boot ROM jumps.
    ///  - <c>RiscV\linux\Image</c> (-Only linux), loaded at <c>0x8020_0000</c>, where fw_jump jumps in S-mode.
    /// The kernel carries its root file system as an initramfs, so no disk is needed. OpenSBI
    /// passes on the device tree the boot ROM handed it in a1; the kernel finds its console
    /// through the tree's stdout-path. Without the images the machine starts with empty RAM,
    /// and the hart runs into zeros: an illegal instruction trap loop.
    /// </remarks>
    [MediaDirectory(MachineMediaType.Firmware, "opensbi", "OpenSBI v1.7 firmware: fw_jump-rv64.bin (build-guests.ps1 -Only opensbi)")]
    [MediaDirectory(MachineMediaType.Programs, "linux", "Linux kernel with its BusyBox root inside: Image (build-guests.ps1 -Only linux)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", RiscVVirt.HardDiskFolderDescription)]
    [Machine(
        Id = "riscv64-linux",
        DisplayName = "RISC-V 64 (Linux)",
        Description = "RV64IMAC hart with S-mode and Sv39 on the QEMU virt memory map, booting OpenSBI and Linux to a BusyBox shell on the UART.",
        Family = "RISC-V",
        Vendor = "RISC-V International",
        FolderName = "RiscV",
        WindowTitle = "RISC-V 64 (Linux)",
        CpuClockHz = RiscVVirt.ClockHz * RiscV64DebianMachine.CoreCyclesPerTick,
        Tags = new[] { "risc-v", "riscv", "rv64", "qemu-virt", "linux", "opensbi", "busybox" })]
    [MachineHelp("RiscV")]
    public sealed class RiscV64LinuxMachine : RiscVVirt
    {
        /// <summary>
        /// The firmware's path below the machine's media folder.
        /// </summary>
        public const string FirmwareFile = "opensbi/fw_jump-rv64.bin";

        /// <summary>
        /// The kernel's path below the machine's media folder.
        /// </summary>
        public const string KernelFile = "linux/Image";

        /// <summary>
        /// Where fw_jump jumps: the kernel's load address (FW_JUMP_ADDR of the generic platform).
        /// </summary>
        public const ulong KernelAddress = 0x8020_0000;

        /// <summary>
        /// RAM size, 256 MiB: room for the kernel, its initramfs and the page cache.
        /// </summary>
        public const uint RamBytes = 256u * 1024 * 1024;

        /// <summary>
        /// The hart's extensions: what the kernel and user space are built for (RV64IMAC, no F or
        /// D), S-mode for the kernel, and the counters.
        /// </summary>
        public const IsaExtensions Extensions =
            IsaExtensions.M | IsaExtensions.A | IsaExtensions.C | IsaExtensions.S |
            IsaExtensions.Zifencei | IsaExtensions.Zicntr | IsaExtensions.Zihpm;

        /// <summary>
        /// Builds the machine and loads the kernel and the firmware when they are in the media root.
        /// </summary>
        public RiscV64LinuxMachine()
            : base(Xlen.Rv64, Extensions, RamBytes, RiscV64DebianMachine.CoreCyclesPerTick)
        {
            string firmware = FirmwarePath();
            string kernel = KernelPath();
            if (!File.Exists(firmware) || !File.Exists(kernel)) return;
            // The kernel first: loading the firmware as the entry resets the machine, which keeps RAM.
            LoadImage(File.ReadAllBytes(kernel), KernelAddress, false);
            LoadImage(File.ReadAllBytes(firmware), RamBase, true);
        }

        /// <summary>
        /// Where the machine looks for the firmware.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string FirmwarePath() => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), FirmwareFile);

        /// <summary>
        /// Where the machine looks for the kernel.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string KernelPath() => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), KernelFile);
    }
}
