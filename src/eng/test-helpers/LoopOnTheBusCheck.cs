//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Goes with AccessLoop.cs: a test project takes in both with a Compile line in its project file.

#nullable enable

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Testing
{
    /// <summary>
    /// Checks that the bus activity window and a listener for memory accesses see every load, store and instruction
    /// fetch of an <see cref="AccessLoop"/>, when they are switched on in the middle of the run.
    /// </summary>
    internal static class LoopOnTheBusCheck
    {
        // Long enough for generated code and remembered addresses to come into use.
        private const int WarmUp = 20_000;
        private const int Watched = 4_000;
        // No loop is longer.
        private const int LongestLoop = 64;

        /// <summary>
        /// Runs the program unwatched, with the window open, and with a listener.
        /// </summary>
        /// <param name="machine">
        /// The machine, with memory at the program's addresses.
        /// </param>
        /// <param name="cpu">
        /// The CPU that runs.
        /// </param>
        /// <param name="loop">
        /// The program for that CPU. It is written to memory here.
        /// </param>
        /// <param name="toPhysical">
        /// Gives the address on the bus of an address of the program, or null when the two are the same.
        /// </param>
        public static void Run(MachineBase machine, CpuBase cpu, AccessLoop loop, Func<uint, uint>? toPhysical = null)
        {
            byte[] code = loop.Bytes;
            for (int i = 0; i < code.Length; i++) cpu.WriteByteForDebugger(loop.Code + (uint)i, code[i]);
            Assert.That(cpu.TryGotoAddress(loop.Code, out string? error), Is.True, error);
            machine.Run(WarmUp);

            // Two rounds: after the window is closed the machine takes its fast ways again.
            for (int round = 0; round < 2; round++)
            {
                Counts window = new Counts();
                MemoryBusActivitySource source = new MemoryBusActivitySource("Memory", machine.Bus, 1UL << 32);
                source.Attach(new BusActivityMap(1UL << 32));
                for (int done = 0; done < Watched;)
                {
                    done += (int)machine.Run(100);
                    source.Pump(window);
                }
                Assert.That(source.Dropped, Is.Zero);
                source.Detach();
                Compare(loop, code.Length, window, toPhysical, everyByte: false, "the window");
                machine.Run(WarmUp);

                Counts listener = new Counts();
                machine.Bus.MemoryAccessed += listener.Told;
                machine.Run(Watched);
                machine.Bus.MemoryAccessed -= listener.Told;
                Compare(loop, code.Length, listener, toPhysical, everyByte: true, "a listener");
                machine.Run(WarmUp);
            }
        }

        private static void Compare(AccessLoop loop, int codeBytes, Counts seen, Func<uint, uint>? toPhysical, bool everyByte, string who)
        {
            // The window has one line for an access of any width, at its first address; a listener is told each byte.
            int codeSeen = everyByte ? codeBytes : 1;
            // How often one trip round the loop touches each byte.
            Dictionary<(uint Address, bool IsWrite), int> perRound = new Dictionary<(uint Address, bool IsWrite), int>();
            uint first = loop.Accesses[0].Address;
            foreach (LoopAccess access in loop.Accesses)
            {
                for (uint i = 0; i < (everyByte ? access.Bytes : 1); i++)
                {
                    perRound.TryGetValue((access.Address + i, access.IsWrite), out int times);
                    perRound[(access.Address + i, access.IsWrite)] = times + 1;
                }
            }
            uint OnTheBus(uint address) => toPhysical == null ? address : toPhysical(address);
            double rounds = (double)seen.Of(OnTheBus(first), true) / perRound[(first, true)];
            Assert.That(rounds, Is.GreaterThan(Watched / LongestLoop), who + " sees the stores");
            foreach (KeyValuePair<(uint Address, bool IsWrite), int> want in perRound)
            {
                double got = (double)seen.Of(OnTheBus(want.Key.Address), want.Key.IsWrite) / want.Value;
                Assert.That(got, Is.EqualTo(rounds).Within(1), $"{who}: byte {want.Key.Address:X}, " + (want.Key.IsWrite ? "stores" : "loads"));
            }
            for (uint i = 0; i < codeSeen; i++)
            {
                Assert.That(seen.Of(OnTheBus(loop.Code + i), false), Is.GreaterThanOrEqualTo((int)rounds - 1), $"{who}: byte {i} of the program is fetched each time round");
            }
        }

        private sealed class Counts : IBusActivityRecentSink
        {
            private readonly Dictionary<(uint Address, bool IsWrite), int> _bytes = new Dictionary<(uint Address, bool IsWrite), int>();

            public int Of(uint address, bool isWrite) => _bytes.TryGetValue((address, isWrite), out int times) ? times : 0;

            public void Add(BusActivitySample sample) => Count((uint)sample.Position, sample.Kind == BusActivityKind.Write);

            public void Told(uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type) => Count(address, isWrite);

            private void Count(uint address, bool isWrite) => _bytes[(address, isWrite)] = Of(address, isWrite) + 1;
        }
    }
}
