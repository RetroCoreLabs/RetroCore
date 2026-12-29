//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Machines.RiscV
{
    /// <summary>
    /// RV64GC with S-mode on the QEMU virt map, booting OpenSBI and the stock Debian 13 riscv64
    /// kernel with its root file system on the virtio-blk disk.
    /// </summary>
    /// <remarks>
    /// The images are Debian's own, unmodified, from the "nocloud" cloud image (see
    /// <c>build-guests.ps1 -Only debian</c>), in the media root's <c>RiscV\debian</c> folder:
    ///  - <see cref="KernelFile"/> at <see cref="RiscV64LinuxMachine.KernelAddress"/>, started
    ///    by OpenSBI fw_jump in S-mode (the file is a PE image with the EFI stub, which is also
    ///    a plain RISC-V Linux Image).
    ///  - <see cref="InitrdFile"/> at <see cref="InitrdAddress"/>, named in the device tree's
    ///    chosen node; it carries the virtio modules the kernel needs to find its root.
    ///  - <see cref="DiskFile"/>, the whole disk, mounted as a snapshot: Linux writes to its root
    ///    file system, and the writes stay in memory, so the image is not changed.
    /// The hart is RV64IMAFDC with Zba, Zbb and Zbs: the Debian kernel enables only what the
    /// device tree lists.
    /// </remarks>
    [MediaDirectory(MachineMediaType.Firmware, "opensbi", "OpenSBI v1.7 firmware: fw_jump-rv64.bin (build-guests.ps1 -Only opensbi)")]
    [MediaDirectory(MachineMediaType.HardDisks, "debian", "Debian 13 nocloud image: vmlinux, initrd.img and disk.raw, mounted as a snapshot (build-guests.ps1 -Only debian)")]
    [Machine(
        Id = "riscv64-debian",
        DisplayName = "RISC-V 64 (Debian)",
        Description = "RV64GC hart with S-mode and Sv39 on the QEMU virt memory map, booting OpenSBI and the stock Debian 13 riscv64 kernel from its cloud image on virtio-blk.",
        Family = "RISC-V",
        Vendor = "RISC-V International",
        FolderName = "RiscV",
        WindowTitle = "RISC-V 64 (Debian)",
        CpuClockHz = RiscVVirt.ClockHz * CoreCyclesPerTick,
        Tags = new[] { "risc-v", "riscv", "rv64", "rv64gc", "qemu-virt", "linux", "debian", "opensbi" })]
    [MachineOption(Name = RootPasswordOption, Default = "",
        Description = "Root's password for the login on the console. Root is locked in Debian's image; a password here goes on the kernel command line as the systemd credential passwd.plaintext-password.root, which systemd-firstboot sets at boot. Empty keeps root locked. No spaces or quotes. Changing it starts the machine again from the firmware.")]
    [MachineHelp("RiscV")]
    public sealed class RiscV64DebianMachine : RiscVVirt
    {
        /// <summary>
        /// The option name that sets root's password (<c>--root-password=text</c>).
        /// </summary>
        public const string RootPasswordOption = "root-password";

        /// <summary>
        /// The kernel's path below the machine's media folder.
        /// </summary>
        public const string KernelFile = "debian/vmlinux";

        /// <summary>
        /// The initrd's path below the machine's media folder.
        /// </summary>
        public const string InitrdFile = "debian/initrd.img";

        /// <summary>
        /// The disk image's path below the machine's media folder.
        /// </summary>
        public const string DiskFile = "debian/disk.raw";

        /// <summary>
        /// The kernel command line: the root partition by its GPT partition UUID, as the image's
        /// own grub.cfg names it, the console on the UART, and systemd.firstboot=off, the systemd
        /// kernel parameter that skips the first-boot setup screen, which waits for a key.
        /// </summary>
        public const string BootArgs = "root=PARTUUID=3dfd6945-38b4-4853-94da-744a2f793378 ro console=ttyS0 systemd.firstboot=off";

        /// <summary>
        /// CPU cycles per timebase tick: a 1 GHz core on the 10 MHz timer.
        /// </summary>
        /// <remarks>
        /// systemd waits 90 seconds for devices such as the console's ttyS0. At one instruction
        /// per 10 MHz tick the boot reaches them hundreds of guest seconds in, the waits run out
        /// and Debian drops to emergency mode; a 1 GHz core reaches them as on QEMU.
        /// </remarks>
        public const int CoreCyclesPerTick = 100;

        /// <summary>
        /// RAM size, 1 GiB.
        /// </summary>
        public const uint RamBytes = 1024u * 1024 * 1024;

        /// <summary>
        /// Where the initrd is loaded: 512 MiB above the kernel, where QEMU virt puts it with
        /// 1 GiB of RAM, clear of the kernel as it unpacks.
        /// </summary>
        public const ulong InitrdAddress = 0xA020_0000;

        /// <summary>
        /// The hart's extensions: RV64GC (IMAFD, C, Zicsr, Zifencei), S-mode, the counters, and
        /// Zba, Zbb and Zbs.
        /// </summary>
        public const IsaExtensions Extensions =
            IsaExtensions.M | IsaExtensions.A | IsaExtensions.F | IsaExtensions.D | IsaExtensions.C |
            IsaExtensions.S | IsaExtensions.Zifencei | IsaExtensions.Zicntr | IsaExtensions.Zihpm |
            IsaExtensions.Zba | IsaExtensions.Zbb | IsaExtensions.Zbs;

        /// <summary>
        /// Builds the machine and loads the firmware, kernel, initrd and disk when they are in the
        /// media root.
        /// </summary>
        public RiscV64DebianMachine()
            : base(Xlen.Rv64, Extensions, RamBytes, CoreCyclesPerTick)
        {
            LoadGuest("");
        }

        /// <summary>
        /// Root's password as the machine booted with it; empty when root is locked.
        /// </summary>
        public string RootPassword { get; private set; } = "";

        /// <summary>
        /// The kernel command line with root's password added as a systemd credential.
        /// </summary>
        /// <param name="bootArgs">
        /// The command line without a password.
        /// </param>
        /// <param name="rootPassword">
        /// Root's password, or empty to leave root locked.
        /// </param>
        /// <returns>
        /// The command line to boot with.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The password holds a space, a tab or a quote, which would split the command line.
        /// </exception>
        public static string CommandLine(string bootArgs, string rootPassword)
        {
            if (rootPassword.Length == 0) return bootArgs;
            for (int i = 0; i < rootPassword.Length; i++)
            {
                char c = rootPassword[i];
                if (char.IsWhiteSpace(c) || c == '"' || c == '\'')
                {
                    throw new ArgumentException("root-password must not hold spaces or quotes: the kernel splits its command line at them.");
                }
            }
            return bootArgs + " systemd.set_credential=passwd.plaintext-password.root:" + rootPassword;
        }

        /// <summary>
        /// Reads a <c>--root-password=</c> argument.
        /// </summary>
        /// <param name="args">
        /// The option arguments.
        /// </param>
        /// <param name="current">
        /// The password to keep when no argument names one.
        /// </param>
        /// <returns>
        /// The password the arguments ask for.
        /// </returns>
        public static string ParseRootPassword(string[] args, string current)
        {
            string prefix = "--" + RootPasswordOption + "=";
            string result = current;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) result = args[i].Substring(prefix.Length).Trim();
            }
            return result;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// <c>--root-password=text</c> as well as everything the virt machine reads. A host
        /// applies options after the machine has started, so a changed password loads the
        /// firmware, kernel and initrd again with the new command line and mounts the disk
        /// afresh: the machine starts over from the firmware, as at power-on.
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// The password holds a space, a tab or a quote.
        /// </exception>
        public override void ConfigureFromArgs(string[] args)
        {
            base.ConfigureFromArgs(args);
            string password = ParseRootPassword(args, RootPassword);
            CommandLine(BootArgs, password);
            if (!string.Equals(password, RootPassword, StringComparison.Ordinal)) LoadGuest(password);
        }

        /// <summary>
        /// Where the machine looks for the kernel.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string KernelPath() => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), KernelFile);

        /// <summary>
        /// Where the machine looks for the initrd.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string InitrdPath() => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), InitrdFile);

        /// <summary>
        /// Where the machine looks for the disk image.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string DiskPath() => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), DiskFile);

        // Mounts the disk afresh and loads the firmware, kernel and initrd when they are all in
        // the media root; the power-on state of the machine.
        private void LoadGuest(string rootPassword)
        {
            string firmware = RiscV64LinuxMachine.FirmwarePath();
            string kernel = KernelPath();
            string initrd = InitrdPath();
            string disk = DiskPath();
            if (!File.Exists(firmware) || !File.Exists(kernel) || !File.Exists(initrd) || !File.Exists(disk)) return;
            byte[] initrdBytes = File.ReadAllBytes(initrd);
            LoadImage(File.ReadAllBytes(kernel), RiscV64LinuxMachine.KernelAddress, false);
            LoadImage(initrdBytes, InitrdAddress, false);
            // A new snapshot: what the guest wrote before is dropped with the old one.
            StorageManager.MountSnapshot(DiskSlot, 0, disk);
            SetBootArguments(CommandLine(BootArgs, rootPassword), InitrdAddress, InitrdAddress + (ulong)initrdBytes.Length);
            RootPassword = rootPassword;
            // The firmware last, as the entry: that resets the machine, which keeps RAM.
            LoadImage(File.ReadAllBytes(firmware), RamBase, true);
        }
    }
}
