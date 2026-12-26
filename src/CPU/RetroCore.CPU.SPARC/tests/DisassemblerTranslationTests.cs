//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests
{
    /// <summary>
    /// The disassembler on a CPU with an MMU: it must read the instruction the CPU would
    /// fetch, through the translator, and change nothing while doing it.
    /// </summary>
    /// <remarks>
    /// Found on the Sun-4c, 2026-10-28: the disassembler read the flat bus at the virtual
    /// address, which is empty on that machine, so every traced PROM instruction showed as
    /// <c>.word 0xFFFFFFFF</c> while the CPU was really running a loop.
    /// </remarks>
    [TestFixture]
    public class DisassemblerTranslationTests
    {
        private const uint CodeVa = 0x1000;
        private const uint Offset = 0x0001_0000;   // the translator maps VA to VA + Offset
        private const uint Nop = 0x0100_0000;
        private const uint SethiG1 = 0x0304_8D15;  // sethi %hi(0x12345400), %g1

        private SystemBus.SystemBus _physical = null!;
        private TestBus _flat = null!;
        private SPARCCpu _cpu = null!;
        private OffsetTranslator _translator = null!;

        /// <summary>
        /// Adds a fixed offset and records how it was called.
        /// </summary>
        private sealed class OffsetTranslator : IAddressTranslator
        {
            public int CpuCalls;
            public int ColdCalls;
            public int LastSideChannel = -1;
            public AccessKind LastKind;

#pragma warning disable CS0067 // this stub never raises virtual watchpoints
            public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

            public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
            {
                CpuCalls++;
                physicalAddr = virtualAddr + Offset;
                space = 0;
                fault = TranslationFault.None;
                return true;
            }

            public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
                out uint physicalAddr, out int space, out TranslationFault fault)
            {
                ColdCalls++;
                LastSideChannel = sideChannel;
                LastKind = kind;
                physicalAddr = virtualAddr + Offset;
                space = 0;
                fault = TranslationFault.None;
                return true;
            }

            public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel,
                out uint physicalAddr, out int space, out TranslationFault fault)
                => TranslateAtContext(virtualAddr, kind, sideChannel, -1, out physicalAddr, out space, out fault);

            public void Flush(FlushScope scope, int context, uint virtualAddr) { }

            public void Reset() { }
        }

        [SetUp]
        public void SetUp()
        {
            _physical = new SystemBus.MachineBuilder()
                .Memory().Space(0, "OBMEM").Ram(0x0000, 0x1FFFF, "phys RAM")
                .Build();
            _flat = new TestBus(0x20000);
            _cpu = new SPARCCpu(_flat, CpuLevel.CY7C601);
            _translator = new OffsetTranslator();
            _cpu.State.Translator = _translator;
            _cpu.State.PhysicalBus = _physical;
            _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
            _cpu.State.PC = CodeVa;
            _cpu.State.NPC = CodeVa + 4;

            // The real instruction is at the translated address; something else sits on the
            // flat bus at the virtual address, so reading the wrong one shows.
            _physical.WritePhysical32(CodeVa + Offset, 0, Nop);
            _flat.WriteInstruction(CodeVa, SethiG1);
        }

        [Test]
        public void Disassemble_ReadsTheTranslatedInstruction()
        {
            string text = _cpu.DebuggerDisassembler!.DisassembleSingleInstruction(CodeVa);
            Assert.That(text, Does.Contain("nop"));
        }

        [Test]
        public void Disassemble_UsesTheSupervisorInstructionAsi_OnTheColdPath()
        {
            _cpu.DebuggerDisassembler!.DisassembleSingleInstruction(CodeVa);

            Assert.That(_translator.LastSideChannel, Is.EqualTo(0x09), "supervisor instruction ASI");
            Assert.That(_translator.LastKind, Is.EqualTo(AccessKind.InstructionFetch));
            Assert.That(_translator.CpuCalls, Is.EqualTo(0), "the CPU translation path (with its side effects) must not be used");
        }

        [Test]
        public void Disassemble_InUserMode_UsesTheUserInstructionAsi()
        {
            _cpu.State.PSR &= ~CpuState.PSR_S;
            _cpu.DebuggerDisassembler!.DisassembleSingleInstruction(CodeVa);
            Assert.That(_translator.LastSideChannel, Is.EqualTo(0x08));
        }

        [Test]
        public void Disassemble_LeavesActiveAsiAlone()
        {
            _cpu.State.ActiveASI = 0x0B;
            _cpu.DebuggerDisassembler!.DisassembleSingleInstruction(CodeVa);
            Assert.That(_cpu.State.ActiveASI, Is.EqualTo(0x0B));
        }

        [Test]
        public void Trace_ShowsTheInstructionTheCpuRan()
        {
            List<string> lines = new List<string>();
            _cpu.OnTraceLine += line => lines.Add(line);
            _cpu.Tracer = _cpu.CreateDisassemblyTracer();
            _cpu.TracingEnabled = true;

            _cpu.ExecuteOne();

            Assert.That(lines.Count, Is.EqualTo(1));
            Assert.That(lines[0], Does.Contain("nop"));
            Assert.That(_cpu.Registers.G1, Is.EqualTo(0u), "the CPU ran the nop, not the flat-bus sethi");
        }
    }
}
