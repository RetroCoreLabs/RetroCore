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
    /// The IDE channel trace on a real PC/AT running its real BIOS: the trace the bus.* commands
    /// and the MCP use records the BIOS reading the hard disk's boot sector.
    /// </summary>
    [TestFixture]
    public class PcAtIdeTraceTests
    {
        private const int DiskBytes = 306 * 4 * 17 * 512;   // a type 1 disk, 10.2 MB

        /// <summary>
        /// The Award 286 BIOS boots from a hard disk whose sector 0 is a boot sector that only
        /// loops (EB FEh) and is marked bootable (55h AAh). With the IDE trace on and a filter
        /// for the master drive, the trace holds the BIOS's READ SECTORS command (20h) and then
        /// the 256 data words of the sector, in order, with the sector's own bytes; and the
        /// sector is in memory at 7C00h.
        /// </summary>
        [Test]
        public void BiosReadsTheBootSector_AndTheIdeTraceRecordsTheCommandAndItsData()
        {
            byte[] disk = new byte[DiskBytes];
            disk[0] = 0xEB;          // JMP $: the boot sector only loops
            disk[1] = 0xFE;
            for (int i = 2; i < 510; i++)
            {
                disk[i] = (byte)(i * 7);
            }
            disk[510] = 0x55;
            disk[511] = 0xAA;

            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            Assert.That(machine.MountHardDisk(0, disk, "trace-test.img"), Is.True);
            IBusTraceSource trace = FindTrace(machine, "ide");
            Assert.That(trace.TrySetFilter("drive:0", out string error), Is.True, error);
            trace.SetTracing(true);

            long run = 0;
            const long Budget = 200_000_000;
            while (run < Budget)
            {
                run += machine.Run(1_000_000);
                if (machine.Bus.ReadMemory(0x7C00) == 0xEB && machine.Bus.ReadMemory(0x7DFE) == 0x55) break;
            }
            trace.SetTracing(false);

            // Find the last READ SECTORS command and the data words after it.
            BusTraceRecorder r = trace.Recorder;
            int count = r.Count;
            int command = -1;
            for (int i = 0; i < count; i++)
            {
                BusTraceRecord record = r.Get(i);
                if (record.Kind == BusActivityKind.Command && (record.Value == 0x20 || record.Value == 0x21))
                {
                    command = i;
                }
            }
            List<ushort> words = new List<ushort>();
            bool allMaster = true;
            for (int i = 0; i < count; i++)
            {
                BusTraceRecord record = r.Get(i);
                if (record.Member != 0) allMaster = false;
                if (command >= 0 && i > command && record.Address == 0 && record.Kind == BusActivityKind.IoRead)
                {
                    words.Add((ushort)record.Value);
                }
            }
            string commandLine = command >= 0 ? trace.DescribeRecord(r.Get(command)) : "(none)";
            byte boot0 = machine.Bus.ReadMemory(0x7C00);
            machine.Dispose();

            TestContext.Out.WriteLine("[ide trace] " + count + " records after " + run + " instructions; command: " + commandLine
                + "; data words after it: " + words.Count);
            Assert.That(boot0, Is.EqualTo(0xEB), "the BIOS loaded the boot sector to 7C00h within " + run + " instructions");
            Assert.That(command, Is.GreaterThanOrEqualTo(0), "the trace holds a READ SECTORS command");
            Assert.That(commandLine, Does.EndWith("command 20h (READ SECTORS)").Or.EndWith("command 21h (READ SECTORS)"));
            Assert.That(allMaster, Is.True, "the filter keeps only the master drive");
            Assert.That(words.Count, Is.EqualTo(256), "one sector is 256 data words");
            for (int w = 0; w < 256; w++)
            {
                ushort expected = (ushort)(disk[w * 2] | (disk[w * 2 + 1] << 8));
                Assert.That(words[w], Is.EqualTo(expected), "data word " + w);
            }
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
