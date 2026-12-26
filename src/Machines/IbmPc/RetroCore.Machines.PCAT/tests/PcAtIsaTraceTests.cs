//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The PC/AT's ISA bus trace: the machine registers the bus's own trace for debugging, and
    /// the trace records what the serial cards do, named by slot and card, both for port traffic
    /// a test sends and for the BIOS's own power-on test.
    /// </summary>
    [TestFixture]
    public class PcAtIsaTraceTests
    {
        /// <summary>
        /// The machine registers "ISA" next to the IDE channels, as the bus's one trace object
        /// (not a copy), which can record.
        /// </summary>
        [Test]
        public void Machine_RegistersTheIsaBusesOwnTrace()
        {
            PcAt286Machine machine = new PcAt286Machine();
            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            DebugBusEntry? isa = null;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Kind == BusKind.Isa)
                {
                    isa = buses[i];
                }
            }
            machine.Dispose();

            Assert.That(isa, Is.Not.Null, "an ISA entry is registered");
            Assert.That(isa!.Value.Name, Is.EqualTo("ISA"));
            Assert.That(isa.Value.Id, Is.EqualTo("isa"));
            Assert.That(isa.Value.Bus, Is.SameAs(machine.Isa.Activity));
            Assert.That(isa.Value.Bus, Is.InstanceOf<IBusTraceSource>());
            Assert.That(isa.Value.Bus, Is.InstanceOf<IBusActivitySource>());
        }

        /// <summary>
        /// Programming COM2 as a guest would: each write to the card's ports is recorded with the
        /// card's slot and name, and so is the card raising IRQ 3. The writes to the 8259 on the
        /// motherboard are not, since no card claimed its ports.
        /// </summary>
        [Test]
        public void Com2Programmed_IsRecordedByCard_AndThePicIsNot()
        {
            PcAt286Machine machine = new PcAt286Machine();
            IsaBusActivitySource trace = machine.Isa.Activity;
            int slot = machine.Isa.SlotOf(machine.SerialCard(1));
            trace.SetTracing(true);

            // The master 8259 set up as an AT BIOS does (PcAtIsaSerialCardTests.InitMasterPic).
            machine.Bus.WriteIO(0x20, 0x11);
            machine.Bus.WriteIO(0x21, 0x08);
            machine.Bus.WriteIO(0x21, 0x04);
            machine.Bus.WriteIO(0x21, 0x01);
            machine.Bus.WriteIO(0x21, 0x00);
            machine.Bus.WriteIO(0x2FB, 0x03);   // COM2 LCR: 8 data bits
            machine.Bus.WriteIO(0x2FC, 0x08);   // COM2 MCR: OUT 2
            machine.Bus.WriteIO(0x2F9, 0x02);   // COM2 IER: transmitter holding register empty

            List<string> lines = new List<string>();
            for (int i = 0; i < trace.Recorder.Count; i++)
            {
                lines.Add(trace.DescribeRecord(trace.Recorder.Get(i)));
            }
            machine.Dispose();

            string card = "slot " + slot + " (Serial port (NS16450)): ";
            Assert.That(lines, Is.EqualTo(new[]
            {
                card + "I/O write 02FBh = 03h",
                card + "I/O write 02FCh = 08h",
                card + "I/O write 02F9h = 02h",
                card + "IRQ 3 raised",
            }));
        }

        /// <summary>
        /// The BIOS's own power-on test, traced with a filter for I/O on COM1's slot only: the
        /// trace holds the BIOS's accesses to COM1's ports, every one from that slot, stamped with
        /// a CPU cycle count that never goes backwards.
        /// </summary>
        [Test]
        public void BiosPowerOnTest_TouchesCom1_AndTheTraceRecordsIt()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            IsaBusActivitySource trace = machine.Isa.Activity;
            int com1 = machine.Isa.SlotOf(machine.SerialCard(0));
            Assert.That(trace.TrySetFilter("card:" + com1 + " kind:io", out string error), Is.True, error);
            trace.SetTracing(true);

            long run = 0;
            const long Budget = 60_000_000;
            while (run < Budget)
            {
                run += machine.Run(1_000_000);
                ushort port = (ushort)(machine.Bus.ReadMemory(0x400) | (machine.Bus.ReadMemory(0x401) << 8));
                if (port == 0x3F8) break;
            }

            BusTraceRecorder r = trace.Recorder;
            int count = r.Count;
            bool allCom1 = true;
            bool inOrder = true;
            ulong lastTime = 0;
            for (int i = 0; i < count; i++)
            {
                BusTraceRecord record = r.Get(i);
                if (record.Member != com1 || record.Address < 0x3F8 || record.Address > 0x3FF) allCom1 = false;
                if (record.Time < lastTime) inOrder = false;
                lastTime = record.Time;
            }
            machine.Dispose();

            Assert.That(count, Is.GreaterThan(0), "the BIOS found COM1 after " + run + " instructions, so it touched its ports");
            Assert.That(allCom1, Is.True, "the filter keeps only COM1's slot");
            Assert.That(inOrder, Is.True, "time stamps never go backwards");
            Assert.That(lastTime, Is.GreaterThan(0UL), "records carry the CPU cycle count");
        }
    }
}
