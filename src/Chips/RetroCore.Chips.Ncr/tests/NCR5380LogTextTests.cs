//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.Legacy.NCR5380;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using RetroCore.Common;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The two NCR 5380 models build their trace text only when the line is really written (bus
    /// tracing design, phase 0 item 4). Before, every register access with the register category
    /// switched on formatted a line, and so did every control change and DMA byte, even with the
    /// log switched off. The text is measured by what it allocates: with the log off, a burst of
    /// register accesses allocates nothing.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class NCR5380LogTextTests
    {
        private const int Accesses = 2000;

        // The registers a burst reads; see Burst for why 4, 5 and 7 are not among them.
        private static readonly byte[] MeasuredReads = { 0, 1, 2, 3, 6 };

        private Logger.LogDestination _savedDestination;
        private Logger.LogLevel _savedLevel;
        private readonly List<string> _lines = new List<string>();

        [SetUp]
        public void SaveLogger()
        {
            _savedDestination = Logger.GetDestination();
            _savedLevel = Logger.GetLogLevel();
            _lines.Clear();
        }

        [TearDown]
        public void RestoreLogger()
        {
            Logger.OnLogDebugMessage -= OnLogLine;
            Logger.SetDestination(_savedDestination);
            Logger.SetLogLevel(_savedLevel);
        }

        [Test]
        public void Ncr5380_LogOff_RegisterAccessesBuildNoText()
        {
            Logger.SetDestination(Logger.LogDestination.Disabled);
            NCR5380 chip = new NCR5380("ncr-test");
            chip.SetAddressRange(0x0000, 0x0007);
            chip.Reset();
            chip.Trace = NCR5380Trace.All;

            Burst(chip);   // first calls compile the code; only the second burst is measured
            long before = GC.GetAllocatedBytesForCurrentThread();
            Burst(chip);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // Is.Zero, not Is.EqualTo(0L): the expected 0L of Is.EqualTo is put in an object of
            // 24 bytes, and that object was counted in the stretch measured above (measured
            // 2026-12-27: 24 bytes with nothing at all between the two readings, 0 with Is.Zero).
            Assert.That(allocated, Is.Zero);
        }

        [Test]
        public void Ncr5380Scsi_LogOff_RegisterAccessesBuildNoText()
        {
            Logger.SetDestination(Logger.LogDestination.Disabled);
            NCR5380SCSI chip = new NCR5380SCSI(new SCSIBus(), 7, 5_000_000);
            chip.Trace = NCR5380Trace.All;

            Burst(chip);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Burst(chip);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // Is.Zero, not Is.EqualTo(0L): the expected 0L of Is.EqualTo is put in an object of
            // 24 bytes, and that object was counted in the stretch measured above (measured
            // 2026-12-27: 24 bytes with nothing at all between the two readings, 0 with Is.Zero).
            Assert.That(allocated, Is.Zero);
        }

        [Test]
        public void Ncr5380_LogOn_RegisterAccessIsStillLogged()
        {
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.OnLogDebugMessage += OnLogLine;
            NCR5380 chip = new NCR5380("ncr-test");
            chip.SetAddressRange(0x0000, 0x0007);
            chip.Reset();
            chip.Trace = NCR5380Trace.Registers;

            chip.ReadRegister(4);

            Assert.That(Contains("Reading from"), Is.True);
        }

        [Test]
        public void Ncr5380_CategoryOff_IsNotLogged_EvenWithTheLogOn()
        {
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.OnLogDebugMessage += OnLogLine;
            NCR5380 chip = new NCR5380("ncr-test");
            chip.SetAddressRange(0x0000, 0x0007);
            chip.Reset();
            chip.Trace = NCR5380Trace.None;

            chip.ReadRegister(4);

            Assert.That(Contains("Reading from"), Is.False);
        }

        // Reads the data, command, mode and input registers, and writes the target command
        // register, which changes no bus line. Registers 4 and 5 (bus status) are left out on
        // purpose: their read tests the control lines with Enum.HasFlag, which allocates a box per
        // call in a Debug build, and that would hide the text this test measures. Register 7 is
        // left out because its read clears interrupts.
        private static void Burst(NCR5380 chip)
        {
            for (int i = 0; i < Accesses; i++)
            {
                for (int r = 0; r < MeasuredReads.Length; r++)
                {
                    chip.ReadRegister(MeasuredReads[r]);
                }
                chip.WriteRegister(3, 0);
            }
        }

        private static void Burst(NCR5380SCSI chip)
        {
            for (int i = 0; i < Accesses; i++)
            {
                for (int r = 0; r < MeasuredReads.Length; r++)
                {
                    chip.ReadRegister(MeasuredReads[r]);
                }
                chip.WriteRegister(3, 0);
            }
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
