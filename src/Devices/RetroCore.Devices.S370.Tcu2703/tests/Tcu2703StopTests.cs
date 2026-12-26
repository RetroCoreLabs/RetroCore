//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Devices.S370.CommLines;
using static RetroCore.Devices.S370.Tcu2703.Tests.Tcu2703TestRig;

namespace RetroCore.Devices.S370.Tcu2703.Tests
{
    /// <summary>
    /// A path that is not built, or that the manual leaves open, is answered by the one line that
    /// met it; the other lines go on (GA27-2703-2: the sense byte is per line, MCW-2; nothing in the
    /// manual stops a line set). At initial selection the command gets Unit Check alone with Command
    /// Reject (page 30: a command not acceptable to the 2703 gets Unit Check at initial selection;
    /// pages 31-34.1: "a command that is not defined or cannot be executed by the 2703"). Met in the
    /// middle of an operation the command ends with Channel End, Device End and Unit Check, sense
    /// Equipment Check (page 31: a check condition detected within the 2703). The machine's problem
    /// list names each gap once per line.
    /// </summary>
    /// <remarks>
    /// Before 2026-12-03 these tests held the earlier rule, copied from the 3705's hard stop: the
    /// whole line set stopped, Intervention Required, and condition code 3 for every line. The 2703
    /// manual has no such stop (page 34: Intervention Required is for a data set or line not ready),
    /// so the tests were changed to the rule above.
    /// </remarks>
    [TestFixture]
    public class Tcu2703StopTests
    {
        /// <summary>Wrap (not built, page 25): Unit Check alone at selection, Command Reject on that line, the problem named.</summary>
        [Test]
        [Timeout(10_000)]
        public void NotBuilt_Wrap_CommandRejectAtSelection()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype, 2);
            List<string> reported = new List<string>();
            rig.Tcu.Problem += m => reported.Add(m);
            Assert.That(rig.Start(Tcu2703Commands.Wrap), Is.EqualTo(1), "refused at initial selection: CSW stored");
            Assert.That(rig.CswUnit, Is.EqualTo(UC), "Unit Check alone");
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.CommandReject));
            Assert.That(reported.Count, Is.EqualTo(1));
            Assert.That(reported[0], Does.Contain("Wrap"));
            Assert.That(rig.Tcu.LastProblem, Is.EqualTo(reported[0]));

            // The line itself and the other line still answer.
            Assert.That(rig.Start(Tcu2703Commands.NoOp, line: 0), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
            Assert.That(rig.Start(Tcu2703Commands.NoOp, line: 1), Is.EqualTo(0));
            Assert.That(Unit(rig.Interruption()), Is.EqualTo(CE | DE));
        }

        /// <summary>Poll on an IBM Terminal Control Type I line without the 2741 Break feature (page 25, not built): Command Reject, the line goes on.</summary>
        [Test]
        [Timeout(10_000)]
        public void NotBuilt_PollOnTypeI_CommandRejectAtSelection()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Ibm2741Correspondence, break2741: false);
            Assert.That(rig.Start(Tcu2703Commands.Poll), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UC));
            Assert.That(rig.Tcu.LastProblem, Does.Contain("Poll"));
            rig.Run(10_000_000);
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.CommandReject));
        }

        /// <summary>Break on a 2741 Break line (pages 25 and 34.1 disagree): Command Reject, the problem named.</summary>
        [Test]
        [Timeout(10_000)]
        public void Open_BreakOn2741BreakLine_CommandRejectAtSelection()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Ibm2741Correspondence, break2741: true);
            Assert.That(rig.Start(Tcu2703Commands.Break), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UC));
            Assert.That(rig.Sense(), Is.EqualTo(Tcu2703Sense.CommandReject));
            Assert.That(rig.Tcu.LastProblem, Does.Contain("Break"));
        }

        /// <summary>A Read running on another line is not touched when a line meets a gap at selection.</summary>
        [Test]
        [Timeout(10_000)]
        public void Reject_LeavesTheOtherLinesRunning()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype, 2);
            rig.EnableConnected(1);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x400, Sli, 10, 1), Is.EqualTo(0));
            Assert.That(rig.Quiet(50_000_000), Is.True);
            Assert.That(rig.Start(Tcu2703Commands.Wrap, line: 0), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(UC));
            Assert.That(rig.Quiet(100_000_000), Is.True, "the Read on line 1 runs on");
            Assert.That(rig.Tcu.Line(1).Command, Is.EqualTo("Read"));

            // And it still takes characters and ends on X-OFF as usual (page 44).
            rig.Hosts[1].Type("\u0013");
            ulong csw = rig.Interruption(2_000_000_000);
            Assert.That(Unit(csw), Is.EqualTo(CE | DE));
        }

        /// <summary>A polling program meets the same gap again and again: the problem list names it once per line.</summary>
        [Test]
        [Timeout(10_000)]
        public void Gap_NamedOncePerLine()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Teletype, 2);
            int count = 0;
            rig.Tcu.Problem += _ => count++;
            for (int i = 0; i < 5; i++)
            {
                Assert.That(rig.Start(Tcu2703Commands.Wrap, line: 0), Is.EqualTo(1));
                Assert.That(rig.CswUnit, Is.EqualTo(UC), "rejected every time, round " + i);
            }

            Assert.That(count, Is.EqualTo(1));
            Assert.That(rig.Start(Tcu2703Commands.Wrap, line: 1), Is.EqualTo(1));
            Assert.That(count, Is.EqualTo(2), "the other line names its own");
        }

        /// <summary>
        /// EOB in a Write on an IBM Type I line starts the LRC sequence, not given by page 39: met in
        /// the middle of the Write, which ends with Channel End, Device End and Unit Check, sense
        /// Equipment Check; a Read on the other line runs on.
        /// </summary>
        [Test]
        [Timeout(10_000)]
        public void Gap_InTheMiddleOfAWrite_EquipmentCheck_OtherLineRuns()
        {
            Tcu2703TestRig rig = new Tcu2703TestRig(Tcu2703LineKind.Ibm2741Correspondence, 2);
            rig.EnableConnected(0);
            rig.EnableConnected(1);
            Assert.That(rig.Start(Tcu2703Commands.Read, 0x700, Sli, 20, 1), Is.EqualTo(0));
            int count = 0;
            rig.Tcu.Problem += _ => count++;

            // EOA, 'i', EOB.
            rig.Data(0x600, 0x16, 0x4C, IbmByte(Ibm2741Code.EndOfBlockCode));
            Assert.That(rig.Start(Tcu2703Commands.Write, 0x600, Sli, 3, 0), Is.EqualTo(0));
            ulong csw = rig.Interruption(2_000_000_000);
            Assert.That(Unit(csw), Is.EqualTo(CE | DE | UC));
            Assert.That(count, Is.EqualTo(1));
            Assert.That(rig.Tcu.LastProblem, Does.Contain("LRC"));
            Assert.That(rig.Tcu.Line(1).Command, Is.EqualTo("Read"), "the other line's Read runs on");
            Assert.That(rig.Sense(0), Is.EqualTo(Tcu2703Sense.EquipmentCheck));
            Assert.That(rig.Tcu.Line(1).Command, Is.EqualTo("Read"));
        }

        /// <summary>The byte S B A 8 4 2 1 C of a 2741 line code (B in bit 0 of the code), as Tcu2703Line maps it (page 39).</summary>
        private static byte IbmByte(int code)
        {
            int b = 0;
            for (int k = 0; k < 7; k++) b |= ((code >> k) & 1) << (6 - k);
            return (byte)b;
        }
    }
}
