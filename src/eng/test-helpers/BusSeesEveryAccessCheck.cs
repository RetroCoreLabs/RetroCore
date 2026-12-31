//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared check for the machines with a processor of the 68000 family. A test project takes it in with a Compile
// line in its project file, and needs references to the processor and to RetroCore.SystemBus.

#nullable enable

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Testing
{
    /// <summary>
    /// Checks that the bus activity window sees every read and write of the processor, instruction fetches included,
    /// also when it is opened while the machine runs.
    /// </summary>
    internal static class BusSeesEveryAccessCheck
    {
        private const int InstructionsPerLoop = 8;
        private const int Loops = 200;

        // ADDQ.L #1,D1 ; write the byte, the word and the long ; read the three back ; BRA to the start.
        private static readonly ushort[] Code =
        {
            0x5281, 0x1081, 0x3141, 0x0002, 0x2141, 0x0004, 0x1410, 0x3428, 0x0002, 0x2428, 0x0004, 0x60E8,
        };

        /// <summary>
        /// Runs a loop whose every access is known, with the window open, closed and open again beside a listener for
        /// data breakpoints, and compares the accesses one by one.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="cpu">
        /// Its processor.
        /// </param>
        /// <param name="code">
        /// Where the program goes, as the program sees it: 256 bytes, the data in the upper half.
        /// </param>
        /// <param name="physical">
        /// The same address on the bus.
        /// </param>
        /// <param name="chipsRead">
        /// True when a chip reads the memory over the same bus, as the video chip of the Atari ST does: the window
        /// shows those accesses too, away from the program.
        /// </param>
        public static void Run(MachineBase machine, MC68KCpu cpu, uint code, uint physical, bool chipsRead = false)
        {
            for (int i = 0; i < Code.Length; i++)
            {
                cpu.WriteByteForDebugger(code + (uint)(2 * i), (byte)(Code[i] >> 8));
                cpu.WriteByteForDebugger(code + (uint)(2 * i) + 1, (byte)Code[i]);
            }
            cpu.State.InterruptMask = 7;
            cpu.State.PC = code;
            cpu.State.A0 = code + 0x80;
            cpu.State.D1 = 0x0102_0000;
            Assert.That(machine.Run(InstructionsPerLoop), Is.EqualTo(InstructionsPerLoop));

            const ulong Extent = 1UL << 32;
            MemoryBusActivitySource window = new MemoryBusActivitySource("Memory", machine.Bus, Extent);
            Check(machine, cpu, window, physical, chipsRead);
            machine.Run(InstructionsPerLoop);
            Samples closed = new Samples();
            window.Pump(closed);
            Assert.That(closed.List, Is.Empty, "a closed window sees nothing");

            int told = 0;
            RetroCore.Abstractions.Bus.MemoryAccessedHandler listener = (_, _, _, _, _, _) => told++;
            machine.Bus.MemoryAccessed += listener;
            Check(machine, cpu, window, physical, chipsRead);
            machine.Bus.MemoryAccessed -= listener;
        }

        private static void Check(MachineBase machine, MC68KCpu cpu, MemoryBusActivitySource window, uint physical, bool chipsRead)
        {
            uint counter = cpu.State.D1;
            Samples seen = new Samples();
            window.Attach(new BusActivityMap(1UL << 32));
            for (int i = 0; i < Loops; i++)
            {
                Assert.That(machine.Run(InstructionsPerLoop), Is.EqualTo(InstructionsPerLoop));
                window.Pump(seen);
            }
            Assert.That(window.Dropped, Is.Zero);
            window.Detach();
            Assert.That(cpu.State.D1, Is.EqualTo(counter + Loops), "the program ran");

            List<string> fetches = new List<string>();
            List<string> data = new List<string>();
            for (int i = 0; i < seen.List.Count; i++)
            {
                BusActivitySample sample = seen.List[i];
                uint at = (uint)sample.Position - physical;
                if (chipsRead && at >= 0x100) continue;
                if (at < 0x80) AddWords(fetches, at, sample);
                else data.Add($"{sample.Kind} {at:X} {sample.Value:X}");
            }
            List<string> expectedFetches = new List<string>();
            List<string> expectedLongs = new List<string>();
            List<string> expectedHalves = new List<string>();
            for (uint loop = 1; loop <= Loops; loop++)
            {
                for (int i = 0; i < Code.Length; i++) expectedFetches.Add($"{2 * i:X} {Code[i]:X4}");
                AddData(expectedLongs, counter + loop, longs: true);
                AddData(expectedHalves, counter + loop, longs: false);
            }
            Assert.That(fetches, Is.EqualTo(expectedFetches), "instruction fetches");
            // A long goes over a 16-bit bus in two halves when the machine counts its bus cycles.
            Assert.That(data, Is.EqualTo(data.Count == expectedLongs.Count ? expectedLongs : expectedHalves), "reads and writes of data");
        }

        // The program has no word 0 in a high half, so a value above 16 bits is a fetch of two words.
        private static void AddWords(List<string> into, uint at, BusActivitySample sample)
        {
            Assert.That(sample.Kind, Is.EqualTo(BusActivityKind.Read), "nothing writes to the program");
            if (sample.Value > 0xFFFF)
            {
                into.Add($"{at:X} {sample.Value >> 16:X4}");
                into.Add($"{at + 2:X} {sample.Value & 0xFFFF:X4}");
            }
            else into.Add($"{at:X} {sample.Value:X4}");
        }

        private static void AddData(List<string> into, uint counter, bool longs)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                BusActivityKind kind = pass == 0 ? BusActivityKind.Write : BusActivityKind.Read;
                into.Add($"{kind} 80 {counter & 0xFF:X}");
                into.Add($"{kind} 82 {counter & 0xFFFF:X}");
                if (longs) into.Add($"{kind} 84 {counter:X}");
                else
                {
                    into.Add($"{kind} 84 {counter >> 16:X}");
                    into.Add($"{kind} 86 {counter & 0xFFFF:X}");
                }
            }
        }

        private sealed class Samples : IBusActivityRecentSink
        {
            public readonly List<BusActivitySample> List = new List<BusActivitySample>();

            public void Add(BusActivitySample sample) => List.Add(sample);
        }
    }
}
