//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Diagnostics;
using RetroCore.Hosting;
using NUnit.Framework;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The S/370 in the window app's engine at full speed against the machine's own run loop: what
    /// the engine's lock, frames and slices cost.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    [Category("Performance")]
    public sealed class S370EngineSpeedTests
    {
        /// <summary>A loop of a load, an add, a store and a branch, 2 seconds each way.</summary>
        [Test]
        [Explicit("Runs for seconds and measures this host")]
        public void Busy_loop_in_the_engine_and_out_of_it()
        {
            using System370Machine direct = NewMachine();
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 2000) direct.Run(16_667);
            TestContext.Out.WriteLine("run loop: " + direct.HostSpeedMeter.Describe());

            using System370Machine machine = NewMachine();
            using EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            engine.Start();
            watch.Restart();
            while (watch.ElapsedMilliseconds < 3000) System.Threading.Thread.Sleep(10);
            string text = machine.HostSpeedMeter.Describe();
            double rate = machine.HostSpeedMeter.BusyInstructionsPerSecond;
            engine.Stop();
            TestContext.Out.WriteLine("engine: " + text);
            Assert.That(rate, Is.GreaterThan(1_000_000.0));
        }

        /// <summary>A machine with the loop at 700, started.</summary>
        /// <returns>The machine.</returns>
        private static System370Machine NewMachine()
        {
            System370Machine m = new System370Machine();
            uint[] loop = { 0x58100800, 0x5A100804, 0x50100808, 0x47F00700 };
            for (int n = 0; n < loop.Length; n++) BinaryPrimitives.WriteUInt32BigEndian(m.MainStorage.AsSpan(0x700 + (n * 4)), loop[n]);
            m.S370.Registers.Psw = 0x000C000000000700ul;
            m.PressStartKey();
            return m;
        }
    }
}
