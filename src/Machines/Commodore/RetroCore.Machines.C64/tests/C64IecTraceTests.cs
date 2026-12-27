//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The IEC bus trace on a real C64 with its real KERNAL: a bit-level LOAD is recorded line
    /// change by line change, and a fast load, which moves the file without the bus, leaves one
    /// record saying so in plain words. The trace is the one the bus.* commands and the MCP use.
    /// </summary>
    [TestFixture]
    public class C64IecTraceTests
    {
        /// <summary>
        /// LOAD"TEST",8,1 typed at BASIC with the fast load off: the KERNAL bit-bangs the bus and
        /// the drive answers. The trace holds hundreds of line changes, ATN among them, every one
        /// a line record, and no fast-load record; the file is in memory at C000h.
        /// </summary>
        [Test]
        public void BitLevelLoad_IsRecordedLineByLine()
        {
            // A missing C64 ROM fails the test inside BuildBootMachine, with the ROM helper's text.
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            c64!.KernalTrapEnabled = false;
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                c64.MountDrive(folder);
                IBusTraceSource trace = FindTrace(c64, "iec");
                for (int i = 0; i < 40; i++) c64.Run(100_000);   // to READY

                trace.SetTracing(true);
                IMatrixKeyboardMachine kb = c64;
                const string command = "LOAD\"TEST\",8,1\r";
                for (int i = 0; i < command.Length; i++) kb.QueueChar(command[i]);
                bool loaded = false;
                for (int i = 0; i < 300 && !loaded; i++)
                {
                    c64.Run(100_000);
                    loaded = c64.Peek(0xC000) == 0xAA && c64.Peek(0xC002) == 0xCC;
                }
                trace.SetTracing(false);

                BusTraceRecorder r = trace.Recorder;
                BusTraceRecorder lines = trace.LineRecorder!;
                int atn = 0;
                int shortcuts = 0;
                for (int i = 0; i < r.Count; i++)
                {
                    if (r.Get(i).Kind == BusActivityKind.Command) shortcuts++;
                }
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines.Get(i).Address == 0) atn++;
                }
                TestContext.Out.WriteLine("[iec trace] " + r.Count + " bytes, " + lines.Count + " line records, " + atn + " ATN changes; first: "
                    + (r.Count > 0 ? trace.DescribeRecord(r.Get(0)) : "(none)"));

                Assert.That(loaded, Is.True, "the file loaded over the bus");
                Assert.That(lines.Count, Is.GreaterThan(200), "a LOAD over the bus is hundreds of line changes");
                Assert.That(atn, Is.GreaterThanOrEqualTo(4), "the KERNAL pulled and released ATN for its commands");
                Assert.That(shortcuts, Is.EqualTo(0), "nothing skipped the bus");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The same bit-level LOAD, read back as the bytes it carried: the KERNAL's command bytes
        /// under ATN with their device and channel numbers, the file name it sends, the file the
        /// drive sends back, and the close. The command bytes are the ones Commodore's KERNAL
        /// source sends (serial4.0: TALK ORA #$40, LISTN ORA #$20, UNTLK #$5F, UNLSN #$3F; open:
        /// ORA #$F0 and the secondary address ORA #$60; save, CLSEI: ORA #$E0). The last byte of
        /// the file name and the last byte of the file carry EOI: the talker waits after "ready for
        /// data" until the listener pulls DATA low and lets it go again before it pulls CLK for bit
        /// 0 (serial4.0, ISOUR ISR02/ISR03 for the sender, ACPTR ACP00C for the listener).
        /// </summary>
        [Test]
        public void BitLevelLoad_ReadsAsTheCommandsAndBytesItCarried()
        {
            // A missing C64 ROM fails the test inside BuildBootMachine, with the ROM helper's text.
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            c64!.KernalTrapEnabled = false;
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                c64.MountDrive(folder);
                IBusTraceSource trace = FindTrace(c64, "iec");
                for (int i = 0; i < 40; i++) c64.Run(100_000);   // to READY

                Assert.That(trace.TrySetFilter("kind:bytes", out string error), Is.True, error);
                trace.SetTracing(true);
                IMatrixKeyboardMachine kb = c64;
                const string command = "LOAD\"TEST\",8,1\r";
                for (int i = 0; i < command.Length; i++) kb.QueueChar(command[i]);
                bool loaded = false;
                for (int i = 0; i < 300 && !loaded; i++)
                {
                    c64.Run(100_000);
                    loaded = c64.Peek(0xC000) == 0xAA && c64.Peek(0xC002) == 0xCC;
                }
                for (int i = 0; i < 10; i++) c64.Run(100_000);   // the close after the last byte
                trace.SetTracing(false);

                BusTraceRecorder r = trace.Recorder;
                List<string> lines = new List<string>();
                for (int i = 0; i < r.Count; i++) lines.Add(trace.DescribeRecord(r.Get(i)));
                TestContext.Out.WriteLine(string.Join("\n", lines));

                Assert.That(loaded, Is.True, "the file loaded over the bus");
                Assert.That(lines, Is.EqualTo(new[]
                {
                    "under ATN: LISTEN device 8 ($28)",
                    "under ATN: OPEN channel 0 ($F0)",
                    "data: $54 'T' controller -> device",
                    "data: $45 'E' controller -> device",
                    "data: $53 'S' controller -> device",
                    "data: $54 'T' controller -> device, last byte (EOI)",
                    "under ATN: UNLISTEN ($3F)",
                    "under ATN: TALK device 8 ($48)",
                    "under ATN: SECONDARY (re-open channel) 0 ($60)",
                    "data: $00 '.' device -> controller",
                    "data: $C0 '.' device -> controller",
                    "data: $AA '.' device -> controller",
                    "data: $BB '.' device -> controller",
                    "data: $CC '.' device -> controller, last byte (EOI)",
                    "under ATN: UNTALK ($5F)",
                    "under ATN: LISTEN device 8 ($28)",
                    "under ATN: CLOSE channel 0 ($E0)",
                    "under ATN: UNLISTEN ($3F)",
                }));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The same LOAD with the fast load on: the file is in memory, the bus carried no LOAD,
        /// and the trace holds a record that says so in plain words, with device, name and size.
        /// </summary>
        [Test]
        public void FastLoad_LeavesARecordSayingItSkippedTheBus()
        {
            // A missing C64 ROM fails the test inside BuildBootMachine, with the ROM helper's text.
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            Assert.That(c64!.KernalTrapEnabled, Is.True);
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                c64.MountDrive(folder);
                IBusTraceSource trace = FindTrace(c64, "iec");
                for (int i = 0; i < 40; i++) c64.Run(100_000);

                trace.SetTracing(true);
                IMatrixKeyboardMachine kb = c64;
                const string command = "LOAD\"TEST\",8,1\r";
                for (int i = 0; i < command.Length; i++) kb.QueueChar(command[i]);
                bool loaded = false;
                for (int i = 0; i < 80 && !loaded; i++)
                {
                    c64.Run(100_000);
                    loaded = c64.Peek(0xC000) == 0xAA && c64.Peek(0xC002) == 0xCC;
                }
                trace.SetTracing(false);

                BusTraceRecorder r = trace.Recorder;
                List<string> skipped = new List<string>();
                for (int i = 0; i < r.Count; i++)
                {
                    BusTraceRecord record = r.Get(i);
                    if (record.Kind == BusActivityKind.Command) skipped.Add(trace.DescribeRecord(in record));
                }

                Assert.That(loaded, Is.True);
                Assert.That(skipped, Is.EqualTo(new[]
                {
                    "LOAD \"TEST\" from device 8 did NOT use the bus: the fast load put 3 bytes straight into memory (set the drive to bit-level to see the transfer on the bus)",
                }));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// A bus event stops the running machine the way a breakpoint does: the CPU is paused after
        /// the instruction it came in and says why, and after the debugger's continue the LOAD goes on to its end.
        /// </summary>
        [Test]
        public void ABusEvent_StopsTheMachine_AndItGoesOnFromThere()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            c64.KernalTrapEnabled = false;
            string folder = C64TestSupport.MakeFolderWithFile("TEST.PRG", C64TestSupport.SentinelPrg);
            try
            {
                c64.MountDrive(folder);
                for (int i = 0; i < 40; i++) c64.Run(100_000);
                FindTrace(c64, "iec").SetTracing(true);
                Assert.That(c64.DebugBuses.Stops.TryAdd(c64, FindBus(c64, "iec"), "text:TEST", out _, out string error), Is.True, error);
                ulong came = 0;
                Assert.That(BusTraceWatch.TryCreate(FindTrace(c64, "iec"), "text:TEST", Remember, out BusTraceWatch? watch, out error), Is.True, error);
                void Remember(BusTraceWatch w, in BusTraceRecord record) => came = record.Time;
                watch!.Start();
                IMatrixKeyboardMachine kb = c64;
                const string command = "LOAD\"TEST\",8,1\r";
                for (int i = 0; i < command.Length; i++) kb.QueueChar(command[i]);

                for (int i = 0; i < 300 && c64.Cpu.StopMode == StopMode.NONE; i++) c64.Run(100_000);

                Assert.That(c64.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
                Assert.That(c64.Cpu.LastStopReason, Does.StartWith("Bus event on iec (text:TEST): data: $54 'T'"));
                Assert.That((ulong)c64.Cpu.TotalCycles - came, Is.LessThan(20UL), "Run ended with the instruction it came in");

                c64.Cpu.ClearStopMode();
                for (int i = 0; i < 100 && c64.Peek(0xC002) != 0xCC; i++) c64.Run(100_000);
                Assert.That(c64.Peek(0xC002), Is.EqualTo(0xCC), "the LOAD went on");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // The trace of the bus with this id, as the bus.* commands find it.
        private static IBusTraceSource FindTrace(MachineBase machine, string id) => FindBus(machine, id).Trace!;

        private static DebugBusEntry FindBus(MachineBase machine, string id)
        {
            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Id == id && buses[i].Trace != null)
                {
                    return buses[i];
                }
            }
            Assert.Fail("The machine registers no bus '" + id + "' with a trace.");
            return default;
        }
    }
}
