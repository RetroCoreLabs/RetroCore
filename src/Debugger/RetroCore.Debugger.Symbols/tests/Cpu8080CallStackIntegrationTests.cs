//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.CPU.Intel8080;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests
{
    /// <summary>
    /// End-to-end smoke test for the call-stack tracker against a real CPU.
    /// Builds a tiny Intel 8080 program that calls a subroutine, attaches a
    /// <see cref="CallStackTracker"/> + <see cref="MutableSymbolProvider"/>,
    /// runs the CPU, and verifies the tracker recorded the call + the
    /// symbol provider resolved the function name onto the frame.
    /// </summary>
    [TestFixture]
    public class Cpu8080CallStackIntegrationTests
    {
        [Test]
        public void Call_Then_Return_PushesAndPops_TrackerFrame()
        {
            // Program at 0x0000:
            //   0x0000: 31 FF FF        LXI SP, 0xFFFF   ; init stack
            //   0x0003: CD 10 00        CALL 0x0010      ; call SYSMAIN
            //   0x0006: 76              HLT
            //   ...
            //   0x0010: 3E 42           MVI A, 0x42
            //   0x0012: C9              RET
            RetroCore.SystemBus.SystemBus bus =
                new MachineBuilder().WithCpuType(CpuArchitecture.I8080)
                    .Memory().Ram(0x0000, 0xFFFF, "RAM")
                    .Build();

            // Load program bytes.
            byte[] prog = new byte[] { 0x31, 0xFF, 0xFF, 0xCD, 0x10, 0x00, 0x76 };
            for (int i = 0; i < prog.Length; i++) bus.WriteMemory((uint)i, prog[i]);
            bus.WriteMemory(0x0010, 0x3E);
            bus.WriteMemory(0x0011, 0x42);
            bus.WriteMemory(0x0012, 0xC9);

            Cpu8080 cpu = new Cpu8080(bus);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0010, "SYSMAIN");
            cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            cpu.CallStack = tracker;

            // Run until HLT — at most 50 instructions (we expect ~6).
            for (int i = 0; i < 50; i++)
            {
                cpu.ExecuteOne();
                if (cpu.StopMode != StopMode.NONE) break;
            }

            // The CALL/RET should have balanced.
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "CALL + RET should leave the tracker empty.");

            // ExecuteOne ran past RET — A should be 0x42 from MVI inside SYSMAIN.
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x42),
                "Subroutine should have executed and set A=0x42.");
        }

        [Test]
        public void NestedCalls_ResolveNames_ThroughSymbolProvider()
        {
            // Program at 0x0000:
            //   LXI SP, 0xFFFF
            //   CALL 0x0010     ; SYSMAIN
            //   HLT
            //   ...
            //   0x0010: CALL 0x0020   ; SUB1 calls SUB2
            //   0x0013: RET
            //   ...
            //   0x0020: NOP           ; SUB2
            //   0x0021: NOP           ; (with HLT inside SUB2 so we can observe mid-call depth)
            //   0x0022: 76            ; HLT
            RetroCore.SystemBus.SystemBus bus =
                new MachineBuilder().WithCpuType(CpuArchitecture.I8080)
                    .Memory().Ram(0x0000, 0xFFFF, "RAM")
                    .Build();

            byte[] head = new byte[] { 0x31, 0xFF, 0xFF, 0xCD, 0x10, 0x00, 0x76 };
            for (int i = 0; i < head.Length; i++) bus.WriteMemory((uint)i, head[i]);

            bus.WriteMemory(0x0010, 0xCD); // CALL 0x0020
            bus.WriteMemory(0x0011, 0x20);
            bus.WriteMemory(0x0012, 0x00);
            bus.WriteMemory(0x0013, 0xC9); // RET

            bus.WriteMemory(0x0020, 0x00); // NOP
            bus.WriteMemory(0x0021, 0x00); // NOP
            bus.WriteMemory(0x0022, 0x76); // HLT — inside SUB2 so depth is observable.

            Cpu8080 cpu = new Cpu8080(bus);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");   // call site of the outer CALL
            symbols.Add(0x0010, "SUB1");
            symbols.Add(0x0020, "SUB2");
            cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            cpu.CallStack = tracker;

            for (int i = 0; i < 50; i++)
            {
                cpu.ExecuteOne();
                if (cpu.StopMode != StopMode.NONE) break;
            }

            // Halted inside SUB2 → both frames still on the stack.
            Assert.That(tracker.Depth, Is.EqualTo(2),
                "Should have SUB1 and SUB2 both on the tracked stack at HLT.");

            IReadOnlyList<CallStackFrame> frames = tracker.GetFramesDetailed();
            // Frames are shallowest-first. FunctionName is the enclosing
            // function the call originated from (caller-PC resolved): for
            // the outer call its $0003 lives inside MAIN; for the inner
            // call $0010 is the start of SUB1.
            Assert.That(frames[0].TargetPc, Is.EqualTo((uint)0x0010));
            Assert.That(frames[0].FunctionName, Is.EqualTo("MAIN"));
            Assert.That(frames[1].TargetPc, Is.EqualTo((uint)0x0020));
            Assert.That(frames[1].FunctionName, Is.EqualTo("SUB1"));

            // STEP-OUT target = SUB1's return-PC = 0x0006.
            Assert.That(tracker.GetStepOutTarget(), Is.EqualTo((uint)0x0013));
        }

        [Test]
        public void NoTrackerAttached_NoOverheadFault()
        {
            // Sanity: a CPU running with no CallStack attached must still
            // execute calls correctly.
            RetroCore.SystemBus.SystemBus bus =
                new MachineBuilder().WithCpuType(CpuArchitecture.I8080)
                    .Memory().Ram(0x0000, 0xFFFF, "RAM")
                    .Build();

            byte[] prog = new byte[] { 0x31, 0xFF, 0xFF, 0xCD, 0x10, 0x00, 0x76 };
            for (int i = 0; i < prog.Length; i++) bus.WriteMemory((uint)i, prog[i]);
            bus.WriteMemory(0x0010, 0x3E);
            bus.WriteMemory(0x0011, 0x99);
            bus.WriteMemory(0x0012, 0xC9);

            Cpu8080 cpu = new Cpu8080(bus);
            Assert.That(cpu.CallStack, Is.Null);

            for (int i = 0; i < 50; i++)
            {
                cpu.ExecuteOne();
                if (cpu.StopMode != StopMode.NONE) break;
            }

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x99),
                "CALL + RET should still work with no tracker attached.");
        }
    }
}
