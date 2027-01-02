//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 35, 42 to 44 and 57
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 28 to 30
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13, 17, 27, 32 and 33
//

using NUnit.Framework;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The commands of the chip as initiator: transfer information in each phase with and
    /// without DMA, command complete, message accepted, transfer pad, set and reset ATN, and
    /// the loss of the target.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Ncr53C90InitiatorTests
    {
        private static readonly int[] s_outPhases =
        {
            Ncr53C90Bench.PhaseDataOut, Ncr53C90Bench.PhaseCommand, Ncr53C90Bench.PhaseMessageOut,
        };

        private static readonly int[] s_inPhases =
        {
            Ncr53C90Bench.PhaseDataIn, Ncr53C90Bench.PhaseStatus, Ncr53C90Bench.PhaseMessageIn,
        };

        // ── Transfer information, sending: 53C90 data sheet pages 42, 43 and 57 ──

        [Test]
        public void TransferInfo_WithoutDma_SendsTheFifoInEveryOutPhase_C90Page42()
        {
            for (int i = 0; i < s_outPhases.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench();
                b.AddPhaseOut(s_outPhases[i], 5);
                b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
                b.Connect();
                b.Device.Received.Clear();
                b.Fill(10, 11, 12, 13, 14);
                b.Command(CommandCode.TransferInfo);
                Assert.That(b.RunToInterrupt(), Is.GreaterThan(0), "phase " + s_outPhases[i]);

                Assert.That(b.Device.Received, Is.EqualTo(new byte[] { 10, 11, 12, 13, 14 }), "phase " + s_outPhases[i]);
                Assert.That(b.Chip.FifoCount, Is.EqualTo(0));
                Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x07, Is.EqualTo(Ncr53C90Bench.PhaseStatus));
                Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10), "bus service when the target asks again");
                Assert.That(b.Line(SCSIControl.Acknowledge), Is.False);
            }
        }

        [Test]
        public void TransferInfo_WithDma_SendsTheCountInEveryOutPhase_C90Page43()
        {
            for (int i = 0; i < s_outPhases.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench();
                b.AddPhaseOut(s_outPhases[i], 40);
                b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
                b.Connect();
                b.Device.Received.Clear();
                byte[] bytes = new byte[40];
                for (int n = 0; n < bytes.Length; n++)
                {
                    bytes[n] = (byte)(0x60 + n);
                    b.DmaOut.Enqueue(bytes[n]);
                }

                b.SetCount(40);
                b.Command(CommandCode.TransferInfo, dma: true);
                Assert.That(b.RunToInterrupt(), Is.GreaterThan(0), "phase " + s_outPhases[i]);

                Assert.That(b.Device.Received, Is.EqualTo(bytes), "phase " + s_outPhases[i]);
                Assert.That(b.Chip.TransferCounter, Is.EqualTo(0));
                Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0x10), "transfer count zero");
                Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10));
                Assert.That(b.Dreq, Is.False);
            }
        }

        [Test]
        public void TransferInfo_WithDma_InCommandAndMessageOutPhase_AsksForOneByteAtATime_C90Page43()
        {
            int[] phases = { Ncr53C90Bench.PhaseCommand, Ncr53C90Bench.PhaseMessageOut, Ncr53C90Bench.PhaseDataOut };
            int[] most = { 1, 1, 16 };
            for (int i = 0; i < phases.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench();
                b.AddPhaseOut(phases[i], 40);
                b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
                b.Connect();
                for (int n = 0; n < 40; n++)
                {
                    b.DmaOut.Enqueue((byte)n);
                }

                b.SetCount(40);
                b.Command(CommandCode.TransferInfo, dma: true);
                int highest = 0;
                for (int n = 0; n < 2000 && !b.Irq; n++)
                {
                    b.Clock();
                    if (b.Chip.FifoCount > highest)
                    {
                        highest = b.Chip.FifoCount;
                    }
                }

                Assert.That(b.Irq, Is.True);
                Assert.That(highest, Is.EqualTo(most[i]), "phase " + phases[i] + ": most bytes in the FIFO");
            }
        }

        [Test]
        public void TransferInfo_MessageOut_AtnIsReleasedBeforeTheLastByte_C90Page42()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 3);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.Device.Received.Clear();
            b.Device.ReceivedInfo.Clear();
            b.Command(CommandCode.SetATN);
            b.Fill(0x01, 0x02, 0x03);
            b.Command(CommandCode.TransferInfo);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.ReceivedInfo, Is.EqualTo(new int[] { 1, 1, 0 }), "ATN at each acknowledged byte");
            Assert.That(b.Line(SCSIControl.Attention), Is.False);
        }

        [Test]
        public void TransferInfo_OtherOutPhases_DoNotTouchAtn_C90Page42()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseDataOut, 2);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.Command(CommandCode.SetATN);
            b.Fill(0x01, 0x02);
            b.Command(CommandCode.TransferInfo);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Line(SCSIControl.Attention), Is.True);
        }

        [Test]
        public void TransferInfo_PhaseChangesBeforeAllIsSent_BusService_TheRestStaysInTheFifo_C90Page57()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseDataOut, 2);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.Fill(1, 2, 3, 4, 5);
            b.Command(CommandCode.TransferInfo);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(3));
        }

        // ── Transfer information, receiving: 53C90 data sheet page 43, 53C94 data sheet page 33 ──

        [Test]
        public void TransferInfo_WithoutDma_ReceivesOneByte_C94Page33()
        {
            // Data in and status: one byte, then bus service at the next request.
            int[] phases = { Ncr53C90Bench.PhaseDataIn, Ncr53C90Bench.PhaseStatus };
            for (int i = 0; i < phases.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench();
                b.AddPhase(phases[i], 0x51, 0x52, 0x53);
                b.Connect();
                b.Command(CommandCode.TransferInfo);
                Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
                Assert.That(b.Chip.FifoCount, Is.EqualTo(1), "phase " + phases[i]);
                Assert.That(b.Rd(Ncr53C90Bench.RegFifo), Is.EqualTo(0x51));
                Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10));
                Assert.That(b.Line(SCSIControl.Acknowledge), Is.False);
                Assert.That(b.Line(SCSIControl.Request), Is.True, "the second byte is offered and not taken");
            }
        }

        [Test]
        public void TransferInfo_MessageIn_WithoutDma_OneByte_AckStaysOn_FunctionComplete_C90Page43()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhase(Ncr53C90Bench.PhaseMessageIn, 0x04, 0x05);
            b.Connect();
            b.Command(CommandCode.TransferInfo);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegFifo), Is.EqualTo(0x04));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08), "function complete, no bus service");
            Assert.That(b.Line(SCSIControl.Acknowledge), Is.True, "ACK stays until message accepted");
            Assert.That(b.Line(SCSIControl.Request), Is.False);
        }

        [Test]
        public void TransferInfo_WithDma_ReceivesTheCountInDataIn_C90Page43()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            byte[] bytes = new byte[50];
            for (int n = 0; n < bytes.Length; n++)
            {
                bytes[n] = (byte)(0x80 + n);
            }

            b.AddPhase(Ncr53C90Bench.PhaseDataIn, bytes);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.DmaInput = true;
            b.SetCount(50);
            b.Command(CommandCode.TransferInfo, dma: true);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.DmaIn, Is.EqualTo(bytes));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x17, Is.EqualTo(0x10 | Ncr53C90Bench.PhaseStatus));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(0));
        }

        [Test]
        public void TransferInfo_WithDma_DataIn_TargetEndsEarly_TheBytesTakenReachTheHost_C90Page57()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhase(Ncr53C90Bench.PhaseDataIn, 1, 2, 3, 4, 5);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.DmaInput = true;
            b.SetCount(20);
            b.Command(CommandCode.TransferInfo, dma: true);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            b.ServeDma();
            Assert.That(b.DmaIn, Is.EqualTo(new byte[] { 1, 2, 3, 4, 5 }));
            Assert.That(b.Chip.TransferCounter, Is.EqualTo(15), "what was not moved is left in the counter");
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10));
        }

        [Test]
        public void TransferInfo_WithDma_DataIn_WaitsWhenTheFifoIsFull_AndGoesOnWhenItIsRead_C90Page30()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            byte[] bytes = new byte[20];
            for (int n = 0; n < bytes.Length; n++)
            {
                bytes[n] = (byte)(n + 1);
            }

            b.AddPhase(Ncr53C90Bench.PhaseDataIn, bytes);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.SetCount(20);
            b.Command(CommandCode.TransferInfo, dma: true);
            b.Run(500);
            Assert.That(b.Chip.FifoCount, Is.EqualTo(16), "no DMA cycle was made: the FIFO is full");
            Assert.That(b.Dreq, Is.True);
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x40, Is.EqualTo(0), "a full FIFO is no error: the chip stops acknowledging");
            Assert.That(b.Irq, Is.False);

            b.DmaInput = true;
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.DmaIn, Is.EqualTo(bytes));
        }

        [Test]
        public void TransferInfo_WithDma_MessageIn_LastByteLeavesAckOn_C94Page33()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhase(Ncr53C90Bench.PhaseMessageIn, 0x01, 0x03, 0x01);
            b.Connect();
            b.DmaInput = true;
            b.SetCount(3);
            b.Command(CommandCode.TransferInfo, dma: true);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            b.ServeDma();
            Assert.That(b.DmaIn, Is.EqualTo(new byte[] { 0x01, 0x03, 0x01 }));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08));
            Assert.That(b.Line(SCSIControl.Acknowledge), Is.True);
        }

        [Test]
        public void Dreq_OnThe53C94WithThreshold8_WaitsForEightBytes_C94Page27()
        {
            Ncr53C90Bench b = new Ncr53C90Bench(Ncr53C90Model.Ncr53C94);
            b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
            byte[] bytes = new byte[20];
            b.AddPhase(Ncr53C90Bench.PhaseDataIn, bytes);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.Wr(Ncr53C90Bench.RegConfig3, 0x01);
            b.SetCount(20);
            b.Command(CommandCode.TransferInfo, dma: true);
            int first = -1;
            for (int n = 0; n < 500 && first < 0; n++)
            {
                b.Clock();
                if (b.Dreq)
                {
                    first = b.Chip.FifoCount;
                }
            }

            Assert.That(first, Is.EqualTo(8), "DREQ comes when the bottom eight bytes are full");
        }

        [Test]
        public void DmaCycle_AgainstTheDirectionOfTheTransfer_SetsGrossError_C94Page15()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseDataOut, 4);
            b.Connect();
            b.SetCount(4);
            b.Command(CommandCode.TransferInfo, dma: true);
            b.Run(3);
            Assert.That(b.Dreq, Is.True, "set-up: the chip asks for a byte to send");
            b.Chip.DmaRead();
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x40, Is.EqualTo(0x40));
        }

        // ── Initiator command complete: 53C90 data sheet page 43 ──

        [Test]
        public void CommandComplete_TakesStatusAndMessage_AckStaysOn_C90Page43()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x02);
            b.AddPhase(Ncr53C90Bench.PhaseMessageIn, 0x00);
            b.Connect();
            b.Command(CommandCode.InitiatorCommandComplete);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(2));
            Assert.That(b.Rd(Ncr53C90Bench.RegFifo), Is.EqualTo(0x02), "status first");
            Assert.That(b.Rd(Ncr53C90Bench.RegFifo), Is.EqualTo(0x00), "then the message");
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x08), "function complete");
            Assert.That(b.Line(SCSIControl.Acknowledge), Is.True, "ACK stays on for the message byte");
        }

        [Test]
        public void CommandComplete_NoMessageInAfterTheStatus_BusService_C90Page57()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x02);
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 1);
            b.Connect();
            b.Command(CommandCode.InitiatorCommandComplete);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(1));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10), "bus service, no function complete");
            Assert.That(b.Line(SCSIControl.Acknowledge), Is.False);
        }

        // ── Message accepted: 53C90 data sheet page 43 ──

        [Test]
        public void MessageAccepted_ReleasesAck_ThenBusServiceAtTheNextRequest_C90Page43()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhase(Ncr53C90Bench.PhaseMessageIn, 0x02);
            b.AddPhase(Ncr53C90Bench.PhaseDataIn, 0x77);
            b.Connect();
            b.Command(CommandCode.TransferInfo);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            b.Rd(Ncr53C90Bench.RegInterrupt);

            b.Command(CommandCode.MessageAccepted);
            Assert.That(b.Line(SCSIControl.Acknowledge), Is.False, "ACK is released by the command itself");
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x07, Is.EqualTo(Ncr53C90Bench.PhaseDataIn));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10));
        }

        [Test]
        public void MessageAccepted_TargetLetsGoOfTheBus_DisconnectInterrupt_C90Page43()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.AddPhase(Ncr53C90Bench.PhaseMessageIn, 0x00);
            b.Device.DisconnectAtEnd = true;
            b.Connect();
            b.Command(CommandCode.InitiatorCommandComplete);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            b.Rd(Ncr53C90Bench.RegInterrupt);

            b.Command(CommandCode.MessageAccepted);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x20), "disconnect");
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected));
            Assert.That(b.Lines, Is.EqualTo(0u));
            Assert.That(b.Chip.CheckValidCommand((byte)CommandCode.SelectWithATN), Is.True);
        }

        [Test]
        public void WithAckStillOn_TransferCommandsAreIllegalOnTheFirstChipOnly_C90Page44()
        {
            Ncr53C90Model[] models = { Ncr53C90Model.Ncr53C90, Ncr53C90Model.Ncr53C90A, Ncr53C90Model.Ncr53C94 };
            bool[] illegal = { true, false, false };
            byte[] commands = { 0x10, 0x11, 0x18 };
            for (int m = 0; m < models.Length; m++)
            {
                for (int c = 0; c < commands.Length; c++)
                {
                    Ncr53C90Bench b = new Ncr53C90Bench(models[m]);
                    b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
                    b.AddPhase(Ncr53C90Bench.PhaseMessageIn, 0x02);
                    b.Connect();
                    b.Command(CommandCode.TransferInfo);
                    Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
                    b.Rd(Ncr53C90Bench.RegInterrupt);
                    Assert.That(b.Line(SCSIControl.Acknowledge), Is.True, "set-up: ACK is on");

                    b.Wr(Ncr53C90Bench.RegCommand, commands[c]);
                    Assert.That((b.Chip.InterruptStatus & 0x40) != 0, Is.EqualTo(illegal[m]), models[m] + " command " + commands[c].ToString("X2"));
                }
            }
        }

        // ── Transfer pad: 53C90 data sheet page 43, 53C94 data sheet page 33 ──

        [Test]
        public void TransferPad_Out_SendsZerosByTheCounter_WithoutDmaRequests_C94Page33()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseDataOut, 30);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.Device.Received.Clear();
            b.SetCount(30);
            b.Command(CommandCode.TransferPad, dma: true);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Device.Received.Count, Is.EqualTo(30));
            for (int i = 0; i < 30; i++)
            {
                Assert.That(b.Device.Received[i], Is.EqualTo(0));
            }

            Assert.That(b.DreqRises, Is.EqualTo(0), "no DMA request is made");
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0x10));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10), "ends like transfer information");
        }

        [Test]
        public void TransferPad_In_ThrowsTheBytesAway_C90Page43()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            byte[] bytes = new byte[30];
            b.AddPhase(Ncr53C90Bench.PhaseDataIn, bytes);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.SetCount(30);
            b.Command(CommandCode.TransferPad, dma: true);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(0), "nothing stays in the FIFO");
            Assert.That(b.DreqRises, Is.EqualTo(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x17, Is.EqualTo(0x10 | Ncr53C90Bench.PhaseStatus));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10));
        }

        [Test]
        public void TransferPad_PhaseChangesEarly_BusService_C90Page57()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseDataOut, 10);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.SetCount(30);
            b.Command(CommandCode.TransferPad, dma: true);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Chip.TransferCounter, Is.EqualTo(20));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x10));
        }

        // ── Set ATN and reset ATN: 53C90 data sheet page 44, 53C90A manual page 30 ──

        [Test]
        public void SetAtn_DrivesAtn_WithoutAnInterrupt_C90Page44()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.ConnectIdle();
            b.Command(CommandCode.SetATN);
            Assert.That(b.Line(SCSIControl.Attention), Is.True);
            b.Run(20);
            Assert.That(b.Irq, Is.False);
        }

        [Test]
        public void ResetAtn_ReleasesAtn_OnTheLaterChips_C90APage30()
        {
            Ncr53C90Bench b = new Ncr53C90Bench(Ncr53C90Model.Ncr53C90A);
            b.Wr(Ncr53C90Bench.RegConfig1, Ncr53C90Bench.ChipId);
            b.ConnectIdle();
            b.Command(CommandCode.SetATN);
            b.Command(CommandCode.ResetATN);
            Assert.That(b.Line(SCSIControl.Attention), Is.False);
            b.Run(20);
            Assert.That(b.Irq, Is.False);
        }

        // ── Losing the target: 53C90 data sheet page 35 ──

        [Test]
        public void TargetLetsGoWhileTheChipIsIdle_DisconnectInterrupt_C90Page35()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.ConnectIdle();
            b.Command(CommandCode.SetATN);
            b.Device.ReleaseAll();
            Assert.That(b.RunToInterrupt(100), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x20));
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected));
            Assert.That(b.Lines, Is.EqualTo(0u), "ATN is released too");
        }

        [Test]
        public void TargetLetsGoDuringATransfer_DisconnectInterrupt_AndTheCommandIsGone_C90Page35()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseDataOut, 3);
            b.Device.DisconnectAtEnd = true;
            b.Connect();
            b.Fill(1, 2, 3, 4, 5, 6);
            b.Command(CommandCode.TransferInfo);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x20));
            Assert.That(b.Chip.SequencerStep, Is.EqualTo(Ncr53C90Step.Idle));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(3));
        }
    }
}
