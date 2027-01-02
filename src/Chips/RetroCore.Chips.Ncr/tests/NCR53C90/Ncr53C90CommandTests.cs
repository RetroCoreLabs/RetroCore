//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 30, 31, 39 and 44
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 14, 24 and 28
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13 to 15 and 28
//

using NUnit.Framework;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The command register: which codes each model takes in which state, with and without the
    /// DMA bit, and how commands wait behind one another.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Ncr53C90CommandTests
    {
        private static readonly Ncr53C90Model[] s_allModels =
        {
            Ncr53C90Model.Ncr53C90, Ncr53C90Model.Ncr53C90A, Ncr53C90Model.Ncr53C94,
        };

        [Test]
        public void EveryCommandCode_InEveryState_WithAndWithoutDma_IsTakenOrIllegalAsTheTablesSay()
        {
            ChipMode[] modes = { ChipMode.Disconnected, ChipMode.Initiator, ChipMode.Target };
            int checkedCodes = 0;
            for (int m = 0; m < s_allModels.Length; m++)
            {
                for (int s = 0; s < modes.Length; s++)
                {
                    for (int code = 0; code < 0x80; code++)
                    {
                        for (int dma = 0; dma < 2; dma++)
                        {
                            Ncr53C90Bench b = InMode(s_allModels[m], modes[s]);
                            string what = s_allModels[m] + " " + modes[s] + " code " + code.ToString("X2") + (dma != 0 ? " with DMA" : string.Empty);
                            bool expected = Expected(s_allModels[m], modes[s], code);
                            Assert.That(b.Chip.CheckValidCommand((byte)code), Is.EqualTo(expected), what);

                            b.Wr(Ncr53C90Bench.RegCommand, (byte)(code | (dma << 7)));
                            bool illegal = (b.Chip.InterruptStatus & 0x40) != 0;
                            Assert.That(illegal, Is.EqualTo(!expected), what);
                            if (illegal)
                            {
                                Assert.That(b.Irq, Is.True, what + ": the illegal command interrupt is at once");
                                Assert.That(b.Chip.InterruptStatus, Is.EqualTo(0x40), what);
                            }

                            checkedCodes++;
                        }
                    }
                }
            }

            Assert.That(checkedCodes, Is.EqualTo(3 * 3 * 128 * 2));
        }

        [Test]
        public void DmaBit_LoadsTheCounter_OnEveryCommandThatIsTaken_C94Page13()
        {
            byte[] disconnected = { 0x00, 0x01, 0x44, 0x45, 0x41, 0x42, 0x43, 0x40 };
            for (int i = 0; i < disconnected.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench();
                b.SetCount(0x0123);
                b.Wr(Ncr53C90Bench.RegCommand, disconnected[i]);
                Assert.That(b.Chip.TransferCounter, Is.EqualTo(0), disconnected[i].ToString("X2") + " without DMA does not load");

                b = new Ncr53C90Bench();
                b.SetCount(0x0123);
                b.Wr(Ncr53C90Bench.RegCommand, (byte)(disconnected[i] | 0x80));
                Assert.That(b.Chip.TransferCounter, Is.EqualTo(0x0123), disconnected[i].ToString("X2") + " with DMA loads");
            }

            byte[] initiator = { 0x10, 0x11, 0x12, 0x18, 0x1A };
            for (int i = 0; i < initiator.Length; i++)
            {
                Ncr53C90Bench b = InMode(Ncr53C90Model.Ncr53C90, ChipMode.Initiator);
                b.SetCount(0x0123);
                b.Wr(Ncr53C90Bench.RegCommand, (byte)(initiator[i] | 0x80));
                Assert.That(b.Chip.TransferCount, Is.EqualTo(0x0123));
                Assert.That(b.Chip.TransferCounter, Is.Not.EqualTo(0), initiator[i].ToString("X2") + " with DMA loads");
            }
        }

        [Test]
        public void IllegalCommand_DoesNotLoadTheCounter_AndEmptiesTheCommandRegister_C90Page52()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.SetCount(0x0123);
            b.Wr(Ncr53C90Bench.RegCommand, 0x90);
            Assert.That(b.Chip.InterruptStatus, Is.EqualTo(0x40), "transfer information while disconnected");
            Assert.That(b.Chip.TransferCounter, Is.EqualTo(0));

            b.Command(CommandCode.FlushFIFO);
            Assert.That(b.Rd(Ncr53C90Bench.RegCommand), Is.EqualTo(0x01), "the next command is taken at once");
        }

        [Test]
        public void CommandSeven_OnThe53C90A_IsNotIllegalAndDoesNothing_C90APage14()
        {
            Ncr53C90Bench b = new Ncr53C90Bench(Ncr53C90Model.Ncr53C90A);
            b.Fill(1, 2);
            b.Wr(Ncr53C90Bench.RegCommand, 0x07);
            b.Run(50);
            Assert.That(b.IrqRises, Is.EqualTo(0));
            Assert.That(b.Chip.FifoCount, Is.EqualTo(2));
            Assert.That(b.Lines, Is.EqualTo(0u));
        }

        [Test]
        public void SecondCommand_WaitsUntilTheFirstHasEnded_C90Page31()
        {
            Ncr53C90Bench b = WaitingTransfer(4);
            b.Command(CommandCode.SetATN);
            b.Run(10);
            Assert.That(b.Line(SCSIControl.Attention), Is.False, "the second command has not run yet");
            Assert.That(b.Rd(Ncr53C90Bench.RegCommand), Is.EqualTo(0x90), "the register shows the command that runs");
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x40, Is.EqualTo(0), "two commands are no error");

            FeedFour(b);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Chip.InterruptStatus, Is.EqualTo(0x10));
            Assert.That(b.Line(SCSIControl.Attention), Is.True, "the second command ran when the first ended");
            Assert.That(b.Rd(Ncr53C90Bench.RegCommand), Is.EqualTo(0x1A));
        }

        [Test]
        public void ThirdCommand_OverwritesTheWaitingOne_AndSetsGrossError_C94Page15()
        {
            Ncr53C90Bench b = WaitingTransfer(4);
            b.Command(CommandCode.SetATN);
            b.Command(CommandCode.NOP);
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x40, Is.EqualTo(0x40), "gross error: top of the command register overwritten");

            FeedFour(b);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Line(SCSIControl.Attention), Is.False, "set ATN was overwritten by the NOP");
            Assert.That(b.Rd(Ncr53C90Bench.RegCommand), Is.EqualTo(0x00));
        }

        [Test]
        public void WaitingCommand_IsThrownAwayWhenTheFirstEndsEarly_C90Page57()
        {
            // The target takes two of the four bytes and changes phase: "Clear Cmds".
            Ncr53C90Bench b = WaitingTransfer(2);
            b.Command(CommandCode.SetATN);
            FeedFour(b);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Chip.InterruptStatus, Is.EqualTo(0x10));
            b.Run(10);
            Assert.That(b.Line(SCSIControl.Attention), Is.False, "the waiting command was cleared");
        }

        [Test]
        public void ResetScsiBus_DoesNotWaitBehindARunningCommand_C94Page14()
        {
            Ncr53C90Bench b = WaitingTransfer(4);
            b.Command(CommandCode.ResetSCSIBus);
            Assert.That(b.Line(SCSIControl.Reset), Is.True);
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected));
        }

        [Test]
        public void SelectWithDma_AfterEnableSelectionWithDma_IsIllegalOnTheFirstChip_C90Page44()
        {
            bool[] illegal = { true, false, false };
            for (int i = 0; i < s_allModels.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench(s_allModels[i]);
                b.Command(CommandCode.EnableSelectionReselection, dma: true);
                b.Command(CommandCode.SelectWithATN, dma: true);
                Assert.That((b.Chip.InterruptStatus & 0x40) != 0, Is.EqualTo(illegal[i]), s_allModels[i].ToString());

                b = new Ncr53C90Bench(s_allModels[i]);
                b.Command(CommandCode.EnableSelectionReselection, dma: true);
                b.Command(CommandCode.SelectWithATN);
                Assert.That(b.Chip.InterruptStatus & 0x40, Is.EqualTo(0), s_allModels[i] + ": without DMA it is taken");
            }
        }

        /// <summary>
        /// The command tables: 53C90 data sheet page 30, 53C90A manual pages 24 and 28, 53C94
        /// data sheet page 28. Group 0 is taken in every state, group 1 as initiator, group 2 as
        /// target, group 4 when disconnected.
        /// </summary>
        /// <param name="model">
        /// The part.
        /// </param>
        /// <param name="mode">
        /// The state the chip is in.
        /// </param>
        /// <param name="code">
        /// The command code.
        /// </param>
        /// <returns>
        /// True when the chip has to take the command in that state.
        /// </returns>
        private static bool Expected(Ncr53C90Model model, ChipMode mode, int code)
        {
            bool later = model != Ncr53C90Model.Ncr53C90;
            switch (code)
            {
                case 0x00:
                case 0x01:
                case 0x02:
                case 0x03:
                    return true;
                case 0x04:
                    return later && mode == ChipMode.Target;
                case 0x07:
                    return model == Ncr53C90Model.Ncr53C90A;
                case 0x10:
                case 0x11:
                case 0x12:
                case 0x18:
                case 0x1A:
                    return mode == ChipMode.Initiator;
                case 0x1B:
                    return later && mode == ChipMode.Initiator;
                case 0x20:
                case 0x21:
                case 0x22:
                case 0x23:
                case 0x24:
                case 0x25:
                case 0x27:
                case 0x28:
                case 0x29:
                case 0x2A:
                case 0x2B:
                    return mode == ChipMode.Target;
                case 0x40:
                case 0x41:
                case 0x42:
                case 0x43:
                case 0x44:
                case 0x45:
                    return mode == ChipMode.Disconnected;
                case 0x46:
                    return later && mode == ChipMode.Disconnected;
                default:
                    return false;
            }
        }

        private static Ncr53C90Bench InMode(Ncr53C90Model model, ChipMode mode)
        {
            Ncr53C90Bench b = new Ncr53C90Bench(model);
            if (mode == ChipMode.Initiator)
            {
                b.ConnectIdle();
            }
            else if (mode == ChipMode.Target)
            {
                Assert.That(b.GetSelected(false, 0x00, 0, 0, 0, 0, 0), Is.GreaterThan(0), "set-up: selected");
                b.Rd(Ncr53C90Bench.RegInterrupt);
                b.Command(CommandCode.FlushFIFO);
            }

            Assert.That(b.Chip.Mode, Is.EqualTo(mode), "set-up");
            Assert.That(b.Irq, Is.False, "set-up");
            return b;
        }

        // ── Two places in the command register: 53C90 data sheet page 31, 53C94 data sheet page 14 ──

        private static Ncr53C90Bench WaitingTransfer(int targetTakes)
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseDataOut, targetTakes);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.SetCount(4);
            b.Command(CommandCode.TransferInfo, dma: true);
            b.Run(10);
            Assert.That(b.Irq, Is.False, "set-up: the transfer waits for its DMA bytes");
            return b;
        }

        private static void FeedFour(Ncr53C90Bench b)
        {
            b.DmaOut.Enqueue(1);
            b.DmaOut.Enqueue(2);
            b.DmaOut.Enqueue(3);
            b.DmaOut.Enqueue(4);
            b.ServeDma();
        }
    }
}
