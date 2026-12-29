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
    /// RV64GC with S-mode and Sstc on the QEMU virt map, booting the xv6-riscv teaching kernel.
    /// </summary>
    /// <remarks>
    /// The kernel and its file system come from the media root, <c>RiscV\xv6\kernel</c> and
    /// <c>RiscV\xv6\fs.img</c>, built by src/eng/scripts/riscv/build-guests.ps1 -Only xv6 (one
    /// hart, xv6's own -march=rv64gc). The kernel enters at <c>0x8000_0000</c> in M-mode as with QEMU's
    /// <c>-bios none</c>, sets up its own S-mode, and reaches the disk through the virtio-blk
    /// device in the first virtio-mmio slot.
    /// <para>
    /// The file system is mounted from a copy in memory, so the image in the media root is never
    /// changed: every start sees the file system the build made. Without the kernel the machine
    /// starts with empty RAM, and the hart runs into zeros: an illegal instruction trap loop.
    /// </para>
    /// </remarks>
    [MediaDirectory(MachineMediaType.Programs, "xv6", "xv6 kernel (kernel) and its file system (fs.img), upstream commit e93dabe (build-guests.ps1 -Only xv6)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", RiscVVirt.HardDiskFolderDescription)]
    [Machine(
        Id = "riscv64-xv6",
        DisplayName = "RISC-V 64 (xv6)",
        Description = "RV64GC hart with S-mode, Sstc and Sv39 on the QEMU virt memory map, booting the xv6-riscv teaching Unix to its shell, with its file system on a virtio-blk disk.",
        Family = "RISC-V",
        Vendor = "RISC-V International",
        FolderName = "RiscV",
        WindowTitle = "RISC-V 64 (xv6)",
        CpuClockHz = RiscVVirt.ClockHz * RiscV64DebianMachine.CoreCyclesPerTick,
        Tags = new[] { "risc-v", "riscv", "rv64", "qemu-virt", "xv6", "unix", "virtio" })]
    [MachineHelp("RiscV")]
    public sealed class RiscV64Xv6Machine : RiscVVirt
    {
        /// <summary>
        /// The kernel's path below the machine's media folder.
        /// </summary>
        public const string KernelFile = "xv6/kernel";

        /// <summary>
        /// The file system image's path below the machine's media folder.
        /// </summary>
        public const string FileSystemFile = "xv6/fs.img";

        /// <summary>
        /// RAM size, 128 MiB: xv6 hands out pages up to <c>0x8800_0000</c>.
        /// </summary>
        public const uint RamBytes = 128u * 1024 * 1024;

        /// <summary>
        /// The hart's extensions: what xv6 is built for (RV64GC), S-mode for its kernel, the
        /// counters it reads, and Sstc, through which it programs its timer (stimecmp).
        /// </summary>
        public const IsaExtensions Extensions =
            IsaExtensions.M | IsaExtensions.A | IsaExtensions.F | IsaExtensions.D | IsaExtensions.C |
            IsaExtensions.S | IsaExtensions.Zifencei | IsaExtensions.Zicntr | IsaExtensions.Sstc;

        /// <summary>
        /// Builds the machine, loads the kernel and mounts a copy of the file system when they
        /// are in the media root.
        /// </summary>
        public RiscV64Xv6Machine()
            : base(Xlen.Rv64, Extensions, RamBytes, RiscV64DebianMachine.CoreCyclesPerTick)
        {
            string kernel = KernelPath();
            string fileSystem = FileSystemPath();
            if (File.Exists(kernel)) TryLoadFile(kernel);
            if (File.Exists(fileSystem))
            {
                StorageManager.MountFromData(DiskSlot, 0, "fs.img", File.ReadAllBytes(fileSystem), false);
            }
        }

        /// <summary>
        /// Where the machine looks for the kernel.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string KernelPath() => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), KernelFile);

        /// <summary>
        /// Where the machine looks for the file system image.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string FileSystemPath() => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), FileSystemFile);
    }
}
