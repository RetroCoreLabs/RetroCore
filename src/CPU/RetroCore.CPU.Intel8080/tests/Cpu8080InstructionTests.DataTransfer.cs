//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Per-opcode single-step tests for the <b>Data Transfer</b> instruction
    /// group: MOV, MVI, LXI, LDA, STA, LHLD, SHLD, LDAX, STAX, XCHG, PCHL, SPHL.
    /// Each test sets up initial state, executes one instruction, and asserts
    /// register state + memory diff + exact cycle count against the 8080 cycle
    /// table (Intel, MCS-80/85 Family User's Manual, page 5-19). MOV / MVI
    /// are parameterized with <c>[TestCase]</c> to cover all 8 register
    /// variants from a single method body.
    /// </summary>
    [TestFixture]
    public class Cpu8080InstructionTests_DataTransfer : Cpu8080TestFixture
    {
        // ─── MOV r, r' ─────────────────────────────────────────────────────
        // Opcode layout: 01 ddd sss (0x40..0x7F minus 0x76 which is HLT).
        // Dst (ddd) = B(0) C(1) D(2) E(3) H(4) L(5) M(6) A(7);
        // Src (sss) same encoding.

        [TestCase(0x78, 0, 7)]   // MOV A,B
        [TestCase(0x79, 1, 7)]   // MOV A,C
        [TestCase(0x7A, 2, 7)]   // MOV A,D
        [TestCase(0x7B, 3, 7)]   // MOV A,E
        [TestCase(0x7C, 4, 7)]   // MOV A,H
        [TestCase(0x7D, 5, 7)]   // MOV A,L
        [TestCase(0x7F, 7, 7)]   // MOV A,A
        [TestCase(0x40, 0, 0)]   // MOV B,B
        [TestCase(0x41, 1, 0)]   // MOV B,C
        [TestCase(0x47, 7, 0)]   // MOV B,A
        [TestCase(0x48, 0, 1)]   // MOV C,B
        [TestCase(0x4F, 7, 1)]   // MOV C,A
        [TestCase(0x50, 0, 2)]   // MOV D,B
        [TestCase(0x57, 7, 2)]   // MOV D,A
        [TestCase(0x58, 0, 3)]   // MOV E,B
        [TestCase(0x5F, 7, 3)]   // MOV E,A
        [TestCase(0x60, 0, 4)]   // MOV H,B
        [TestCase(0x67, 7, 4)]   // MOV H,A
        [TestCase(0x68, 0, 5)]   // MOV L,B
        [TestCase(0x6F, 7, 5)]   // MOV L,A
        public void MOV_RegisterToRegister(byte opcode, int srcIdx, int dstIdx)
        {
            SetReg(srcIdx, 0xAB);
            // Pre-clobber dst if it differs from src so we can see the copy actually move.
            if (srcIdx != dstIdx) SetReg(dstIdx, 0x11);

            int cycles = LoadAndExecute(opcode);

            Assert.That(GetReg(dstIdx), Is.EqualTo((byte)0xAB), "Destination register must take the source value.");
            Assert.That(cycles, Is.EqualTo(5), "MOV r,r' = 5 cycles.");
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)1));
        }

        // ─── MOV r, M (read from memory at HL) ─────────────────────────────

        [TestCase(0x7E, 7)]   // MOV A,M
        [TestCase(0x46, 0)]   // MOV B,M
        [TestCase(0x4E, 1)]   // MOV C,M
        [TestCase(0x56, 2)]   // MOV D,M
        [TestCase(0x5E, 3)]   // MOV E,M
        [TestCase(0x66, 4)]   // MOV H,M
        [TestCase(0x6E, 5)]   // MOV L,M
        public void MOV_FromMemory(byte opcode, int dstIdx)
        {
            HL = 0x2000;
            bus.Memory[0x2000] = 0x5A;

            int cycles = LoadAndExecute(opcode);

            Assert.That(GetReg(dstIdx), Is.EqualTo((byte)0x5A));
            Assert.That(cycles, Is.EqualTo(7), "MOV r,M = 7 cycles (memory read).");
        }

        // ─── MOV M, r (write register to memory at HL) ─────────────────────

        [TestCase(0x77, 7)]   // MOV M,A
        [TestCase(0x70, 0)]   // MOV M,B
        [TestCase(0x71, 1)]   // MOV M,C
        [TestCase(0x72, 2)]   // MOV M,D
        [TestCase(0x73, 3)]   // MOV M,E
        public void MOV_ToMemory(byte opcode, int srcIdx)
        {
            HL = 0x2000;
            SetReg(srcIdx, 0x77);

            int cycles = LoadAndExecute(opcode);

            Assert.That(bus.Memory[0x2000], Is.EqualTo((byte)0x77));
            Assert.That(cycles, Is.EqualTo(7), "MOV M,r = 7 cycles.");
        }

        [Test]
        public void MOV_M_H_WritesHRegister_ToMemory()
        {
            // MOV M,H (0x74) writes H itself. HL points at the target.
            HL = 0x2000;
            // Note: MOV M,H reads H then writes it — the address is still HL.
            int cycles = LoadAndExecute(0x74);

            Assert.That(bus.Memory[0x2000], Is.EqualTo(cpu.Registers.H));
            Assert.That(cycles, Is.EqualTo(7));
        }

        // ─── MVI r, b (immediate to register) ──────────────────────────────

        [TestCase(0x3E, 7)]   // MVI A,b
        [TestCase(0x06, 0)]   // MVI B,b
        [TestCase(0x0E, 1)]   // MVI C,b
        [TestCase(0x16, 2)]   // MVI D,b
        [TestCase(0x1E, 3)]   // MVI E,b
        [TestCase(0x26, 4)]   // MVI H,b
        [TestCase(0x2E, 5)]   // MVI L,b
        public void MVI_Register(byte opcode, int dstIdx)
        {
            int cycles = LoadAndExecute(opcode, 0x42);

            Assert.That(GetReg(dstIdx), Is.EqualTo((byte)0x42));
            Assert.That(cycles, Is.EqualTo(7), "MVI r,b = 7 cycles.");
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)2));
        }

        [Test]
        public void MVI_M_WritesImmediate_ToMemoryAtHL()
        {
            HL = 0x2000;
            int cycles = LoadAndExecute(0x36, 0x99);   // MVI M,0x99

            Assert.That(bus.Memory[0x2000], Is.EqualTo((byte)0x99));
            Assert.That(cycles, Is.EqualTo(10), "MVI M,b = 10 cycles.");
        }

        // ─── LXI rp, dd (16-bit immediate into register pair) ──────────────

        [Test]
        public void LXI_B_LoadsImmediate_LittleEndian()
        {
            int cycles = LoadAndExecute(0x01, 0x34, 0x12);
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0x12), "High byte -> B.");
            Assert.That(cpu.Registers.C, Is.EqualTo((byte)0x34), "Low byte -> C.");
            Assert.That(BC, Is.EqualTo((ushort)0x1234));
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void LXI_D_LoadsImmediate()
        {
            int cycles = LoadAndExecute(0x11, 0x34, 0x12);
            Assert.That(DE, Is.EqualTo((ushort)0x1234));
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void LXI_H_LoadsImmediate()
        {
            int cycles = LoadAndExecute(0x21, 0xCD, 0xAB);
            Assert.That(HL, Is.EqualTo((ushort)0xABCD));
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void LXI_SP_LoadsImmediate()
        {
            int cycles = LoadAndExecute(0x31, 0xFE, 0xFF);
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFFFE));
            Assert.That(cycles, Is.EqualTo(10));
        }

        // ─── LDA / STA (direct address) ────────────────────────────────────

        [Test]
        public void LDA_LoadsAccumulator_FromDirectAddress()
        {
            bus.Memory[0x2000] = 0x77;
            int cycles = LoadAndExecute(0x3A, 0x00, 0x20);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x77));
            Assert.That(cycles, Is.EqualTo(13));
        }

        [Test]
        public void STA_StoresAccumulator_ToDirectAddress()
        {
            cpu.Registers.A = 0x55;
            int cycles = LoadAndExecute(0x32, 0x00, 0x20);
            Assert.That(bus.Memory[0x2000], Is.EqualTo((byte)0x55));
            Assert.That(cycles, Is.EqualTo(13));
        }

        // ─── LHLD / SHLD (direct word ↔ HL) ────────────────────────────────

        [Test]
        public void LHLD_LoadsHL_FromDirectAddress()
        {
            bus.Memory[0x2000] = 0x34;  // L
            bus.Memory[0x2001] = 0x12;  // H
            int cycles = LoadAndExecute(0x2A, 0x00, 0x20);
            Assert.That(HL, Is.EqualTo((ushort)0x1234));
            Assert.That(cycles, Is.EqualTo(16));
        }

        [Test]
        public void SHLD_StoresHL_ToDirectAddress()
        {
            HL = 0x1234;
            int cycles = LoadAndExecute(0x22, 0x00, 0x20);
            Assert.That(bus.Memory[0x2000], Is.EqualTo((byte)0x34));
            Assert.That(bus.Memory[0x2001], Is.EqualTo((byte)0x12));
            Assert.That(cycles, Is.EqualTo(16));
        }

        // ─── LDAX / STAX (indirect via BC / DE) ────────────────────────────

        [Test]
        public void LDAX_B_LoadsAccumulator_FromMemoryAtBC()
        {
            BC = 0x2000;
            bus.Memory[0x2000] = 0x99;
            int cycles = LoadAndExecute(0x0A);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x99));
            Assert.That(cycles, Is.EqualTo(7));
        }

        [Test]
        public void LDAX_D_LoadsAccumulator_FromMemoryAtDE()
        {
            DE = 0x2000;
            bus.Memory[0x2000] = 0x99;
            int cycles = LoadAndExecute(0x1A);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x99));
            Assert.That(cycles, Is.EqualTo(7));
        }

        [Test]
        public void STAX_B_StoresAccumulator_ToMemoryAtBC()
        {
            BC = 0x2000;
            cpu.Registers.A = 0x5A;
            int cycles = LoadAndExecute(0x02);
            Assert.That(bus.Memory[0x2000], Is.EqualTo((byte)0x5A));
            Assert.That(cycles, Is.EqualTo(7));
        }

        [Test]
        public void STAX_D_StoresAccumulator_ToMemoryAtDE()
        {
            DE = 0x2000;
            cpu.Registers.A = 0x5A;
            int cycles = LoadAndExecute(0x12);
            Assert.That(bus.Memory[0x2000], Is.EqualTo((byte)0x5A));
            Assert.That(cycles, Is.EqualTo(7));
        }

        // ─── XCHG / PCHL / SPHL ────────────────────────────────────────────

        [Test]
        public void XCHG_SwapsHL_WithDE()
        {
            HL = 0x1111;
            DE = 0x2222;
            int cycles = LoadAndExecute(0xEB);
            Assert.That(HL, Is.EqualTo((ushort)0x2222));
            Assert.That(DE, Is.EqualTo((ushort)0x1111));
            Assert.That(cycles, Is.EqualTo(4), "Intel, MCS-80/85 Family User's Manual, page 5-19");
        }

        [Test]
        public void PCHL_JumpsToHL()
        {
            HL = 0x8000;
            int cycles = LoadAndExecute(0xE9);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x8000));
            Assert.That(cycles, Is.EqualTo(5));
        }

        [Test]
        public void SPHL_CopiesHL_ToSP()
        {
            HL = 0xABCD;
            int cycles = LoadAndExecute(0xF9);
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xABCD));
            Assert.That(cycles, Is.EqualTo(5));
        }
    }
}
