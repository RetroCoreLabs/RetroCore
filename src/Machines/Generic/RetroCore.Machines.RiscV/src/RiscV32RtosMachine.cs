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
    /// RV32IMC on the QEMU virt map, starting the FreeRTOS QEMU virt demo.
    /// </summary>
    /// <remarks>
    /// The demo comes from the media root, <c>RiscV\freertos\RTOSDemo-rv32.axf</c>, built by
    /// src/eng/scripts/riscv/build-guests.ps1 -Only freertos. Without it the machine starts with
    /// empty RAM, and the hart runs into zeros: an illegal instruction trap loop you can see in
    /// the debugger.
    /// </remarks>
    [MediaDirectory(MachineMediaType.Programs, "freertos", "FreeRTOS demo built for the virt board: RTOSDemo-rv32.axf (build-guests.ps1 -Only freertos)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", RiscVVirt.HardDiskFolderDescription)]
    [Machine(
        Id = "riscv32-rtos",
        DisplayName = "RISC-V 32 (FreeRTOS)",
        Description = "RV32IMC hart on the QEMU virt memory map running the FreeRTOS QEMU virt demo: two tasks pass a queue message once a second on the console.",
        Family = "RISC-V",
        Vendor = "RISC-V International",
        FolderName = "RiscV",
        WindowTitle = "RISC-V 32 (FreeRTOS)",
        CpuClockHz = RiscVVirt.ClockHz,
        Tags = new[] { "risc-v", "riscv", "rv32", "qemu-virt", "freertos", "rtos" })]
    [MachineHelp("RiscV")]
    public sealed class RiscV32RtosMachine : RiscVVirt
    {
        /// <summary>
        /// The demo's path below the machine's media folder.
        /// </summary>
        public const string DemoFile = "freertos/RTOSDemo-rv32.axf";

        /// <summary>
        /// Builds the machine and loads the demo from the media root when it is there.
        /// </summary>
        public RiscV32RtosMachine()
            : base(Xlen.Rv32, RiscV32BareMachine.Extensions, RiscV32BareMachine.RamBytes)
        {
            string demo = DemoPath();
            if (File.Exists(demo)) TryLoadFile(demo);
        }

        /// <summary>
        /// Where the machine looks for the demo.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string DemoPath() => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), DemoFile);
    }
}
