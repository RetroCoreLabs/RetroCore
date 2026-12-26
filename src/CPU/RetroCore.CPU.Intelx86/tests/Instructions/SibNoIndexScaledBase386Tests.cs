//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// A 32-bit address with a SIB byte whose index field is 100 (no index) and whose scale
    /// is 2, 4 or 8: the 80386 shifts the BASE register left by the scale.
    /// </summary>
    /// <remarks>
    /// The 80386 Programmer's Reference Manual (1986), Table 17-4 on page 245, lists the
    /// index=100 rows as "none" for every scale and is silent on what the scale does. The
    /// SingleStepTests/80386 corpus, recorded from a real 80386EX, shows base * scale in every
    /// such case (6402 memory cases and 56 LEA cases in the 0x67 files, checked 2026-11-08);
    /// the corpus notes say "the scale factor is applied to the base register in the absence of
    /// an index register". The first test is case 670FA3 #150 of that corpus, byte for byte.
    /// </remarks>
    [TestFixture]
    public class SibNoIndexScaledBase386Tests
    {
        [Test]
        public void Bt_SibE6_ReadsTheWordAtEsiTimesEight_Case670FA3_150()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            // Initial registers of the corpus case (real mode).
            cpu.Registers.State.CS = 0xBDB2;
            cpu.Registers.State.EIP = 0xDF10;
            cpu.Registers.State.DS = 0xB667;
            cpu.Registers.State.ESI = 0x00000FDF;
            cpu.Registers.State.EDI = 0xC0B7C476;
            cpu.Registers.State.CF = false;

            // bt [ds:esi],di with ModR/M 3C (rm=100: SIB follows) and SIB E6
            // (scale 11 = x8, index 100 = none, base 110 = ESI), at linear CBA30.
            bus.Memory[0xCBA30] = 0x67;
            bus.Memory[0xCBA31] = 0x0F;
            bus.Memory[0xCBA32] = 0xA3;
            bus.Memory[0xCBA33] = 0x3C;
            bus.Memory[0xCBA34] = 0xE6;
            bus.Memory[0xCBA35] = 0xF4;

            // The real 386EX read the word at linear 0BDDF6: DS base B6670 + ESI * 8 (7EF8)
            // + the bit offset DI = C476 taken as a signed word number (-953 words = -772h).
            // The word is 24E5; bit C476 AND 15 = 6 of it is 1.
            bus.Memory[0xBDDF6] = 0xE5;
            bus.Memory[0xBDDF7] = 0x24;

            // Where an unscaled base would point (B6670 + FDF - 772 = B6EDD): the bit is 0 there.
            bus.Memory[0xB6EDD] = 0x00;
            bus.Memory[0xB6EDE] = 0x00;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.CF, Is.True, "BT must test bit 6 of the word at DS:ESI*8 - 772h (linear BDDF6), as the 386EX did");
        }

        [Test]
        public void Lea_SibNoIndexScale2_GivesBaseTimesTwo()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            cpu.Registers.State.CS = 0x1000;
            cpu.Registers.State.EIP = 0x0000;
            cpu.Registers.State.EBX = 0x00001234;
            cpu.Registers.State.EAX = 0;

            // lea ax,[ebx*2] as the chip reads it: 67 8D 04 63 - ModR/M 04 (reg AX, rm=100),
            // SIB 63 (scale 01 = x2, index 100 = none, base 011 = EBX).
            bus.Memory[0x10000] = 0x67;
            bus.Memory[0x10001] = 0x8D;
            bus.Memory[0x10002] = 0x04;
            bus.Memory[0x10003] = 0x63;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX & 0xFFFFu, Is.EqualTo(0x2468u), "the base is shifted by the scale: EBX * 2");
        }

        [Test]
        public void Lea_SibNoIndexScale1_IsTheBaseAlone()
        {
            // Scale 00 with no index is the ordinary [base] form; nothing changes for it.
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            cpu.Registers.State.CS = 0x1000;
            cpu.Registers.State.EIP = 0x0000;
            cpu.Registers.State.EBX = 0x00001234;

            bus.Memory[0x10000] = 0x67;
            bus.Memory[0x10001] = 0x8D;
            bus.Memory[0x10002] = 0x04;
            bus.Memory[0x10003] = 0x23;   // SIB 23: scale 00, index 100, base EBX

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX & 0xFFFFu, Is.EqualTo(0x1234u));
        }
    }
}
