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
    /// RV64GC on the QEMU virt map, booting the NuttX real-time OS to its NSH shell.
    /// </summary>
    /// <remarks>
    /// The kernel comes from the media root, <c>RiscV\nuttx\nuttx</c>, built by
    /// src/eng/scripts/riscv/build-guests.ps1 -Only nuttx: NuttX 13.1.0, the board's stock
    /// rv-virt:nsh64 configuration. It runs flat in M-mode on one hart, enters at
    /// <c>0x8000_0000</c> as with QEMU's <c>-bios none</c>, takes its console from the 16550 and
    /// its tick from the CLINT timer at 10 MHz, and reads the device tree whose address arrives
    /// in a1. NuttX switches its FPU support on by default, so the kernel is built for RV64GC.
    /// <para>
    /// The build also holds semihosting HostFS, which only a "mount -t hostfs" uses; this
    /// machine has no semihosting, so that command fails here.
    /// </para>
    /// </remarks>
    [MediaDirectory(MachineMediaType.Programs, "nuttx", "NuttX 13.1.0 rv-virt:nsh64 image: nuttx (build-guests.ps1 -Only nuttx)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", RiscVVirt.HardDiskFolderDescription)]
    [Machine(
        Id = "riscv64-nuttx",
        DisplayName = "RISC-V 64 (NuttX)",
        Description = "RV64GC hart on the QEMU virt memory map, booting the NuttX real-time OS to its NSH shell on the 16550 console.",
        Family = "RISC-V",
        Vendor = "RISC-V International",
        FolderName = "RiscV",
        WindowTitle = "RISC-V 64 (NuttX)",
        CpuClockHz = RiscVVirt.ClockHz * RiscV64DebianMachine.CoreCyclesPerTick,
        Tags = new[] { "risc-v", "riscv", "rv64", "qemu-virt", "nuttx", "rtos", "nsh" })]
    [MachineHelp("RiscV")]
    public sealed class RiscV64NuttxMachine : RiscVVirt
    {
        /// <summary>
        /// The kernel's path below the machine's media folder.
        /// </summary>
        public const string KernelFile = "nuttx/nuttx";

        /// <summary>
        /// RAM size, 128 MiB, QEMU virt's default; the kernel itself uses the first 32 MiB.
        /// </summary>
        public const uint RamBytes = 128u * 1024 * 1024;

        /// <summary>
        /// The hart's extensions: what the kernel is built for (RV64GC) and the counters.
        /// </summary>
        public const IsaExtensions Extensions =
            IsaExtensions.M | IsaExtensions.A | IsaExtensions.F | IsaExtensions.D | IsaExtensions.C |
            IsaExtensions.Zifencei | IsaExtensions.Zicntr;

        /// <summary>
        /// Builds the machine and loads the kernel when it is in the media root.
        /// </summary>
        public RiscV64NuttxMachine()
            : base(Xlen.Rv64, Extensions, RamBytes, RiscV64DebianMachine.CoreCyclesPerTick)
        {
            string kernel = KernelPath();
            if (File.Exists(kernel)) TryLoadFile(kernel);
        }

        /// <summary>
        /// Where the machine looks for the kernel.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string KernelPath() => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), KernelFile);
    }
}
