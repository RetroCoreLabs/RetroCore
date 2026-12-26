//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>Software-interrupt + halt tests — INT, INT 3, INTO, HLT.</summary>
    [TestFixture]
    public class InterruptsTests
    {
        private const int CodeBase = 0x10000;
        private const int StackBase = 0x30000;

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
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        [Test]
        public void OpCD_Int_PushesFlagsCsIp_LoadsIvtVector()
        {
            // INT 0x21 — opcode 0xCD, imm=0x21. IVT entry at physical 0x21*4 = 0x84.
            var (cpu, bus) = MakeCpu(0xCD, 0x21);
            // IVT[0x21] = IP=0x0500, CS=0x8000.
            bus.Memory[0x84] = 0x00;
            bus.Memory[0x85] = 0x05;
            bus.Memory[0x86] = 0x00;
            bus.Memory[0x87] = 0x80;
            cpu.Registers.IF = true;
            // TF starts clear: with TF set the 486 takes a single-step trap after this instruction
            // (i486 PRM 1992, section 11.3.1.4), and this test is not about that. TF itself is
            // covered by SingleStepTrapTests.
            cpu.Registers.TF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x8000));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0500));
            Assert.That(cpu.Registers.IF, Is.False, "INT entry clears IF.");
            Assert.That(cpu.Registers.TF, Is.False, "INT entry clears TF.");
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FA));
            // Stack now holds: IP(0x0002), CS(0x1000), FLAGS at successively higher offsets.
            ushort pushedIp = (ushort)(bus.Memory[StackBase + 0x00FA] | (bus.Memory[StackBase + 0x00FB] << 8));
            ushort pushedCs = (ushort)(bus.Memory[StackBase + 0x00FC] | (bus.Memory[StackBase + 0x00FD] << 8));
            Assert.That(pushedIp, Is.EqualTo(0x0002));
            Assert.That(pushedCs, Is.EqualTo(0x1000));
        }

        [Test]
        public void OpCC_Int3_UsesVector3()
        {
            var (cpu, bus) = MakeCpu(0xCC);
            // IVT[3] at 0x0C.
            bus.Memory[0x0C] = 0x34;
            bus.Memory[0x0D] = 0x12;
            bus.Memory[0x0E] = 0x00;
            bus.Memory[0x0F] = 0x40;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x1234));
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x4000));
        }

        [Test]
        public void OpCE_Into_NoOp_WhenOfClear()
        {
            var (cpu, _) = MakeCpu(0xCE);
            cpu.Registers.OF = false;
            cpu.ExecuteOne();
            // Should fall through; CS unchanged, IP advanced past the single byte.
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x1000));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0001));
        }

        [Test]
        public void OpCE_Into_RaisesVector4_WhenOfSet()
        {
            var (cpu, bus) = MakeCpu(0xCE);
            // IVT[4] at 0x10.
            bus.Memory[0x10] = 0x78;
            bus.Memory[0x11] = 0x56;
            bus.Memory[0x12] = 0x00;
            bus.Memory[0x13] = 0x20;
            cpu.Registers.OF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x5678));
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x2000));
        }

        [Test]
        public void OpF4_Hlt_SetsHaltedFlag()
        {
            var (cpu, _) = MakeCpu(0xF4);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.Halted, Is.True);
        }

        [Test]
        public void IntCdAndIretRoundTrip()
        {
            // INT 0x10 followed by an IRET should restore IP / CS / FLAGS exactly.
            var (cpu, bus) = MakeCpu(0xCD, 0x10);
            bus.Memory[0x40] = 0x00;     // IP=0x2000
            bus.Memory[0x41] = 0x20;
            bus.Memory[0x42] = 0x00;     // CS=0x9000
            bus.Memory[0x43] = 0x90;
            // Place an IRET (0xCF) at 0x9000:0x2000.
            bus.Memory[(0x9000 << 4) + 0x2000] = 0xCF;
            cpu.Registers.CF = true;
            cpu.Registers.ZF = true;
            cpu.Registers.IF = true;
            ushort spBefore = cpu.Registers.SP;
            cpu.ExecuteOne();           // INT 0x10
            cpu.ExecuteOne();           // IRET
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x1000));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0002));
            Assert.That(cpu.Registers.SP, Is.EqualTo(spBefore));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.IF, Is.True, "IRET restores IF from the pushed FLAGS.");
        }
    }
}
