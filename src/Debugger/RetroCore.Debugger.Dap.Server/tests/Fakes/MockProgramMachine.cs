//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server.Tests.Fakes
{
    /// <summary>
    /// A test machine that can be handed a program file (<see cref="IProgramLoadable"/>). It
    /// loads nothing; it remembers what it was asked, and says yes or no as the test sets it.
    /// </summary>
    public sealed class MockProgramMachine : MachineBase, IProgramLoadable
    {
        /// <summary>The CPU, for stop mode and resume.</summary>
        public MockCpu MockCpu { get; }

        /// <summary>The answer the machine gives to a load.</summary>
        public bool Accepts { get; set; } = true;

        /// <summary>The paths it was asked to load, in order.</summary>
        public List<string> Paths { get; } = new List<string>();

        /// <summary>The "start it" wish that came with each load.</summary>
        public List<bool> AutoRuns { get; } = new List<bool>();

        /// <summary>Loading a program keeps the processor busy for at least this long. 0 = not at all.</summary>
        public int HoldMilliseconds { get; set; }

        /// <summary>Whether a load resets the processor, as on a home computer: it does not stand paused after that.</summary>
        public bool ResetsOnLoad { get; set; }

        private MockProgramMachine(MockMemoryBus bus, MockCpu cpu) : base(bus, cpu)
        {
            MockCpu = cpu;
        }

        /// <summary>Build a machine with a fresh bus and CPU.</summary>
        /// <returns>The machine.</returns>
        public static MockProgramMachine Create()
        {
            MockMemoryBus bus = new MockMemoryBus();
            return new MockProgramMachine(bus, new MockCpu(bus));
        }

        /// <inheritdoc/>
        public string[] ProgramFileExtensions => new string[0];

        /// <inheritdoc/>
        public bool LoadProgram(byte[] data, bool autoRun) => Accepts;

        /// <inheritdoc/>
        public bool LoadProgramFile(string path, bool autoRun)
        {
            // Keeps the request busy for a known time, for tests of "how long did it take".
            if (HoldMilliseconds > 0)
            {
                System.Diagnostics.Stopwatch held = System.Diagnostics.Stopwatch.StartNew();
                while (held.ElapsedMilliseconds < HoldMilliseconds) System.Threading.Thread.SpinWait(100);
            }
            if (ResetsOnLoad) MockCpu.EnterStopMode(CPU.Base.StopMode.NONE, "reset");
            Paths.Add(path);
            AutoRuns.Add(autoRun);
            return Accepts;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            MockCpu.Reset();
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => 0;
    }
}
