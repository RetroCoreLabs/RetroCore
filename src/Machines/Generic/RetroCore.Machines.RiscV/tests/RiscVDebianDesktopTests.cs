//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// Gate for plan Phase 6: Debian 13 with XFCE boots on the riscv64-debian-desktop machine, LightDM
/// logs the user "debian" in, and the XFCE desktop draws on the virtio-gpu screen.
/// </summary>
/// <remarks>
/// The image is the one <c>build-guests.ps1 -Only debian-desktop</c> writes, mounted as a
/// snapshot so it is not changed. The serial console stays a login prompt, so the test logs in
/// there as root (the password set through systemd-firstboot's credential, as in
/// <see cref="RiscVDebianTests"/>) and asks for the XFCE desktop process of the user "debian".
/// Then the screen must hold the desktop: a scanout set by the guest, and many colours.
/// <para>
/// The same image on QEMU 11 (virt, rv64, 1 GiB, the same kernel command line and credential,
/// virtio-gpu-device, virtio-keyboard-device and virtio-tablet-device, with
/// <c>-global virtio-mmio.force-legacy=false</c>) gives a debian session on seat0 with
/// xfce4-session, xfwm4, xfce4-panel, xfdesktop and Thunar running, and 1280x800 as the first mode
/// of the virtio-gpu output; LightDM's login of debian is in the kernel log at 46 seconds. Without
/// that switch QEMU offers legacy virtio-mmio, the virtio-gpu and virtio-input drivers do not bind
/// (they need VIRTIO_F_VERSION_1), there is no /dev/dri, and LightDM waits for a graphical seat
/// for ever. This machine offers only version 2.
/// </para>
/// </remarks>
[TestFixture]
[Explicit("Boots Debian 13 to the XFCE desktop: over an hour. Run by name: dotnet test --filter FullyQualifiedName~RiscVDebianDesktopTests")]
public class RiscVDebianDesktopTests
{
    // Machine time, as in RiscVDebianTests.
    private const ulong GuestSecondsLimit = 5000;

    // The root password the gate sets through systemd-firstboot; a test value, not a machine default.
    private const string RootPassword = "retrocore";
    private const string RootCredential = "systemd.set_credential=passwd.plaintext-password.root:" + RootPassword;

    // What the shell prints once the desktop process runs; the command itself does not contain it.
    private const string DesktopUp = "XFDESKTOP-" + "RUNNING";

    [Test]
    public void DebianDesktop_LogsInToXfce_AndDrawsTheDesktop()
    {
        string[] files = { RiscV64LinuxMachine.FirmwarePath(), RiscV64DebianDesktopMachine.KernelPath(), RiscV64DebianDesktopMachine.InitrdPath(), RiscV64DebianDesktopMachine.DiskPath() };
        for (int i = 0; i < files.Length; i++)
        {
            Assert.That(File.Exists(files[i]), Is.True, "image missing: " + files[i] + " - run src/eng/scripts/riscv/build-guests.ps1 -Only debian-desktop (and -Only opensbi)");
        }
        RiscV64DebianDesktopMachine machine = new RiscV64DebianDesktopMachine(true);
        long initrdBytes = new FileInfo(RiscV64DebianDesktopMachine.InitrdPath()).Length;
        machine.SetBootArguments(RiscV64DebianDesktopMachine.BootArgs + " " + RootCredential,
                                 RiscV64DebianMachine.InitrdAddress, RiscV64DebianMachine.InitrdAddress + (ulong)initrdBytes);
        StringBuilder text = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);
        string log = Path.Combine(TestContext.CurrentContext.WorkDirectory, "debian-desktop-console.txt");

        try
        {
            Assert.That(RunUntil(machine, text, "localhost login: ", GuestSecondsLimit), Is.True, "no login prompt:\n" + Tail(text.ToString(), 6000) + "\n" + Hart(machine));
            Type(machine, "root\r");
            Assert.That(RunUntil(machine, text, "Password: ", GuestSecondsLimit), Is.True, "no password prompt:\n" + Tail(text.ToString(), 2000));
            Type(machine, RootPassword + "\r");
            Assert.That(RunUntil(machine, text, "root@localhost:~# ", GuestSecondsLimit), Is.True, "no root shell:\n" + Tail(text.ToString(), 2000));

            // Ask until the desktop process of the user debian runs, or the machine's time runs out.
            bool up = false;
            for (int attempt = 0; attempt < 60 && !up; attempt++)
            {
                int before = text.Length;
                Type(machine, "pgrep -u debian -x xfdesktop >/dev/null && echo XFDESKTOP-$(echo RUNNING) || sleep 20\r");
                Assert.That(RunUntil(machine, text, "root@localhost:~# ", GuestSecondsLimit), Is.True, "no prompt after asking:\n" + Tail(text.ToString(), 2000));
                up = text.ToString(before, text.Length - before).Contains(DesktopUp);
            }
            Assert.That(up, Is.True, "xfdesktop never ran for debian:\n" + Tail(text.ToString(), 3000));
            // Let XFCE finish drawing: 10 more seconds of machine time.
            ulong settle = machine.Clint.Mtime + 10ul * (ulong)RiscVVirt.ClockHz;
            while (machine.Clint.Mtime < settle) machine.Run(1_000_000);

            Assert.That(machine.Gpu!.ScanoutResource, Is.Not.EqualTo(0u), "the guest set no scanout");
            uint[]? screen = machine.Gpu.GetDisplayBuffer();
            Assert.That(screen, Is.Not.Null);
            HashSet<uint> colours = new HashSet<uint>();
            for (int i = 0; i < screen!.Length && colours.Count < 64; i++) colours.Add(screen[i]);
            Assert.That(colours.Count, Is.GreaterThanOrEqualTo(64), "the screen holds " + colours.Count + " colours; a drawn desktop holds many");
        }
        finally
        {
            File.WriteAllText(log, text.ToString());
            TestContext.Out.WriteLine("console saved to " + log);
        }
    }

    // Runs one million cycles at a time until the text ends with what is expected, or until
    // the machine's own clock passes the limit (an idle hart moves the clock, not the count).
    private static bool RunUntil(RiscVVirt machine, StringBuilder text, string expected, ulong guestSeconds)
    {
        ulong limit = machine.Clint.Mtime + guestSeconds * (ulong)RiscVVirt.ClockHz;
        while (machine.Clint.Mtime < limit)
        {
            machine.Run(1_000_000);
            if (text.Length >= expected.Length && text.ToString(text.Length - expected.Length, expected.Length) == expected) return true;
            if (machine.PoweredOff) return false;
        }
        return false;
    }

    private static void Type(RiscVVirt machine, string line)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(line);
        for (int i = 0; i < bytes.Length; i++)
        {
            Assert.That(machine.PrimaryConsole.TryWriteByte(bytes[i]), Is.True, "console took byte " + i);
        }
    }

    private static string Tail(string text, int length)
    {
        return text.Length <= length ? text : text.Substring(text.Length - length);
    }

    // Where the hart is, for a failure message.
    private static string Hart(RiscVVirt machine)
    {
        CpuStateRiscV s = machine.RiscVCpu.State;
        return "pc=" + s.PC.ToString("X") + " priv=" + s.PrivMode + " minstret=" + s.Csrs.Minstret +
               " scause=" + s.Csrs.Scause.ToString("X") + " sepc=" + s.Csrs.Sepc.ToString("X") + " stval=" + s.Csrs.Stval.ToString("X") +
               " mtime=" + machine.Clint.Mtime;
    }
}
