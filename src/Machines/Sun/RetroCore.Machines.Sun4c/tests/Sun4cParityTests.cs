//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Sun;
using RetroCore.CPU.SPARC;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// Main RAM parity, driven by real instructions the way the SS2 OpenBoot 2.9 PROM drives it.
    /// </summary>
    /// <remarks>
    /// The sequences are the PROM's own: the "Parity Test" (PROM 0xFFE88E18 on) stores a byte
    /// with T set, sets N, reads the byte and wants tt 9, PAR = E, N and the lane, SER = 0x08 and
    /// SEVAR = the byte's VA. The "33-bit SIMM Parity Test" (PROM 0xFFE8969C) does the same with
    /// a word and MER bit 0 set and wants PAR = 0x9F. The "Parity/Memory Control Registers Bit
    /// Test" (PROM 0xFFE88CA4) walks MER bits 1:0 at 0xF4000004.
    /// </remarks>
    [TestFixture]
    public class Sun4cParityTests
    {
        private const uint TrapBase = 0x0001_0000;
        private const uint TrapDataAccess = 0x09;

        private const uint PteValid = 1u << 31;
        private const uint PteWrite = 1u << 30;
        private const uint PteSystem = 1u << 29;
        private const int PteTypeShift = 26;

        private const uint RamVa = 0x0010_0000;      // a RAM page, PA 0x2000
        private const uint RamPa = 0x0000_2000;
        private const uint ParVa = 0x0010_1000;      // the parity register page, PA 0xF4000000 (type 1)

        private const int G1 = 1, G2 = 2, G3 = 3, G4 = 4;

        [TestCase(0, 0x91)]
        [TestCase(1, 0x92)]
        [TestCase(2, 0x94)]
        [TestCase(3, 0x98)]
        public void Ss2_ByteStoredWithInverseParity_TrapsOnReadWithItsLane(int offset, int expectedPar)
        {
            Sun4cMachine m = Boot(
                Sethi(ParVa, G1),
                Sethi(RamVa, G3),
                Mem(op3: 0x04, rd: 0, rs1: G3, simm13: 0),          // st %g0, [%g3]: good parity first
                Or(0x20, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 0),         // st %g2, [PAR]: T
                Or(0x52, G2),
                Mem(op3: 0x05, rd: G2, rs1: G3, simm13: offset),    // stb %g2, [%g3 + offset]: inverse parity
                Or(0x10, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 0),         // st %g2, [PAR]: N, T clear
                Mem(op3: 0x01, rd: G4, rs1: G3, simm13: offset));   // ldub [%g3 + offset], %g4

            Run(m, 10);

            AssertTrapped(m, TrapDataAccess);
            Assert.That(m.ParityRegister.Register, Is.EqualTo((byte)expectedPar), "PAR: E, N and the lane of the byte");
            Assert.That(m.MmuChip.ErrorRegisters.SyncError, Is.EqualTo(0x08u), "SER = MEMERR only");
            Assert.That(m.MmuChip.ErrorRegisters.SyncErrorVa, Is.EqualTo(RamVa + (uint)offset), "SEVAR = the byte VA");
        }

        [Test]
        public void Ss2_ReadWithParityCheckOff_DoesNotTrap()
        {
            Sun4cMachine m = Boot(
                Sethi(ParVa, G1),
                Sethi(RamVa, G3),
                Or(0x20, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 0),         // T
                Or(0x52, G2),
                Mem(op3: 0x05, rd: G2, rs1: G3, simm13: 0),         // stb with inverse parity
                Mem(op3: 0x04, rd: 0, rs1: G1, simm13: 0),          // PAR = 0: T and N clear
                Mem(op3: 0x01, rd: G4, rs1: G3, simm13: 0));        // ldub

            Run(m, 8);

            Assert.That(m.Sparc.State.PSR & CpuState.PSR_ET, Is.Not.EqualTo(0u), "no trap without N");
            Assert.That(m.Sparc.Registers.G4, Is.EqualTo(0x52u), "the data is read as stored");
            Assert.That(m.ParityRegister.Register, Is.EqualTo((byte)0));
        }

        [Test]
        public void Ss2_StoreWithTestOff_WritesGoodParityAgain()
        {
            Sun4cMachine m = Boot(
                Sethi(ParVa, G1),
                Sethi(RamVa, G3),
                Or(0x20, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 0),         // T
                Mem(op3: 0x05, rd: G2, rs1: G3, simm13: 2),         // stb: inverse parity on byte 2
                Mem(op3: 0x04, rd: 0, rs1: G1, simm13: 0),          // PAR = 0
                Mem(op3: 0x04, rd: 0, rs1: G3, simm13: 0),          // st %g0: good parity on all four
                Or(0x10, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 0),         // N
                Mem(op3: 0x00, rd: G4, rs1: G3, simm13: 0));        // ld

            Run(m, 10);

            Assert.That(m.Sparc.State.PSR & CpuState.PSR_ET, Is.Not.EqualTo(0u), "no trap after a clean store");
            Assert.That(m.ParityRegister.Register, Is.EqualTo(Sun4cParityRegister.PAR_CHECK));
            Assert.That(m.MmuChip.ErrorRegisters.SyncError, Is.EqualTo(0u));
        }

        [Test]
        public void Ss2_WordStoredInSimm33Mode_SetsAllFourLanes()
        {
            Sun4cMachine m = Boot(
                Sethi(ParVa, G1),
                Sethi(RamVa, G3),
                Or(0x01, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 4),         // st %g2, [MER]: 33-bit SIMM mode
                Mem(op3: 0x04, rd: 0, rs1: G3, simm13: 0),
                Or(0x20, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 0),         // T
                Or(0x111, G2),
                Mem(op3: 0x04, rd: G2, rs1: G3, simm13: 0),         // st: word with inverse parity
                Or(0x10, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 0),         // N
                Mem(op3: 0x00, rd: G4, rs1: G3, simm13: 0));        // ld

            Run(m, 12);

            AssertTrapped(m, TrapDataAccess);
            Assert.That(m.ParityRegister.Register, Is.EqualTo((byte)0x9F), "E, N and all four lanes");
            Assert.That(m.MmuChip.ErrorRegisters.SyncError, Is.EqualTo(0x08u));
            Assert.That(m.MmuChip.ErrorRegisters.SyncErrorVa, Is.EqualTo(RamVa));
        }

        [Test]
        public void Ss2_Simm33_ByteStore_Throws()
        {
            // The PROM only uses words in 33-bit SIMM mode; how a byte store writes the word's one
            // parity bit is not documented, so it must not pass quietly.
            Sun4cMachine m = Boot(
                Sethi(ParVa, G1),
                Sethi(RamVa, G3),
                Or(0x01, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 4),         // MER bit 0
                Or(0x20, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 0),         // T
                Mem(op3: 0x05, rd: G2, rs1: G3, simm13: 1));        // stb

            Run(m, 6);
            Assert.Throws<NotSupportedException>(() => m.Sparc.ExecuteOne());
        }

        [TestCase(0x02)]
        [TestCase(0x01)]
        public void Ss2_MemoryErrorRegister_HoldsEachBit(int bit)
        {
            Sun4cMachine m = Boot(
                Sethi(ParVa, G1),
                Or(bit, G2),
                Mem(op3: 0x04, rd: G2, rs1: G1, simm13: 4),         // st %g2, [MER]
                Mem(op3: 0x00, rd: G4, rs1: G1, simm13: 4),         // ld [MER], %g4
                Mem(op3: 0x04, rd: 0, rs1: G1, simm13: 4),          // st %g0, [MER]
                Mem(op3: 0x00, rd: G3, rs1: G1, simm13: 4));        // ld [MER], %g3

            Run(m, 6);

            Assert.That(m.Sparc.Registers.G4, Is.EqualTo((uint)bit));
            Assert.That(m.Sparc.Registers.G3, Is.EqualTo(0u));
            Assert.That(m.Sparc.State.PSR & CpuState.PSR_ET, Is.Not.EqualTo(0u), "no trap");
        }

        [Test]
        public void Ss1_HasNoMemoryErrorRegister_TheReadTimesOut()
        {
            // "SPARCstation-1 uses a single Parity Control Register" (Programmer's Model 4.2.1.5).
            Sun4cMachine m = Boot(Program(
                Sethi(ParVa, G1),
                Mem(op3: 0x00, rd: G4, rs1: G1, simm13: 4)), "ss1");

            Run(m, 2);

            AssertTrapped(m, TrapDataAccess);
            Assert.That(m.MmuChip.ErrorRegisters.SyncError & 0x20u, Is.EqualTo(0x20u), "SER timeout");
            Assert.That(Sun4cMachineConfig.ForVariant(Sun4cMachineVariant.SS1).HasMemoryErrorRegister, Is.False);
            Assert.That(Sun4cMachineConfig.ForVariant(Sun4cMachineVariant.SS2).HasMemoryErrorRegister, Is.True);
            Assert.That(Sun4cMachineConfig.ForVariant(Sun4cMachineVariant.IPX).HasMemoryErrorRegister, Is.True);
        }

        // ── Helpers ───────────────────────────────────────────────────────

        private static Sun4cMachine Boot(params uint[] program) => Boot(Program(program), "ss2");

        private static Sun4cMachine Boot(byte[] prom, string model)
        {
            Sun4cMachine m = new Sun4cMachine(model, prom);
            m.Reset();
            m.Sparc.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
            m.Sparc.State.TBR = TrapBase;
            m.Sparc.State.PC = 0;
            m.Sparc.State.NPC = 4;
            Map(m, RamVa, PteValid | PteWrite | PteSystem | (RamPa >> 12));
            Map(m, ParVa, PteValid | PteWrite | PteSystem | (1u << PteTypeShift) | (Sun4cParityRegister.DefaultBase >> 12));
            return m;
        }

        private static void Run(Sun4cMachine m, int instructions)
        {
            for (int i = 0; i < instructions; i++)
            {
                m.Sparc.ExecuteOne();
                if ((m.Sparc.State.PSR & CpuState.PSR_ET) == 0) return;   // trap entered
            }
        }

        private static byte[] Program(params uint[] words)
        {
            byte[] prom = new byte[256 * 1024];
            for (int i = 0; i < prom.Length; i++) prom[i] = 0xFF;
            for (int i = 0; i < words.Length; i++)
            {
                prom[i * 4] = (byte)(words[i] >> 24);
                prom[(i * 4) + 1] = (byte)(words[i] >> 16);
                prom[(i * 4) + 2] = (byte)(words[i] >> 8);
                prom[(i * 4) + 3] = (byte)words[i];
            }
            return prom;
        }

        /// <summary>
        /// Point the segment of <paramref name="va"/> in context 0 at PMEG 0 and write the PTE for the page.
        /// </summary>
        private static void Map(Sun4cMachine m, uint va, uint pte)
        {
            byte saved = m.MmuChip.Context;
            m.MmuChip.Context = 0;
            m.MmuChip.WriteSegmap(va, 0);
            m.MmuChip.WritePte(va, pte);
            m.MmuChip.Context = saved;
        }

        private static uint Sethi(uint value, int rd) => ((uint)rd << 25) | (4u << 22) | (value >> 10);

        // or %g0, imm, rd
        private static uint Or(int imm, int rd)
            => (2u << 30) | ((uint)rd << 25) | (0x02u << 19) | (1u << 13) | ((uint)imm & 0x1FFFu);

        private static uint Mem(int op3, int rd, int rs1, int simm13)
            => (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFFu);

        private static void AssertTrapped(Sun4cMachine m, uint expectedTt)
        {
            Assert.That(m.Sparc.State.PSR & CpuState.PSR_ET, Is.EqualTo(0u), "a trap must have been entered (ET = 0)");
            Assert.That((m.Sparc.State.TBR >> 4) & 0xFF, Is.EqualTo(expectedTt), "TBR.tt");
        }
    }
}
