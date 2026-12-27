//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Emulated.Debugger;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Ctrl-E (byte 05) on the operator console's TCP connection ("tcp console") opens the RetroCore
    /// command console on that connection, like Ctrl-E in the RetroCore window, and CONT resumes.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class Nd100TcpConsoleBreakTests
    {
        /// <summary>
        /// A telnet client sends 05, a help command and CONT. The help text must come back on the
        /// connection, and the machine must run again after CONT. A second 05 stops it again and the
        /// prompt returns; closing the connection ends the session.
        /// </summary>
        [Test]
        [Timeout(60_000)]
        public void CtrlE_OnTcpConsole_RunsCommandsThere_ContResumes()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            var machine = new ND100Machine(MachineEnvironment.Test);
            var parser = new CommandParser();
            parser.machine = machine;

            // A loop the CPU runs at 100 octal (64): AAA 1 (172401 octal = 62721), JMP *-1 (124377 octal = 43263).
            Assert.That(machine.Dbg_Cpu.Dbg_WritePhysicalWord(64, 62721), Is.True);
            Assert.That(machine.Dbg_Cpu.Dbg_WritePhysicalWord(65, 43263), Is.True);

            int port = FreePort();
            Assert.That(machine.ConnectionManager.StartTcpServer(port), Is.True, "tcp start");
            Assert.That(machine.AttachConsoleToTcp(port), Is.True, "tcp console");

            bool exitAsked = true;
            var cpuThread = new Thread(() =>
            {
                machine.Run(64u, -1);
                exitAsked = ConsoleBreakSession.ServeIfRequested(machine, line =>
                {
                    parser.ParseCommand(line);
                    return false;
                });
            });
            cpuThread.IsBackground = true;
            cpuThread.Start();

            using var client = new TcpClient();
            client.Connect(IPAddress.Loopback, port);
            NetworkStream stream = client.GetStream();
            var received = new StringBuilder();

            Thread.Sleep(300); // let the CPU start; nothing is asserted on timing
            Send(stream, "\u0005");
            Assert.That(ReadUntil(stream, received, "Type CONT", 10_000), Is.True, "command console opened: " + received);

            Send(stream, "help tcp console\r");
            Assert.That(ReadUntil(stream, received, "is always on", 10_000), Is.True, "help output came back: " + received);

            ushort aBefore = machine.Dbg_Cpu.regs.currentRegisters.A;
            Send(stream, "cont\r");
            bool moved = false;
            for (int i = 0; i < 200 && !moved; i++)
            {
                Thread.Sleep(20);
                moved = machine.Dbg_Cpu.regs.currentRegisters.A != aBefore;
            }
            Assert.That(moved, Is.True, "the machine runs again after CONT");

            int promptsBefore = Count(received.ToString(), "> ");
            Send(stream, "\u0005");
            Assert.That(ReadUntilCount(stream, received, "> ", promptsBefore + 1, 10_000), Is.True, "second Ctrl-E gives the prompt again: " + received);

            client.Close();
            Assert.That(cpuThread.Join(10_000), Is.True, "closing the connection ends the session");
            Assert.That(exitAsked, Is.False);
        }

        /// <summary>
        /// After CONT from the TCP command console, a character the machine prints must reach the line
        /// exactly once (the window's copy of console output must not be sent to the line as well).
        /// </summary>
        [Test]
        [Timeout(60_000)]
        public void AfterCont_MachineOutput_ArrivesOnceOnTheLine()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            var machine = new ND100Machine(MachineEnvironment.Test);
            var parser = new CommandParser();
            parser.machine = machine;

            // At 100 octal (64): LDA *4 (044004) / JAZ *-1 (131377) / IOX 305 (164305, console output)
            // / JMP * (124000) / data word, 0 until the test stores the character to print.
            ushort[] code = { 18436, 45823, 59589, 43008, 0 };
            for (int i = 0; i < code.Length; i++)
                Assert.That(machine.Dbg_Cpu.Dbg_WritePhysicalWord((uint)(64 + i), code[i]), Is.True);

            int port = FreePort();
            Assert.That(machine.ConnectionManager.StartTcpServer(port), Is.True, "tcp start");
            Assert.That(machine.AttachConsoleToTcp(port), Is.True, "tcp console");

            var cpuThread = new Thread(() =>
            {
                machine.Run(64u, -1);
                ConsoleBreakSession.ServeIfRequested(machine, line =>
                {
                    parser.ParseCommand(line);
                    return false;
                });
            });
            cpuThread.IsBackground = true;
            cpuThread.Start();

            using var client = new TcpClient();
            client.Connect(IPAddress.Loopback, port);
            NetworkStream stream = client.GetStream();
            var received = new StringBuilder();

            Thread.Sleep(300);
            Send(stream, "\u0005");
            Assert.That(ReadUntil(stream, received, "Type CONT", 10_000), Is.True, "command console opened: " + received);
            Send(stream, "cont\r");
            Assert.That(ReadUntil(stream, received, "cont\r\n", 10_000), Is.True, "cont echoed: " + received);
            int afterCont = received.Length;

            Assert.That(machine.Dbg_Cpu.Dbg_WritePhysicalWord(68, 0x7E), Is.True); // '~'
            ReadUntilCount(stream, received, "~", 2, 3_000); // wait the full time for a second copy
            string tail = received.ToString().Substring(afterCont);
            Assert.That(Count(tail, "~"), Is.EqualTo(1), "the printed character arrives exactly once: [" + tail + "]");

            // Stop the machine again and leave, so the session ends.
            int prompts = Count(received.ToString(), "> ");
            Send(stream, "\u0005");
            Assert.That(ReadUntilCount(stream, received, "> ", prompts + 1, 10_000), Is.True, "stopped again");
            client.Close();
            Assert.That(cpuThread.Join(10_000), Is.True, "closing the connection ends the session");
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        private static void Send(NetworkStream s, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            s.Write(b, 0, b.Length);
        }

        private static bool ReadUntil(NetworkStream s, StringBuilder sb, string want, int ms)
        {
            return ReadUntilCount(s, sb, want, Count(sb.ToString(), want) + 1, ms);
        }

        private static bool ReadUntilCount(NetworkStream s, StringBuilder sb, string want, int count, int ms)
        {
            long end = Environment.TickCount64 + ms;
            byte[] buf = new byte[1024];
            while (Environment.TickCount64 < end)
            {
                if (Count(sb.ToString(), want) >= count) return true;
                if (s.DataAvailable)
                {
                    int n = s.Read(buf, 0, buf.Length);
                    for (int i = 0; i < n; i++)
                        sb.Append((char)buf[i]);
                }
                else
                {
                    Thread.Sleep(10);
                }
            }
            return Count(sb.ToString(), want) >= count;
        }

        private static int Count(string text, string want)
        {
            int n = 0;
            int at = text.IndexOf(want, StringComparison.Ordinal);
            while (at >= 0)
            {
                n++;
                at = text.IndexOf(want, at + want.Length, StringComparison.Ordinal);
            }
            return n;
        }
    }
}
