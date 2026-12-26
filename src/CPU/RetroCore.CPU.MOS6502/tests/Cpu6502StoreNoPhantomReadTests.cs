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
    /// A pure store (STA/STX/STY) in a NON-INDEXED addressing mode must NOT read its target on real
    /// 6502 silicon — only loads and read-modify-write ops do. A phantom read is invisible on RAM but
    /// has side effects on read-sensitive memory-mapped I/O: reading the C128 VDC data register
    /// (<c>$D601</c>) auto-increments the VDC update address, so a phantom read on <c>STA $D601</c> made
    /// the KERNAL font copy land each glyph byte one address high, corrupting the 80-column charset
    /// (<c>00 XX 00 XX</c>). These tests lock the fix in using the test bus's read/write trace.
    /// </summary>
    [TestFixture]
    public class Cpu6502StoreNoPhantomReadTests : Cpu6502TestFixture
    {
        [Test]
        public void StaAbsolute_DoesNotReadTarget()
        {
            Bus.Load(0x8000, 0x8D, 0x34, 0x12);   // STA $1234
            Cpu.Registers.State.A = 0x5A;
            Cpu.Registers.State.PC = 0x8000;
            Bus.Recording = true;

            Cpu.ExecuteOne();

            Assert.That(CountReadsAt(0x1234), Is.EqualTo(0),
                "STA absolute must NOT read its target — a phantom read corrupts read-sensitive I/O (VDC $D601 auto-increment).");
            Assert.That(CountWritesAt(0x1234), Is.EqualTo(1), "STA absolute writes its target exactly once");
            Assert.That(Bus.Memory[0x1234], Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void StxStyZeroPage_DoNotReadTarget()
        {
            Bus.Load(0x8000, 0x86, 0x40);         // STX $40
            Bus.Load(0x8002, 0x84, 0x41);         // STY $41
            Cpu.Registers.State.X = 0x11;
            Cpu.Registers.State.Y = 0x22;
            Cpu.Registers.State.PC = 0x8000;
            Bus.Recording = true;

            Cpu.ExecuteOne();   // STX $40
            Cpu.ExecuteOne();   // STY $41

            Assert.That(CountReadsAt(0x40), Is.EqualTo(0), "STX zero-page must not read its target");
            Assert.That(CountReadsAt(0x41), Is.EqualTo(0), "STY zero-page must not read its target");
            Assert.That(Bus.Memory[0x40], Is.EqualTo((byte)0x11));
            Assert.That(Bus.Memory[0x41], Is.EqualTo((byte)0x22));
        }

        [Test]
        public void LdaAbsolute_StillReadsTarget()
        {
            Bus.Load(0x8000, 0xAD, 0x34, 0x12);   // LDA $1234
            Bus.Memory[0x1234] = 0x77;
            Cpu.Registers.State.PC = 0x8000;
            Bus.Recording = true;

            Cpu.ExecuteOne();

            Assert.That(CountReadsAt(0x1234), Is.GreaterThanOrEqualTo(1), "LDA must still read its operand");
            Assert.That(Cpu.Registers.State.A, Is.EqualTo((byte)0x77));
        }

        [Test]
        public void IncAbsolute_RmwStillReadsTarget()
        {
            Bus.Load(0x8000, 0xEE, 0x34, 0x12);   // INC $1234 (read-modify-write)
            Bus.Memory[0x1234] = 0x10;
            Cpu.Registers.State.PC = 0x8000;
            Bus.Recording = true;

            Cpu.ExecuteOne();

            Assert.That(CountReadsAt(0x1234), Is.GreaterThanOrEqualTo(1), "RMW (INC) must still read its target before writing");
            Assert.That(Bus.Memory[0x1234], Is.EqualTo((byte)0x11));
        }

        [Test]
        public void StaAbsoluteX_KeepsGenuineDummyRead()
        {
            // STA $1200,X with X=$05 → $1205, no page cross. A real 6502 performs its indexed-store
            // dummy read at the target; that faithfulness is preserved (only NON-indexed stores skip it).
            Bus.Load(0x8000, 0x9D, 0x00, 0x12);   // STA $1200,X
            Cpu.Registers.State.X = 0x05;
            Cpu.Registers.State.A = 0xAA;
            Cpu.Registers.State.PC = 0x8000;
            Bus.Recording = true;

            Cpu.ExecuteOne();

            Assert.That(CountReadsAt(0x1205), Is.GreaterThanOrEqualTo(1), "indexed store keeps its genuine dummy read");
            Assert.That(Bus.Memory[0x1205], Is.EqualTo((byte)0xAA));
        }

        private int CountReadsAt(ushort address)
        {
            int n = 0;
            for (int i = 0; i < Bus.Trace.Count; i++)
            {
                if (!Bus.Trace[i].IsWrite && Bus.Trace[i].Address == address) { n++; }
            }
            return n;
        }

        private int CountWritesAt(ushort address)
        {
            int n = 0;
            for (int i = 0; i < Bus.Trace.Count; i++)
            {
                if (Bus.Trace[i].IsWrite && Bus.Trace[i].Address == address) { n++; }
            }
            return n;
        }
    }
}
