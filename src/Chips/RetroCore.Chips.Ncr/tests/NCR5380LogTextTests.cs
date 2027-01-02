//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using RetroCore.Common;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The NCR 5380 builds its trace text only when the line is really written. The text is
    /// measured by what it allocates: with the log off, register accesses and a running DMA
    /// transfer allocate nothing, whatever trace categories are on.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class NCR5380LogTextTests
    {
        private const int Accesses = 2000;

        private readonly List<string> _lines = new List<string>();
        private Logger.LogDestination _savedDestination;
        private Logger.LogLevel _savedLevel;

        /// <summary>
        /// Keeps the log settings of the process.
        /// </summary>
        [SetUp]
        public void SaveLogger()
        {
            _savedDestination = Logger.GetDestination();
            _savedLevel = Logger.GetLogLevel();
            _lines.Clear();
        }

        /// <summary>
        /// Puts the log settings of the process back.
        /// </summary>
        [TearDown]
        public void RestoreLogger()
        {
            Logger.OnLogDebugMessage -= OnLogLine;
            Logger.SetDestination(_savedDestination);
            Logger.SetLogLevel(_savedLevel);
        }

        /// <summary>
        /// With the log off, reads of all eight registers and writes of the registers that
        /// change no bus line allocate nothing.
        /// </summary>
        [Test]
        public void Ncr5380Scsi_LogOff_RegisterAccessesBuildNoText()
        {
            Logger.SetDestination(Logger.LogDestination.Disabled);
            NCR5380SCSI chip = new NCR5380SCSI(new SCSIBus(), 7, 5_000_000);
            chip.Trace = NCR5380Trace.All;

            Burst(chip);   // first calls compile the code; only the second burst is measured
            long before = GC.GetAllocatedBytesForCurrentThread();
            Burst(chip);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // Is.Zero, not Is.EqualTo(0L): the expected 0L of Is.EqualTo is put in an object,
            // and that object would be counted in the stretch measured above.
            Assert.That(allocated, Is.Zero);
        }

        /// <summary>
        /// With the log off, a DMA receive of many bytes (bus lines change, DRQ rises and falls,
        /// bytes pass) allocates nothing.
        /// </summary>
        [Test]
        public void Ncr5380Scsi_LogOff_ADmaTransferBuildsNoText()
        {
            Logger.SetDestination(Logger.LogDestination.Disabled);
            long allocated = MeasureReceive(Accesses);
            Assert.That(allocated, Is.Zero);
        }

        /// <summary>
        /// With the log on and the register category on, a register read is written to the log.
        /// </summary>
        [Test]
        public void Ncr5380Scsi_LogOn_RegisterAccessIsLogged()
        {
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.OnLogDebugMessage += OnLogLine;
            NCR5380SCSI chip = new NCR5380SCSI(new SCSIBus(), 7, 5_000_000);
            chip.Trace = NCR5380Trace.Registers;

            chip.ReadRegister(4);

            Assert.That(Contains("read register 4"), Is.True);
        }

        /// <summary>
        /// With the log on and the register category off, a register read is not written.
        /// </summary>
        [Test]
        public void Ncr5380Scsi_CategoryOff_IsNotLogged_EvenWithTheLogOn()
        {
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.OnLogDebugMessage += OnLogLine;
            NCR5380SCSI chip = new NCR5380SCSI(new SCSIBus(), 7, 5_000_000);
            chip.Trace = NCR5380Trace.None;

            chip.ReadRegister(4);

            Assert.That(Contains("read register 4"), Is.False);
        }

        /// <summary>
        /// Each trace kind switches only its own lines on: with the log on and only the error
        /// kind on, a change of the bus lines is not written; with the bus signal kind on, it is.
        /// </summary>
        [Test]
        public void Ncr5380Scsi_OnlyTheKindSwitchedOn_IsLogged()
        {
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.OnLogDebugMessage += OnLogLine;
            NCR5380SCSI chip = new NCR5380SCSI(new SCSIBus(), 7, 5_000_000);

            chip.Trace = NCR5380Trace.Errors;
            chip.WriteRegister(1, 0x08);
            Assert.That(Contains("drives lines"), Is.False, "errors only");

            chip.Trace = NCR5380Trace.BusSignals;
            chip.WriteRegister(1, 0x00);
            Assert.That(Contains("drives lines"), Is.True, "bus signals");
        }

        // Reads every register but 7 (its read clears interrupts) and writes Target Command and
        // Select Enable.
        private static void Burst(NCR5380SCSI chip)
        {
            for (int i = 0; i < Accesses; i++)
            {
                for (byte r = 0; r < 7; r++)
                {
                    chip.ReadRegister(r);
                }
                chip.WriteRegister(3, 0);
                chip.WriteRegister(4, 0x80);
            }
        }

        // Receives bytes from a sending target by DMA and gives the bytes allocated by the second
        // half of the run; the first half compiles the code.
        private static long MeasureReceive(int bytes)
        {
            Ncr5380Bench bench = new Ncr5380Bench();
            bench.Chip.Trace = NCR5380Trace.All;
            bench.TargetHoldsBus(SCSIControl.Input);
            bench.Other.ToSend.Capacity = 2 * bytes;
            for (int i = 0; i < 2 * bytes; i++)
            {
                bench.Other.ToSend.Add((byte)i);
            }
            bench.Other.Role = ScsiTestRole.TargetSends;
            bench.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma);
            bench.Write(Ncr5380Bench.ResetIrq, 0);

            int sum = 0;
            for (int i = 0; i < bytes; i++)
            {
                bench.Bus.Clock();
                sum += bench.Chip.DmaRead();
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < bytes; i++)
            {
                bench.Bus.Clock();
                sum += bench.Chip.DmaRead();
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (sum == 0) throw new InvalidOperationException("No byte was received.");
            return allocated;
        }

        private void OnLogLine(Logger.CoreLogMessage message)
        {
            _lines.Add(message.LogMessage);
        }

        private bool Contains(string text)
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                if (_lines[i].Contains(text, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
