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

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The memory bus trace on a real PC/AT running its real BIOS: the trace the bus.* commands
    /// and the MCP use records the CPU's own memory writes, with address and value.
    /// </summary>
    [TestFixture]
    public class PcAtMemoryTraceTests
    {
        /// <summary>
        /// The Award 286 BIOS's power-on test finds COM1 and writes its port number, 03F8h, into
        /// the BIOS data area at 0400h. Traced with a filter for writes to 0400h-0401h only, the
        /// trace holds those writes, every one inside the range, the last one a single 16-bit
        /// record of 03F8h at 0400h, stamped with a cycle count that never goes backwards. Switched
        /// off, the trace leaves the bus, so the CPU's direct path to RAM is open again.
        /// </summary>
        [Test]
        public void BiosWritesCom1IntoItsDataArea_AndTheMemoryTraceRecordsIt()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            IBusTraceSource trace = FindTrace(machine, "memory");
            Assert.That(trace.TrySetFilter("addr:400-401 kind:write", out string error), Is.True, error);
            trace.SetTracing(true);

            long run = 0;
            const long Budget = 60_000_000;
            while (run < Budget)
            {
                run += machine.Run(1_000_000);
                ushort port = (ushort)(machine.Bus.ReadMemory(0x400) | (machine.Bus.ReadMemory(0x401) << 8));
                if (port == 0x3F8) break;
            }
            trace.SetTracing(false);

            BusTraceRecorder r = trace.Recorder;
            int count = r.Count;
            bool allInRange = true;
            bool allWrites = true;
            bool inOrder = true;
            ulong lastTime = 0;
            uint last400 = 0xFFFF;
            List<string> lines = new List<string>();
            for (int i = 0; i < count; i++)
            {
                BusTraceRecord record = r.Get(i);
                lines.Add(trace.DescribeRecord(in record));
                if (record.Address < 0x400 || record.Address > 0x401) allInRange = false;
                if (record.Kind != BusActivityKind.Write) allWrites = false;
                if (record.Time < lastTime) inOrder = false;
                lastTime = record.Time;
                if (record.Address == 0x400) last400 = record.Value;
            }
            bool slotEmpty = machine.Bus.MemoryStreamer == null;
            machine.Dispose();

            string all = string.Join(" | ", lines);
            TestContext.Out.WriteLine("[memory trace] " + count + " records after " + run + " instructions: " + all);
            Assert.That(count, Is.GreaterThan(0), "the BIOS found COM1 after " + run + " instructions, so it wrote 0400h");
            Assert.That(allInRange, Is.True, "the filter keeps only 0400h-0401h: " + all);
            Assert.That(allWrites, Is.True, "the filter keeps only writes: " + all);
            // The BIOS stores COM1 with STOSW (opcode AB at F000:0B7A in the Award 286 BIOS, a
            // 16-bit store of AX at ES:DI), and a 16- or 32-bit access is one record with the
            // whole value (commit 705928cbc). So the last record is 03F8h at 0400h, not F8h at
            // 0400h and 03h at 0401h as the bus used to report it.
            Assert.That(last400, Is.EqualTo(0x3F8u), all);
            Assert.That(inOrder, Is.True, "time stamps never go backwards");
            Assert.That(lastTime, Is.GreaterThan(0UL), "records carry the CPU cycle count");
            Assert.That(slotEmpty, Is.True, "off: the trace left the bus's streamer slot");
        }

        // The trace of the bus with this id, as the bus.* commands find it.
        private static IBusTraceSource FindTrace(MachineBase machine, string id)
        {
            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Id == id && buses[i].Trace != null)
                {
                    return buses[i].Trace!;
                }
            }
            Assert.Fail("The machine registers no bus '" + id + "' with a trace.");
            return null!;
        }
    }
}
