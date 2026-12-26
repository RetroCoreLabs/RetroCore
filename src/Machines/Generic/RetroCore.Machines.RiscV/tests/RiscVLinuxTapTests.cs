//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using RetroCore.CPU.RiscV;
using RetroIO.Network.Ethernet;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// TAP on Linux (host-networking-design.md section 5.1 and phase 6): the RISC-V Linux guest on
/// <c>tap:IFNAME</c>, and this computer pings the guest through the interface.
/// </summary>
/// <remarks>
/// <para>Runs on a Linux host only, and the TAP interface must already exist, belong to the user
/// running the test, and carry the host's address (RetroCore never creates one). For example,
/// once, as an admin: <c>sudo ip tuntap add dev rc0 mode tap user $USER</c>,
/// <c>sudo ip addr add 192.168.211.1/24 dev rc0</c>, <c>sudo ip link set rc0 up</c>; and
/// afterwards <c>sudo ip link delete rc0</c>.</para>
/// <para>Run parameters: <c>tap</c> (default rc0) and <c>guestaddress</c> (default
/// 192.168.211.2/24). The host's own <c>ping</c> program sends the pings while the test keeps
/// the machine running, so the replies come from the emulated guest.</para>
/// </remarks>
[TestFixture]
[NonParallelizable]
[Explicit("Needs Linux and a TAP interface made for the test; boots Linux: a few minutes. Run by name.")]
public class RiscVLinuxTapTests
{
    [Test]
    public void Linux_OnATapInterface_TheHostPingsTheGuest()
    {
        Assert.That(OperatingSystem.IsLinux(), Is.True, "TAP is Linux only");
        string tap = TestContext.Parameters.Get("tap", "rc0");
        string guest = TestContext.Parameters.Get("guestaddress", "192.168.211.2/24");
        string guestIp = guest.Split('/')[0];
        string firmware = RiscV64LinuxMachine.FirmwarePath();
        string kernel = RiscV64LinuxMachine.KernelPath();
        Assert.That(File.Exists(firmware) && File.Exists(kernel), Is.True, "images missing: " + firmware + ", " + kernel);

        RiscV64LinuxMachine machine = new RiscV64LinuxMachine();
        TapEthernetBackend link = new TapEthernetBackend(tap);
        machine.Ethernet.SetBackend(link);
        machine.Ethernet.Start();
        try
        {
            StringBuilder text = new StringBuilder();
            machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);
            Assert.That(RunUntil(machine, text, "retrocore login: ", 6000), Is.True, Tail(text));
            text.Clear();
            Type(machine, "root\r");
            Assert.That(RunUntil(machine, text, "# ", 500), Is.True, "login:\n" + text);
            Command(machine, text, "ip link set eth0 up");
            Command(machine, text, "ip addr add " + guest + " dev eth0");

            // The host's ping runs beside the machine; the machine keeps running until it ends.
            using Process ping = new Process();
            ping.StartInfo = new ProcessStartInfo("ping", "-c 4 -W 3 " + guestIp)
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            StringBuilder pingOut = new StringBuilder();
            ping.OutputDataReceived += (s, e) => { if (e.Data != null) lock (pingOut) pingOut.AppendLine(e.Data); };
            ping.Start();
            ping.BeginOutputReadLine();
            Stopwatch sw = Stopwatch.StartNew();
            while (!ping.HasExited && sw.Elapsed.TotalSeconds < 60)
            {
                machine.Run(1_000_000);
                machine.Ethernet.Poll();
            }
            if (!ping.HasExited)
            {
                ping.Kill();
            }
            ping.WaitForExit();
            string result;
            lock (pingOut) result = pingOut.ToString();
            TestContext.Out.WriteLine(result);
            TestContext.Out.WriteLine("tap " + tap + ": read " + link.FramesReceived + ", written " + link.FramesSent
                + ", write failures " + link.SendFailures + ", read errors " + link.ReceiveErrors);
            Assert.That(result, Does.Contain("4 packets transmitted, 4 received"), result);
        }
        finally
        {
            machine.Ethernet.Stop();
        }
    }

    private static string Command(RiscVVirt machine, StringBuilder text, string line)
    {
        text.Clear();
        Type(machine, line + "\r");
        Assert.That(RunUntil(machine, text, "# ", 3000), Is.True, line + ":\n" + Tail(text));
        string all = text.ToString();
        string echo = line + "\r\n";
        Assert.That(all.StartsWith(echo, StringComparison.Ordinal), Is.True, "echo of " + line + ":\n" + all);
        return all.Substring(echo.Length, all.Length - echo.Length - 2);
    }

    private static void Type(RiscVVirt machine, string line)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(line);
        for (int i = 0; i < bytes.Length; i++)
        {
            Assert.That(machine.PrimaryConsole.TryWriteByte(bytes[i]), Is.True, "console took byte " + i);
        }
    }

    private static string Tail(StringBuilder text)
    {
        return text.Length <= 6000 ? text.ToString() : text.ToString(text.Length - 6000, 6000);
    }

    private static bool RunUntil(RiscVVirt machine, StringBuilder text, string expected, int slices)
    {
        for (int slice = 0; slice < slices; slice++)
        {
            machine.Run(1_000_000);
            machine.Ethernet.Poll();
            if (text.Length >= expected.Length && text.ToString(text.Length - expected.Length, expected.Length) == expected) return true;
        }
        return false;
    }
}
