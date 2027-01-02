//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 36, 38 to 42, 47 to 49, 51, 55 and 56
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 8, 9, 13 and 18
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13, 14 and 29
//

using NUnit.Framework;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The chip selected or reselected by another device, and its commands as target.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Ncr53C90TargetTests
    {
        private const byte BusIdByte = (1 << Ncr53C90Bench.ChipId) | (1 << Ncr53C90Bench.DeviceId);

        // ── Enable selection/reselection: 53C90 data sheet pages 38 and 40 ──

        [Test]
        public void Selection_IsNotAnsweredUntilItIsEnabled_C90Page40()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Device.SelectChip(1 << Ncr53C90Bench.ChipId, false);
            b.Run(200);
            Assert.That(b.Line(SCSIControl.Busy), Is.False);
            Assert.That(b.Irq, Is.False);
        }

        [Test]
        public void Selection_ForAnotherId_IsNotAnswered_C90Page49()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.EnableSelectionReselection);
            b.Device.SelectChip(1 << 5, false);
            b.Run(200);
            Assert.That(b.Line(SCSIControl.Busy), Is.False);
            Assert.That(b.Irq, Is.False);
        }

        [Test]
        public void EnableSelection_GivesNoInterrupt_DisableGivesFunctionComplete_C90Page40()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.EnableSelectionReselection);
            b.Run(20);
            Assert.That(b.Irq, Is.False);
            b.Command(CommandCode.DisableSelectionReselection);
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));

            b.Device.SelectChip(1 << Ncr53C90Bench.ChipId, false);
            b.Run(200);
            Assert.That(b.Line(SCSIControl.Busy), Is.False, "disabled again");
        }

        // ── Selected without ATN: 53C90 data sheet pages 38, 47, 49 and 55 ──

        [Test]
        public void SelectedWithoutAtn_FifoHoldsBusIdNullByteAndCommand_Step2_C90Page47()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            Assert.That(b.GetSelected(false, 0x12, 1, 2, 3, 4, 5), Is.GreaterThan(0));

            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Target));
            Assert.That(b.Line(SCSIControl.Busy), Is.True, "the chip holds BSY");
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x0F, Is.EqualTo(0x08 | Ncr53C90Bench.PhaseCommand), "transfer complete: a known command group");
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x01), "selected");
            Assert.That(Drain(b), Is.EqualTo(new byte[] { BusIdByte, 0x00, 0x12, 1, 2, 3, 4, 5 }));
            Assert.That(b.Device.OutBytesGiven, Is.EqualTo(6), "six bytes for a group 0 command");
        }

        [Test]
        public void Selected_CommandLengthComesFromTheGroupOfTheFirstByte_C90Page36()
        {
            byte[] first = { 0x00, 0x28, 0x5A, 0x60, 0x80, 0xA8, 0xC1, 0xE1 };
            int[] length = { 6, 10, 6, 6, 6, 12, 6, 10 };
            bool[] known = { true, true, false, false, false, true, true, true };
            for (int i = 0; i < first.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench();
                Assert.That(b.GetSelected(false, first[i]), Is.GreaterThan(0));
                string what = "first byte " + first[i].ToString("X2");
                Assert.That(b.Device.OutBytesGiven, Is.EqualTo(length[i]), what);
                Assert.That((b.Rd(Ncr53C90Bench.RegStatus) & 0x08) != 0, Is.EqualTo(known[i]), what + ": transfer complete bit");
                Assert.That(b.Chip.FifoCount, Is.EqualTo(2 + length[i]), what);
            }
        }

        [Test]
        public void Selected_Group2IsTenBytesWithTheScsi2Bit_C90APage13()
        {
            Ncr53C90Bench b = new Ncr53C90Bench(Ncr53C90Model.Ncr53C90A);
            b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
            b.Wr(Ncr53C90Bench.RegConfig2, 0x08);
            Assert.That(b.GetSelected(false, 0x5A), Is.GreaterThan(0));
            Assert.That(b.Device.OutBytesGiven, Is.EqualTo(10));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x08, Is.EqualTo(0x08));
        }

        [Test]
        public void Selected_AtnComesDuringTheCommand_BusServiceIsAdded_C90Page47()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.EnableSelectionReselection);
            b.Device.OutBytes.AddRange(new byte[] { 0x12, 1, 2, 3, 4, 5 });
            b.Device.SelectChip(1 << Ncr53C90Bench.ChipId, false);
            for (int i = 0; i < 2000 && b.Device.OutBytesGiven < 3; i++)
            {
                b.Clock();
            }

            b.Device.Drive(SCSIControl.Attention, SCSIControl.Attention);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x11), "selected and bus service");
        }

        // ── Selected with ATN: 53C90 data sheet pages 47 and 49 ──

        [Test]
        public void SelectedWithAtn_IdentifyThenCommand_Step2_C90Page47()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Device.ReleaseAtnAtOutByte = 1;
            Assert.That(b.GetSelected(true, 0xC0, 0x12, 1, 2, 3, 4, 5), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x02), "selected with ATN");
            Assert.That(Drain(b), Is.EqualTo(new byte[] { BusIdByte, 0xC0, 0x12, 1, 2, 3, 4, 5 }));
        }

        [Test]
        public void SelectedWithAtn_AtnStaysOnAfterTheMessage_StopsAtStep0WithBusService_C90Page47()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            Assert.That(b.GetSelected(true, 0xC0, 0x12, 1, 2, 3, 4, 5), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x07, Is.EqualTo(Ncr53C90Bench.PhaseMessageOut));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x12), "selected with ATN and bus service");
            Assert.That(Drain(b), Is.EqualTo(new byte[] { BusIdByte, 0xC0 }));
        }

        [Test]
        public void SelectedWithAtn_MessageIsNotIdentify_StopsAtStep0_C90Page49()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Device.ReleaseAtnAtOutByte = 1;
            Assert.That(b.GetSelected(true, 0x06, 0x12, 1, 2, 3, 4, 5), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x02));
            Assert.That(Drain(b), Is.EqualTo(new byte[] { BusIdByte, 0x06 }));
        }

        [Test]
        public void SelectedWithAtn_ThreeMessageBytesWithTheScsi2Bit_C90APages9And18()
        {
            // ATN released before the third byte: the command follows, steps count from 4.
            Ncr53C90Bench b = new Ncr53C90Bench(Ncr53C90Model.Ncr53C90A);
            b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
            b.Wr(Ncr53C90Bench.RegConfig2, 0x08);
            b.Device.ReleaseAtnAtOutByte = 3;
            Assert.That(b.GetSelected(true, 0xC0, 0x20, 0x09, 0x12, 1, 2, 3, 4, 5), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(6));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x02));
            Assert.That(Drain(b), Is.EqualTo(new byte[] { BusIdByte, 0xC0, 0x20, 0x09, 0x12, 1, 2, 3, 4, 5 }));

            // ATN still on after the third byte: stop at step 4.
            b = new Ncr53C90Bench(Ncr53C90Model.Ncr53C90A);
            b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
            b.Wr(Ncr53C90Bench.RegConfig2, 0x08);
            Assert.That(b.GetSelected(true, 0xC0, 0x20, 0x09, 0x12), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(4));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x12));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(4));
        }

        // ── What the host may do while and after it is selected ──

        [Test]
        public void WhileTheSequenceRuns_ACommandIsIgnored_C90Page38()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.EnableSelectionReselection);
            b.Device.OutBytes.AddRange(new byte[] { 0x12, 1, 2, 3, 4, 5 });
            b.Device.SelectChip(1 << Ncr53C90Bench.ChipId, false);
            for (int i = 0; i < 200 && b.Device.OutBytesGiven < 2; i++)
            {
                b.Clock();
            }

            b.Command(CommandCode.FlushFIFO);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(8), "the flush was not carried out");
        }

        [Test]
        public void AfterTheSequence_WritesAreIgnoredUntilTheInterruptIsRead_OnTheLaterChips_C90APage8()
        {
            Ncr53C90Model[] models = { Ncr53C90Model.Ncr53C90, Ncr53C90Model.Ncr53C90A, Ncr53C90Model.Ncr53C94 };
            int[] afterWrite = { 9, 8, 8 };
            for (int i = 0; i < models.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench(models[i]);
                b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
                Assert.That(b.GetSelected(false, 0x12, 1, 2, 3, 4, 5), Is.GreaterThan(0));
                b.Wr(Ncr53C90Bench.RegFifo, 0xEE);
                Assert.That(b.Chip.FifoCount, Is.EqualTo(afterWrite[i]), models[i].ToString());

                b.Rd(Ncr53C90Bench.RegInterrupt);
                b.Wr(Ncr53C90Bench.RegFifo, 0xEE);
                Assert.That(b.Chip.FifoCount, Is.EqualTo(afterWrite[i] + 1), models[i] + ": after the read the write is taken");
            }
        }

        // ── Reselected: 53C90 data sheet pages 38 and 49 ──

        [Test]
        public void Reselected_FifoHoldsBusIdAndMessage_AckStaysOn_C90Page49()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.EnableSelectionReselection);
            b.AddPhase(Ncr53C90Bench.PhaseMessageIn, 0x80);
            b.Device.ReselectChip(1 << Ncr53C90Bench.ChipId);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));

            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Initiator));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x0C), "reselected and function complete");
            Assert.That(Drain(b), Is.EqualTo(new byte[] { BusIdByte, 0x80 }));
            Assert.That(b.Line(SCSIControl.Acknowledge), Is.True, "ACK stays on until message accepted");

            b.Command(CommandCode.MessageAccepted);
            Assert.That(b.Line(SCSIControl.Acknowledge), Is.False);
        }

        [Test]
        public void Reselected_TargetNotInMessageIn_BusService_C90Page49()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.EnableSelectionReselection);
            b.AddPhase(Ncr53C90Bench.PhaseDataIn, 0x55);
            b.Device.ReselectChip(1 << Ncr53C90Bench.ChipId);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x14), "reselected and bus service");
            Assert.That(Drain(b), Is.EqualTo(new byte[] { BusIdByte }));
        }

        [Test]
        public void Reselection_WithOneIdBitOnly_IsNotAnswered_C90Page49()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.EnableSelectionReselection);
            b.Device.DriveData(1 << Ncr53C90Bench.ChipId);
            b.Device.Drive(SCSIControl.Select | SCSIControl.Input, SCSIControl.Select | SCSIControl.Input);
            b.Run(200);
            Assert.That(b.Line(SCSIControl.Busy), Is.False);
            Assert.That(b.Irq, Is.False);
        }

        // ── Target commands: 53C90 data sheet pages 40 to 42, 48 and 56 ──

        [Test]
        public void SendCommands_SendTheFifoInTheirPhase_FunctionComplete_C90Page40()
        {
            CommandCode[] commands = { CommandCode.SendMessage, CommandCode.SendStatus, CommandCode.SendData };
            int[] phases = { Ncr53C90Bench.PhaseMessageIn, Ncr53C90Bench.PhaseStatus, Ncr53C90Bench.PhaseDataIn };
            for (int i = 0; i < commands.Length; i++)
            {
                Ncr53C90Bench b = Selected();
                b.Fill(0x31, 0x32, 0x33);
                b.Command(commands[i]);
                Assert.That(b.RunToInterrupt(), Is.GreaterThan(0), commands[i].ToString());
                Assert.That(b.Device.Received, Is.EqualTo(new byte[] { 0x31, 0x32, 0x33 }), commands[i].ToString());
                Assert.That(b.Device.ReceivedInfo, Is.EqualTo(new int[] { phases[i], phases[i], phases[i] }), commands[i].ToString());
                Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));
                Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Target));
            }
        }

        [Test]
        public void SendData_WithDma_SendsTheCount_C90Page40()
        {
            Ncr53C90Bench b = Selected();
            byte[] bytes = new byte[40];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(i + 3);
                b.DmaOut.Enqueue(bytes[i]);
            }

            b.SetCount(40);
            b.Command(CommandCode.SendData, dma: true);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.Received, Is.EqualTo(bytes));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0x10));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));
        }

        [Test]
        public void SendData_AtnFromTheInitiator_EndsEarlyWithBusService_C90Page56()
        {
            Ncr53C90Bench b = Selected();
            b.Fill(1, 2, 3, 4, 5, 6);
            b.Command(CommandCode.SendData);
            for (int i = 0; i < 500 && b.Device.Received.Count < 2; i++)
            {
                b.Clock();
            }

            b.Device.Drive(SCSIControl.Attention, SCSIControl.Attention);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18), "function complete and bus service");
            Assert.That(b.Chip.FifoCount, Is.GreaterThan(0), "not everything was sent");
        }

        [Test]
        public void ReceiveCommands_WithoutDma_TakeOneByteInTheirPhase_C90Page40()
        {
            CommandCode[] commands = { CommandCode.ReceiveMessage, CommandCode.ReceiveCommand, CommandCode.ReceiveData };
            int[] phases = { Ncr53C90Bench.PhaseMessageOut, Ncr53C90Bench.PhaseCommand, Ncr53C90Bench.PhaseDataOut };
            for (int i = 0; i < commands.Length; i++)
            {
                Ncr53C90Bench b = Selected();
                b.Device.OutBytes.AddRange(new byte[] { 0x71, 0x72 });
                b.Command(commands[i]);
                int phaseSeen = -1;
                for (int n = 0; n < 500 && !b.Irq; n++)
                {
                    b.Clock();
                    if (b.Line(SCSIControl.Request))
                    {
                        phaseSeen = (int)(b.Lines & 7);
                    }
                }

                Assert.That(b.Irq, Is.True, commands[i].ToString());
                Assert.That(phaseSeen, Is.EqualTo(phases[i]), commands[i].ToString());
                Assert.That(Drain(b), Is.EqualTo(new byte[] { 0x71 }), commands[i].ToString());
                Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));
            }
        }

        [Test]
        public void ReceiveData_WithDma_TakesTheCount_C90Page40()
        {
            Ncr53C90Bench b = Selected();
            byte[] bytes = new byte[40];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(i + 9);
            }

            b.Device.OutBytes.AddRange(bytes);
            b.DmaInput = true;
            b.SetCount(40);
            b.Command(CommandCode.ReceiveData, dma: true);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            b.ServeDma();
            Assert.That(b.DmaIn, Is.EqualTo(bytes));
            Assert.That(b.Device.OutBytesGiven, Is.EqualTo(40), "no byte more was asked for");
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));
        }

        [Test]
        public void TargetCommandCompleteSequence_StatusThenMessage_Step2_StaysConnected_C90Page48()
        {
            Ncr53C90Bench b = Selected();
            b.Fill(0x02, 0x00);
            b.Command(CommandCode.TargetCommandComplete);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { 0x02, 0x00 }));
            Assert.That(b.Device.ReceivedInfo, Is.EqualTo(new int[] { Ncr53C90Bench.PhaseStatus, Ncr53C90Bench.PhaseMessageIn }));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Target));
            Assert.That(b.Line(SCSIControl.Busy), Is.True);
        }

        [Test]
        public void TerminateSequence_StatusMessageThenLeavesTheBus_Step2_C90Page48()
        {
            Ncr53C90Bench b = Selected();
            b.Fill(0x02, 0x00);
            b.Command(CommandCode.TerminateSequence);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.ReceivedInfo, Is.EqualTo(new int[] { Ncr53C90Bench.PhaseStatus, Ncr53C90Bench.PhaseMessageIn }));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x28), "disconnect and function complete");
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected));
            Assert.That(b.Lines & (uint)(SCSIControl.Busy | SCSIControl.Request | SCSIControl.PhaseMask), Is.EqualTo(0u));
        }

        [Test]
        public void DisconnectSequence_TwoMessageBytesThenLeavesTheBus_Step2_C90Page48()
        {
            Ncr53C90Bench b = Selected();
            b.Fill(0x02, 0x04);
            b.Command(CommandCode.DisconnectSequence);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { 0x02, 0x04 }));
            Assert.That(b.Device.ReceivedInfo, Is.EqualTo(new int[] { Ncr53C90Bench.PhaseMessageIn, Ncr53C90Bench.PhaseMessageIn }));
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x28));
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected));
        }

        [Test]
        public void TargetSequences_AtnAfterTheFirstByte_StopAtStep0WithBusService_C90Page48()
        {
            CommandCode[] commands = { CommandCode.TargetCommandComplete, CommandCode.TerminateSequence, CommandCode.DisconnectSequence };
            for (int i = 0; i < commands.Length; i++)
            {
                Ncr53C90Bench b = Selected();
                b.Device.Drive(SCSIControl.Attention, SCSIControl.Attention);
                b.Run(2);
                b.Rd(Ncr53C90Bench.RegInterrupt);
                b.Fill(0x02, 0x00);
                b.Command(commands[i]);
                Assert.That(b.RunToInterrupt(), Is.GreaterThan(0), commands[i].ToString());
                Assert.That(b.Device.Received.Count, Is.EqualTo(1), commands[i].ToString());
                Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(0), commands[i].ToString());
                Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x18), commands[i].ToString());
                Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Target), "still on the bus");
            }
        }

        [Test]
        public void DisconnectCommand_LeavesTheBusWithoutAnInterrupt_C90Page41()
        {
            Ncr53C90Bench b = Selected();
            b.Command(CommandCode.Disconnect);
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected));
            b.Run(20);
            Assert.That(b.Lines, Is.EqualTo(0u));
            Assert.That(b.Irq, Is.False);
        }

        [Test]
        public void ReceiveCommandSequence_TakesAWholeCommandBlock_Step2_C90Page48()
        {
            Ncr53C90Bench b = Selected();
            b.Device.OutBytes.AddRange(new byte[] { 0x28, 1, 2, 3, 4, 5, 6, 7, 8, 9, 0xEE });
            b.Command(CommandCode.ReceiveCommandSequence);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(Drain(b), Is.EqualTo(new byte[] { 0x28, 1, 2, 3, 4, 5, 6, 7, 8, 9 }), "ten bytes for group 1");
            Assert.That(b.Rd(Ncr53C90Bench.RegSequence) & 0x07, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));
        }

        [Test]
        public void IdleTarget_AtnFromTheInitiator_BusServiceAlone_C90Page40()
        {
            Ncr53C90Bench b = Selected();
            b.Device.Drive(SCSIControl.Attention, SCSIControl.Attention);
            b.Clock();
            Assert.That(b.Irq, Is.True);
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10), "bus service without function complete");
            b.Run(20);
            Assert.That(b.Irq, Is.False, "one interrupt for one rise of ATN");
        }

        [Test]
        public void PhaseChange_FromOutToIn_Waits800Nanoseconds_Else400_C90Page56()
        {
            // After the selection the phase lines show command (out). Send data turns the bus to
            // in: 4 conversion clocks. A second send data keeps the direction: 2.
            Ncr53C90Bench b = Selected();
            b.Fill(0x01);
            b.Command(CommandCode.SendData);
            int first = ClocksToReq(b);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            b.Rd(Ncr53C90Bench.RegInterrupt);
            b.Fill(0x02);
            b.Command(CommandCode.SendData);
            int second = ClocksToReq(b);
            Assert.That(first - second, Is.EqualTo(2 * 2), "two conversion clocks more for the turn, factor 2");

            b = Selected();
            b.Wr(Ncr53C90Bench.RegClock, 5);
            b.Fill(0x01);
            b.Command(CommandCode.SendData);
            Assert.That(ClocksToReq(b) - first, Is.EqualTo((4 * 5) - (4 * 2)), "the wait is in conversion clocks");
        }

        [Test]
        public void TargetAbortDma_EndsADmaSendThatWaitsForBytes_OnTheLaterChips_C94Page29()
        {
            Ncr53C90Bench b = Selected(Ncr53C90Model.Ncr53C90A);
            b.SetCount(10);
            b.Command(CommandCode.SendData, dma: true);
            b.Run(50);
            Assert.That(b.Irq, Is.False, "set-up: waits for DMA bytes");
            Assert.That(b.Dreq, Is.True);

            b.Command(CommandCode.TargetAbortDMA);
            Assert.That(b.Dreq, Is.False, "DREQ is released");
            Assert.That(b.RunToInterrupt(100), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));
        }

        // ── Reselect command: 53C90 data sheet pages 39 and 51 ──

        [Test]
        public void ReselectCommand_ArbitratesReselectsAndSendsTheMessage_C90Page51()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Fill(0x80);
            b.Command(CommandCode.Reselect);
            for (int i = 0; i < 200 && !(b.Line(SCSIControl.Select) && !b.Line(SCSIControl.Busy)); i++)
            {
                b.Clock();
            }

            Assert.That(b.Line(SCSIControl.Input), Is.True, "I/O marks a reselection");
            Assert.That(b.Line(SCSIControl.Attention), Is.False);
            Assert.That(b.Bus.DataRead(), Is.EqualTo(BusIdByte));

            // The initiator answers with BSY, and lets go of it when SEL is released.
            // The chip looks for BSY after the 400 ns it waits with its own BSY released, and
            // releases SEL two clocks after it saw the answer.
            b.Device.Drive(SCSIControl.Busy, SCSIControl.Busy);
            b.Run((2 * 2) + 2 + 1);
            Assert.That(b.Line(SCSIControl.Select), Is.False);
            b.Device.Drive(0, SCSIControl.Busy);
            Assert.That(b.Line(SCSIControl.Busy), Is.True, "the chip holds BSY as target");
            b.Device.AnswerAsInitiator();

            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.Received, Is.EqualTo(new byte[] { 0x80 }));
            Assert.That(b.Device.ReceivedInfo, Is.EqualTo(new int[] { Ncr53C90Bench.PhaseMessageIn }));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Target));
        }

        private static byte[] Drain(Ncr53C90Bench b)
        {
            byte[] bytes = new byte[b.Chip.FifoCount];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = b.Rd(Ncr53C90Bench.RegFifo);
            }

            return bytes;
        }

        private static Ncr53C90Bench Selected(Ncr53C90Model model = Ncr53C90Model.Ncr53C90)
        {
            Ncr53C90Bench b = new Ncr53C90Bench(model);
            b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
            Assert.That(b.GetSelected(false, 0x00, 0, 0, 0, 0, 0), Is.GreaterThan(0), "set-up: selected");
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x01), "set-up: selected");
            b.Command(CommandCode.FlushFIFO);
            b.Device.Received.Clear();
            b.Device.ReceivedInfo.Clear();
            b.Device.OutBytes.Clear();
            b.Device.AnswerAsInitiator();
            return b;
        }

        private static int ClocksToReq(Ncr53C90Bench b)
        {
            int clocks = 0;
            while (!b.Line(SCSIControl.Request) && clocks < 500)
            {
                b.Clock();
                clocks++;
            }

            return clocks;
        }
    }
}
