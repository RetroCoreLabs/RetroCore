//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.Floppy;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// The 82077AA front end, checked against the NCR82077 core chapter of the NCR89C105
    /// manual (page numbers as in the chip's remarks). The shared command core is covered by
    /// <see cref="Intel82072Tests"/>.
    /// </summary>
    [TestFixture]
    public class Intel82077AATests
    {
        private const uint Base = 0x7140_0000;
        private const uint Dor = Base + 2;
        private const uint Msr = Base + 4;
        private const uint Fifo = Base + 5;
        private const uint DirCcr = Base + 7;

        private long _now;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
        }

        [Test]
        public void Maps_EightBytes()
        {
            Intel82077AA fdc = new Intel82077AA(Base);
            Assert.That(fdc.EndAddress, Is.EqualTo(Base + 7));
            Assert.That(fdc.IsMappedAddress(Base + 7), Is.True);
            Assert.That(fdc.IsMappedAddress(Base + 8), Is.False);
        }

        [Test]
        public void AfterReset_DorIsZero_AndHoldsTheControllerInReset()
        {
            // Page 6-33: all DOR bits are 0 after reset; page 8-37: bit 2 = 0 holds reset.
            Intel82077AA fdc = new Intel82077AA(Base);
            Assert.That(fdc.ReadByte(Dor), Is.EqualTo(0));
            Assert.That(fdc.HeldInReset, Is.True);
            Assert.Throws<NotSupportedException>(() => fdc.ReadByte(Msr));
        }

        [Test]
        public void HeldInReset_TimeDoesNotRun()
        {
            Intel82077AA fdc = new Intel82077AA(Base);
            Advance(fdc, 2_000_000);
            Assert.That(fdc.InterruptRequested, Is.False, "no polling loop while held in reset");
        }

        [Test]
        public void HeldInReset_SleepsUntilWoken()
        {
            Intel82077AA fdc = new Intel82077AA(Base);
            fdc.AttachWake(() => { }, 24_000_000);
            fdc.Clock(new SchedulerTick(0, 0));
            Assert.That(fdc.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        // Time held in reset is not polling time: the loop starts when the reset ends.
        [Test]
        public void ResetReleasedAfterALongSleep_PollsFromTheRelease()
        {
            Intel82077AA fdc = new Intel82077AA(Base);
            fdc.Clock(new SchedulerTick(0, 0));
            long wakeNow = 40_000_000;
            // What the scheduler does on a wake: one clock call up to now.
            fdc.AttachWake(() => fdc.Clock(new SchedulerTick(wakeNow, 0, 1)), 1e9);   // 1 ns clocks

            fdc.WriteByte(Dor, Intel82077AA.DOR_NOT_RESET);
            long untilPoll = fdc.ClocksUntilWork() + 1;   // the clock that ends the loop, in ns
            fdc.Clock(new SchedulerTick(wakeNow + untilPoll - 1, 0));

            Assert.That(fdc.InterruptRequested, Is.False, "1 ns before the loop ends");
            fdc.Clock(new SchedulerTick(wakeNow + untilPoll, 0));
            Assert.That(fdc.InterruptRequested, Is.True);
        }

        [Test]
        public void DorReset_Released_MsrReadyForACommand()
        {
            Intel82077AA fdc = new Intel82077AA(Base);
            fdc.WriteByte(Dor, Intel82077AA.DOR_NOT_RESET);
            Assert.That(fdc.ReadByte(Dor), Is.EqualTo(Intel82077AA.DOR_NOT_RESET));
            Assert.That(fdc.ReadByte(Msr), Is.EqualTo(FloppyControllerCore.MSR_RQM));
        }

        // The trace event reports each CPU access with its offset and byte, a write before the
        // controller acts on it; a debugger peek is not reported.
        [Test]
        public void RegisterAccess_IsReported_ButAPeekIsNot()
        {
            Intel82077AA fdc = new Intel82077AA(Base);
            System.Collections.Generic.List<string> seen = new System.Collections.Generic.List<string>();
            fdc.OnRegisterAccess += (offset, value, isWrite) => seen.Add($"{(isWrite ? "W" : "R")}{offset}:{value:X2}");

            fdc.WriteByte(Dor, Intel82077AA.DOR_NOT_RESET);
            fdc.ReadByte(Msr);
            fdc.PeekByte(Msr);

            Assert.That(seen, Is.EqualTo(new[] { "W2:04", "R4:80" }));
        }

        [Test]
        public void Version_Returns0x90_WithNoInterrupt()
        {
            // Page 8-27.
            Intel82077AA fdc = new Intel82077AA(Base);
            fdc.WriteByte(Dor, Intel82077AA.DOR_NOT_RESET | Intel82077AA.DOR_DMAGATE);
            fdc.WriteByte(Fifo, 0x10);
            Assert.That(fdc.ReadByte(Msr) & FloppyControllerCore.MSR_DIO, Is.EqualTo(FloppyControllerCore.MSR_DIO));
            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo(0x90));
            Assert.That(fdc.InterruptRequested, Is.False);
        }

        [Test]
        public void Dmagate_GatesTheIntPin()
        {
            // Page 8-37: DMAGATE high enables INT out of the chip.
            Intel82077AA fdc = new Intel82077AA(Base);
            int changes = 0;
            fdc.OnInterruptChanged += a => changes++;
            fdc.WriteByte(Dor, Intel82077AA.DOR_NOT_RESET);
            Advance(fdc, 300_000);

            Assert.That(fdc.InterruptRequested, Is.True, "the polling loop ended");
            Assert.That(fdc.InterruptAsserted, Is.False, "DMAGATE is 0");
            Assert.That(changes, Is.EqualTo(0));

            fdc.WriteByte(Dor, Intel82077AA.DOR_NOT_RESET | Intel82077AA.DOR_DMAGATE);
            Assert.That(fdc.InterruptAsserted, Is.True);
            Assert.That(changes, Is.EqualTo(1));
        }

        [Test]
        public void DorReset_Entered_DropsThePendingStatus()
        {
            Intel82077AA fdc = new Intel82077AA(Base);
            fdc.WriteByte(Dor, Intel82077AA.DOR_NOT_RESET | Intel82077AA.DOR_DMAGATE);
            Advance(fdc, 300_000);
            Assert.That(fdc.InterruptAsserted, Is.True);

            fdc.WriteByte(Dor, Intel82077AA.DOR_DMAGATE);
            Assert.That(fdc.InterruptAsserted, Is.False);
        }

        [Test]
        public void CcrWrite_SetsTheDataRate()
        {
            // Page 8-44: CCR bits 1-0 select the data rate.
            Intel82077AA fdc = new Intel82077AA(Base);
            fdc.WriteByte(Dor, Intel82077AA.DOR_NOT_RESET);
            fdc.WriteByte(DirCcr, 0x00);
            Assert.That(fdc.DataRateSelect & 3, Is.EqualTo(0));
        }

        [Test]
        public void UnmodelledRegisters_Throw()
        {
            Intel82077AA fdc = new Intel82077AA(Base);
            fdc.WriteByte(Dor, Intel82077AA.DOR_NOT_RESET);
            Assert.Throws<NotSupportedException>(() => fdc.ReadByte(Base + 0), "SRA");
            Assert.Throws<NotSupportedException>(() => fdc.ReadByte(Base + 3), "TDR");
            Assert.Throws<NotSupportedException>(() => fdc.ReadByte(DirCcr), "DIR");
            Assert.Throws<NotSupportedException>(() => fdc.WriteByte(Fifo, 0x14), "LOCK");
        }

        private void Advance(Intel82077AA fdc, long ns)
        {
            // Small ticks, as the scheduler would deliver them.
            if (_now == 0) fdc.Clock(new SchedulerTick(0, 0));
            long end = _now + ns;
            while (_now < end)
            {
                long step = end - _now;
                if (step > 100_000) step = 100_000;
                _now += step;
                fdc.Clock(new SchedulerTick(_now, 0));
            }
        }
    }
}
