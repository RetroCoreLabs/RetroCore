//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// Gate for plan Phase 2: NuttX boots to its NSH prompt, runs commands, and a sleep returns
/// after the time it was asked for.
/// </summary>
/// <remarks>
/// The expected text is QEMU 11's, from the same kernel (NuttX 13.1.0, rv-virt:nsh64, built
/// by build-guests.ps1 -Only nuttx) with the board documentation's command line on one hart:
/// qemu-system-riscv64 -semihosting -M virt,aclint=on -cpu rv64 -smp 1 -bios none -kernel
/// nuttx -nographic. NSH redraws its prompt with an erase-to-end-of-line (ESC [K) after it.
/// </remarks>
[TestFixture]
public class RiscVNuttxTests
{
    private const string Prompt = "nsh> \u001b[K";

    // Machine time for the 1 ms NuttX tick: one second is ClockHz CLINT ticks.
    private const ulong Second = (ulong)RiscVVirt.ClockHz;

    [Test]
    public void Nuttx_BootsToNsh_RunsCommands_AndSleepsOnTime()
    {
        string kernel = RiscV64NuttxMachine.KernelPath();
        Assert.That(File.Exists(kernel), Is.True, "image missing: " + kernel + " - run src/eng/scripts/riscv/build-guests.ps1 -Only nuttx");
        RiscV64NuttxMachine machine = new RiscV64NuttxMachine();
        StringBuilder text = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);

        Assert.That(RunUntil(machine, text, Prompt, 200), Is.True, "boot text so far:\n" + text);
        Assert.That(text.ToString(), Is.EqualTo("ABC" + Prompt));

        Command(machine, text, "echo hello", "echo hello\r\nhello\r\n" + Prompt);
        Command(machine, text, "ls /", "ls /\r\n/:\r\n dev/\r\n etc/\r\n proc/\r\n system/\r\n" + Prompt);
        Command(machine, text, "ls /dev", "ls /dev\r\n/dev:\r\n console\r\n null\r\n ram0\r\n ttyS0\r\n zero\r\n" + Prompt);

        // uname carries the build time, so only the parts a rebuild keeps are compared.
        text.Clear();
        Type(machine, "uname -a\r");
        Assert.That(RunUntil(machine, text, Prompt, 100), Is.True, "uname text so far:\n" + text);
        Assert.That(text.ToString(), Does.StartWith("uname -a\r\nNuttX 13.1.0 2b5c0de5 "));
        Assert.That(text.ToString(), Does.EndWith(" risc-v rv-virt\r\n" + Prompt));

        ulong before = machine.Clint.Mtime;
        // Three seconds of machine time to sleep two in: a slice is one million CPU cycles, so the
        // count follows the core clock (1 GHz since 2026-11-02, 10 MHz before).
        Command(machine, text, "sleep 2", "sleep 2\r\n" + Prompt, (int)(3 * machine.CpuHz / 1_000_000));
        ulong slept = machine.Clint.Mtime - before;
        Assert.That(slept, Is.GreaterThanOrEqualTo(2 * Second), "sleep 2 returned early: " + slept + " ticks");
        Assert.That(slept, Is.LessThan(2 * Second + Second / 5), "sleep 2 returned late: " + slept + " ticks");
    }

    // Types one line, runs until the prompt comes back (at most slices million cycles), and
    // compares everything in between.
    private static void Command(RiscVVirt machine, StringBuilder text, string line, string expected, int slices = 100)
    {
        text.Clear();
        Type(machine, line + "\r");
        Assert.That(RunUntil(machine, text, Prompt, slices), Is.True, line + " text so far:\n" + text);
        Assert.That(text.ToString(), Is.EqualTo(expected), line);
    }

    private static void Type(RiscVVirt machine, string line)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(line);
        for (int i = 0; i < bytes.Length; i++)
        {
            Assert.That(machine.PrimaryConsole.TryWriteByte(bytes[i]), Is.True, "console took byte " + i);
        }
    }

    // Runs one million instructions at a time until the text ends with what is expected.
    private static bool RunUntil(RiscVVirt machine, StringBuilder text, string expected, int slices)
    {
        for (int slice = 0; slice < slices; slice++)
        {
            machine.Run(1_000_000);
            if (text.ToString().EndsWith(expected, System.StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
