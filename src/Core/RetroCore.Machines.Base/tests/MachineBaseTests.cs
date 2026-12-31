//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    [TestFixture]
    public class MachineBaseTests
    {
        [Test]
        public void ARun_IsRefused_WhenTheCpuShallBeAccurate_AndTheMachineGaveItNoClock()
        {
            AccurateCpu cpu = new AccurateCpu();
            AccurateMachine machine = new AccurateMachine(cpu);

            Assert.That(() => machine.Run(1), Throws.InvalidOperationException);
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));

            cpu.GivenAClock = true;
            Assert.That(() => machine.Run(1), Throws.Nothing);
        }

        [Test]
        public void Construct_StoresBusAndCpu()
        {
            NullBus bus = new NullBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);

            Assert.That(machine.Bus, Is.SameAs(bus));
            Assert.That(machine.Cpu, Is.SameAs(cpu));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void Construct_NullBus_Throws()
        {
            CountingCpu cpu = new CountingCpu(new NullBus());
            Assert.Throws<ArgumentNullException>(() => new ToyMachine(null!, cpu));
        }

        [Test]
        public void Construct_NullCpu_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new ToyMachine(new NullBus(), null!));
        }

        [Test]
        public void Reset_TransitionsToStopped_AndCallsCpuReset()
        {
            NullBus bus = new NullBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);

            machine.Reset();

            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
            Assert.That(cpu.ResetCalls, Is.EqualTo(1), "Machine.Reset must delegate to the CPU's Reset.");
        }

        [Test]
        public void Run_RespectsMaxInstructions()
        {
            NullBus bus = new NullBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);
            machine.Reset();

            long executed = machine.Run(maxInstructions: 1000);

            Assert.That(executed, Is.EqualTo(1000));
            Assert.That(cpu.ExecuteCalls, Is.EqualTo(1000));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped),
                "Run must transition back to Stopped when the instruction budget is reached.");
        }

        [Test]
        public void Stop_FromAnotherThread_InterruptsRun()
        {
            NullBus bus = new NullBus();
            // The CPU stands in its first instruction until Stop was called: ten million empty steps can be over
            // before the other thread gets its turn.
            using System.Threading.ManualResetEventSlim stopped = new System.Threading.ManualResetEventSlim(false);
            CountingCpu cpu = new CountingCpu(bus, () => stopped.Wait(System.TimeSpan.FromSeconds(30)));
            ToyMachine machine = new ToyMachine(bus, cpu);
            machine.Reset();

            // Deterministic handshake: WaitForRunStarted unblocks the
            // moment the machine's TransitionTo signals Running, so the
            // stopper calls Stop while Run is provably iterating. No
            // polling, no budget inflation. Previous shapes (Thread.Sleep,
            // then SpinWait + 1 B-instruction budget) raced against the
            // no-op CountingCpu and were flaky on fast hardware.
            //
            // The 5-second timeout below is the upper bound. If it ever
            // fires, the new signal mechanism is broken (or this machine
            // is so slow that the assumption "Run gets to its loop within
            // 5s" no longer holds) and the test asserts THAT specific
            // failure -- not the downstream "executed == budget" symptom,
            // which would point at the wrong thing.
            bool waitFired = false;
            System.Threading.Thread stopper = new System.Threading.Thread(() =>
            {
                waitFired = machine.WaitForRunStarted(System.TimeSpan.FromSeconds(30));
                if (waitFired) machine.Stop();
                stopped.Set();
            });
            stopper.Start();

            long executed = machine.Run(maxInstructions: 10_000_000);
            stopper.Join();

            // Assert the SIGNAL first. If it never fired the downstream
            // assertions would still fail, but with messages that hide
            // the real cause (the signal mechanism, not Stop, is broken).
            Assert.That(waitFired, Is.True,
                "WaitForRunStarted timed out after 30 s -- the signal mechanism did not fire. "
                + "The deflake pattern depends on this; if it is broken every consumer "
                + "(test stoppers, debugger attach, input injection) falls back to polling.");
            Assert.That(executed, Is.LessThan(10_000_000),
                "Stop() from another thread must cause Run to return early.");
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void WaitForRunStarted_FreshlyReset_TimesOut()
        {
            // Sanity: a machine that never enters Run does not have the
            // signal set, so WaitForRunStarted returns false. Guards
            // against accidentally pre-arming the signal in Reset() or
            // a future ctor change.
            NullBus bus = new NullBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);
            machine.Reset();

            bool fired = machine.WaitForRunStarted(System.TimeSpan.FromMilliseconds(50));

            Assert.That(fired, Is.False, "Signal must not be set on a freshly-reset machine.");
        }

        [Test]
        public void WaitForRunStarted_ResetsAfterStop_RearmsForSecondRun()
        {
            // The signal must be reset whenever the machine leaves the
            // Running state, so the same machine can be waited on across
            // multiple run / stop cycles. Without the reset, the second
            // wait would return immediately on the stale signal from the
            // first run and call Stop before Run has had a chance to
            // iterate from a fresh start.
            //
            // Each iteration explicitly asserts the signal fired (= the
            // rearm worked); a 5 s timeout caps the wait so a stuck signal
            // produces a clear failure rather than a hang.
            NullBus bus = new NullBus();
            // As above: the CPU waits for the other thread.
            using System.Threading.ManualResetEventSlim stopped = new System.Threading.ManualResetEventSlim(false);
            CountingCpu cpu = new CountingCpu(bus, () => stopped.Wait(System.TimeSpan.FromSeconds(30)));
            ToyMachine machine = new ToyMachine(bus, cpu);
            machine.Reset();

            for (int i = 0; i < 3; i++)
            {
                bool waitFired = false;
                stopped.Reset();
                System.Threading.Thread stopper = new System.Threading.Thread(() =>
                {
                    waitFired = machine.WaitForRunStarted(System.TimeSpan.FromSeconds(30));
                    if (waitFired) machine.Stop();
                    stopped.Set();
                });
                stopper.Start();
                long executed = machine.Run(maxInstructions: 10_000_000);
                stopper.Join();

                Assert.That(waitFired, Is.True,
                    "Iteration " + i + ": WaitForRunStarted timed out -- the signal did not rearm "
                    + "after the previous Stop. TransitionTo's Reset path is broken.");
                Assert.That(executed, Is.LessThan(10_000_000),
                    "Iteration " + i + ": Stop must have interrupted Run on the rearmed signal.");
                Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped),
                    "Iteration " + i + ": Run must have transitioned back to Stopped (which resets the signal).");
            }
        }

        [Test]
        public void RunState_Lifecycle_ReachesRunningDuringExecute()
        {
            NullBus bus = new NullBus();
            // Observe the state transition by letting the CPU's ExecuteOne hook snapshot it.
            ToyMachine machine = null!;
            CountingCpu cpu = new CountingCpu(bus, onExecute: () =>
            {
                if (machine != null && machine.RunState != MachineRunState.Running)
                {
                    throw new InvalidOperationException("Expected RunState.Running during Run loop.");
                }
            });
            machine = new ToyMachine(bus, cpu);
            machine.Reset();

            machine.Run(maxInstructions: 64);

            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
            Assert.That(cpu.ExecuteCalls, Is.EqualTo(64));
        }

        [Test]
        public void GetDescription_ReturnsAttribute_WhenPresent()
        {
            NullBus bus = new NullBus();
            DescribedMachine machine = new DescribedMachine(bus, new CountingCpu(bus));
            MachineAttribute? desc = machine.GetDescription();

            Assert.That(desc, Is.Not.Null);
            Assert.That(desc!.FolderName, Is.EqualTo("ToyDescribed"));
            Assert.That(desc.WindowTitle, Is.EqualTo("Toy described machine"));
        }

        [Test]
        public void GetDescription_ReturnsNull_WhenAttributeMissing()
        {
            ToyMachine machine = new ToyMachine(new NullBus(), new CountingCpu(new NullBus()));
            Assert.That(machine.GetDescription(), Is.Null);
        }

        // ── Debugger attachment ─────────────────────────────────────────────

        [Test]
        public void AttachDebugger_WiresCpuDebuggerAndTracer_AndPhysicalWatchpointEvent()
        {
            FiringBus bus = new FiringBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);

            FullDebugger host = new FullDebugger();
            machine.AttachDebugger(host);

            Assert.That(machine.Debugger, Is.SameAs(host));
            Assert.That(cpu.Debugger, Is.SameAs(host));
            Assert.That(cpu.Tracer, Is.SameAs(host));

            // Firing the bus event must now reach the watchpoint manager side of the host.
            bus.FireMemoryAccessed(0x1234, 0xAB, isWrite: true, deviceName: "ram", accessType: MemoryAccessType.Write);
            Assert.That(host.PhysicalAccessCalls, Is.EqualTo(1));
        }

        [Test]
        public void AttachDebugger_HostWithoutWatchpointManager_DoesNotSubscribeToBus()
        {
            FiringBus bus = new FiringBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);

            MinimalDebugger host = new MinimalDebugger();
            machine.AttachDebugger(host);

            // Bus has no subscriber we can observe directly, but firing it must not crash.
            bus.FireMemoryAccessed(0x1234, 0xAB, isWrite: false, deviceName: "rom", accessType: MemoryAccessType.Read);
            Assert.That(cpu.Debugger, Is.SameAs(host));
            Assert.That(cpu.Tracer, Is.Null, "Host is not an ICpuTracer — Cpu.Tracer must stay null.");
        }

        // ── Replacing bus and CPU ───────────────────────────────────────────

        [Test]
        public void ReplaceBusAndCpu_MachineHandsOutTheNewOnes_AndTellsListeners()
        {
            FiringBus bus = new FiringBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);

            ISystemBus? toldOldBus = null;
            CpuBase? toldOldCpu = null;
            ISystemBus? busSeenByListener = null;
            int told = 0;
            machine.BusAndCpuReplaced += (oldBus, oldCpu) =>
            {
                told++;
                toldOldBus = oldBus;
                toldOldCpu = oldCpu;
                busSeenByListener = machine.Bus;
            };

            FiringBus newBus = new FiringBus();
            CountingCpu newCpu = new CountingCpu(newBus);
            machine.Swap(newBus, newCpu);

            Assert.That(machine.Bus, Is.SameAs(newBus));
            Assert.That(machine.Cpu, Is.SameAs(newCpu));
            Assert.That(told, Is.EqualTo(1));
            Assert.That(toldOldBus, Is.SameAs(bus));
            Assert.That(toldOldCpu, Is.SameAs(cpu));
            Assert.That(busSeenByListener, Is.SameAs(newBus), "The listener is told after the new ones are in place.");

            machine.Reset();
            Assert.That(newCpu.ResetCalls, Is.EqualTo(1), "The machine now drives the new CPU.");
            Assert.That(cpu.ResetCalls, Is.EqualTo(0));
        }

        [Test]
        public void ReplaceBusAndCpu_AttachedDebuggerMovesToTheNewCpuAndBus()
        {
            FiringBus bus = new FiringBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);
            FullDebugger host = new FullDebugger();
            machine.AttachDebugger(host);

            FiringBus newBus = new FiringBus();
            CountingCpu newCpu = new CountingCpu(newBus);
            machine.Swap(newBus, newCpu);

            Assert.That(machine.Debugger, Is.SameAs(host));
            Assert.That(newCpu.Debugger, Is.SameAs(host));
            Assert.That(newCpu.Tracer, Is.SameAs(host));
            Assert.That(cpu.Debugger, Is.Null, "The old CPU is let go of.");
            Assert.That(cpu.Tracer, Is.Null);

            bus.FireMemoryAccessed(0x1234, 0xAB, isWrite: true, deviceName: "ram", accessType: MemoryAccessType.Write);
            Assert.That(host.PhysicalAccessCalls, Is.EqualTo(0), "The old bus no longer reaches the debugger.");
            newBus.FireMemoryAccessed(0x1234, 0xAB, isWrite: true, deviceName: "ram", accessType: MemoryAccessType.Write);
            Assert.That(host.PhysicalAccessCalls, Is.EqualTo(1), "The new bus does.");
        }

        [Test]
        public void ReplaceBusAndCpu_TheMemoryBusInTheDebugListIsTheNewOne_SameNameSamePlace()
        {
            NullBus bus = new NullBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);
            object other = new object();
            machine.DebugBuses.Register("Other", BusKind.Memory, other);

            NullBus newBus = new NullBus();
            machine.Swap(newBus, new CountingCpu(newBus));

            Assert.That(machine.DebugBuses.Buses.Count, Is.EqualTo(2));
            Assert.That(machine.DebugBuses.Buses[0].Bus, Is.SameAs(newBus));
            Assert.That(machine.DebugBuses.Buses[0].Name, Is.EqualTo("Memory"));
            Assert.That(machine.DebugBuses.Buses[1].Bus, Is.SameAs(other));
        }

        [Test]
        public void ReplaceBusAndCpu_TheNewCpuGetsTheTraceNumberingAndTheTraceClockOfTheFirst()
        {
            NullBus bus = new NullBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);
            Assert.That(cpu.TraceClock, Is.Not.Null, "The machine gives its first CPU a trace clock.");

            NullBus newBus = new NullBus();
            CountingCpu newCpu = new CountingCpu(newBus);
            machine.Swap(newBus, newCpu);

            Assert.That(newCpu.TraceOrder, Is.SameAs(machine.DebugBuses.Order));
            Assert.That(newCpu.TraceClock, Is.Not.Null, "A CPU put in later is set up as the first one was.");
        }

        [Test]
        public void ReplaceBusAndCpu_WhileRunning_Throws_AndChangesNothing()
        {
            NullBus bus = new NullBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);
            machine.MarkRunning();

            NullBus newBus = new NullBus();
            Assert.Throws<InvalidOperationException>(() => machine.Swap(newBus, new CountingCpu(newBus)));
            Assert.That(machine.Bus, Is.SameAs(bus));
            Assert.That(machine.Cpu, Is.SameAs(cpu));
        }

        [Test]
        public void ReplaceBusAndCpu_Null_Throws()
        {
            NullBus bus = new NullBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);

            Assert.Throws<ArgumentNullException>(() => machine.Swap(null!, cpu));
            Assert.Throws<ArgumentNullException>(() => machine.Swap(bus, null!));
        }

        [Test]
        public void AttachDebugger_NullHost_Throws()
        {
            FiringBus bus = new FiringBus();
            ToyMachine machine = new ToyMachine(bus, new CountingCpu(bus));
            Assert.Throws<ArgumentNullException>(() => machine.AttachDebugger(null!));
        }

        [Test]
        public void AttachDebugger_Twice_Throws()
        {
            FiringBus bus = new FiringBus();
            ToyMachine machine = new ToyMachine(bus, new CountingCpu(bus));
            machine.AttachDebugger(new FullDebugger());
            Assert.Throws<InvalidOperationException>(() => machine.AttachDebugger(new FullDebugger()));
        }

        [Test]
        public void DetachDebugger_UnsubscribesWatchpointHandler_AndClearsCpuHooks()
        {
            FiringBus bus = new FiringBus();
            CountingCpu cpu = new CountingCpu(bus);
            ToyMachine machine = new ToyMachine(bus, cpu);

            FullDebugger host = new FullDebugger();
            machine.AttachDebugger(host);
            bus.FireMemoryAccessed(0x1, 0, false, "", MemoryAccessType.Read);
            Assert.That(host.PhysicalAccessCalls, Is.EqualTo(1));

            machine.DetachDebugger();

            Assert.That(machine.Debugger, Is.Null);
            Assert.That(cpu.Debugger, Is.Null);
            Assert.That(cpu.Tracer, Is.Null);
            bus.FireMemoryAccessed(0x2, 0, false, "", MemoryAccessType.Read);
            Assert.That(host.PhysicalAccessCalls, Is.EqualTo(1),
                "Detach must unsubscribe the bus event — no further calls after firing.");
        }

        [Test]
        public void DetachDebugger_WhenNoneAttached_IsNoOp()
        {
            FiringBus bus = new FiringBus();
            ToyMachine machine = new ToyMachine(bus, new CountingCpu(bus));
            Assert.DoesNotThrow(() => machine.DetachDebugger());
            Assert.That(machine.Debugger, Is.Null);
        }

        // ── Test doubles ─────────────────────────────────────────────────────

        /// <summary>
        /// Minimal <see cref="MachineBase"/> subclass with a no-op Run / Reset and
        /// a NullBus + CountingCpu, exposed so sibling test fixtures (e.g.
        /// <see cref="MachineBaseFirmwareLoaderTests"/>) can derive marker
        /// types from it without re-importing the bus / CPU stubs. The
        /// firmware-loader helpers only reflect over the supplied
        /// <c>TMachine</c> type, so the markers never run anything.
        /// </summary>
        internal class LoaderMarkerMachine : MachineBase
        {
            public LoaderMarkerMachine() : base(new NullBus(), new CountingCpu(new NullBus())) { }
            public override void Reset() { }
            public override long Run(int maxInstructions) => 0;
        }

        // A CPU that can count its clocks at every access, when the machine gives it a clock.
        private sealed class AccurateCpu : CpuBase
        {
            public AccurateCpu() : base(new NullBus(), CpuTimings.Accurate, new CpuOptions { Timing = CpuTiming.Accurate }) { }

            public bool GivenAClock { get; set; }

            protected override bool HasAccessClock => GivenAClock;
        }

        private sealed class AccurateMachine : MachineBase
        {
            public AccurateMachine(AccurateCpu cpu) : base(new NullBus(), cpu) { }

            public override void Reset() { }

            public override long Run(int maxInstructions)
            {
                EnterRunning();
                EnterStopped();
                return 0;
            }
        }

        /// <summary>
        /// Representative concrete machine: keeps a field-typed CountingCpu so its
        /// Run loop can call the concrete type's (non-virtual) ExecuteOne — matching
        /// the real pattern future 8080 / Z80 / etc. machines will use.
        /// </summary>
        internal class ToyMachine : MachineBase
        {
            private CountingCpu _cpu;

            public ToyMachine(ISystemBus bus, CountingCpu cpu) : base(bus, cpu)
            {
                _cpu = cpu;
            }

            /// <summary>What a machine does when it makes everything fresh: new bus, new CPU.</summary>
            public void Swap(ISystemBus bus, CountingCpu cpu)
            {
                ReplaceBusAndCpu(bus, cpu);
                _cpu = cpu;
            }

            /// <summary>Lets a test put the machine into the running state without a run loop.</summary>
            public void MarkRunning()
            {
                EnterRunning();
            }

            public override void Reset()
            {
                _cpu.Reset();
                RunState = MachineRunState.Stopped;
            }

            public override long Run(int maxInstructions)
            {
                EnterRunning();
                long executed = 0;
                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch && !StopRequested; i++)
                    {
                        _cpu.ExecuteOne();
                        executed++;
                    }
                }
                EnterStopped();
                return executed;
            }
        }

        [Machine(
            FolderName = "ToyDescribed",
            WindowTitle = "Toy described machine",
            ScreenWidth = 320,
            ScreenHeight = 200,
            XFactor = 2,
            YFactor = 2,
            Description = "For attribute-discovery test.")]
        private sealed class DescribedMachine : ToyMachine
        {
            public DescribedMachine(ISystemBus bus, CountingCpu cpu) : base(bus, cpu) { }
        }

        /// <summary>
        /// CpuBase subclass with a non-virtual ExecuteOne the concrete machine calls
        /// through. Counts invocations + optionally raises an observer callback on
        /// each call so tests can assert lifecycle transitions during the run loop.
        /// </summary>
        internal sealed class CountingCpu : CpuBase
        {
            private readonly Action? _onExecute;
            public int ResetCalls;
            public int ExecuteCalls;

            public CountingCpu(ISystemBus bus, Action? onExecute = null) : base(bus)
            {
                _onExecute = onExecute;
            }

            public override void Reset()
            {
                base.Reset();
                ResetCalls++;
            }

            public int ExecuteOne()
            {
                ExecuteCalls++;
                _onExecute?.Invoke();
                return 1;
            }
        }

        /// <summary>
        /// Full <see cref="IDebuggerHost"/> + <see cref="ICpuTracer"/> +
        /// <see cref="IWatchpointManager"/> test double — records the calls
        /// <see cref="MachineBase.AttachDebugger"/> is expected to route to it.
        /// </summary>
        private sealed class FullDebugger : IDebuggerHost, ICpuTracer, IWatchpointManager
        {
            public int PhysicalAccessCalls;

            // IDebuggerHost
            public bool ShouldBreak(uint pc) => false;
            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }

            // ICpuTracer
            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output) { }

            // IWatchpointManager
            public int AddPhysical(uint physicalAddress, MemoryAccessType accessType) => 1;
            public int AddPhysical(uint physicalAddress, int space, MemoryAccessType accessType) => 1;
            public int AddPhysicalRange(uint startAddress, uint endAddress, MemoryAccessType accessType) => 2;
            public int AddPhysicalRange(uint startAddress, uint endAddress, int space, MemoryAccessType accessType) => 2;
            public void OnPhysicalMemoryAccessed(uint physicalAddress, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
            {
                PhysicalAccessCalls++;
            }
            public int AddVirtual(uint virtualAddress, MemoryAccessType accessType) => 3;
            public int AddVirtual(uint virtualAddress, int space, MemoryAccessType accessType) => 3;
            public int AddVirtualRange(uint startAddress, uint endAddress, MemoryAccessType accessType) => 4;
            public int AddVirtualRange(uint startAddress, uint endAddress, int space, MemoryAccessType accessType) => 4;
            public void OnVirtualMemoryAccessed(uint virtualAddress, int space, byte value, bool isWrite, MemoryAccessType accessType) { }
            public bool Remove(int watchpointId) => false;
            public void Clear() { }
        }

        /// <summary>Minimal <see cref="IDebuggerHost"/> — no tracer, no watchpoint manager.</summary>
        private sealed class MinimalDebugger : IDebuggerHost
        {
            public bool ShouldBreak(uint pc) => false;
            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }
        }

        /// <summary>
        /// Test bus that exposes <see cref="FireMemoryAccessed"/> so the debugger
        /// attachment tests can trigger the event and check that the watchpoint
        /// manager received the call.
        /// </summary>
        private sealed class FiringBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public void FireMemoryAccessed(uint address, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
            {
                MemoryAccessed?.Invoke(address, 0, value, isWrite, deviceName, accessType);
            }

            public byte ReadMemory(uint address) => 0;
            public void WriteMemory(uint address, byte value) { }
            public ushort ReadMemory16(uint address) => 0;
            public void WriteMemory16(uint address, ushort value) { }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) { }
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { }
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => 0;
            public ushort ReadMemory16(uint address, ReadFlags flags) => 0;
            public uint ReadMemory32(uint address, ReadFlags flags) => 0;
            public byte ReadIO(ushort port) => 0;
            public void WriteIO(ushort port, byte value) { }
            public ushort ReadIO16(ushort port) => 0;
            public void WriteIO16(ushort port, ushort value) { }
            public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
            public bool WriteIOWord(uint port, ushort value) => false;
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            public string GetDeviceName(uint address) => "";
            public string GetIODeviceName(ushort port) => "";
            public bool IsROM(uint address) => false;
            public bool IsMemoryMapped => true;
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
#pragma warning disable CS0067
            public event IOPortLogHandler? IOPortAccessed;
            public event IOAccessedHandler? IOAccessed;
            public event CartridgeChangedHandler? CartridgeInserted;
            public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067
            public event MemoryAccessedHandler? MemoryAccessed;
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public ICartridge? CurrentCartridge => null;
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public void Reset() { }
            public void SetAddressBusMask(int addressBits) { }
            public IMemoryStreamer? MemoryStreamer { get; set; }
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void SetEndian(Endian bigEndian) { }
            public Endian GetEndian() => Endian.LittleEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }

        /// <summary>Minimal ISystemBus stub — just enough to satisfy MachineBase's ctor.</summary>
        internal sealed class NullBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public RetroCore.Abstractions.Machines.BoardWiring? Wiring { get; set; }
            public byte ReadMemory(uint address) => 0;
            public void WriteMemory(uint address, byte value) { }
            public ushort ReadMemory16(uint address) => 0;
            public void WriteMemory16(uint address, ushort value) { }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) { }
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { }
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => 0;
            public ushort ReadMemory16(uint address, ReadFlags flags) => 0;
            public uint ReadMemory32(uint address, ReadFlags flags) => 0;
            public byte ReadIO(ushort port) => 0;
            public void WriteIO(ushort port, byte value) { }
            public ushort ReadIO16(ushort port) => 0;
            public void WriteIO16(ushort port, ushort value) { }
            public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
            public bool WriteIOWord(uint port, ushort value) => false;
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            public string GetDeviceName(uint address) => "";
            public string GetIODeviceName(ushort port) => "";
            public bool IsROM(uint address) => false;
            public bool IsMemoryMapped => true;
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
#pragma warning disable CS0067
            public event IOPortLogHandler? IOPortAccessed;
            public event MemoryAccessedHandler? MemoryAccessed;
            public event IOAccessedHandler? IOAccessed;
            public event CartridgeChangedHandler? CartridgeInserted;
            public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public ICartridge? CurrentCartridge => null;
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public void Reset() { }
            public void SetAddressBusMask(int addressBits) { }
            public IMemoryStreamer? MemoryStreamer { get; set; }
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void SetEndian(Endian bigEndian) { }
            public Endian GetEndian() => Endian.LittleEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }
    }
}
