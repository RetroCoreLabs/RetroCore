//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Disassembler
{
    /// <summary>
    /// What the debugger shows of a stopped x86: the trace line (registers at the CPU's width,
    /// CS:EIP and the linear address) and the disassembly ABOVE the current instruction, built
    /// from the instructions that really ran.
    /// </summary>
    [TestFixture]
    public class Cpu8086DebuggerViewTests
    {
        /// <summary>A 486 running a flat 32-bit code segment at CS = 0018, EIP = 0x10000, paging off.</summary>
        private static (Cpu8086 cpu, TestBus bus) Make32(params byte[] code)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.CR0 = 0x0000_0001u;
            cpu.OnCr0Changed();
            s.Pmode = true;
            s.CS = 0x0018;
            s.CsBase = 0;
            s.CsLimit = 0xFFFF_FFFFu;
            s.CsAccess = 0x0C9B;
            s.EIP = 0x10000;
            for (int i = 0; i < code.Length; i++) bus.Memory[0x10000 + i] = code[i];
            return (cpu, bus);
        }

        [Test]
        public void TraceLine_On486_ShowsCsEip_And32BitRegisters()
        {
            (Cpu8086 cpu, _) = Make32(0xC1, 0xE0, 0x04, 0x90);
            cpu.Registers.State.EAX = 0x1234_5678u;
            cpu.EnableTraceRingBuffer(8);
            cpu.Tracer = cpu.CreateDisassemblyTracer();
            cpu.TracingEnabled = true;
            cpu.ExecuteOne();
            IReadOnlyList<ExecutionTrace> ring = cpu.GetTraceRingSnapshot();
            Assert.That(ring.Count, Is.EqualTo(1));
            string line = ring[0].Text;
            Assert.That(line, Does.Contain("00010000 0018:00010000"));
            Assert.That(line, Does.Contain("shl eax, 0x04"));
            Assert.That(line, Does.Contain("EAX=23456780"));
            Assert.That(line, Does.Contain("EFL="));
            Assert.That(line, Does.Contain("FS="));
        }

        [Test]
        public void History_WithDebuggerAttached_HoldsTheLinearAddressesThatRan()
        {
            (Cpu8086 cpu, _) = Make32(0x90, 0x90, 0xC9);
            cpu.Debugger = new NeverBreakHost();
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            uint[] h = new uint[8];
            int n = cpu.CopyRecentPcs(h);
            Assert.That(n, Is.EqualTo(2));
            Assert.That(h[0], Is.EqualTo(0x10000u));
            Assert.That(h[1], Is.EqualTo(0x10001u));
        }

        [Test]
        public void History_WithoutDebugger_StaysEmpty()
        {
            (Cpu8086 cpu, _) = Make32(0x90, 0x90);
            cpu.ExecuteOne();
            Assert.That(cpu.CopyRecentPcs(new uint[8]), Is.EqualTo(0));
        }

        [Test]
        public void Window_ShowsTheInstructionsThatRanAboveTheCurrentOne()
        {
            // shl eax,4 / enter 0x10,0 / leave / nop — run the first three, stop on the nop.
            (Cpu8086 cpu, _) = Make32(0xC1, 0xE0, 0x04, 0xC8, 0x10, 0x00, 0x00, 0xC9, 0x90, 0x90);
            cpu.Registers.State.ESP = 0x8000;
            cpu.Registers.State.SsAccess = 0x0C93;
            cpu.Registers.State.SsLimit = 0xFFFF_FFFFu;
            cpu.Debugger = new NeverBreakHost();
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            uint pc = cpu.BreakpointAddress;
            Assert.That(pc, Is.EqualTo(0x10008u));
            cpu.CheckBreakpointAndHaltIfHit();   // the run loop checks the current one too

            List<DisassemblyLine> lines = DisassemblyWindow.Build(cpu, pc, 3, 2, pc);
            Assert.That(lines.Count, Is.EqualTo(5));
            Assert.That(lines[0].Text, Is.EqualTo("shl eax, 0x04"));
            Assert.That(lines[0].Kind, Is.EqualTo(DisassemblyLineKind.Executed));
            Assert.That(lines[1].Text, Is.EqualTo("enter 0x0010, 0x00"));
            Assert.That(lines[2].Text, Is.EqualTo("leave"));
            Assert.That(lines[2].Kind, Is.EqualTo(DisassemblyLineKind.Executed));
            Assert.That(lines[3].Address, Is.EqualTo(pc));
            Assert.That(lines[3].Kind, Is.EqualTo(DisassemblyLineKind.Current));
            Assert.That(lines[4].Kind, Is.EqualTo(DisassemblyLineKind.Decoded));
        }

        [Test]
        public void Goto_RealMode_TurnsTheLinearAddressIntoIp()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            Assert.That(cpu.TryGotoAddress(0x10234, out string? err), Is.True, err);
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0234));
            Assert.That(cpu.BreakpointAddress, Is.EqualTo(0x10234u));
            Assert.That(cpu.TryGotoAddress(0x0FFFF, out err), Is.False, "below CS base");
            Assert.That(cpu.TryGotoAddress(0x20000, out err), Is.False, "past the 64 KB segment");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0234), "a refused goto moves nothing");
        }

        [Test]
        public void Goto_ProtectedMode_SubtractsTheCsBase()
        {
            (Cpu8086 cpu, _) = Make32(0x90);
            cpu.Registers.State.CsBase = 0x0040_0000u;
            Assert.That(cpu.TryGotoAddress(0x0040_1000u, out string? err), Is.True, err);
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x1000u));
        }

        [Test]
        public void CallStack_CallAndRet_AreReportedWithTheStackSlot()
        {
            // Real mode, CS = 0, SS = 0, SP = 0x8000. 0x100: call 0x0200 (E8 FD 00); 0x200: ret.
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0; cpu.Registers.IP = 0x100; cpu.Registers.SS = 0; cpu.Registers.SP = 0x8000;
            bus.Memory[0x100] = 0xE8; bus.Memory[0x101] = 0xFD; bus.Memory[0x102] = 0x00;
            bus.Memory[0x200] = 0xC3;
            RecordingTracker t = new RecordingTracker();
            cpu.CallStack = t;

            cpu.ExecuteOne();
            Assert.That(t.Log, Is.EqualTo(new List<string> { "call 100->200 ret 103 slot 7FFE" }));
            cpu.ExecuteOne();
            Assert.That(t.Log[1], Is.EqualTo("return to 103 sp 8000"));
        }

        [Test]
        public void CallStack_WithoutTracker_ReportsNothing_AndNonCallsAreNotReported()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0; cpu.Registers.IP = 0x100; cpu.Registers.SS = 0; cpu.Registers.SP = 0x8000;
            bus.Memory[0x100] = 0x50;   // push ax: moves the stack, is not a call
            RecordingTracker t = new RecordingTracker();
            cpu.CallStack = t;
            cpu.ExecuteOne();
            Assert.That(t.Log, Is.Empty);
        }

        [TestCase(new byte[] { 0xE8, 0x10, 0x00, 0x00, 0x00 }, 5, 0x10015, 0x7FFC)]
        [TestCase(new byte[] { 0x66, 0xE8, 0x10, 0x00 }, 4, 0x14, 0x7FFE)]
        [TestCase(new byte[] { 0x2E, 0xE8, 0x10, 0x00, 0x00, 0x00 }, 6, 0x10016, 0x7FFC)]
        public void CallStack_NearCall_IsReportedWithItsLength(byte[] code, int length, int target, int slot)
        {
            (Cpu8086 cpu, _) = Make32(code);
            cpu.Registers.State.ESP = 0x8000;
            cpu.Registers.State.SsAccess = 0x4C93;
            cpu.Registers.State.SsLimit = 0xFFFF_FFFFu;
            RecordingTracker t = new RecordingTracker();
            cpu.CallStack = t;

            cpu.ExecuteOne();

            Assert.That(t.Log, Is.EqualTo(new List<string> { $"call 10000->{target:X} ret {0x10000 + length:X} slot {slot:X}" }));
        }

        [Test]
        public void CallStack_AttachedAndTakenAway_WhileTheProgramRuns()
        {
            // call 0x0200; 0x200: jmp back to 0x100. The tracker comes after the first call and leaves after the second.
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0; cpu.Registers.IP = 0x100; cpu.Registers.SS = 0; cpu.Registers.SP = 0x8000;
            bus.Memory[0x100] = 0xE8; bus.Memory[0x101] = 0xFD; bus.Memory[0x102] = 0x00;
            bus.Memory[0x200] = 0xE9; bus.Memory[0x201] = 0xFD; bus.Memory[0x202] = 0xFE;
            RecordingTracker t = new RecordingTracker();

            cpu.ExecuteOne();
            cpu.ExecuteOne();
            cpu.CallStack = t;
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            cpu.CallStack = null;
            cpu.ExecuteOne();

            Assert.That(t.Log, Is.EqualTo(new List<string> { "call 100->200 ret 103 slot 7FFC" }));

            // Back again: each call is still reported once.
            cpu.ExecuteOne();
            cpu.CallStack = t;
            cpu.ExecuteOne();
            Assert.That(t.Log, Has.Count.EqualTo(2));
        }

        [Test]
        public void ADebuggerThatOnlyWantsTheRecentAddresses_GetsThem_AndABreakpointSetMeanwhileStops()
        {
            (Cpu8086 cpu, _) = Make32(0x90, 0x90, 0x90, 0x90);
            ChangingHost host = new ChangingHost();
            cpu.Debugger = host;
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            uint[] h = new uint[8];
            Assert.That(cpu.CopyRecentPcs(h), Is.EqualTo(2));
            Assert.That(h[0], Is.EqualTo(0x10000u));
            Assert.That(h[1], Is.EqualTo(0x10001u));

            host.At = 0x10002;
            cpu.DebuggerNeedsChanged();
            Assert.That(cpu.ExecuteOne(), Is.Zero);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x10002u));
        }

        /// <summary>A debugger host whose breakpoint may come later.</summary>
        private sealed class ChangingHost : IDebuggerHost
        {
            public uint? At { get; set; }
            public bool HasBreakpoints => At != null;
            public bool ShouldBreak(uint pc) => pc == At;
            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }
        }

        /// <summary>Writes each report as a line.</summary>
        private sealed class RecordingTracker : ICallStackTracker
        {
            public readonly List<string> Log = new List<string>();
            public int Depth => 0;
            public void OnCall(uint callerPc, uint targetPc, uint returnPc) => Log.Add("plain call");
            public void OnReturn(uint toPc) => Log.Add("plain return");
            public void OnCallOnStack(uint callerPc, uint targetPc, uint returnPc, uint returnSlot)
                => Log.Add($"call {callerPc:X}->{targetPc:X} ret {returnPc:X} slot {returnSlot:X}");
            public void OnReturnFromStack(uint toPc, uint stackPointer) => Log.Add($"return to {toPc:X} sp {stackPointer:X}");
            public void Clear() => Log.Clear();
            public IReadOnlyList<uint> GetFrames() => System.Array.Empty<uint>();
            public uint? GetStepOutTarget() => null;
        }

        /// <summary>A debugger host that never stops the CPU.</summary>
        private sealed class NeverBreakHost : IDebuggerHost
        {
            public bool ShouldBreak(uint pc) => false;
            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }
        }
    }
}
