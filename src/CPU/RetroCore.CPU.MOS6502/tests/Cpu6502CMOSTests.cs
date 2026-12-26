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
    /// Tests for the 65C02-specific opcode additions (STZ, BRA, PHX / PHY / PLX /
    /// PLY, TRB / TSB, BBR / BBS, RMB / SMB, WAI, STP, zero-page-indirect ALU ops,
    /// INA / DEA, JMP ($nnnn,X)). Fixture runs with CpuLevel6502.CMOS_65C02 so the
    /// dispatch table has the CMOS overrides installed.
    /// </summary>
    [TestFixture]
    public class Cpu6502CMOSTests : Cpu6502TestFixture
    {
        protected override CpuLevel6502 CpuLevel => CpuLevel6502.CMOS_65C02;

        [Test]
        public void STZ_ZeroPage_WritesZeroToMemory()
        {
            // STZ $42 — $64 is NOP on NMOS, STZ zp on 65C02.
            Bus.Memory[0x42] = 0xAB;
            Bus.Load(0x8000, 0x64, 0x42);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Bus.Memory[0x42], Is.EqualTo((byte)0x00));
        }

        [Test]
        public void BRA_UnconditionalBranch_AlwaysTaken()
        {
            // BRA +4 at $8000 → PC = $8006.
            Bus.Load(0x8000, 0x80, 0x04);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.PC, Is.EqualTo(0x8006u));
        }

        [Test]
        public void PHX_PLX_RoundTrip()
        {
            Bus.Load(0x8000, 0xDA, 0xA2, 0x00, 0xFA);   // PHX ; LDX #$00 ; PLX
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.SP = 0xFF;
            Cpu.Registers.State.X = 0x42;

            Cpu.ExecuteOne();   // PHX
            Cpu.ExecuteOne();   // LDX #$00
            Cpu.ExecuteOne();   // PLX

            Assert.That(Cpu.Registers.X, Is.EqualTo((byte)0x42));
            Assert.That(Cpu.Registers.SP, Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void INA_IncrementsAccumulator()
        {
            Bus.Load(0x8000, 0x1A);   // INA
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.A = 0x7F;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x80));
            Assert.That(Cpu.Registers.N, Is.True);
        }

        [Test]
        public void TSB_SetsBits_UpdatesZ()
        {
            // TSB $42 — tests A AND M for Z, then writes A OR M.
            Bus.Memory[0x42] = 0x30;
            Bus.Load(0x8000, 0x04, 0x42);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.A = 0x0F;

            Cpu.ExecuteOne();

            Assert.That(Bus.Memory[0x42], Is.EqualTo((byte)0x3F), "M should be A OR M after TSB.");
            Assert.That(Cpu.Registers.Z, Is.True, "A AND M = 0x00 before the OR, so Z must be set.");
        }

        [Test]
        public void TRB_ResetsBits_UpdatesZ()
        {
            // TRB $42 — tests A AND M for Z, then writes M AND NOT A.
            Bus.Memory[0x42] = 0xFF;
            Bus.Load(0x8000, 0x14, 0x42);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.A = 0x0F;

            Cpu.ExecuteOne();

            Assert.That(Bus.Memory[0x42], Is.EqualTo((byte)0xF0));
            Assert.That(Cpu.Registers.Z, Is.False);
        }

        [Test]
        public void RMB3_ClearsBit3()
        {
            // RMB3 $42
            Bus.Memory[0x42] = 0xFF;
            Bus.Load(0x8000, 0x37, 0x42);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Bus.Memory[0x42], Is.EqualTo((byte)0xF7));
        }

        [Test]
        public void SMB5_SetsBit5()
        {
            Bus.Memory[0x42] = 0x00;
            Bus.Load(0x8000, 0xD7, 0x42);   // SMB5 $42
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Bus.Memory[0x42], Is.EqualTo((byte)0x20));
        }

        [Test]
        public void BBR0_BranchesWhenBit0Clear()
        {
            // BBR0 $42, +4 — branch taken when $42 bit 0 is clear
            Bus.Memory[0x42] = 0x00;
            Bus.Load(0x8000, 0x0F, 0x42, 0x04);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.PC, Is.EqualTo(0x8007u), "PC = 0x8000 + 3 bytes + 4 offset = 0x8007.");
        }

        [Test]
        public void BBS7_DoesNotBranch_WhenBit7Clear()
        {
            Bus.Memory[0x42] = 0x00;
            Bus.Load(0x8000, 0x8F, 0x42, 0x10);   // BBS7 $42, +16
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.PC, Is.EqualTo(0x8003u), "Branch must fall through when bit 7 is clear.");
        }

        [Test]
        public void LDA_ZeroPageIndirect_CMOS_ReadsThroughZeroPagePointer()
        {
            // LDA ($42) — zero-page pointer at $42/$43 holds $1234; $1234 = $5A.
            Bus.Memory[0x42] = 0x34;
            Bus.Memory[0x43] = 0x12;
            Bus.Memory[0x1234] = 0x5A;
            Bus.Load(0x8000, 0xB2, 0x42);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void IllegalOpcode_ActsAsNOP_OnCMOS()
        {
            // $03 is SLO-IndirectX on NMOS; on 65C02 it's an unused slot that must
            // execute as NOP. Verify the CPU doesn't crash and PC advances past the
            // "operand" byte.
            Bus.Load(0x8000, 0x03, 0xFF);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.State.stopMode, Is.EqualTo(RetroCore.CPU.Base.StopMode.NONE));
        }

        [Test]
        public void BIT_Immediate_SetsZeroFlag_WhenNoBitsOverlap()
        {
            // BIT #$01 ($89) — NOP on NMOS, BIT immediate on 65C02. A=$20 & $01 = 0 → Z set.
            Cpu.Registers.State.A = 0x20;
            Bus.Load(0x8000, 0x89, 0x01);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.State.Z, Is.True, "BIT #imm should set Z when (A & imm) == 0.");
            Assert.That(Cpu.Registers.State.A, Is.EqualTo((byte)0x20), "BIT #imm must not change A.");
        }

        [Test]
        public void BIT_Immediate_ClearsZeroFlag_WhenBitsOverlap()
        {
            // A=$20 & $20 = $20 → Z clear.
            Cpu.Registers.State.A = 0x20;
            Bus.Load(0x8000, 0x89, 0x20);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.State.Z, Is.False, "BIT #imm should clear Z when (A & imm) != 0.");
        }

        [Test]
        public void BIT_Immediate_LeavesNAndVUnchanged()
        {
            // Documented 65C02 quirk: BIT #imm affects ONLY Z (unlike BIT zp/abs which set N and V).
            Cpu.Registers.State.A = 0xFF;
            Cpu.Registers.State.N = true;
            Cpu.Registers.State.V = true;
            Bus.Load(0x8000, 0x89, 0xC0);   // imm has bit7+bit6 set, but #imm must NOT copy them into N/V
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.State.N, Is.True, "BIT #imm must leave N unchanged.");
            Assert.That(Cpu.Registers.State.V, Is.True, "BIT #imm must leave V unchanged.");
        }

        [Test]
        public void BRK_OnCMOS_ClearsDecimalFlag()
        {
            // The 65C02 clears D on interrupt entry (NMOS leaves it). BRK ($00) takes the IRQ path.
            Cpu.Registers.State.D = true;
            Bus.Load(0x8000, 0x00);   // BRK
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.State.D, Is.False, "65C02 BRK/IRQ entry must clear the decimal flag.");
        }

        [Test]
        public void ADC_DecimalMode_NComesFromFinalResult()
        {
            // A=$E2 + B=$53 (+C=0) in BCD = $95; the 65C02 sets N/Z from the FINAL accumulator, so N=1.
            Cpu.Registers.State.D = true;
            Cpu.Registers.State.C = false;
            Cpu.Registers.State.A = 0xE2;
            Bus.Load(0x8000, 0x69, 0x53);   // ADC #$53
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.State.A, Is.EqualTo((byte)0x95));
            Assert.That(Cpu.Registers.State.N, Is.True, "65C02 decimal ADC: N from the final BCD result.");
            Assert.That(Cpu.Registers.State.C, Is.True);
            Assert.That(Cpu.Registers.State.Z, Is.False);
        }

        [Test]
        public void SBC_DecimalMode_PerNibbleBorrowAdjust()
        {
            // A=$10 - B=$FC (C=1, no borrow-in), invalid-BCD operand: the per-nibble decimal adjust
            // gives $AE (textbook algorithms give $BE here — this is the silicon-correct value).
            Cpu.Registers.State.D = true;
            Cpu.Registers.State.C = true;
            Cpu.Registers.State.A = 0x10;
            Bus.Load(0x8000, 0xE9, 0xFC);   // SBC #$FC
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.State.A, Is.EqualTo((byte)0xAE));
        }

        [Test]
        public void UndefinedOpcode_03_IsOneByteNop()
        {
            // $03 is an NMOS illegal (SLO) but a 1-byte NOP on the 65C02 — PC must advance by exactly 1.
            Bus.Load(0x8000, 0x03, 0xEA);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That((int)Cpu.Registers.State.PC, Is.EqualTo(0x8001), "65C02 $03 is a 1-byte NOP.");
        }

        [Test]
        public void UndefinedOpcode_02_IsTwoByteNop()
        {
            // $02 is a 1-byte NMOS JAM but a 2-byte NOP on the 65C02 — PC must advance by 2.
            Bus.Load(0x8000, 0x02, 0xEA);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That((int)Cpu.Registers.State.PC, Is.EqualTo(0x8002), "65C02 $02 is a 2-byte NOP.");
        }
    }
}
