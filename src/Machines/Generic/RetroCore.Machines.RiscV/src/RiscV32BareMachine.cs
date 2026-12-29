//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.RiscV
{
    /// <summary>
    /// RV32IMC on the QEMU virt map with nothing loaded: for your own bare-metal programs.
    /// </summary>
    /// <remarks>
    /// Load an ELF file built for qemu-system-riscv32 -machine virt -bios none (entry in RAM at
    /// 0x8000_0000 or above). The console is the UART at 0x1000_0000.
    /// </remarks>
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", RiscVVirt.HardDiskFolderDescription)]
    [Machine(
        Id = "riscv32-bare",
        DisplayName = "RISC-V 32 (bare metal)",
        Description = "RV32IMC hart on the QEMU virt memory map: 128 MB RAM, NS16550A console, CLINT timer, PLIC. Load your own ELF program.",
        Family = "RISC-V",
        Vendor = "RISC-V International",
        FolderName = "RiscV",
        WindowTitle = "RISC-V 32 (bare metal)",
        CpuClockHz = RiscVVirt.ClockHz,
        Tags = new[] { "risc-v", "riscv", "rv32", "qemu-virt", "bare-metal" })]
    [MachineHelp("RiscV")]
    public sealed class RiscV32BareMachine : RiscVVirt
    {
        /// <summary>
        /// RAM size: 128 MiB, QEMU virt's default.
        /// </summary>
        public const uint RamBytes = 128u * 1024 * 1024;

        /// <summary>
        /// The hart's extensions.
        /// </summary>
        public const IsaExtensions Extensions =
            IsaExtensions.M | IsaExtensions.C | IsaExtensions.Zifencei | IsaExtensions.Zicntr | IsaExtensions.Zihpm;

        /// <summary>
        /// Builds the machine with nothing in RAM.
        /// </summary>
        public RiscV32BareMachine()
            : base(Xlen.Rv32, Extensions, RamBytes)
        {
        }
    }
}
