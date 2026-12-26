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
    /// Flag-control instruction tests — CLC / STC / CMC, CLI / STI, CLD /
    /// STD, LAHF / SAHF, PUSHF / POPF. PUSHF / POPF additionally exercise
    /// the shared <c>PushWord</c> / <c>PopWord</c> primitives from
    /// <c>InstructionsStack.cs</c>.
    /// </summary>
    [TestFixture]
    public class FlagsTests
    {
        private const int CodeBase = 0x10000;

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
        public void OpF8_Clc_ClearsCarry()
        {
            var (cpu, _) = MakeCpu(0xF8);
            cpu.Registers.CF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.False);
        }

        [Test]
        public void OpF9_Stc_SetsCarry()
        {
            var (cpu, _) = MakeCpu(0xF9);
            cpu.Registers.CF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.True);
        }

        [Test]
        public void OpF5_Cmc_TogglesCarry()
        {
            {
                var (cpu, _) = MakeCpu(0xF5);
                cpu.Registers.CF = false;
                cpu.ExecuteOne();
                Assert.That(cpu.Registers.CF, Is.True);
            }
            {
                var (cpu, _) = MakeCpu(0xF5);
                cpu.Registers.CF = true;
                cpu.ExecuteOne();
                Assert.That(cpu.Registers.CF, Is.False);
            }
        }

        [Test]
        public void OpFA_Cli_ClearsIf()
        {
            var (cpu, _) = MakeCpu(0xFA);
            cpu.Registers.IF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IF, Is.False);
        }

        [Test]
        public void OpFB_Sti_SetsIf()
        {
            var (cpu, _) = MakeCpu(0xFB);
            cpu.Registers.IF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IF, Is.True);
        }

        [Test]
        public void OpFC_Cld_ClearsDf()
        {
            var (cpu, _) = MakeCpu(0xFC);
            cpu.Registers.DF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.DF, Is.False);
        }

        [Test]
        public void OpFD_Std_SetsDf()
        {
            var (cpu, _) = MakeCpu(0xFD);
            cpu.Registers.DF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.DF, Is.True);
        }

        // ── LAHF / SAHF — 8080-compatibility byte layout ────────────────

        [Test]
        public void Op9F_Lahf_PacksFlagBitsIntoAh()
        {
            // SF=1, ZF=0, AF=1, PF=1, CF=1 — expect AH = 0b10010111 = 0x97.
            var (cpu, _) = MakeCpu(0x9F);
            cpu.Registers.SF = true;
            cpu.Registers.ZF = false;
            cpu.Registers.AF = true;
            cpu.Registers.PF = true;
            cpu.Registers.CF = true;
            cpu.Registers.AL = 0x42;          // AL must be preserved.
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AH, Is.EqualTo(0x97));
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x42));
        }

        [Test]
        public void Op9F_Lahf_ReservedBitOneAlwaysSet()
        {
            // All low-byte flags cleared — AH still has bit 1 set.
            var (cpu, _) = MakeCpu(0x9F);
            cpu.Registers.CF = false;
            cpu.Registers.PF = false;
            cpu.Registers.AF = false;
            cpu.Registers.ZF = false;
            cpu.Registers.SF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AH, Is.EqualTo(0x02));
        }

        [Test]
        public void Op9E_Sahf_UnpacksAhIntoFlags()
        {
            // AH = 0xD5 = 0b11010101 → SF=1 ZF=1 AF=1 PF=1 CF=1 (5/5 set bits we transfer).
            var (cpu, _) = MakeCpu(0x9E);
            cpu.Registers.AH = 0xD5;
            // Pre-set OF / DF / IF / TF — SAHF must not touch them.
            cpu.Registers.OF = true;
            cpu.Registers.DF = true;
            cpu.Registers.IF = true;
            // TF starts clear: with TF set the 486 takes a single-step trap after this instruction
            // (i486 PRM 1992, section 11.3.1.4), and this test is not about that. TF itself is
            // covered by SingleStepTrapTests.
            cpu.Registers.TF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.AF, Is.True);
            Assert.That(cpu.Registers.PF, Is.True);
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.OF, Is.True, "SAHF must not touch OF.");
            Assert.That(cpu.Registers.DF, Is.True, "SAHF must not touch DF.");
            Assert.That(cpu.Registers.IF, Is.True, "SAHF must not touch IF.");
            Assert.That(cpu.Registers.TF, Is.False, "SAHF must not touch TF.");
        }

        // ── PUSHF / POPF — round-trip ───────────────────────────────────

        [Test]
        public void Op9C_9D_PushfPopf_RoundTrip()
        {
            // PUSHF then POPF must round-trip every flag bit transparently.
            var (cpu, _) = MakeCpu(0x9C, 0x9D);
            cpu.Registers.CF = true;
            cpu.Registers.PF = true;
            cpu.Registers.AF = false;
            cpu.Registers.ZF = true;
            cpu.Registers.SF = false;
            // TF starts clear: with TF set the 486 takes a single-step trap after this instruction
            // (i486 PRM 1992, section 11.3.1.4), and this test is not about that. TF itself is
            // covered by SingleStepTrapTests.
            cpu.Registers.TF = false;
            cpu.Registers.IF = false;
            cpu.Registers.DF = true;
            cpu.Registers.OF = false;
            ushort beforeFlags = cpu.Registers.FLAGS16;

            cpu.ExecuteOne();   // PUSHF
            ushort spAfterPush = cpu.Registers.SP;
            Assert.That(spAfterPush, Is.EqualTo(0x0100 - 2), "PUSHF must decrement SP by 2.");

            // Clobber every flag between push and pop.
            cpu.Registers.CF = false;
            cpu.Registers.PF = false;
            cpu.Registers.AF = true;
            cpu.Registers.ZF = false;
            cpu.Registers.SF = true;
            cpu.Registers.TF = false;
            cpu.Registers.IF = true;
            cpu.Registers.DF = false;
            cpu.Registers.OF = true;

            cpu.ExecuteOne();   // POPF
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0100), "POPF must restore SP.");
            Assert.That(cpu.Registers.FLAGS16, Is.EqualTo(beforeFlags), "POPF must restore the exact FLAGS word.");
        }
    }
}
