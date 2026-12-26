//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// String-primitive tests — MOVS / CMPS / SCAS / LODS / STOS with their
    /// REP / REPE / REPNE wrappers, DF=0 and DF=1, and a segment-override
    /// smoke test on the DS source side.
    /// </summary>
    [TestFixture]
    public class StringTests
    {
        private const int CodeBase = 0x10000;
        private const int DsBase = 0x20000;
        private const int EsBase = 0x40000;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.ES = 0x4000;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        [Test]
        public void OpA4_Movsb_CopiesByte_Df0()
        {
            var (cpu, bus) = MakeCpu(0xA4);
            cpu.Registers.SI = 0x0100;
            cpu.Registers.DI = 0x0200;
            cpu.Registers.DF = false;
            bus.Memory[DsBase + 0x0100] = 0x42;
            cpu.ExecuteOne();
            Assert.That(bus.Memory[EsBase + 0x0200], Is.EqualTo(0x42));
            Assert.That(cpu.Registers.SI, Is.EqualTo(0x0101));
            Assert.That(cpu.Registers.DI, Is.EqualTo(0x0201));
        }

        [Test]
        public void OpA4_Movsb_DecrementsWhenDf1()
        {
            var (cpu, bus) = MakeCpu(0xA4);
            cpu.Registers.SI = 0x0100;
            cpu.Registers.DI = 0x0200;
            cpu.Registers.DF = true;
            bus.Memory[DsBase + 0x0100] = 0x42;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.SI, Is.EqualTo(0x00FF));
            Assert.That(cpu.Registers.DI, Is.EqualTo(0x01FF));
        }

        [Test]
        public void OpA5_Movsw_CopiesWord()
        {
            var (cpu, bus) = MakeCpu(0xA5);
            cpu.Registers.SI = 0x0100;
            cpu.Registers.DI = 0x0200;
            bus.Memory[DsBase + 0x0100] = 0x34;
            bus.Memory[DsBase + 0x0101] = 0x12;
            cpu.ExecuteOne();
            Assert.That(bus.Memory[EsBase + 0x0200], Is.EqualTo(0x34));
            Assert.That(bus.Memory[EsBase + 0x0201], Is.EqualTo(0x12));
            Assert.That(cpu.Registers.SI, Is.EqualTo(0x0102));
            Assert.That(cpu.Registers.DI, Is.EqualTo(0x0202));
        }

        [Test]
        public void RepMovsb_CopiesCxBytes()
        {
            // F3 A4 — REP MOVSB. One repetition per ExecuteOne call since 2026-11-20 (RepTestRun).
            var (cpu, bus) = MakeCpu(0xF3, 0xA4);
            cpu.Registers.SI = 0x0100;
            cpu.Registers.DI = 0x0200;
            cpu.Registers.CX = 5;
            for (int i = 0; i < 5; i++) bus.Memory[DsBase + 0x0100 + i] = (byte)('A' + i);
            RepTestRun.RunWhole(cpu);
            for (int i = 0; i < 5; i++)
            {
                Assert.That(bus.Memory[EsBase + 0x0200 + i], Is.EqualTo((byte)('A' + i)));
            }
            Assert.That(cpu.Registers.CX, Is.EqualTo(0));
        }

        [Test]
        public void OpAA_Stosb_StoresAl()
        {
            var (cpu, bus) = MakeCpu(0xAA);
            cpu.Registers.AL = 0x77;
            cpu.Registers.DI = 0x0300;
            cpu.ExecuteOne();
            Assert.That(bus.Memory[EsBase + 0x0300], Is.EqualTo(0x77));
            Assert.That(cpu.Registers.DI, Is.EqualTo(0x0301));
        }

        [Test]
        public void RepStosb_FillsBuffer()
        {
            // F3 AA — REP STOSB.
            var (cpu, bus) = MakeCpu(0xF3, 0xAA);
            cpu.Registers.AL = 0xAA;
            cpu.Registers.DI = 0x0400;
            cpu.Registers.CX = 8;
            RepTestRun.RunWhole(cpu);
            for (int i = 0; i < 8; i++)
            {
                Assert.That(bus.Memory[EsBase + 0x0400 + i], Is.EqualTo(0xAA));
            }
            Assert.That(cpu.Registers.CX, Is.EqualTo(0));
        }

        [Test]
        public void OpAC_Lodsb_LoadsAl()
        {
            var (cpu, bus) = MakeCpu(0xAC);
            cpu.Registers.SI = 0x0500;
            bus.Memory[DsBase + 0x0500] = 0x55;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x55));
            Assert.That(cpu.Registers.SI, Is.EqualTo(0x0501));
        }

        [Test]
        public void OpAD_Lodsw_LoadsAx()
        {
            var (cpu, bus) = MakeCpu(0xAD);
            cpu.Registers.SI = 0x0500;
            bus.Memory[DsBase + 0x0500] = 0xCD;
            bus.Memory[DsBase + 0x0501] = 0xAB;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xABCD));
        }

        [Test]
        public void OpA6_Cmpsb_SetsZfOnMatch()
        {
            var (cpu, bus) = MakeCpu(0xA6);
            cpu.Registers.SI = 0x0100;
            cpu.Registers.DI = 0x0200;
            bus.Memory[DsBase + 0x0100] = 0x55;
            bus.Memory[EsBase + 0x0200] = 0x55;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void OpAE_Scasb_ComparesAlToEsDi()
        {
            var (cpu, bus) = MakeCpu(0xAE);
            cpu.Registers.AL = 0x42;
            cpu.Registers.DI = 0x0200;
            bus.Memory[EsBase + 0x0200] = 0x42;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void RepneScasb_FindsByte()
        {
            // F2 AE — REPNE SCASB: scan until match or CX=0.
            var (cpu, bus) = MakeCpu(0xF2, 0xAE);
            cpu.Registers.AL = 0x55;
            cpu.Registers.DI = 0x0200;
            cpu.Registers.CX = 10;
            bus.Memory[EsBase + 0x0200] = 0x00;
            bus.Memory[EsBase + 0x0201] = 0x11;
            bus.Memory[EsBase + 0x0202] = 0x55;     // match here
            bus.Memory[EsBase + 0x0203] = 0x33;
            RepTestRun.RunWhole(cpu);
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.DI, Is.EqualTo(0x0203), "DI is post-incremented past the match.");
            Assert.That(cpu.Registers.CX, Is.EqualTo(7));
        }

        [Test]
        public void RepeCmpsb_StopsOnMismatch()
        {
            // F3 A6 — REPE CMPSB: continue while equal.
            var (cpu, bus) = MakeCpu(0xF3, 0xA6);
            cpu.Registers.SI = 0x0100;
            cpu.Registers.DI = 0x0200;
            cpu.Registers.CX = 5;
            bus.Memory[DsBase + 0x0100] = 0x41;
            bus.Memory[EsBase + 0x0200] = 0x41;
            bus.Memory[DsBase + 0x0101] = 0x42;
            bus.Memory[EsBase + 0x0201] = 0x42;
            bus.Memory[DsBase + 0x0102] = 0x43;
            bus.Memory[EsBase + 0x0202] = 0x99;     // mismatch
            RepTestRun.RunWhole(cpu);
            Assert.That(cpu.Registers.ZF, Is.False);
            Assert.That(cpu.Registers.CX, Is.EqualTo(2), "Stopped after the third iteration that mismatched.");
        }

        [Test]
        public void OpAC_Lodsb_WithEsSegmentOverride()
        {
            // 26 AC — ES: LODSB → source reads from ES, not DS.
            var (cpu, bus) = MakeCpu(0x26, 0xAC);
            cpu.Registers.SI = 0x0500;
            bus.Memory[EsBase + 0x0500] = 0x99;
            bus.Memory[DsBase + 0x0500] = 0x11;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x99));
        }
    }
}
