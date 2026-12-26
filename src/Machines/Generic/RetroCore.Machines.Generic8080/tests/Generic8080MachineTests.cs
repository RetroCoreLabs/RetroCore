//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using RetroCore.CPU.Base;
using RetroCore.CPU.Intel8080;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Generic8080.Tests
{
    /// <summary>
    /// Complete-stack validation for the RetroCoreLabs Emulation NuGet ecosystem.
    /// These tests exercise CPU + bus + registers + machine + (optionally) debugger
    /// attachment end-to-end — the first proof that the pieces compose correctly.
    /// </summary>
    [TestFixture]
    public class Generic8080MachineTests
    {
        [Test]
        public void Construct_Default_BusAndCpuWired()
        {
            Generic8080Machine machine = new Generic8080Machine();

            // The machine's bus is the CANONICAL SystemBus, not the FlatRamBus holder. This
            // assertion used to be Is.SameAs(machine.Ram), which pinned the old design where
            // this machine ran on a hand-rolled ISystemBus — the thing the standard forbids
            // and that was removed on 2026-09-04.
            Assert.That(machine.Bus, Is.Not.SameAs(machine.Ram),
                "the machine must run on the canonical SystemBus, not the FlatRamBus holder");
            Assert.That(machine.Bus, Is.InstanceOf<RetroCore.SystemBus.SystemBus>());

            // What actually has to hold: the holder's array IS the bus's fast memory, so a
            // poke through Ram.Memory is visible to a CPU read of the same address. That is
            // the property every test in this file depends on.
            machine.Ram.Memory[0x1234] = 0x5A;
            Assert.That(machine.Bus.ReadMemory(0x1234), Is.EqualTo((byte)0x5A),
                "Ram.Memory and the bus must be the same 64 KB, not two copies");

            Assert.That(machine.Cpu, Is.SameAs(machine.Intel8080));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void Construct_PrebuiltBus_IsUsedByCpu()
        {
            FlatRamBus bus = new FlatRamBus();
            bus.Memory[0x0000] = 0xC3;        // JMP 0x8000
            bus.Memory[0x0001] = 0x00;
            bus.Memory[0x0002] = 0x80;
            Generic8080Machine machine = new Generic8080Machine(bus);

            machine.Run(maxInstructions: 1);

            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x8000),
                "CPU must read its opcode from the pre-populated bus.");
        }

        [Test]
        public void Reset_ClearsRam_And_Cpu()
        {
            Generic8080Machine machine = new Generic8080Machine();
            machine.Ram.Memory[0x1234] = 0x42;
            machine.Intel8080.Registers.A = 0xFF;
            machine.Intel8080.Registers.PC = 0x8000;

            machine.Reset();

            Assert.That(machine.Ram.Memory[0x1234], Is.EqualTo((byte)0), "Reset zeroes the RAM bus.");
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0));
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void Run_ExecutesSmallProgram_FinalStateVerified()
        {
            // Program at 0x0000:
            //   MVI A, 05h       3E 05
            //   MVI B, 03h       06 03
            //   ADD B            80
            //   HLT              76
            Generic8080Machine machine = new Generic8080Machine();
            machine.Ram.Memory[0x0000] = 0x3E; machine.Ram.Memory[0x0001] = 0x05;
            machine.Ram.Memory[0x0002] = 0x06; machine.Ram.Memory[0x0003] = 0x03;
            machine.Ram.Memory[0x0004] = 0x80;
            machine.Ram.Memory[0x0005] = 0x76;

            long executed = machine.Run(maxInstructions: 100);

            Assert.That(executed, Is.EqualTo(4), "MVI A, MVI B, ADD B, HLT — 4 instructions before the CPU halts.");
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x08), "5 + 3 = 8.");
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Halted),
                "HLT must transition the machine to Halted, not Stopped.");
        }

        [Test]
        public void Run_LoopWithConditionalBranch_TerminatesOnFlag()
        {
            // Count down from 5 to 0 using DCR + JNZ:
            //  0x0000: MVI B, 05h       06 05
            //  0x0002: DCR B            05
            //  0x0003: JNZ 0x0002       C2 02 00
            //  0x0006: HLT              76
            Generic8080Machine machine = new Generic8080Machine();
            machine.Ram.Memory[0x0000] = 0x06; machine.Ram.Memory[0x0001] = 0x05;
            machine.Ram.Memory[0x0002] = 0x05;
            machine.Ram.Memory[0x0003] = 0xC2; machine.Ram.Memory[0x0004] = 0x02; machine.Ram.Memory[0x0005] = 0x00;
            machine.Ram.Memory[0x0006] = 0x76;

            machine.Run(maxInstructions: 500);

            Assert.That(machine.Intel8080.Registers.B, Is.EqualTo((byte)0));
            Assert.That(machine.Intel8080.Registers.ZF, Is.True);
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Halted));
        }

        [Test]
        public void Run_HonorsMaxInstructions()
        {
            // Infinite loop of NOP + JMP 0
            Generic8080Machine machine = new Generic8080Machine();
            machine.Ram.Memory[0x0000] = 0x00;   // NOP
            machine.Ram.Memory[0x0001] = 0xC3;   // JMP 0x0000
            machine.Ram.Memory[0x0002] = 0x00;
            machine.Ram.Memory[0x0003] = 0x00;

            long executed = machine.Run(maxInstructions: 1000);

            Assert.That(executed, Is.EqualTo(1000));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped),
                "Reaching the instruction budget ends with Stopped (not Halted).");
        }

        [Test]
        public void Stop_FromAnotherThread_InterruptsRun()
        {
            Generic8080Machine machine = new Generic8080Machine();
            // Tight NOP loop — PC wraps at 64K since all RAM is zero.
            Thread stopper = new Thread(() =>
            {
                Thread.Sleep(10);
                machine.Stop();
            });
            stopper.Start();

            long executed = machine.Run(maxInstructions: int.MaxValue);
            stopper.Join();

            Assert.That(executed, Is.LessThan(int.MaxValue),
                "Cooperative Stop() must interrupt Run() in a timely manner.");
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void IOPort_OutInstruction_InvokesCallback()
        {
            Generic8080Machine machine = new Generic8080Machine();
            // MVI A, 0x42  ;  OUT 7  ;  HLT
            machine.Ram.Memory[0x0000] = 0x3E; machine.Ram.Memory[0x0001] = 0x42;
            machine.Ram.Memory[0x0002] = 0xD3; machine.Ram.Memory[0x0003] = 0x07;
            machine.Ram.Memory[0x0004] = 0x76;

            byte observedPort = 0xFF;
            byte observedValue = 0;
            machine.Ram.OnIOWrite = (port, value) =>
            {
                observedPort = port;
                observedValue = value;
            };

            machine.Run(maxInstructions: 10);

            Assert.That(observedPort, Is.EqualTo((byte)7));
            Assert.That(observedValue, Is.EqualTo((byte)0x42));
        }

        [Test]
        public void IOPort_InInstruction_UsesCallback()
        {
            Generic8080Machine machine = new Generic8080Machine();
            // IN 4  ;  HLT
            machine.Ram.Memory[0x0000] = 0xDB; machine.Ram.Memory[0x0001] = 0x04;
            machine.Ram.Memory[0x0002] = 0x76;

            machine.Ram.OnIORead = port => (byte)(port == 4 ? 0xAB : 0x00);

            machine.Run(maxInstructions: 10);

            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void AttachDebugger_ReceivesInstructionExecutedCallbacks()
        {
            Generic8080Machine machine = new Generic8080Machine();
            machine.Ram.Memory[0x0000] = 0x00; // NOP
            machine.Ram.Memory[0x0001] = 0x00; // NOP
            machine.Ram.Memory[0x0002] = 0x76; // HLT

            RecordingDebugger host = new RecordingDebugger();
            machine.AttachDebugger(host);

            // Toy CPUs call Debugger.ShouldBreak explicitly; Cpu8080 doesn't yet, so we
            // just validate attachment: Tracer should be set (host implements ICpuTracer),
            // Bus.MemoryAccessed should be wired (host is IWatchpointManager), and
            // DetachDebugger unsubscribes cleanly.
            Assert.That(machine.Debugger, Is.SameAs(host));
            Assert.That(machine.Cpu.Debugger, Is.SameAs(host));
            Assert.That(machine.Cpu.Tracer, Is.SameAs(host));

            machine.Run(maxInstructions: 10);

            // Host received physical memory accesses (opcode fetches) via the watchpoint hook.
            Assert.That(host.PhysicalAccesses, Is.GreaterThan(0),
                "AttachDebugger must wire Bus.MemoryAccessed into the host's watchpoint manager.");

            machine.DetachDebugger();
            Assert.That(machine.Debugger, Is.Null);
            Assert.That(machine.Cpu.Debugger, Is.Null);
            Assert.That(machine.Cpu.Tracer, Is.Null);
        }

        // ── Test doubles ────────────────────────────────────────────────────

        private sealed class RecordingDebugger : IDebuggerHost, ICpuTracer, IWatchpointManager
        {
            public int PhysicalAccesses;

            public bool ShouldBreak(uint pc) => false;
            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }

            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output) { }

            public int AddPhysical(uint physicalAddress, RetroCore.Abstractions.Memory.MemoryAccessType accessType) => 1;
            public int AddPhysical(uint physicalAddress, int space, RetroCore.Abstractions.Memory.MemoryAccessType accessType) => 1;
            public int AddPhysicalRange(uint startAddress, uint endAddress, RetroCore.Abstractions.Memory.MemoryAccessType accessType) => 2;
            public int AddPhysicalRange(uint startAddress, uint endAddress, int space, RetroCore.Abstractions.Memory.MemoryAccessType accessType) => 2;
            public void OnPhysicalMemoryAccessed(uint physicalAddress, int space, byte value, bool isWrite, string deviceName, RetroCore.Abstractions.Memory.MemoryAccessType accessType)
            {
                PhysicalAccesses++;
            }
            public int AddVirtual(uint virtualAddress, RetroCore.Abstractions.Memory.MemoryAccessType accessType) => 3;
            public int AddVirtual(uint virtualAddress, int space, RetroCore.Abstractions.Memory.MemoryAccessType accessType) => 3;
            public int AddVirtualRange(uint startAddress, uint endAddress, RetroCore.Abstractions.Memory.MemoryAccessType accessType) => 4;
            public int AddVirtualRange(uint startAddress, uint endAddress, int space, RetroCore.Abstractions.Memory.MemoryAccessType accessType) => 4;
            public void OnVirtualMemoryAccessed(uint virtualAddress, int space, byte value, bool isWrite, RetroCore.Abstractions.Memory.MemoryAccessType accessType) { }
            public bool Remove(int watchpointId) => false;
            public void Clear() { }
        }
    }
}
