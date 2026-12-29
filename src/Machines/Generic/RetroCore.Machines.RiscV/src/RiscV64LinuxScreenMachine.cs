//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.RiscV
{
    /// <summary>
    /// The riscv64-linux machine with a screen: the same hart, RAM, OpenSBI and Linux Image, plus
    /// the virtio-gpu display, keyboard and tablet, with the kernel log on the screen.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The kernel command line is <see cref="BootArgs"/>: <c>console=tty0</c> puts the kernel
    /// log on the framebuffer console, which the kernel's virtio-gpu driver draws on the
    /// screen; <c>console=ttyS0</c> last keeps <c>/dev/console</c>, and BusyBox's shell, on the
    /// UART, as on riscv64-linux.
    /// </para>
    /// <para>
    /// The Image must have the virtio-gpu driver built in, not as a module, because the BusyBox
    /// initramfs loads no modules: build-guests.ps1 -Only linux builds it that way
    /// (src/eng/scripts/riscv/buildroot/retrocore_riscv64_linux.fragment). This machine is the
    /// quick check that a guest's screen reaches the host's window: the kernel draws its log in
    /// a few minutes, where the XFCE desktop takes most of an hour.
    /// </para>
    /// </remarks>
    [MediaDirectory(MachineMediaType.Firmware, "opensbi", "OpenSBI v1.7 firmware: fw_jump-rv64.bin (build-guests.ps1 -Only opensbi)")]
    [MediaDirectory(MachineMediaType.Programs, "linux", "Linux kernel with its BusyBox root inside, virtio-gpu driver built in: Image (build-guests.ps1 -Only linux)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", RiscVVirt.HardDiskFolderDescription)]
    [Machine(
        Id = "riscv64-linux-screen",
        DisplayName = "RISC-V 64 (Linux, screen)",
        Description = "RV64IMAC hart with S-mode and Sv39 on the QEMU virt memory map, with a virtio-gpu screen, keyboard and tablet, booting OpenSBI and Linux with the kernel log on the screen and a BusyBox shell on the UART.",
        Family = "RISC-V",
        Vendor = "RISC-V International",
        FolderName = "RiscV",
        WindowTitle = "RISC-V 64 (Linux, screen)",
        ScreenWidth = RiscVVirt.ScreenWidth,
        ScreenHeight = RiscVVirt.ScreenHeight,
        CpuClockHz = RiscVVirt.ClockHz * RiscV64DebianMachine.CoreCyclesPerTick,
        Tags = new[] { "risc-v", "riscv", "rv64", "qemu-virt", "linux", "opensbi", "busybox", "virtio-gpu", "framebuffer" })]
    [MachineHelp("RiscV")]
    public sealed class RiscV64LinuxScreenMachine : RiscVVirtDesktop
    {
        /// <summary>
        /// The kernel command line: the kernel log on the screen's console and on the UART, the
        /// UART last so it is <c>/dev/console</c>.
        /// </summary>
        public const string BootArgs = "console=tty0 console=ttyS0";

        /// <summary>
        /// Builds the machine and, when the firmware and the Image are in the media root, loads
        /// them and the command line.
        /// </summary>
        public RiscV64LinuxScreenMachine()
            : base(Xlen.Rv64, RiscV64LinuxMachine.Extensions, RiscV64LinuxMachine.RamBytes, RiscV64DebianMachine.CoreCyclesPerTick)
        {
            string firmware = RiscV64LinuxMachine.FirmwarePath();
            string kernel = RiscV64LinuxMachine.KernelPath();
            if (!File.Exists(firmware) || !File.Exists(kernel)) return;
            LoadImage(File.ReadAllBytes(kernel), RiscV64LinuxMachine.KernelAddress, false);
            SetBootArguments(BootArgs, 0, 0);
            // The firmware last, as the entry: that resets the machine, which keeps RAM.
            LoadImage(File.ReadAllBytes(firmware), RamBase, true);
        }
    }
}
