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
    /// Control-flow tests — unconditional JMP / CALL / RET / IRET, the
    /// conditional Jcc family (sample of taken / not-taken pairs across
    /// flag combinations), LOOP / JCXZ, and the Group-5 indirect CALL/JMP
    /// variants.
    /// </summary>
    [TestFixture]
    public class ControlFlowTests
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

        // ── Unconditional JMP ────────────────────────────────────────────

        [Test]
        public void OpEB_JmpShort_Forward()
        {
            // JMP +0x10 — opcode 0xEB, disp=0x10.  IP after fetch = 2, target = 2 + 0x10 = 0x12.
            var (cpu, _) = MakeCpu(0xEB, 0x10);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0012));
        }

        [Test]
        public void OpEB_JmpShort_Backward()
        {
            // JMP -2 — opcode 0xEB, disp=0xFE → IP after fetch = 2, target = 2 + (-2) = 0.
            var (cpu, _) = MakeCpu(0xEB, 0xFE);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0000));
        }

        [Test]
        public void OpE9_JmpNear_Rel16()
        {
            // JMP +0x0123 — opcode 0xE9, disp=0x0123. IP after fetch = 3, target = 3 + 0x123 = 0x126.
            var (cpu, _) = MakeCpu(0xE9, 0x23, 0x01);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0126));
        }

        [Test]
        public void OpEA_JmpFar_LoadsCsIp()
        {
            // JMP 0x2000:0x0100 — opcode 0xEA, off=0x0100, seg=0x2000.
            var (cpu, _) = MakeCpu(0xEA, 0x00, 0x01, 0x00, 0x20);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0100));
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x2000));
        }

        // ── CALL / RET round-trip ────────────────────────────────────────

        [Test]
        public void OpE8_CallNear_PushesReturnIp()
        {
            // CALL +0x10 — pushes the return-IP (= IP after the 3-byte CALL) onto SS:SP.
            var (cpu, bus) = MakeCpu(0xE8, 0x10, 0x00);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0013));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            ushort returnIp = (ushort)(bus.Memory[StackBase + 0x00FE] | (bus.Memory[StackBase + 0x00FF] << 8));
            Assert.That(returnIp, Is.EqualTo(0x0003));
        }

        [Test]
        public void OpC3_RetNear_PopsIp()
        {
            // RET near — pre-seed return IP on the stack.
            var (cpu, bus) = MakeCpu(0xC3);
            bus.Memory[StackBase + 0x0100] = 0x42;
            bus.Memory[StackBase + 0x0101] = 0x00;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0042));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0102));
        }

        [Test]
        public void OpC2_RetNear_WithSpAdjust()
        {
            // RET 4 — pop IP, then SP += 4.
            var (cpu, bus) = MakeCpu(0xC2, 0x04, 0x00);
            bus.Memory[StackBase + 0x0100] = 0x42;
            bus.Memory[StackBase + 0x0101] = 0x00;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0042));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0106));
        }

        [Test]
        public void Op9A_CallFar_PushesCsAndIp()
        {
            // CALL 0x2000:0x0100 — pushes CS then IP (so pop order on RET far: IP, CS).
            var (cpu, bus) = MakeCpu(0x9A, 0x00, 0x01, 0x00, 0x20);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x2000));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0100));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FC));
            ushort pushedIp = (ushort)(bus.Memory[StackBase + 0x00FC] | (bus.Memory[StackBase + 0x00FD] << 8));
            ushort pushedCs = (ushort)(bus.Memory[StackBase + 0x00FE] | (bus.Memory[StackBase + 0x00FF] << 8));
            Assert.That(pushedIp, Is.EqualTo(0x0005));
            Assert.That(pushedCs, Is.EqualTo(0x1000));
        }

        [Test]
        public void OpCB_RetFar_PopsIpThenCs()
        {
            // RET far — pre-seed IP at SP, CS at SP+2.
            var (cpu, bus) = MakeCpu(0xCB);
            bus.Memory[StackBase + 0x0100] = 0x42;
            bus.Memory[StackBase + 0x0101] = 0x00;
            bus.Memory[StackBase + 0x0102] = 0x00;
            bus.Memory[StackBase + 0x0103] = 0x20;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0042));
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x2000));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0104));
        }

        // ── IRET ────────────────────────────────────────────────────────

        [Test]
        public void OpCF_Iret_RestoresIpCsAndFlags()
        {
            // IRET pops IP, CS, FLAGS. Pre-seed all three.
            var (cpu, bus) = MakeCpu(0xCF);
            bus.Memory[StackBase + 0x0100] = 0x42;
            bus.Memory[StackBase + 0x0101] = 0x00;
            bus.Memory[StackBase + 0x0102] = 0x00;
            bus.Memory[StackBase + 0x0103] = 0x20;
            // FLAGS with CF + IF set (CF=0x0001, IF=0x0200, baseline 0xF002).
            ushort flags = (ushort)(FlagCompute.F_8086_BASELINE | FlagCompute.F_CF | FlagCompute.F_IF);
            bus.Memory[StackBase + 0x0104] = (byte)flags;
            bus.Memory[StackBase + 0x0105] = (byte)(flags >> 8);

            cpu.Registers.CF = false;
            cpu.Registers.IF = false;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0042));
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x2000));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.IF, Is.True);
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0106));
        }

        // ── Jcc — sample pairs ─────────────────────────────────────────

        [Test]
        public void OpJz_Taken_WhenZf()
        {
            // JZ +5 — opcode 0x74. ZF=1 → branch taken.
            var (cpu, _) = MakeCpu(0x74, 0x05);
            cpu.Registers.ZF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0007));
        }

        [Test]
        public void OpJz_NotTaken_WhenZfClear()
        {
            var (cpu, _) = MakeCpu(0x74, 0x05);
            cpu.Registers.ZF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0002));
        }

        [Test]
        public void OpJnz_Taken_WhenZfClear()
        {
            // JNZ +5 — opcode 0x75.
            var (cpu, _) = MakeCpu(0x75, 0x05);
            cpu.Registers.ZF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0007));
        }

        [Test]
        public void OpJc_Taken_WhenCf()
        {
            // JC +5 — opcode 0x72.
            var (cpu, _) = MakeCpu(0x72, 0x05);
            cpu.Registers.CF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0007));
        }

        [Test]
        public void OpJg_Signed_GreaterThan()
        {
            // JG +5 — opcode 0x7F.  Take iff ZF=0 and SF==OF.
            var (cpu, _) = MakeCpu(0x7F, 0x05);
            cpu.Registers.ZF = false;
            cpu.Registers.SF = false;
            cpu.Registers.OF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0007));
        }

        [Test]
        public void OpJg_NotTaken_WhenSignsDiffer()
        {
            var (cpu, _) = MakeCpu(0x7F, 0x05);
            cpu.Registers.ZF = false;
            cpu.Registers.SF = true;
            cpu.Registers.OF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0002));
        }

        [Test]
        public void OpJo_Taken_WhenOf()
        {
            // JO — opcode 0x70.
            var (cpu, _) = MakeCpu(0x70, 0x05);
            cpu.Registers.OF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0007));
        }

        [Test]
        public void OpJs_Taken_WhenSf()
        {
            // JS — opcode 0x78.
            var (cpu, _) = MakeCpu(0x78, 0x05);
            cpu.Registers.SF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0007));
        }

        // ── LOOP family ─────────────────────────────────────────────────

        [Test]
        public void OpE2_Loop_BranchesUntilCxZero()
        {
            // LOOP -2 — opcode 0xE2, disp=0xFE. CX=3 → after one execute: CX=2, branch taken (IP back to start).
            var (cpu, _) = MakeCpu(0xE2, 0xFE);
            cpu.Registers.CX = 3;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CX, Is.EqualTo(2));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0000));
        }

        [Test]
        public void OpE2_Loop_FallsThroughWhenCxOne()
        {
            // CX = 1 → decrement to 0 → no branch.
            var (cpu, _) = MakeCpu(0xE2, 0xFE);
            cpu.Registers.CX = 1;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CX, Is.EqualTo(0));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0002));
        }

        [Test]
        public void OpE1_Loopz_RequiresZfAndCx()
        {
            // LOOPZ — CX=3, ZF=1 → branch taken.
            var (cpu, _) = MakeCpu(0xE1, 0xFE);
            cpu.Registers.CX = 3;
            cpu.Registers.ZF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CX, Is.EqualTo(2));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0000));
        }

        [Test]
        public void OpE0_Loopnz_RequiresNotZf()
        {
            // LOOPNZ — CX=3, ZF=0 → branch taken; CX=3, ZF=1 → not taken.
            var (cpu, _) = MakeCpu(0xE0, 0xFE);
            cpu.Registers.CX = 3;
            cpu.Registers.ZF = true;
            cpu.ExecuteOne();
            // CX decremented but no branch.
            Assert.That(cpu.Registers.CX, Is.EqualTo(2));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0002));
        }

        [Test]
        public void OpE3_Jcxz_TakesWhenCxZero()
        {
            var (cpu, _) = MakeCpu(0xE3, 0x05);
            cpu.Registers.CX = 0;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0007));
        }

        [Test]
        public void OpE3_Jcxz_FallsThroughWhenCxNonZero()
        {
            var (cpu, _) = MakeCpu(0xE3, 0x05);
            cpu.Registers.CX = 1;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0002));
            Assert.That(cpu.Registers.CX, Is.EqualTo(1), "JCXZ does not decrement CX.");
        }

        // ── Group 5 indirect CALL / JMP ─────────────────────────────────

        [Test]
        public void OpFF_Group5_CallNearIndirect_Register()
        {
            // CALL BX — opcode 0xFF, ModR/M=0xD3 (mod=11 reg=2 rm=BX).
            var (cpu, _) = MakeCpu(0xFF, 0xD3);
            cpu.Registers.BX = 0x0500;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0500));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
        }

        [Test]
        public void OpFF_Group5_JmpNearIndirect_Register()
        {
            // JMP BX — opcode 0xFF, ModR/M=0xE3 (reg=4 JMP near, rm=BX).
            var (cpu, _) = MakeCpu(0xFF, 0xE3);
            cpu.Registers.BX = 0x0500;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0500));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0100), "JMP must not push.");
        }

        [Test]
        public void OpFF_Group5_JmpFarMemory()
        {
            // JMP FAR [BX] — opcode 0xFF, ModR/M=0x2F (mod=00 reg=5 rm=111 [BX]).
            var (cpu, bus) = MakeCpu(0xFF, 0x2F);
            cpu.Registers.BX = 0x0200;
            bus.Memory[0x20200] = 0x34;     // IP lo
            bus.Memory[0x20201] = 0x12;     // IP hi → 0x1234
            bus.Memory[0x20202] = 0x00;     // CS lo
            bus.Memory[0x20203] = 0x40;     // CS hi → 0x4000
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x1234));
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x4000));
        }
    }
}
