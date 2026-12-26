//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// What the TDV 2200/9 S firmware answers to ESC P T C ESC \ and ESC P T A ESC \ (read the cell at the
    /// cursor), measured on the real firmware for RetroTerm (its PLAN item T-B1c, 23 December 2026).
    /// </summary>
    /// <remarks>
    /// Nothing. U32 8C72 reads 'A' (13B7, the attribute) or 'C' (1472, the character) into B, then
    /// fetches the next byte with 21F1 and returns unless it is 1Bh (8C8D). 21F1 waits by taking over
    /// the NORMAL receive vector 5800 (21F7-21FA), which only printable bytes reach; ESC is a control
    /// byte and goes to the control vector instead, so 21F1 comes back with A = 00h, the compare fails
    /// and 8B8C (send three digits) is never called. Seen here: 8C72 and both readers run, A is 00h
    /// at 8C8D every time, 8B8C and 842A are never reached, and the host gets no byte.
    /// </remarks>
    [TestFixture]
    public class Tdv2200ReadCellTests
    {
        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.ReadCellTests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
        }

        // Counts the visits to the firmware addresses retro-tdv named for ESC P T (2733, 8C9B, 8C72, 8B8C, 842A).
        private sealed class Visits : RetroCore.CPU.Base.IDebuggerHost
        {
            public readonly int[] Count = new int[0x10000];

            public RetroCore.CPU.Intel8080.Cpu8080? Cpu;

            public readonly System.Text.StringBuilder AtEscCompare = new System.Text.StringBuilder();

            // Counted here: ShouldBreak is asked before every fetch (CpuBase 558); OnInstructionExecuted
            // is not called by every CPU.
            public bool ShouldBreak(uint pc)
            {
                Count[pc & 0xFFFF]++;
                if ((pc & 0xFFFF) == 0x8C8D && Cpu != null)
                {
                    AtEscCompare.Append(Cpu.Registers.A.ToString("X2")).Append(' ');
                }

                return false;
            }

            public void OnInstructionExecuted(uint pc, RetroCore.Debugger.Abstractions.InstructionFlags flags)
            {
            }
        }

        private static string Show(byte[] bytes)
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                text.Append(bytes[i].ToString("X2")).Append(' ');
            }

            return text.ToString();
        }

        private static byte[] Ask(Tdv2200SpecRig rig, string prefix, char what)
        {
            byte[] p = System.Text.Encoding.ASCII.GetBytes(prefix);
            byte[] q = new byte[p.Length + 5];
            Array.Copy(p, q, p.Length);
            q[p.Length] = 0x1B;
            q[p.Length + 1] = (byte)'P';
            q[p.Length + 2] = (byte)'T';
            q[p.Length + 3] = (byte)what;
            byte[] all = new byte[q.Length + 2];
            Array.Copy(q, all, q.Length);
            all[q.Length] = 0x1B;
            all[q.Length + 1] = (byte)'\\';
            rig.SendFromHost(p);
            rig.RunUntilQuiet();
            rig.SendFromHost(all.AsSpan(p.Length));
            rig.RunUntilQuiet();
            return rig.TakeHostBytes();
        }

        [Test]
        public void ReadCell_SendsNothing_BecauseTheEscOfTheTerminatorNeverReachesIt()
        {
            byte[] setup = new byte[11];
            Array.Copy(TDV2200Machine.FactoryParameters, setup, 11);
            setup[3] = Tdv2200SpecGenerator.OnlineSetupByte3;
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, s_nvramScratch);
            rig.SendFromHost(new byte[] { 0x19, 0x1B, (byte)'Q', 0x1B, (byte)'[', (byte)'6', (byte)'6', (byte)'h' });   // clear, then Extended Control on: ESC Q (handler 26D2 with 5F22 = 0) and CSI 66 h
            rig.RunUntilQuiet();
            rig.TakeHostBytes();

            // Sanity: the cursor position report, CSI 6 n.
            rig.SendFromHost(new byte[] { 0x1B, (byte)'[', (byte)'6', (byte)'n' });
            rig.RunUntilQuiet();
            TestContext.Out.WriteLine("CSI 6 n: " + Show(rig.TakeHostBytes()));

            var visits = new Visits();
            visits.Cpu = rig.Machine.Intel8085;
            rig.Machine.Intel8085.Debugger = visits;

            // 'A' at home, then the cursor back home (BS).
            byte[] c1 = Ask(rig, "A\b", 'C');
            byte[] a1 = Ask(rig, "", 'A');
            Tdv2200ScreenState s = rig.Snapshot();
            TestContext.Out.WriteLine("C on 'A': " + Show(c1));
            TestContext.Out.WriteLine("A on 'A': " + Show(a1));
            TestContext.Out.WriteLine("cursor after: row " + s.CursorRow + " column " + s.CursorColumn);

            // Reverse video 'z' (CSI 7 m), then back over it.
            byte[] c2 = Ask(rig, "\u001b[7mz\b", 'C');
            byte[] a2 = Ask(rig, "", 'A');
            TestContext.Out.WriteLine("C on reverse 'z': " + Show(c2));
            TestContext.Out.WriteLine("A on reverse 'z': " + Show(a2));

            // An empty cell (blank row 5).
            byte[] c3 = Ask(rig, "\u001b[6;1H", 'C');
            byte[] a3 = Ask(rig, "", 'A');
            TestContext.Out.WriteLine("C on empty: " + Show(c3));
            TestContext.Out.WriteLine("A on empty: " + Show(a3));
            int[] at = { 0x00A0, 0x00AF, 0x13B7, 0x1472, 0x21F1, 0x2718, 0x2733, 0x8C9B, 0x8C72, 0x8B8C, 0x842A, 0x8BF3 };
            for (int i = 0; i < at.Length; i++)
            {
                TestContext.Out.WriteLine("visits " + at[i].ToString("X4") + ": " + visits.Count[at[i]]);
            }

            long total = 0;
            var hot = new System.Text.StringBuilder();
            for (int a = 0x8C72; a < 0x8CA0; a++)
            {
                total += visits.Count[a];
                if (visits.Count[a] > 0) hot.Append(a.ToString("X4")).Append('=').Append(visits.Count[a]).Append(' ');
            }

            long all = 0;
            for (int a = 0; a < 0x10000; a++) all += visits.Count[a];
            TestContext.Out.WriteLine("visits all " + all + "; 8C72-8C9F: " + hot);
            TestContext.Out.WriteLine("visits A at 8C8D: " + visits.AtEscCompare);
            Assert.That(c1.Length + a1.Length + c2.Length + a2.Length + c3.Length + a3.Length, Is.EqualTo(0), "no answer to ESC P T");
            Assert.That(visits.Count[0x8C72], Is.EqualTo(6), "the T branch ran for each request");
            Assert.That(visits.Count[0x8B8C], Is.EqualTo(0), "the digit sender never ran");
            Assert.That(visits.AtEscCompare.ToString(), Is.EqualTo("00 00 00 00 00 00 "), "21F1 never hands ESC back");
        }
    }
}
