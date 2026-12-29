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
    /// The Debian machine with a screen, a keyboard and a pointer, booting Debian 13 with the
    /// XFCE desktop on the virtio-gpu display.
    /// </summary>
    /// <remarks>
    /// The images come from <c>build-guests.ps1 -Only debian-desktop</c>, in the media root's
    /// <c>RiscV\debian-desktop</c> folder: Debian's own nocloud disk grown to 4 GiB, with XFCE,
    /// LightDM and the X server installed from snapshot.debian.org at a fixed moment, and a
    /// user "debian" whom LightDM logs in on its own. The kernel and initrd are the image's own,
    /// read out of it after the install.
    /// <para>
    /// The disk is the machine's own: Linux's writes go to the image file, so what is done on the
    /// desktop is still there at the next start. A test builds it with the disk as a snapshot
    /// instead, so the image is not changed; a host does the same with the <c>snapshot</c>
    /// option.
    /// </para>
    /// <para>
    /// The hart, the RAM, the 1 GHz core and the kernel command line are those of
    /// <see cref="RiscV64DebianMachine"/>; the root file system is mounted read-write from the
    /// start, as the install left it.
    /// </para>
    /// </remarks>
    [MediaDirectory(MachineMediaType.Firmware, "opensbi", "OpenSBI v1.7 firmware: fw_jump-rv64.bin (build-guests.ps1 -Only opensbi)")]
    [MediaDirectory(MachineMediaType.HardDisks, "debian-desktop", "Debian 13 with XFCE: vmlinux, initrd.img and disk.raw, which the machine writes to (build-guests.ps1 -Only debian-desktop)")]
    [Machine(
        Id = "riscv64-debian-desktop",
        DisplayName = "RISC-V 64 (Debian desktop)",
        Description = "RV64GC hart with S-mode and Sv39 on the QEMU virt memory map, with a virtio-gpu screen, keyboard and tablet, booting OpenSBI and Debian 13 with the XFCE desktop.",
        Family = "RISC-V",
        Vendor = "RISC-V International",
        FolderName = "RiscV",
        WindowTitle = "RISC-V 64 (Debian desktop)",
        ScreenWidth = RiscVVirt.ScreenWidth,
        ScreenHeight = RiscVVirt.ScreenHeight,
        CpuClockHz = RiscVVirt.ClockHz * RiscV64DebianMachine.CoreCyclesPerTick,
        Tags = new[] { "risc-v", "riscv", "rv64", "rv64gc", "qemu-virt", "linux", "debian", "xfce", "desktop", "opensbi" })]
    [MachineOption(Tab = MachineOptionTab.Media, Name = SnapshotOption, Kind = MachineOptionKind.Bool, Default = "false",
        Description = "Mount the disk as a snapshot: Linux reads and writes it as usual, the image file is only read, and what Linux writes is lost when the machine stops. Changing it starts the machine again from the firmware.")]
    [MachineOption(Name = RiscV64DebianMachine.RootPasswordOption, Default = "",
        Description = "Root's password for the login on the serial console (the desktop logs the user debian in on its own). A password here goes on the kernel command line as the systemd credential passwd.plaintext-password.root. Empty leaves root as the disk has it. No spaces or quotes. Changing it starts the machine again from the firmware.")]
    [MachineHelp("RiscV")]
    public sealed class RiscV64DebianDesktopMachine : RiscVVirtDesktop
    {
        /// <summary>
        /// The option name that mounts the disk as a snapshot (<c>--snapshot=true|false</c>).
        /// </summary>
        public const string SnapshotOption = "snapshot";

        /// <summary>
        /// The kernel's path below the machine's media folder.
        /// </summary>
        public const string KernelFile = "debian-desktop/vmlinux";

        /// <summary>
        /// The initrd's path below the machine's media folder.
        /// </summary>
        public const string InitrdFile = "debian-desktop/initrd.img";

        /// <summary>
        /// The disk image's path below the machine's media folder.
        /// </summary>
        public const string DiskFile = "debian-desktop/disk.raw";

        /// <summary>
        /// The kernel command line: <see cref="RiscV64DebianMachine.BootArgs"/>, with the root
        /// file system mounted read-write.
        /// </summary>
        public const string BootArgs = "root=PARTUUID=3dfd6945-38b4-4853-94da-744a2f793378 rw console=ttyS0 systemd.firstboot=off";

        /// <summary>
        /// Builds the machine with its own disk and loads the firmware, kernel, initrd and disk
        /// when they are in the media root.
        /// </summary>
        public RiscV64DebianDesktopMachine()
            : this(false)
        {
        }

        /// <summary>
        /// Builds the machine and loads the firmware, kernel, initrd and disk when they are in the
        /// media root.
        /// </summary>
        /// <param name="snapshot">
        /// True to mount the disk as a snapshot, so the guest's writes stay in memory and the
        /// image is not changed; false to write to the image.
        /// </param>
        public RiscV64DebianDesktopMachine(bool snapshot)
            : base(Xlen.Rv64, RiscV64DebianMachine.Extensions, RiscV64DebianMachine.RamBytes, RiscV64DebianMachine.CoreCyclesPerTick)
        {
            LoadGuest(snapshot, "");
        }

        /// <summary>
        /// True when the disk is mounted as a snapshot and the image file is only read.
        /// </summary>
        public bool Snapshot { get; private set; }

        /// <summary>
        /// Root's password as the machine booted with it; empty when none was given.
        /// </summary>
        public string RootPassword { get; private set; } = "";

        /// <inheritdoc/>
        /// <remarks>
        /// <c>--snapshot=true|false</c> and <c>--root-password=text</c> as well as everything the
        /// desktop machine reads. A host applies options after the machine has started, so a
        /// changed value mounts the disk the new way and loads the firmware, kernel and initrd
        /// again: the machine starts over from the firmware, as at power-on. The same values as
        /// now change nothing.
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// A <c>snapshot</c> value is neither <c>true</c> nor <c>false</c>, or the password holds
        /// a space, a tab or a quote.
        /// </exception>
        public override void ConfigureFromArgs(string[] args)
        {
            base.ConfigureFromArgs(args);
            bool snapshot = Snapshot;
            string prefix = "--" + SnapshotOption + "=";
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string value = args[i].Substring(prefix.Length).Trim();
                if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)) snapshot = true;
                else if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)) snapshot = false;
                else throw new ArgumentException("riscv64-debian-desktop: snapshot must be true or false, not '" + value + "'.");
            }
            string password = RiscV64DebianMachine.ParseRootPassword(args, RootPassword);
            RiscV64DebianMachine.CommandLine(BootArgs, password);
            if (snapshot != Snapshot || !string.Equals(password, RootPassword, StringComparison.Ordinal)) LoadGuest(snapshot, password);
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

        // Mounts the disk and loads the firmware, kernel and initrd when they are all in the
        // media root; the power-on state of the machine.
        private void LoadGuest(bool snapshot, string rootPassword)
        {
            string firmware = RiscV64LinuxMachine.FirmwarePath();
            string kernel = KernelPath();
            string initrd = InitrdPath();
            string disk = DiskPath();
            if (!File.Exists(firmware) || !File.Exists(kernel) || !File.Exists(initrd) || !File.Exists(disk)) return;
            byte[] initrdBytes = File.ReadAllBytes(initrd);
            LoadImage(File.ReadAllBytes(kernel), RiscV64LinuxMachine.KernelAddress, false);
            LoadImage(initrdBytes, RiscV64DebianMachine.InitrdAddress, false);
            // Either mount replaces the one before it.
            if (snapshot) StorageManager.MountSnapshot(DiskSlot, 0, disk);
            else StorageManager.Mount(DiskSlot, 0, disk, false);
            Snapshot = snapshot;
            SetBootArguments(RiscV64DebianMachine.CommandLine(BootArgs, rootPassword), RiscV64DebianMachine.InitrdAddress, RiscV64DebianMachine.InitrdAddress + (ulong)initrdBytes.Length);
            RootPassword = rootPassword;
            // The firmware last, as the entry: that resets the machine, which keeps RAM.
            LoadImage(File.ReadAllBytes(firmware), RamBase, true);
        }
    }
}
