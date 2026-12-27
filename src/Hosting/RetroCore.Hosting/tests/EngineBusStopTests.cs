//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using NUnit.Framework;
using RetroCore.Abstractions;
using RetroCore.Buses.IEC;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// The engine leaves a machine that a bus event stopped (bus.stop) standing until the user lets it
    /// run again, also with no debugger there.
    /// </summary>
    [TestFixture]
    public class EngineBusStopTests
    {
        /// <summary>
        /// The machine's own loop does not look at the CPU's stop mode, as the C64's does not; the
        /// event still ends the run at once, the engine stops running it, and run goes on.
        /// </summary>
        [Test]
        public void ABusEvent_ParksTheEngine_AndRunGoesOn()
        {
            using EmulationEngine engine = new EmulationEngine();
            BusMachine machine = new BusMachine();
            engine.AttachMachine(machine);
            machine.DebugBuses.Buses[1].Trace!.SetTracing(true);
            Assert.That(machine.DebugBuses.Stops.TryAdd(machine, machine.DebugBuses.Buses[1], "error", out _, out string error), Is.True, error);
            using ManualResetEventSlim parked = new ManualResetEventSlim();
            using ManualResetEventSlim again = new ManualResetEventSlim();
            engine.OnRunStateChanged += running => (running ? again : parked).Set();
            engine.Start();
            try
            {
                engine.SetAutoRun(true);
                machine.FailNow = true;

                Assert.That(parked.Wait(10000), Is.True, "the engine stops running the machine");
                engine.Invoke(() =>
                {
                    Assert.That(machine.RunAfterEvent, Is.Zero, "the run ended with the instruction the event came in");
                    Assert.That(machine.DebugBuses.Stops.Reason, Does.Contain("WRITE ERROR"));
                });

                again.Reset();
                machine.Ran.Reset();
                engine.SetAutoRun(true);
                Assert.That(again.Wait(10000), Is.True);
                Assert.That(machine.Ran.Wait(10000), Is.True, "it runs on");
                Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
            }
            finally
            {
                engine.Stop();
            }
        }

        private sealed class BusMachine : MachineBase
        {
            private readonly IECBus _iec = new IECBus();
            private readonly CountingCpu _cpu;
            private bool _failed;

            public BusMachine() : this(new Fakes.NullBus())
            {
            }

            private BusMachine(ISystemBus bus) : this(bus, new CountingCpu(bus))
            {
            }

            private BusMachine(ISystemBus bus, CountingCpu cpu) : base(bus, cpu)
            {
                _cpu = cpu;
                CpuClockHz = 1_000_000;
                DebugBuses.Register("IEC", BusKind.Iec, _iec);
            }

            public volatile bool FailNow;

            public ManualResetEventSlim Ran { get; } = new ManualResetEventSlim();

            public int RunAfterEvent { get; private set; }

            public override long Run(int maxInstructions)
            {
                EnterRunning();
                int done = 0;
                bool failedHere = false;
                while (done < maxInstructions && !StopRequested)
                {
                    if (failedHere)
                    {
                        RunAfterEvent++;
                    }
                    if (FailNow && !_failed)
                    {
                        _failed = true;
                        failedHere = true;
                        _iec.NoteShortcut(IecShortcut.Save, 8, "X", 0, "WRITE ERROR");
                    }
                    _cpu.Retire();
                    done++;
                }
                EnterStopped();
                Ran.Set();
                return done;
            }

            public override void Reset()
            {
            }
        }

        private sealed class CountingCpu : CpuBase
        {
            public CountingCpu(ISystemBus bus) : base(bus)
            {
            }

            public void Retire()
            {
                TotalCycles++;
            }
        }
    }
}
