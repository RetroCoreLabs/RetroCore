//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Printing;
using RetroCore.Buses.IEC;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The IEC printer's print job while the computer holds a channel of the printer open: a pause
    /// between bytes must not cut the job, because the CLOSE will end it.
    /// </summary>
    /// <remarks>
    /// The case: the GEOS printer driver "MPS-803" opens channel 7 (F7h) in StartPrint and closes
    /// it (E7h) in StopPrint. After the first line of a page its own code runs for at least 5.64
    /// million 6502 cycles before the next byte (measured on the driver's code, see
    /// <see cref="GeosMps803Driver"/>: the row move with a count of 0 runs 256 times), more than 5
    /// seconds at 1 MHz, and the printer's idle time is 5 seconds
    /// (<see cref="PortPrinter.DefaultIdleMilliseconds"/>).
    /// </remarks>
    [TestFixture]
    public sealed class IecPrinterOpenChannelTests
    {
        private long _now;

        [Test]
        public void A_Pause_While_A_Channel_Is_Open_Does_Not_End_The_Print_Job()
        {
            IecSerialController master = Build(out IECPrinter printer, out List<PrinterPage> pages, out List<PrintJob> jobs);

            Open(master, 7);
            SendLine(master, 7, 0x08, 0x81, 0x0D, 0x0F);
            _now += 60000;                       // a minute with no byte
            Assert.That(printer.Printer.CheckIdle(), Is.False, "the channel is open: the CLOSE ends the job");
            SendLine(master, 7, 0x08, 0x82, 0x0D, 0x0F);
            Assert.That(jobs.Count, Is.EqualTo(0));

            Close(master, 7);

            Assert.That(jobs.Count, Is.EqualTo(1));
            Assert.That(jobs[0].EndedBy, Is.EqualTo(PrintJobEnd.PortClosed));
            Assert.That(pages.Count, Is.EqualTo(1), "both lines are on one page");
            Assert.That(pages[0].Items.Count, Is.EqualTo(2));
            Assert.That(pages[0].Items[1].Y, Is.EqualTo(CommodoreMpsPrinter.BitImageLineFeed), "the second line is under the first");
        }

        [Test]
        public void With_No_Channel_Open_The_Idle_Time_Still_Ends_The_Print_Job()
        {
            // BASIC's OPEN 4,4 sends no OPEN on the bus (C64 KERNAL, F3D9h: with a file name of
            // length 0 the serial OPEN returns before its LISTEN), only LISTEN and the secondary
            // address with each PRINT#; a program that never closes still gets its printout.
            IecSerialController master = Build(out IECPrinter printer, out _, out List<PrintJob> jobs);

            SendLine(master, 0, (byte)'A', 0x0D);
            _now += PortPrinter.DefaultIdleMilliseconds;
            Assert.That(printer.Printer.CheckIdle(), Is.True);
            Assert.That(jobs.Count, Is.EqualTo(1));
            Assert.That(jobs[0].EndedBy, Is.EqualTo(PrintJobEnd.IdleTime));
        }

        [Test]
        public void After_The_Close_The_Idle_Time_Counts_Again()
        {
            IecSerialController master = Build(out IECPrinter printer, out _, out List<PrintJob> jobs);

            Open(master, 7);
            SendLine(master, 7, (byte)'A', 0x0D);
            Close(master, 7);
            Assert.That(jobs.Count, Is.EqualTo(1));
            Assert.That(printer.Printer.IdleMilliseconds, Is.EqualTo(PortPrinter.DefaultIdleMilliseconds));

            SendLine(master, 7, (byte)'B', 0x0D);
            _now += PortPrinter.DefaultIdleMilliseconds;
            Assert.That(printer.Printer.CheckIdle(), Is.True);
            Assert.That(jobs.Count, Is.EqualTo(2));
        }

        [Test]
        public void An_Open_Does_Not_Join_A_Job_Whose_Idle_Time_Is_Already_Over()
        {
            IecSerialController master = Build(out _, out _, out List<PrintJob> jobs);

            SendLine(master, 0, (byte)'A', 0x0D);            // a job with no channel open
            _now += PortPrinter.DefaultIdleMilliseconds;     // ... left alone for the idle time
            Open(master, 7);
            Assert.That(jobs.Count, Is.EqualTo(1), "the old job ends when the channel is opened");
            Assert.That(jobs[0].EndedBy, Is.EqualTo(PrintJobEnd.IdleTime));
        }

        [Test]
        public void A_Reset_With_A_Channel_Open_Puts_The_Idle_Time_Back()
        {
            IecSerialController master = Build(out IECPrinter printer, out _, out _);
            Open(master, 7);
            printer.Reset();
            Assert.That(printer.Printer.IdleMilliseconds, Is.EqualTo(PortPrinter.DefaultIdleMilliseconds));
        }

        // ── Helpers ──

        private IecSerialController Build(out IECPrinter printer, out List<PrinterPage> pages, out List<PrintJob> jobs)
        {
            _now = 1000;
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            printer = new IECPrinter(4, Now);
            bus.AddDevice(controller);
            bus.AddDevice(printer);
            List<PrinterPage> pageList = new List<PrinterPage>();
            printer.Printer.PageDone += pageList.Add;
            pages = pageList;
            jobs = new List<PrintJob>();
            printer.Printer.AddOutput(new JobList(jobs));
            return new IecSerialController(bus, controller);
        }

        private long Now()
        {
            return _now;
        }

        // LISTEN 4, OPEN channel (F0h + channel), UNLISTEN.
        private static void Open(IecSerialController master, int channel)
        {
            master.Listen(4);
            master.SendCommand((byte)(0xF0 | channel));
            master.Unlisten();
        }

        // LISTEN 4, CLOSE channel (E0h + channel), UNLISTEN.
        private static void Close(IecSerialController master, int channel)
        {
            master.Listen(4);
            master.SendCommand((byte)(0xE0 | channel));
            master.Unlisten();
        }

        // LISTEN 4, secondary address (60h + channel), the bytes, UNLISTEN.
        private static void SendLine(IecSerialController master, int channel, params byte[] bytes)
        {
            master.Listen(4);
            master.SendCommand((byte)(0x60 | channel));
            master.AtnRelease();
            for (int i = 0; i < bytes.Length; i++)
            {
                master.SendData(bytes[i], i == bytes.Length - 1);
            }
            master.Unlisten();
        }

        private sealed class JobList : IPrintOutput
        {
            private readonly List<PrintJob> _ended;

            public JobList(List<PrintJob> ended)
            {
                _ended = ended;
            }

            public string Description => "job list";

            public void JobStarted(PrintJob job)
            {
            }

            public void ByteReceived(byte value)
            {
            }

            public void PageDone(PrinterPage page)
            {
            }

            public void JobDone(PrintJob job)
            {
                _ended.Add(job);
            }
        }
    }
}
