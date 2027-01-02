//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Sleeping: the bus may run K clocks in one call when the chip says it has nothing to do
    /// for that long. The chip must then be in the same state as after K single clocks.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Ncr53C90SleepTests
    {
        private delegate void Scenario(Ncr53C90Bench bench);

        [Test]
        public void SelectionTimeout_KClocksInOneCallEqualKSingleClocks()
        {
            long end = 1 + (25 * 2) + 4 + (8192 * 2) + (1000 * 2);
            Compare(NoTargetFactor2, new long[] { 1, 2, 12, 13, 14, 35, 47, 51, 52, 55, 56, 59, 60, 5000, 16443, 16444, end - 1, end, end + 1, end + 5000 });

            end = 1 + (25 * 5) + 4 + (2 * 8192 * 5) + (1000 * 5);
            Compare(NoTargetFactor5, new long[] { 1, 31, 32, 86, 87, 120, 140, 50000, end - 1, end, end + 1 });
        }

        [Test]
        public void ResetPulse_KClocksInOneCallEqualKSingleClocks()
        {
            Compare(ResetBus, new long[] { 1, 2, 100, 519, 520, 521, 522, 2000 });
        }

        [Test]
        public void WholeSelectionWithATarget_KClocksInOneCallEqualKSingleClocks()
        {
            Compare(WholeCommand, new long[] { 1, 40, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 70, 75, 80, 90, 100, 120, 150, 300 });
        }

        [Test]
        public void WaitingForAFreeBus_KClocksInOneCallEqualKSingleClocks()
        {
            Compare(BusBusy, new long[] { 1, 2, 50, 100000 });
        }

        [Test]
        public void TheChipSaysHowLongItHasNothingToDo()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Run(2);
            Assert.That(b.Bus.ClocksUntilWork(), Is.GreaterThan(1_000_000_000L), "idle: nothing to do until a register is written");

            NoTargetFactor2(b);
            Assert.That(b.Bus.ClocksUntilWork(), Is.EqualTo(0), "a command was written: the next clock has work");
            b.Run(60);
            long until = b.Bus.ClocksUntilWork();
            Assert.That(until, Is.GreaterThan(16000).And.LessThan(16384), "inside the time-out the chip sleeps to its end");

            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            b.Run(2);
            Assert.That(b.Bus.ClocksUntilWork(), Is.GreaterThan(1_000_000_000L), "after the interrupt: nothing again");
        }

        private static string Snapshot(Ncr53C90Bench b)
        {
            StringBuilder text = new StringBuilder();
            text.Append("irq=").Append(b.Irq).Append(" rises=").Append(b.IrqRises);
            text.Append(" dreq=").Append(b.Dreq);
            text.Append(" lines=").Append(b.Lines.ToString("X3"));
            text.Append(" data=").Append(b.Bus.DataRead().ToString("X2"));
            text.Append(" step=").Append(b.Chip.SequencerStep);
            text.Append(" mode=").Append(b.Chip.Mode);
            text.Append(" regs=");
            for (uint register = 0; register < 16; register++)
            {
                text.Append(b.Chip.PeekByte(register).ToString("X2"));
            }

            text.Append(" counter=").Append(b.Chip.TransferCounter);
            text.Append(" until=").Append(b.Bus.ClocksUntilWork());
            return text.ToString();
        }

        private static void NoTargetFactor2(Ncr53C90Bench b)
        {
            b.Fill(0xC0, 0, 0, 0, 0, 0, 0);
            b.Command(CommandCode.SelectWithATN);
        }

        private static void NoTargetFactor5(Ncr53C90Bench b)
        {
            b.Wr(Ncr53C90Bench.RegClock, 5);
            b.Wr(Ncr53C90Bench.RegTimeout, 2);
            b.Command(CommandCode.SelectWithoutATN);
        }

        private static void ResetBus(Ncr53C90Bench b)
        {
            b.Wr(Ncr53C90Bench.RegClock, 4);
            b.Command(CommandCode.ResetSCSIBus);
        }

        private static void WholeCommand(Ncr53C90Bench b)
        {
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 1);
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Device.PlayTarget();
            b.Fill(0xC0, 0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithATN);
        }

        private static void BusBusy(Ncr53C90Bench b)
        {
            b.Device.Drive(SCSIControl.Busy, SCSIControl.Busy);
            b.Command(CommandCode.SelectWithoutATN);
        }

        private static void Compare(Scenario scenario, long[] points)
        {
            for (int i = 0; i < points.Length; i++)
            {
                Ncr53C90Bench single = new Ncr53C90Bench();
                scenario(single);
                for (long n = 0; n < points[i]; n++)
                {
                    single.Bus.Clock();
                }

                Ncr53C90Bench oneCall = new Ncr53C90Bench();
                scenario(oneCall);
                oneCall.RunInOneCall(points[i]);
                Assert.That(Snapshot(oneCall), Is.EqualTo(Snapshot(single)), "after " + points[i] + " clocks in one call");

                // And in uneven pieces.
                Ncr53C90Bench pieces = new Ncr53C90Bench();
                scenario(pieces);
                long left = points[i];
                long piece = 1;
                while (left > 0)
                {
                    long now = piece < left ? piece : left;
                    pieces.RunInOneCall(now);
                    left -= now;
                    piece = (piece * 3) + 1;
                }

                Assert.That(Snapshot(pieces), Is.EqualTo(Snapshot(single)), "after " + points[i] + " clocks in pieces");
            }
        }
    }
}
