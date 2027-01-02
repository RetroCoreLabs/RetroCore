//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 37, 38, 44 and 50
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 13, 14 and 21
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 16, 24 and 29
//

using NUnit.Framework;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The three kinds of reset of the chip (reset input, reset chip command, reset SCSI bus
    /// command) and a SCSI bus reset made by another device.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Ncr53C90ResetTests
    {
        private static readonly Ncr53C90Model[] s_allModels =
        {
            Ncr53C90Model.Ncr53C90, Ncr53C90Model.Ncr53C90A, Ncr53C90Model.Ncr53C94,
        };

        [Test]
        public void ResetInput_PutsTheChipInTheStateOfTheTable_C90Page37()
        {
            for (int i = 0; i < s_allModels.Length; i++)
            {
                Ncr53C90Bench b = Dirty(s_allModels[i]);
                b.Chip.DeviceReset();
                AssertHardResetState(b, s_allModels[i], s_allModels[i] + " reset input");
                Assert.That(b.IrqFalls, Is.EqualTo(1), "the listener was told that the line went off");
            }
        }

        [Test]
        public void ResetChipCommand_DoesWhatTheResetInputDoes_C90Page44()
        {
            for (int i = 0; i < s_allModels.Length; i++)
            {
                Ncr53C90Bench b = Dirty(s_allModels[i]);
                b.Command(CommandCode.ResetChip);
                AssertHardResetState(b, s_allModels[i], s_allModels[i] + " reset chip");
                Assert.That(b.Rd(Ncr53C90Bench.RegCommand), Is.EqualTo(0x02), "the command stays in the command register");
            }
        }

        [Test]
        public void ResetChipCommand_HoldsTheChipInResetUntilTheNextCommand_C90Page44()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.ResetChip);

            b.Wr(Ncr53C90Bench.RegFifo, 0x11);
            b.Wr(Ncr53C90Bench.RegClock, 5);
            b.Wr(Ncr53C90Bench.RegConfig1, 0xFF);
            Assert.That(b.Rd(Ncr53C90Bench.RegFlags) & 0x1F, Is.EqualTo(0), "the FIFO stays empty");
            Assert.That(b.Chip.ClockConversion, Is.EqualTo(2), "the factor stays 2");
            Assert.That(b.Rd(Ncr53C90Bench.RegConfig1), Is.EqualTo(0x07), "only the bus ID, which reset does not touch, is taken");

            b.Command(CommandCode.NOP);
            b.Wr(Ncr53C90Bench.RegFifo, 0x11);
            b.Wr(Ncr53C90Bench.RegClock, 5);
            Assert.That(b.Rd(Ncr53C90Bench.RegFlags) & 0x1F, Is.EqualTo(1), "after the NOP the chip works again");
            Assert.That(b.Chip.ClockConversion, Is.EqualTo(5));
        }

        [Test]
        public void ResetChipCommand_RunsAtOnceAlsoWhileACommandRuns_C90Page31()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Wr(Ncr53C90Bench.RegDestination, 5);
            b.Command(CommandCode.SelectWithATN);
            b.Run(100);
            Assert.That(b.Line(SCSIControl.Select), Is.True, "set-up: the selection is on the bus");

            b.Command(CommandCode.ResetChip);
            Assert.That(b.Lines & (uint)SCSIControl.All, Is.EqualTo(0u), "every line is released");
            Assert.That(b.Bus.DataRead(), Is.EqualTo(0));
            b.Command(CommandCode.NOP);
            Assert.That(b.RunToInterrupt(40_000), Is.EqualTo(-1), "the selection does not go on");
        }

        [Test]
        public void ResetScsiBusCommand_DrivesRstFor130ConversionClocks_C94Page29()
        {
            int[] factor = { 8, 2, 3, 4, 5, 6, 7 };
            byte[] register = { 0, 2, 3, 4, 5, 6, 7 };
            for (int i = 0; i < register.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench();
                b.Wr(Ncr53C90Bench.RegClock, register[i]);
                b.Command(CommandCode.ResetSCSIBus);
                Assert.That(b.Line(SCSIControl.Reset), Is.True, "RST is driven from the write on");

                int clocks = 0;
                while (b.Line(SCSIControl.Reset) && clocks < 5000)
                {
                    b.Clock();
                    clocks++;
                }

                // The value 0 is not in the manuals; see Ncr53C90Timing.ClockConversionForZero.
                Assert.That(clocks, Is.EqualTo(130 * factor[i]), "register value " + register[i]);
            }
        }

        [Test]
        public void ResetScsiBusCommand_TheChipSeesItsOwnRst_AndReportsIt_C90Page44()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.ResetSCSIBus);
            Assert.That(b.Irq, Is.False, "the command itself gives no interrupt");
            b.Clock();
            Assert.That(b.Irq, Is.True, "RSTI is wired to RSTO: the reset is seen at the next clock");
            b.Run(130 * 2);
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x80));
            Assert.That(b.Irq, Is.False);
            Assert.That(b.Rd(Ncr53C90Bench.RegCommand), Is.EqualTo(0x03));
        }

        [Test]
        public void ResetScsiBusCommand_WithReportingDisabled_C90Page33_C90APage14_C94Page16()
        {
            // The 53C90A sets the bit without an interrupt; the other two leave it clear.
            byte[] expected = { 0x00, 0x80, 0x00 };
            for (int i = 0; i < s_allModels.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench(s_allModels[i]);
                b.Wr(Ncr53C90Bench.RegConfig1, 0x47);
                b.Command(CommandCode.ResetSCSIBus);
                b.Run(400);
                Assert.That(b.IrqRises, Is.EqualTo(0), s_allModels[i] + ": no interrupt");
                Assert.That(b.Chip.InterruptStatus, Is.EqualTo(expected[i]), s_allModels[i].ToString());
            }
        }

        [Test]
        public void ResetScsiBusCommand_KeepsConfigurationFactorAndFifo_C90Page37()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Wr(Ncr53C90Bench.RegConfig1, 0x97);
            b.Wr(Ncr53C90Bench.RegClock, 4);
            b.Fill(1, 2, 3);
            b.Command(CommandCode.ResetSCSIBus);
            b.Run(130 * 4 + 2);
            Assert.That(b.Rd(Ncr53C90Bench.RegConfig1), Is.EqualTo(0x97));
            Assert.That(b.Chip.ClockConversion, Is.EqualTo(4));
            Assert.That(b.Rd(Ncr53C90Bench.RegFlags) & 0x1F, Is.EqualTo(3), "the FIFO is emptied by a hard reset only");
        }

        [Test]
        public void BusResetFromAnotherDevice_InterruptsAndDisconnects_C90Page38()
        {
            for (int i = 0; i < s_allModels.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench(s_allModels[i]);
                b.ConnectIdle();
                b.Command(CommandCode.SetATN);
                Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Initiator));
                Assert.That(b.Line(SCSIControl.Attention), Is.True);

                b.Device.ReleaseAll();
                b.Device.Drive(SCSIControl.Reset, SCSIControl.Reset);
                Assert.That(b.Irq, Is.False, "the chip acts on a clock");
                b.Clock();
                Assert.That(b.Irq, Is.True);
                Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected));
                Assert.That(b.Lines, Is.EqualTo((uint)SCSIControl.Reset), "the chip drives no line");

                b.Device.Drive(0, SCSIControl.Reset);
                b.Clock();
                Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x80));
                Assert.That(b.Irq, Is.False);
            }
        }

        [Test]
        public void BusReset_StillActiveWhenTheInterruptIsRead_InterruptsAgain_C90Page38()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Device.Drive(SCSIControl.Reset, SCSIControl.Reset);
            b.Clock();
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x80));
            Assert.That(b.Irq, Is.True, "a new interrupt, as RST is still driven");
            Assert.That(b.IrqRises, Is.EqualTo(2));

            b.Device.Drive(0, SCSIControl.Reset);
            b.Clock();
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x80));
            Assert.That(b.Irq, Is.False, "RST is gone: no further interrupt");
            b.Run(10);
            Assert.That(b.IrqRises, Is.EqualTo(2));
        }

        [Test]
        public void BusReset_TurnsOffEnabledSelection_C90Page37()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.EnableSelectionReselection);
            b.Device.Drive(SCSIControl.Reset, SCSIControl.Reset);
            b.Clock();
            b.Device.Drive(0, SCSIControl.Reset);
            b.Clock();
            b.Rd(Ncr53C90Bench.RegInterrupt);

            b.Device.SelectChip(1 << Ncr53C90Bench.ChipId, false);
            b.Run(200);
            Assert.That(b.Line(SCSIControl.Busy), Is.False, "the chip does not answer the selection");
            Assert.That(b.Irq, Is.False);
        }

        [Test]
        public void BusReset_TransferCountZeroBit_ClearedOnTheFirstChipOnly_C90Page37_C90APage13_C94Page16()
        {
            byte[] expected = { 0x00, 0x10, 0x10 };
            for (int i = 0; i < s_allModels.Length; i++)
            {
                Ncr53C90Bench b = new Ncr53C90Bench(s_allModels[i]);
                b.Connect2(Ncr53C90Bench.PhaseDataOut, 1);
                b.SetCount(1);
                b.DmaOut.Enqueue(0x55);
                b.Command(CommandCode.TransferInfo, dma: true);
                b.Run(3);
                Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(0x10), "set-up: the count is at zero");

                b.Device.ReleaseAll();
                b.Device.Drive(SCSIControl.Reset, SCSIControl.Reset);
                b.Clock();
                b.Device.Drive(0, SCSIControl.Reset);
                b.Clock();
                Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x10, Is.EqualTo(expected[i]), s_allModels[i].ToString());
            }
        }

        [Test]
        public void BusReset_ThrowsAwayTheRunningAndTheWaitingCommand_C90Page37()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Wr(Ncr53C90Bench.RegDestination, 5);
            b.Command(CommandCode.SelectWithATN);
            b.Command(CommandCode.NOP, dma: true);
            b.Run(60);
            b.Device.Drive(SCSIControl.Reset, SCSIControl.Reset);
            b.Clock();
            b.Device.Drive(0, SCSIControl.Reset);
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0x80));
            Assert.That(b.RunToInterrupt(40_000), Is.EqualTo(-1), "no time-out interrupt follows: the selection is gone");
            Assert.That(b.Lines, Is.EqualTo(0u));
        }

        private static Ncr53C90Bench Dirty(Ncr53C90Model model)
        {
            Ncr53C90Bench b = new Ncr53C90Bench(model);
            b.Wr(Ncr53C90Bench.RegConfig1, 0xF7);
            b.Wr(Ncr53C90Bench.RegClock, 5);
            b.Wr(Ncr53C90Bench.RegConfig2, 0xFF);
            b.Wr(Ncr53C90Bench.RegConfig3, 0xFF);
            b.Wr(Ncr53C90Bench.RegDestination, 3);
            b.Wr(Ncr53C90Bench.RegTimeout, 0x55);
            b.SetCount(0x4321);
            b.Command(CommandCode.NOP, dma: true);
            for (int i = 0; i < 17; i++)
            {
                b.Wr(Ncr53C90Bench.RegFifo, 0xEE);
            }

            b.Wr(Ncr53C90Bench.RegCommand, 0x7F);
            Assert.That(b.Irq, Is.True, "set-up: an interrupt is up");
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x40, Is.EqualTo(0x40), "set-up: gross error is up");
            return b;
        }

        private static void AssertHardResetState(Ncr53C90Bench b, Ncr53C90Model model, string what)
        {
            // 53C90 data sheet page 37, the lines marked H.
            Assert.That(b.Chip.ClockConversion, Is.EqualTo(2), what + ": clock conversion factor 2");
            Assert.That(b.Rd(Ncr53C90Bench.RegConfig1) & 0xF8, Is.EqualTo(0), what + ": configuration bits 7 to 3");
            Assert.That(b.Rd(Ncr53C90Bench.RegFlags) & 0x1F, Is.EqualTo(0), what + ": FIFO empty");
            Assert.That(b.Irq, Is.False, what + ": interrupt line released");
            Assert.That(b.Rd(Ncr53C90Bench.RegInterrupt), Is.EqualTo(0), what + ": interrupt register");
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x78, Is.EqualTo(0), what + ": status bits");
            Assert.That(b.Rd(Ncr53C90Bench.RegConfig2), Is.EqualTo(0), what + ": configuration 2");
            Assert.That(b.Rd(Ncr53C90Bench.RegConfig3), Is.EqualTo(0), what + ": configuration 3");
            Assert.That(b.Chip.Mode, Is.EqualTo(ChipMode.Disconnected), what);

            // "Registers not initialized by a chip reset": transfer count, destination ID, time-out.
            Assert.That(b.Chip.TransferCount, Is.EqualTo(0x4321), what + ": transfer count is kept");
            Assert.That(b.Chip.TransferCounter, Is.EqualTo(0x4321), what + ": the counter is kept");
            Assert.That(b.Chip.DestinationId, Is.EqualTo(3), what + ": destination ID is kept");
            Assert.That(b.Chip.SelectTimeout, Is.EqualTo(0x55), what + ": time-out is kept");

            // The own bus ID: kept on the 53C90 (page 37) and the 53C94 (its page 24), cleared on
            // the 53C90A (its page 21).
            int id = model == Ncr53C90Model.Ncr53C90A ? 0 : 7;
            Assert.That(b.Rd(Ncr53C90Bench.RegConfig1) & 0x07, Is.EqualTo(id), what + ": own bus ID");
        }
    }
}
