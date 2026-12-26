//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// Gate for plan Phase 5: the stock Debian 13 riscv64 kernel and user space, unmodified, boot to
/// a login prompt on the UART of the riscv64-debian machine, and root logs in to a shell.
/// </summary>
/// <remarks>
/// The images are Debian's nocloud cloud image of 2026-10-26 (build-guests.ps1 -Only debian):
/// its kernel, its initrd and the whole disk, mounted as a snapshot so the image is not
/// changed. QEMU 11 (-machine virt, a hart with the same extensions, -m 1G, the same command
/// line and disk) reaches "localhost login:" through the same milestones; the log carries
/// timestamps and systemd's colour codes, so it is checked by those milestones.
/// <para>
/// Root is locked in this image (its shadow entry is "!unprovisioned") and the image has no
/// cloud-init. systemd-firstboot runs at every boot of the snapshot (machine-id stays
/// "uninitialized") and sets root's password from the systemd credential
/// passwd.plaintext-password.root, which the test adds to the kernel command line. QEMU 11 with
/// the same command line logs in as root and gives "root@localhost:~#".
/// </para>
/// </remarks>
[TestFixture]
[Explicit("Boots Debian 13 and logs in as root: about 1 hour. Run by name: dotnet test --filter FullyQualifiedName~RiscVDebianTests")]
public class RiscVDebianTests
{
    // The milestones in the order QEMU prints them.
    private static readonly string[] s_milestones =
    {
        "OpenSBI v1.7",
        "Linux version 6.12.113+deb13-riscv64",
        "riscv: base ISA extensions acdfim",
        "riscv: ELF capabilities acdfim",
        "Run /init as init process",
        "virtio_blk virtio0: [vda] 6291456 512-byte logical blocks (3.22 GB/3.00 GiB)",
        "EXT4-fs (vda1): mounted filesystem 3e0cd2ad-8bad-4bc8-a97a-27105bfce0d5",
        "Debian GNU/Linux 13 (trixie)",
        "multi-user.target",
        "Debian GNU/Linux 13 localhost ttyS0",
    };

    [Test]
    public void Debian_BootsToTheLoginPrompt_AndRootLogsIn_AsOnQemu()
    {
        string[] files = { RiscV64LinuxMachine.FirmwarePath(), RiscV64DebianMachine.KernelPath(), RiscV64DebianMachine.InitrdPath(), RiscV64DebianMachine.DiskPath() };
        for (int i = 0; i < files.Length; i++)
        {
            Assert.That(File.Exists(files[i]), Is.True, "image missing: " + files[i] + " - run src/eng/scripts/riscv/build-guests.ps1 -Only debian (and -Only opensbi)");
        }
        RiscV64DebianMachine machine = new RiscV64DebianMachine();
        long initrdBytes = new FileInfo(RiscV64DebianMachine.InitrdPath()).Length;
        machine.SetBootArguments(RiscV64DebianMachine.BootArgs + " " + RootCredential,
                                 RiscV64DebianMachine.InitrdAddress, RiscV64DebianMachine.InitrdAddress + (ulong)initrdBytes);
        StringBuilder text = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);

        bool reached = RunUntil(machine, text, "localhost login: ", GuestSecondsLimit);

        string boot = text.ToString();
        // The whole console, for reading against QEMU's when a milestone is missed.
        string log = Path.Combine(TestContext.CurrentContext.WorkDirectory, "debian-console.txt");
        File.WriteAllText(log, boot);
        TestContext.Out.WriteLine("console saved to " + log);
        Assert.That(reached, Is.True, "console so far (last 6000 characters):\n" + Tail(boot, 6000) + "\n" + Hart(machine));
        int at = 0;
        for (int i = 0; i < s_milestones.Length; i++)
        {
            int found = boot.IndexOf(s_milestones[i], at, System.StringComparison.Ordinal);
            Assert.That(found, Is.GreaterThanOrEqualTo(0), "milestone " + i + " \"" + s_milestones[i] + "\" missing after offset " + at);
            at = found + s_milestones[i].Length;
        }

        // Log in as root, as on QEMU.
        Type(machine, "root\r");
        Assert.That(RunUntil(machine, text, "Password: ", GuestSecondsLimit), Is.True, "no password prompt:\n" + Tail(text.ToString(), 2000));
        Type(machine, RootPassword + "\r");
        Assert.That(RunUntil(machine, text, "root@localhost:~# ", GuestSecondsLimit), Is.True, "no root shell:\n" + Tail(text.ToString(), 2000));
        int before = text.Length;
        Type(machine, "uname -m\r");
        Assert.That(RunUntil(machine, text, "root@localhost:~# ", GuestSecondsLimit), Is.True, "no prompt after uname:\n" + Tail(text.ToString(), 2000));
        File.WriteAllText(log, text.ToString());
        // The bytes as they arrive: the echo "uname -m" CR LF, bash turning bracketed paste off
        // (ESC [?2004l) and returning the cursor with a lone CR, then "riscv64" CR LF (the
        // terminal turns each line end into CR LF), and bracketed paste on again before the prompt.
        Assert.That(text.ToString(before, text.Length - before), Does.Contain("\x1b[?2004l\rriscv64\r\n"));
    }

    // Machine time, not instructions: an idle hart moves the clock without retiring anything, so
    // a boot that waits for something it never gets ends here. The 1 GHz hart retires one
    // instruction per cycle, a rate QEMU does not keep, so QEMU's 37 seconds is no guide to
    // this number.
    private const ulong GuestSecondsLimit = 5000;

    // The root password the gate sets through systemd-firstboot; a test value, not a machine default.
    private const string RootPassword = "retrocore";
    private const string RootCredential = "systemd.set_credential=passwd.plaintext-password.root:" + RootPassword;

    // Runs one million cycles at a time until the text ends with what is expected, or until
    // the machine's own clock passes the limit (an idle hart moves the clock, not the count).
    private static bool RunUntil(RiscVVirt machine, StringBuilder text, string expected, ulong guestSeconds)
    {
        ulong limit = guestSeconds * (ulong)RiscVVirt.ClockHz;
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
