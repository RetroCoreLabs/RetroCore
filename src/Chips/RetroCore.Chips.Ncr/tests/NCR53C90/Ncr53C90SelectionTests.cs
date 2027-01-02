//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 31, 35, 36, 39, 45, 46, 51, 53 and 54
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 8, 16, 17 and 20
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 17, 23, 30 and 31
//

using NUnit.Framework;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Arbitration and the select commands: every way a selection can end, with the interrupt,
    /// the status and the sequence step the data sheet gives for it.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Ncr53C90SelectionTests
    {
        private const byte Identify = 0xC0;

        private static readonly byte[] s_clockRegister = { 0, 2, 3, 4, 5, 6, 7 };
        private static readonly int[] s_clockFactor = { 8, 2, 3, 4, 5, 6, 7 };

        // ── No target ──

        [Test]
        public void NoTarget_TimesOutAfterTheCountOfTheDataSheet_ForEveryClockConversionValue_C90Page35()
        {
            for (int i = 0; i < s_clockRegister.Length; i++)
            {
                for (int register = 1; register <= 3; register += 2)
                {
                    Ncr53C90Bench b = new Ncr53C90Bench();
                    b.Wr(Ncr53C90Bench.RegClock, s_clockRegister[i]);
                    b.Wr(Ncr53C90Bench.RegTimeout, (byte)register);
                    b.Fill(Identify, 0, 0, 0, 0, 0, 0);
                    b.Command(CommandCode.SelectWithATN);

                    int clocks = b.RunToInterrupt(400_000);
                    string what = "clock conversion " + s_clockRegister[i] + ", time-out register " + register;
                    Assert.That(clocks, Is.EqualTo(TimeoutClocks(s_clockFactor[i], register)), what);
                }
            }
        }

        [Test]
        public void NoTarget_OneMoreInTheTimeoutRegisterIs8192ConversionClocksMore_C90Page35()
        {
            for (int i = 0; i < s_clockRegister.Length; i++)
            {
                int[] clocks = new int[2];
                for (int n = 0; n < 2; n++)
                {
                    Ncr53C90Bench b = new Ncr53C90Bench();
                    b.Wr(Ncr53C90Bench.RegClock, s_clockRegister[i]);
                    b.Wr(Ncr53C90Bench.RegTimeout, (byte)(4 + n));
                    b.Command(CommandCode.SelectWithoutATN);
                    clocks[n] = b.RunToInterrupt(600_000);
                    Assert.That(clocks[n], Is.GreaterThan(0));
                }

                Assert.That(clocks[1] - clocks[0], Is.EqualTo(8192 * s_clockFactor[i]), "clock conversion " + s_clockRegister[i]);
            }
        }

        [Test]
        public void NoTarget_EverySelectCommandEndsWithDisconnectAndStepZero_C90Page46()
        {
            byte[] commands = { 0x41, 0x42, 0x43, 0x46, 0x40 };
            for (int i = 0; i < commands.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench(Ncr53C90Model.Ncr53C90A);
                b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
                b.Fill(Identify, 1, 2, 3, 4, 5, 6);
                b.Wr(Ncr53C90Bench.RegCommand, commands[i]);
                Assert.That(b.RunToInterrupt(), Is.GreaterThan(0), commands[i].ToString("X2"));

                Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(0), commands[i].ToString("X2"));
                Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x78, Is.EqualTo(0));
                Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x20), "disconnect alone");
                Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected));
                Assert.That(b.Lines, Is.EqualTo(0u), "every line released");
                Assert.That(b.Bus.DataRead(), Is.EqualTo(0));
                Assert.That(b.Chip.FifoCount, Is.EqualTo(7), "the bytes are still in the FIFO");
            }
        }

        [Test]
        public void TheLinesOfArbitrationAndSelection_FollowTheFlowCharts_C90Pages53And54()
        {
            const int F = 2;
            bool[] withAtn = { false, true };
            for (int i = 0; i < 2; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench();
                b.Wr(Ncr53C90Bench.RegDestination, 5);
                b.Command(withAtn[i] ? CommandCode.SelectWithATN : CommandCode.SelectWithoutATN);
                Assert.That(b.Lines, Is.EqualTo(0u), "nothing before the first clock");

                // "BUS FREE WAIT" 1200 ns.
                b.Run(6 * F);
                Assert.That(b.Lines, Is.EqualTo(0u), "bus free wait");
                b.Run(1);
                Assert.That(b.Lines, Is.EqualTo((uint)SCSIControl.Busy), "arbitration: BSY");
                Assert.That(b.Bus.DataRead(), Is.EqualTo(0x80), "arbitration: the own ID bit");

                // "more than 2200 ns and won": SEL.
                b.Run((11 * F) - 1);
                Assert.That(b.Line(SCSIControl.Select), Is.False);
                b.Run(1);
                Assert.That(b.Lines, Is.EqualTo((uint)(SCSIControl.Busy | SCSIControl.Select)));
                Assert.That(b.Bus.DataRead(), Is.EqualTo(0x80));

                // After 1200 ns: both IDs, ATN for a select with ATN.
                b.Run(6 * F);
                uint atn = withAtn[i] ? (uint)SCSIControl.Attention : 0u;
                Assert.That(b.Lines, Is.EqualTo((uint)(SCSIControl.Busy | SCSIControl.Select) | atn));
                Assert.That(b.Bus.DataRead(), Is.EqualTo(0xA0), "the OR of the own and the destination ID (page 36)");

                // After 4 clocks: BSY released.
                b.Run(3);
                Assert.That(b.Line(SCSIControl.Busy), Is.True);
                b.Run(1);
                Assert.That(b.Lines, Is.EqualTo((uint)SCSIControl.Select | atn), "BSY released, SEL and ATN stay");
                Assert.That(b.Bus.DataRead(), Is.EqualTo(0xA0));

                // 400 ns, then the time-out; at its end the IDs go off the data lines and SEL
                // stays for the selection abort time.
                b.Run((2 * F) + (8192 * F));
                Assert.That(b.Bus.DataRead(), Is.EqualTo(0), "time-out: data lines released");
                Assert.That(b.Line(SCSIControl.Select), Is.True, "SEL is held through the abort time");
                Assert.That(b.Irq, Is.False);
                b.Run((1000 * F) - 1);
                Assert.That(b.Irq, Is.False);
                b.Run(1);
                Assert.That(b.Irq, Is.True);
                Assert.That(b.Lines, Is.EqualTo(0u));
            }
        }

        [Test]
        public void BusyInsideTheAbortTime_StillCounts_C90Page54()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.SelectWithoutATN);
            b.Run(TimeoutClocks(2, 1) - 500);
            Assert.That(b.Bus.DataRead(), Is.EqualTo(0), "set-up: inside the abort time");

            b.Device.Drive(SCSIControl.Busy, SCSIControl.Busy);
            b.Run(1);
            Assert.That(b.Line(SCSIControl.Select), Is.True, "deskew wait of two clocks");
            b.Run(2);
            Assert.That(b.Line(SCSIControl.Select), Is.False, "SEL released: the selection is made");
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Initiator));
            Assert.That(b.Irq, Is.False);
        }

        // ── Arbitration ──

        [Test]
        public void BusBusy_TheChipWaitsForABusFreeOf1200Nanoseconds_C90Page53()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Device.Drive(SCSIControl.Busy, SCSIControl.Busy);
            b.Command(CommandCode.SelectWithoutATN);
            b.Run(500);
            Assert.That(b.Lines, Is.EqualTo((uint)SCSIControl.Busy), "the chip drives nothing");
            Assert.That(b.Bus.DataRead(), Is.EqualTo(0));

            b.Device.Drive(0, SCSIControl.Busy);
            b.Run(12);
            Assert.That(b.Line(SCSIControl.Busy), Is.False);
            b.Run(1);
            Assert.That(b.Line(SCSIControl.Busy), Is.True, "arbitration starts after six conversion clocks of free bus");
        }

        [Test]
        public void LostArbitration_ToAHigherId_TheChipLetsGoAndTriesAgain_C90Page53_C94Page17()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Wr(Ncr53C90Bench.RegConfig1, 3);
            b.Command(CommandCode.EnableSelectionReselection);
            b.Command(CommandCode.SelectWithoutATN);
            b.Run(1 + 12);
            Assert.That(b.Bus.DataRead(), Is.EqualTo(0x08), "set-up: the chip arbitrates as ID 3");

            // Another device arbitrates with ID 6 at the same time.
            b.Device.Drive(SCSIControl.Busy, SCSIControl.Busy);
            b.Device.DriveData(0x40);
            b.Run(22);
            Assert.That(b.Bus.DataRead(), Is.EqualTo(0x40), "lost: the chip took its ID off the bus");
            Assert.That(b.Line(SCSIControl.Select), Is.False, "lost: no SEL from the chip");
            Assert.That(b.Irq, Is.False, "a lost arbitration gives no interrupt");

            b.Device.Drive(0, SCSIControl.Busy);
            b.Device.DriveData(0);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(TimeoutClocks(2, 1) - 2), "the whole selection runs again");
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x20));
        }

        [Test]
        public void LostArbitration_WhenAnotherDeviceDrivesSel_C90Page53()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.SelectWithoutATN);
            b.Run(1 + 12 + 4);
            Assert.That(b.Line(SCSIControl.Busy), Is.True, "set-up: arbitrating");

            b.Device.Drive(SCSIControl.Select | SCSIControl.Busy, SCSIControl.Select | SCSIControl.Busy);
            b.Run(2);
            Assert.That(b.Bus.DataRead(), Is.EqualTo(0), "the chip left the bus");
            b.Device.Drive(0, SCSIControl.Select | SCSIControl.Busy);
            Assert.That(b.Line(SCSIControl.Busy), Is.False);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0), "it tries again when the bus is free");
        }

        [Test]
        public void WinningArbitration_TurnsOffEnabledSelection_C90APage8()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.EnableSelectionReselection);
            b.Command(CommandCode.SelectWithoutATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            b.Rd(Ncr53C90Bench.RegInterrupt);

            b.Device.SelectChip(1 << Ncr53C90Bench.ChipId, false);
            b.Run(200);
            Assert.That(b.Line(SCSIControl.Busy), Is.False, "the chip no longer answers a selection");
        }

        // ── Select without ATN: 53C90 data sheet page 46 ──

        [Test]
        public void SelectWithoutAtn_WholeCommandBlockSent_Step4_C90Page46()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Device.PlayTarget();
            b.Fill(0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithoutATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));

            Assert.That(b.Device.SelectionData, Is.EqualTo(0x84), "own ID 7 and destination ID 2");
            Assert.That(b.Device.AtnAtSelectionEnd, Is.False);
            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { 0x12, 1, 2, 3, 4, 5 }));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x07, Is.EqualTo(Ncr53C90Bench.PhaseStatus), "the phase the target asks for");
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(4));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18), "function complete and bus service");
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Initiator));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(0));
        }

        [Test]
        public void SelectWithoutAtn_TargetNotInCommandPhase_Step2_C90Page46()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x02);
            b.Device.PlayTarget();
            b.Fill(0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithoutATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(6), "no command byte was sent");
        }

        [Test]
        public void SelectWithoutAtn_CommandPhaseEndsEarly_Step3_C90Page46()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 3);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x02);
            b.Device.PlayTarget();
            b.Fill(0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithoutATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(3));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { 0x12, 1, 2 }));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(3), "the rest stays in the FIFO");
        }

        [Test]
        public void Select_TargetWantsMoreCommandBytesThanGiven_PadBytesAreSent_C90Page51()
        {
            // Two bytes given, the target asks for six: four pad bytes, step 4.
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Device.PlayTarget();
            b.Fill(0x12, 0x34);
            b.Command(CommandCode.SelectWithoutATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { 0x12, 0x34, 0, 0, 0, 0 }));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(4));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));

            // No byte given at all: "Cmd Phase and REQ and Cmp (SEQ = 3)", then pad bytes.
            b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Device.PlayTarget();
            b.Command(CommandCode.SelectWithoutATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { 0, 0, 0, 0, 0, 0 }));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(3));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
        }

        // ── Select with ATN: 53C90 data sheet page 45 ──

        [Test]
        public void SelectWithAtn_MessageAndCommandSent_Step4_AtnReleasedBeforeTheMessageByte_C90Page45()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 1);
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.AddPhase(Ncr53C90Bench.PhaseDataIn, 0x99);
            b.Device.PlayTarget();
            b.Fill(Identify, 0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));

            Assert.That(b.Device.AtnAtSelectionEnd, Is.True, "ATN is driven through the selection");
            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { Identify, 0x12, 1, 2, 3, 4, 5 }));
            Assert.That(b.Device.ReceivedInfo[0], Is.EqualTo(0), "ATN was off when the message byte was acknowledged");
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x07, Is.EqualTo(Ncr53C90Bench.PhaseDataIn));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(4));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
        }

        [Test]
        public void SelectWithAtn_TargetSkipsMessageOut_Step0_AtnStays_C90Page45()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.Device.PlayTarget();
            b.Fill(Identify, 0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
            Assert.That(b.Line(SCSIControl.Attention), Is.True, "ATN is still driven");
            Assert.That(b.Chip.FifoCount, Is.EqualTo(7));
            Assert.That(b.Device.Received, Is.Empty);
        }

        [Test]
        public void SelectWithAtn_NoCommandPhaseAfterTheMessage_Step2_C90Page45()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 1);
            b.AddPhase(Ncr53C90Bench.PhaseMessageIn, 0x07);
            b.Device.PlayTarget();
            b.Fill(Identify, 0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(6));
        }

        [Test]
        public void SelectWithAtn_CommandPhaseEndsEarly_Step3_C90Page45()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 1);
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 2);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x02);
            b.Device.PlayTarget();
            b.Fill(Identify, 0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(3));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(4));
        }

        // ── Select with ATN and stop: 53C90 data sheet page 45 ──

        [Test]
        public void SelectWithAtnAndStop_OneMessageByte_Step1_AtnStays_C90Page45()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 2);
            b.Device.PlayTarget();
            b.Fill(Identify, 0x01, 0x03);
            b.Command(CommandCode.SelectWithATNAndStop);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));

            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { Identify }), "one byte and no more");
            Assert.That(b.Device.ReceivedInfo[0], Is.EqualTo(1), "ATN stays on through the byte");
            Assert.That(b.Line(SCSIControl.Attention), Is.True);
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(1));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(2));
        }

        [Test]
        public void SelectWithAtnAndStop_TargetSkipsMessageOut_Step0_C90Page45()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.Device.PlayTarget();
            b.Fill(Identify);
            b.Command(CommandCode.SelectWithATNAndStop);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(1));
        }

        // ── Select with ATN3: 53C90A manual pages 16 and 17 ──

        [Test]
        public void SelectWithAtn3_ThreeMessageBytes_AtnReleasedBeforeTheThird_C90APage17()
        {
            Ncr53C90Bench b = new Ncr53C90Bench(Ncr53C90Model.Ncr53C90A);
            b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 3);
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Device.PlayTarget();
            b.Fill(Identify, 0x20, 0x05, 0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithATN3);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));

            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { Identify, 0x20, 0x05, 0x12, 1, 2, 3, 4, 5 }));
            Assert.That(b.Device.ReceivedInfo[0], Is.EqualTo(1), "ATN on at the first message byte");
            Assert.That(b.Device.ReceivedInfo[1], Is.EqualTo(1), "ATN on at the second");
            Assert.That(b.Device.ReceivedInfo[2], Is.EqualTo(0), "ATN off at the third");
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(4));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
        }

        [Test]
        public void SelectWithAtn3_TargetLeavesMessageOutEarly_Step2_C90APage17()
        {
            Ncr53C90Bench b = new Ncr53C90Bench(Ncr53C90Model.Ncr53C90A);
            b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 1);
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.Device.PlayTarget();
            b.Fill(Identify, 0x20, 0x05, 0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithATN3);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
            Assert.That(b.Line(SCSIControl.Attention), Is.True, "ATN was not yet released");
        }

        // ── The target drops out ──

        [Test]
        public void TargetLetsGoRightAfterTheSelection_DisconnectInterrupt_C90Page35()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Device.DropBeforePhase = 0;
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.Device.PlayTarget();
            b.Fill(0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithoutATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.WasSelected, Is.True, "set-up: the target was selected");
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x20), "disconnect, no function complete");
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected));
            Assert.That(b.Lines, Is.EqualTo(0u));
        }

        [Test]
        public void TargetLetsGoAfterTheMessageByte_DisconnectInterrupt_C90Page35()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Device.DropBeforePhase = 1;
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 1);
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.Device.PlayTarget();
            b.Fill(Identify, 0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { Identify }));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(1), "the message byte was sent");
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x20));
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected));
        }

        [Test]
        public void TargetLetsGoInTheMiddleOfTheCommandBlock_DisconnectInterrupt_C90Page35()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Device.DropBeforePhase = 1;
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 3);
            b.Device.PlayTarget();
            b.Fill(0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithoutATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(3));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x20));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(3));
        }

        // ── Other ──

        [Test]
        public void SelectWithDma_TheBytesComeThroughTheDmaLines_C94Page30()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 1);
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Device.PlayTarget();
            byte[] bytes = { Identify, 0x12, 1, 2, 3, 4, 5 };
            for (int i = 0; i < bytes.Length; i++)
            {
                b.DmaOut.Enqueue(bytes[i]);
            }

            b.SetCount(7);
            b.Command(CommandCode.SelectWithATN, dma: true);
            b.ServeDma();
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.Received, Is.EqualTo(bytes));
            Assert.That(b.DmaOut.Count, Is.EqualTo(0));
            Assert.That(b.Dreq, Is.False);
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0x10), "transfer count zero");
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(4));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18));
        }

        [Test]
        public void SelectWithDma_NoTarget_WhenTheBytesAreAskedFor_IsTheValueKeptInTheTimingFile()
        {
            // In no document for the select commands. The pin description of DREQ (53C90A
            // manual page 4) read to the letter says at once; the chip has so far waited for
            // the target. Both are checked against Ncr53C90Timing.SelectAsksForDmaBytesAtOnce.
            Ncr53C90Bench b = new Ncr53C90Bench();
            for (int i = 0; i < 7; i++)
            {
                b.DmaOut.Enqueue((byte)i);
            }

            b.SetCount(7);
            b.Command(CommandCode.SelectWithATN, dma: true);
            b.ServeDma();
            bool atOnce = Ncr53C90Timing.SelectAsksForDmaBytesAtOnce;
            Assert.That(b.DmaOut.Count, Is.EqualTo(atOnce ? 0 : 7), "bytes left with the DMA controller");
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.DmaOut.Count, Is.EqualTo(atOnce ? 0 : 7), "the same after the time-out");
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(atOnce ? 0x10 : 0x00), "transfer count zero");
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x20), "disconnect alone");
            Assert.That(b.Chip.FifoCount, Is.EqualTo(atOnce ? 7 : 0), "bytes in the FIFO");
            Assert.That(b.Chip.TransferCounter, Is.EqualTo(atOnce ? 0 : 7), "the counter");
            Assert.That(b.Dreq, Is.False);
        }

        [Test]
        public void SelectionComplete_ThrowsAwayAWaitingCommand_C90Page31()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.AddPhaseOut(Ncr53C90Bench.PhaseDataOut, 1);
            b.Device.PlayTarget();
            b.Fill(0x12, 1, 2, 3, 4, 5);
            b.Command(CommandCode.SelectWithoutATN);
            b.Command(CommandCode.SetATN);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            b.Run(20);
            Assert.That(b.Line(SCSIControl.Attention), Is.False, "the waiting set ATN did not run");
            Assert.That(b.IrqRises, Is.EqualTo(1), "and gave no illegal command interrupt either");
        }

        [Test]
        public void FifoFlags_ShowTheSequenceStepOnTheLaterChipsOnly_C90APage20_C94Page23()
        {
            Ncr53C90Model[] models = { Ncr53C90Model.Ncr53C90, Ncr53C90Model.Ncr53C90A, Ncr53C90Model.Ncr53C94 };
            int[] expected = { 0x02, 0x82, 0x82 };
            for (int i = 0; i < models.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench(models[i]);
                b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
                b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
                b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
                b.Device.PlayTarget();
                b.Fill(0x12, 1, 2, 3, 4, 5);
                b.Command(CommandCode.SelectWithoutATN);
                Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
                b.Fill(0xAA, 0xBB);
                Assert.That(b.Rd(Ncr53C90Bench.RegFlags), Is.EqualTo(expected[i]), models[i] + ": step 4 in bits 7 to 5, two bytes");
            }
        }

        /// <summary>
        /// Clocks from the command write to the time-out interrupt, from the flow charts on pages
        /// 53 and 54 of the 53C90 data sheet: one clock to start, bus free 1200 ns (6 conversion
        /// clocks), arbitration 2200 ns (11), SEL 1200 ns (6), the IDs for 4 clocks, BSY released
        /// 400 ns (2), the time-out itself (register x 8192 conversion clocks, page 35) and the
        /// selection abort time of 200 microseconds (1000).
        /// </summary>
        /// <param name="factor">
        /// The clock conversion factor: chip clocks in a conversion clock.
        /// </param>
        /// <param name="register">
        /// The value in the select time-out register.
        /// </param>
        /// <returns>
        /// The number of chip clocks.
        /// </returns>
        private static int TimeoutClocks(int factor, int register)
        {
            return 1 + (6 * factor) + (11 * factor) + (6 * factor) + 4 + (2 * factor) + (register * 8192 * factor) + (1000 * factor);
        }
    }
}
