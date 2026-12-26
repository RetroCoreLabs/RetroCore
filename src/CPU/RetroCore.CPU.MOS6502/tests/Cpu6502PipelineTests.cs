//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// Regression tests for the Phase-5 instruction pipeline — addressing-mode
    /// resolution (<c>CalculateAbsoluteAddress</c>), operand fetch, operand store,
    /// page-crossing cycle penalties, and stack push / pop. These are the routines
    /// every per-instruction handler relies on, so covering them independently
    /// catches pipeline regressions before the handler suites land.
    /// </summary>
    [TestFixture]
    public class Cpu6502PipelineTests : Cpu6502TestFixture
    {
        // ── Addressing-mode resolution ────────────────────────────────────────

        [Test]
        public void Immediate_SetsEffectiveAddressToPC_AndAdvances()
        {
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Instructionset.CalculateAbsoluteAddress(AddressingMode.Immediate);
            Assert.That(Cpu.Registers.AddressAbsolute, Is.EqualTo((ushort)0x8000));
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0x8001));
        }

        [Test]
        public void ZeroPage_ReadsByteOperand()
        {
            Bus.Load(0x8000, 0x42);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Instructionset.CalculateAbsoluteAddress(AddressingMode.ZeroPage);
            Assert.That(Cpu.Registers.AddressAbsolute, Is.EqualTo((ushort)0x0042));
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0x8001));
        }

        [Test]
        public void ZeroPageX_WrapsWithinPageZero()
        {
            Bus.Load(0x8000, 0xF0);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.X = 0x20;
            Cpu.Instructionset.CalculateAbsoluteAddress(AddressingMode.ZeroPageX);
            // $F0 + $20 = $110 — must wrap to $0010 in zero page.
            Assert.That(Cpu.Registers.AddressAbsolute, Is.EqualTo((ushort)0x0010));
        }

        [Test]
        public void Absolute_ReadsLittleEndianAddress()
        {
            Bus.Load(0x8000, 0x34, 0x12);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Instructionset.CalculateAbsoluteAddress(AddressingMode.Absolute);
            Assert.That(Cpu.Registers.AddressAbsolute, Is.EqualTo((ushort)0x1234));
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0x8002));
        }

        [Test]
        public void AbsoluteX_PageCrossPenalty_BumpsCycles()
        {
            Bus.Load(0x8000, 0xF0, 0x12);   // base $12F0
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.X = 0x20;   // EA becomes $1310 → page crossed
            Cpu.Registers.State.Cycles = 0;
            Cpu.Instructionset.CalculateAbsoluteAddress(AddressingMode.AbsoluteX);
            Assert.That(Cpu.Registers.AddressAbsolute, Is.EqualTo((ushort)0x1310));
            Assert.That(Cpu.Registers.State.Cycles, Is.EqualTo(1), "AbsoluteX must charge +1 cycle when EA crosses a page boundary.");
        }

        [Test]
        public void AbsoluteX_NoPageCross_LeavesCyclesUntouched()
        {
            Bus.Load(0x8000, 0x00, 0x12);   // base $1200
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.X = 0x20;   // EA becomes $1220 — same page
            Cpu.Registers.State.Cycles = 0;
            Cpu.Instructionset.CalculateAbsoluteAddress(AddressingMode.AbsoluteX);
            Assert.That(Cpu.Registers.AddressAbsolute, Is.EqualTo((ushort)0x1220));
            Assert.That(Cpu.Registers.State.Cycles, Is.EqualTo(0));
        }

        [Test]
        public void Indirect_NMOS_PageBoundaryBug_HighByteWraps()
        {
            // JMP ($10FF) — NMOS silicon reads the low byte from $10FF and the high
            // byte from $1000 (same-page wrap), not from $1100 as a sane CPU would.
            Bus.Load(0x10FF, 0x34);
            Bus.Load(0x1000, 0x12);
            Bus.Load(0x8000, 0xFF, 0x10);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Instructionset.CalculateAbsoluteAddress(AddressingMode.Indirect);
            Assert.That(Cpu.Registers.AddressAbsolute, Is.EqualTo((ushort)0x1234),
                "NMOS JMP (indirect) must reproduce the page-boundary hardware bug.");
        }

        [Test]
        public void IndirectY_PageCrossPenalty_BumpsCycles()
        {
            // Pointer at $40 → $12F0; +Y ($20) → $1310 (page cross).
            Bus.Load(0x0040, 0xF0, 0x12);
            Bus.Load(0x8000, 0x40);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.Y = 0x20;
            Cpu.Registers.State.Cycles = 0;
            Cpu.Instructionset.CalculateAbsoluteAddress(AddressingMode.IndirectY);
            Assert.That(Cpu.Registers.AddressAbsolute, Is.EqualTo((ushort)0x1310));
            Assert.That(Cpu.Registers.State.Cycles, Is.EqualTo(1));
        }

        [Test]
        public void Relative_SignExtendsNegativeOffsetIntoHighByte()
        {
            Bus.Load(0x8000, 0xF0);   // -16 signed
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Instructionset.CalculateAbsoluteAddress(AddressingMode.Relative);
            Assert.That(Cpu.Registers.AddressRelative, Is.EqualTo((ushort)0xFFF0));
        }

        [Test]
        public void Accumulator_FetchedValue_MirrorsA()
        {
            Cpu.Registers.State.A = 0x5A;
            Cpu.Instructionset.CalculateAbsoluteAddress(AddressingMode.Accumulator);
            Assert.That(Cpu.Registers.FetchedValue, Is.EqualTo((byte)0x5A));
        }

        // ── Stack helpers ─────────────────────────────────────────────────────

        [Test]
        public void Push_WritesTo0100_OR_SP_AndDecrements()
        {
            Cpu.Registers.State.SP = 0xFF;
            Cpu.Instructionset.Push(0xAB);
            Assert.That(Bus.Memory[0x01FF], Is.EqualTo((byte)0xAB));
            Assert.That(Cpu.Registers.State.SP, Is.EqualTo((byte)0xFE));
        }

        [Test]
        public void Push_WrapsFrom00ToFF()
        {
            Cpu.Registers.State.SP = 0x00;
            Cpu.Instructionset.Push(0x55);
            Assert.That(Bus.Memory[0x0100], Is.EqualTo((byte)0x55));
            Assert.That(Cpu.Registers.State.SP, Is.EqualTo((byte)0xFF),
                "SP must wrap from $00 to $FF on push, not underflow.");
        }

        [Test]
        public void Pop_IncrementsThenReads()
        {
            Bus.Memory[0x01FE] = 0xCD;
            Cpu.Registers.State.SP = 0xFD;
            byte popped = Cpu.Instructionset.Pop();
            Assert.That(popped, Is.EqualTo((byte)0xCD));
            Assert.That(Cpu.Registers.State.SP, Is.EqualTo((byte)0xFE));
        }

        [Test]
        public void Push16_Then_Pop16_RoundTrips()
        {
            Cpu.Registers.State.SP = 0xFF;
            Cpu.Instructionset.Push16(0xABCD);
            Assert.That(Cpu.Registers.State.SP, Is.EqualTo((byte)0xFD));
            ushort value = Cpu.Instructionset.Pop16();
            Assert.That(value, Is.EqualTo((ushort)0xABCD));
            Assert.That(Cpu.Registers.State.SP, Is.EqualTo((byte)0xFF));
        }
    }
}
