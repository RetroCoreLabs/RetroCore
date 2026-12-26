//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Sun.SCSI;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The ESP's selection timeout, counted in board ticks: one board tick is one ESP input clock.
    /// </summary>
    /// <remarks>
    /// The NCR53C90 data sheet gives the selection timeout as 8192 times the Select/Reselect
    /// Timeout register (STIMREG) times the clock conversion factor (CCF) input clocks. A
    /// selection of a target that is not there must interrupt after that many clocks, and not
    /// sooner: the PROM and the kernel probe every SCSI ID this way.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class SunESPBoardSelectionTimeoutTests
    {
        private const uint BoardBase = 0x7880_0000u;
        private const uint DmaBase = 0x7840_0000u;

        // NCR53C90 register numbers (write side).
        private const byte RegFifo = 2;
        private const byte RegCommand = 3;
        private const byte RegDestinationId = 4;
        private const byte RegSelectTimeout = 5;
        private const byte RegClockConversion = 9;

        // Select without ATN steps, no DMA.
        private const byte CommandSelectWithoutAtn = 0x41;

        // The arbitration, selection and abort steps around the timeout itself, in CCF units and
        // raw clocks, with room for the step that ends each delay.
        private const int StepAllowance = 2048;

        private bool _irq;

        /// <summary>
        /// A selection of an empty ID interrupts after 8192 x STIMREG x CCF clocks, not sooner.
        /// </summary>
        /// <param name="stimreg">
        /// The value written to the Select/Reselect Timeout register.
        /// </param>
        /// <param name="ccf">
        /// The value written to the Clock Conversion register.
        /// </param>
        [TestCase(10, 2)]
        [TestCase(4, 5)]
        public void SelectionOfAnEmptyId_TimesOutAfterTheDataSheetCount(int stimreg, int ccf)
        {
            SunESPBoard board = new SunESPBoard(BoardBase, 0x40, "esp", DmaBase, dmaDeviceId: SunESPBoard.DmaRevisionDma2);
            board.OnInterrupt += asserted => _irq = asserted;
            board.WriteDmaRegister((uint)SunESPDmaRegister.CSR, (uint)SunESPDmaCSRFlags.IntEnable);

            board.WriteEspRegister(RegClockConversion, (byte)ccf);
            board.WriteEspRegister(RegSelectTimeout, (byte)stimreg);
            board.WriteEspRegister(RegDestinationId, 3);
            // A six-byte TEST UNIT READY for the selection to carry.
            for (int i = 0; i < 6; i++)
            {
                board.WriteEspRegister(RegFifo, 0);
            }
            board.WriteEspRegister(RegCommand, CommandSelectWithoutAtn);

            long timeout = 8192L * stimreg * ccf;
            long limit = timeout + (long)StepAllowance * ccf;
            long ticks = 0;
            while (!_irq && ticks < limit)
            {
                board.Tick();
                ticks++;
            }

            Assert.That(_irq, Is.True, $"no interrupt within {limit} clocks");
            Assert.That(ticks, Is.GreaterThanOrEqualTo(timeout),
                $"the selection timed out after {ticks} clocks; the data sheet gives 8192 x {stimreg} x {ccf} = {timeout}");
        }

        /// <summary>
        /// Driven the way the scheduler drives a sleeping board, the board is called a handful
        /// of times instead of once per clock, and the interrupt comes on exactly the same clock.
        /// </summary>
        /// <param name="stimreg">
        /// The value written to the Select/Reselect Timeout register.
        /// </param>
        /// <param name="ccf">
        /// The value written to the Clock Conversion register.
        /// </param>
        [TestCase(10, 2)]
        [TestCase(4, 5)]
        public void SelectionOfAnEmptyId_Sleeping_InterruptsOnTheSameClock(int stimreg, int ccf)
        {
            long clockByClock = ClocksToTimeout(stimreg, ccf, sleeping: false, out _);
            long sleeping = ClocksToTimeout(stimreg, ccf, sleeping: true, out int calls);

            Assert.That(sleeping, Is.EqualTo(clockByClock));
            Assert.That(calls, Is.LessThan(50), "the board sleeps through the countdown");
        }

        private long ClocksToTimeout(int stimreg, int ccf, bool sleeping, out int calls)
        {
            _irq = false;
            SunESPBoard board = new SunESPBoard(BoardBase, 0x40, "esp", DmaBase, dmaDeviceId: SunESPBoard.DmaRevisionDma2);
            board.OnInterrupt += asserted => _irq = asserted;
            board.WriteDmaRegister((uint)SunESPDmaRegister.CSR, (uint)SunESPDmaCSRFlags.IntEnable);
            board.WriteEspRegister(RegClockConversion, (byte)ccf);
            board.WriteEspRegister(RegSelectTimeout, (byte)stimreg);
            board.WriteEspRegister(RegDestinationId, 3);
            for (int i = 0; i < 6; i++)
            {
                board.WriteEspRegister(RegFifo, 0);
            }
            board.WriteEspRegister(RegCommand, CommandSelectWithoutAtn);

            long limit = 8192L * stimreg * ccf + (long)StepAllowance * ccf;
            long clocks = 0;
            calls = 0;
            while (!_irq && clocks < limit)
            {
                long run = 1;
                if (sleeping)
                {
                    long idle = board.ClocksUntilWork();
                    Assert.That(idle, Is.Not.EqualTo(IWakeableDevice.NoWorkUntilWoken), "a selection is running");
                    run = idle + 1;
                }
                board.Clock(new SchedulerTick(0, clocks + run, run));
                clocks += run;
                calls++;
            }
            Assert.That(_irq, Is.True, $"no interrupt within {limit} clocks");
            return clocks;
        }
    }
}
