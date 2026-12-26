//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;
using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa.Tests
{
    /// <summary>
    /// The IBM Parallel Printer Adapter (card <c>parallel</c>) and its printer on their own, in no
    /// machine: the catalogue, the resources, and the printer's sleep between clocks. The tests
    /// of the card in a PC/AT are in the PC/AT package (<c>PcAtParallelPrinterCardTests</c>).
    /// </summary>
    /// <remarks>
    /// Page numbers are those of the IBM Personal Computer Technical Reference, 6025008, August
    /// 1981: the adapter p.2-65 to 2-69 and its logic p.D-34 (and p.D-22 for the status bits), the
    /// printer's interface p.2-71 to 2-77.
    /// </remarks>
    [TestFixture]
    public class ParallelPrinterAdapterCardTests
    {
        /// <summary>
        /// The card list finds the card as an 8-bit card with the J1 address jumper, 378h by
        /// default and 278h the other choice.
        /// </summary>
        [Test]
        public void Catalogue_FindsTheCard_WithItsAddressJumper()
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            catalogue.Scan(typeof(ParallelPrinterAdapterCard).Assembly);

            IsaCardInfo? info = catalogue.Find("parallel");
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.CardType, Is.EqualTo(typeof(ParallelPrinterAdapterCard)));
            Assert.That(info.Identity.Width, Is.EqualTo(IsaSlotWidth.Bits8));
            Assert.That(info.Jumpers.Length, Is.EqualTo(1));
            Assert.That(info.Jumpers[0].GetChoices(), Is.EqualTo(new[] { "378", "278" }));
            Assert.That(info.Jumpers[0].Default, Is.EqualTo("378"));
        }

        /// <summary>
        /// Each address claims eight ports (A2 is not decoded) and IRQ 7, which the card drives at
        /// either address (p.D-34).
        /// </summary>
        /// <param name="basePort">
        /// The jumper's address.
        /// </param>
        [TestCase(0x378u)]
        [TestCase(0x278u)]
        public void Resources_AreEightPortsAndIrq7(uint basePort)
        {
            ParallelPrinterAdapterCard card = new ParallelPrinterAdapterCard("test");
            IsaResources r = card.GetResources(ParallelPrinterAdapterCard.SettingsFor(basePort));

            Assert.That(r.Count, Is.EqualTo(2));
            Assert.That(r[0].Kind, Is.EqualTo(IsaResourceKind.IoPorts));
            Assert.That(r[0].First, Is.EqualTo(basePort));
            Assert.That(r[0].Last, Is.EqualTo(basePort + 7));
            Assert.That(r[1].Kind, Is.EqualTo(IsaResourceKind.Irq));
            Assert.That(r[1].First, Is.EqualTo(7u));
        }

        /// <summary>
        /// At rest the printer sleeps until woken; after a STROBE it sleeps 198 clocks and works
        /// on the 199th, where ACKNLG starts.
        /// </summary>
        [Test]
        public void Printer_SleepsAtRest_AndUntilTheAcknowledgeClock()
        {
            ParallelPrinter printer = new ParallelPrinter("test");
            Assert.That(printer.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
            printer.SetControl(strobe: true, autoFeed: false, init: false, selectIn: true);
            printer.SetControl(strobe: false, autoFeed: false, init: false, selectIn: true);
            Assert.That(printer.ClocksUntilWork(), Is.EqualTo(198));
            printer.Clock(new SchedulerTick(0, 0, 198));
            Assert.That(printer.PeekLines() & ParallelPrinterLines.Acknowledge, Is.EqualTo(ParallelPrinterLines.Acknowledge), "198 clocks only count");
            Assert.That(printer.ClocksUntilWork(), Is.EqualTo(0));
            printer.Clock(new SchedulerTick(0, 0, 1));
            Assert.That(printer.PeekLines() & ParallelPrinterLines.Acknowledge, Is.EqualTo(ParallelPrinterLines.None), "ACKNLG on the 199th");
            Assert.That(printer.ClocksUntilWork(), Is.EqualTo(0));
            printer.Clock(new SchedulerTick(0, 0, 1));
            Assert.That(printer.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken), "back at rest");
        }

        /// <summary>
        /// A sleeping printer on the real scheduler changes its lines on exactly the same clocks
        /// and the same scheduler ticks, and prints the same text, as one clocked on every clock.
        /// </summary>
        [Test]
        public void SleepingPrinter_MatchesOneClockedEveryClock()
        {
            List<string> every = RunPrinter(sleeping: false, out string everyText);
            List<string> sleeping = RunPrinter(sleeping: true, out string sleepingText);

            Assert.That(every.Count, Is.EqualTo(3 * 20), "20 bytes, three line changes each");
            Assert.That(sleeping, Is.EqualTo(every));
            Assert.That(sleepingText, Is.EqualTo(everyText));
            Assert.That(everyText, Is.EqualTo("ABCDEFGHIJKLMNOPQRST"));
        }

        // Sends 20 bytes to a printer on a scheduler, each as soon as the last one is done,
        // with gaps of different lengths, and records each line change with its clock.
        private static List<string> RunPrinter(bool sleeping, out string text)
        {
            ParallelPrinter printer = new ParallelPrinter("test");
            List<string> changes = new List<string>();
            DeviceScheduler scheduler = new DeviceScheduler(8_000_000);
            // The scheduler's tick at each change: when the card would move IRQ 7, so a printer
            // called late (slept a clock too long) shows here even though it counts right.
            printer.LinesChanged += () => changes.Add(scheduler.CurrentTick + ":" + printer.Clocks + ":" + (int)printer.PeekLines());
            if (sleeping)
            {
                scheduler.RegisterDeviceByFrequency(printer, ParallelPrinter.ClockHz, "printer");
            }
            else
            {
                scheduler.RegisterDeviceByFrequency(new EveryClock(printer), ParallelPrinter.ClockHz, "printer");
            }

            uint seed = 99;
            for (int i = 0; i < 20; i++)
            {
                seed = seed * 1103515245 + 12345;
                if ((i & 1) == 0)
                {
                    // As an interrupt-driven driver: nobody reads the status, so the printer
                    // sleeps through the whole handshake (8000 ticks at 8 MHz) and its own
                    // calls alone must land on the right ticks.
                    scheduler.ProcessTicks(8100 + (int)((seed >> 16) % 3000));
                }
                else
                {
                    // As the BIOS: poll the status until BUSY drops, which wakes the printer.
                    while ((printer.ReadLines() & ParallelPrinterLines.Busy) != 0)
                    {
                        scheduler.ProcessTicks(37);
                    }
                    scheduler.ProcessTicks(1 + (int)((seed >> 16) % 5000));
                }
                printer.SetData((byte)('A' + i));
                printer.SetControl(strobe: true, autoFeed: false, init: false, selectIn: true);
                scheduler.ProcessTicks(7);
                printer.SetControl(strobe: false, autoFeed: false, init: false, selectIn: true);
            }
            while ((printer.ReadLines() & ParallelPrinterLines.Busy) != 0)
            {
                scheduler.ProcessTicks(37);
            }
            text = printer.Capture.GetText();
            return changes;
        }

        // Hides the printer's sleep from the scheduler, so it is clocked on every clock.
        private sealed class EveryClock : ISchedulableDevice
        {
            private readonly ParallelPrinter _printer;

            public EveryClock(ParallelPrinter printer) => _printer = printer;

            public void Clock(in SchedulerTick tick) => _printer.Clock(in tick);
        }
    }
}
