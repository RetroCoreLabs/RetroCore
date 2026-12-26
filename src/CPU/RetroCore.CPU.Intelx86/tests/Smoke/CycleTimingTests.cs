//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// End-to-end validation of the "good-enough" table-driven cycle-timing model.
// These assert that the CENTRAL opcode→slot→value path in Cpu8086.ExecuteOne
// (plus the effective-address surcharge and the group sub-op map) produces the
// published i8086 cycle counts — i.e. that the data tables and the central
// application are wired together correctly. See
// docs/cycle-timing-good-enough.md.
//
// NB: this validates against the published per-instruction EXECUTION-clock
// table (our chosen reference), NOT the dbalsom CYCL per-cycle bus traces —
// cycle-exact was deliberately dropped. So these are exact-against-the-table,
// not against the captured SST cycle spread.
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Smoke
{
    /// <summary>
    /// Validates the central good-enough timing path end-to-end against the
    /// published i8086 timing table for a representative set of operand forms: a no-modrm
    /// opcode, a register-form ModR/M opcode, a memory-form opcode (base + EA),
    /// and a Group-3 sub-op (MUL) whose cost depends on the ModR/M.reg field.
    /// </summary>
    [TestFixture]
    public class CycleTimingTests
    {
        /// <summary>
        /// Run one instruction encoded by <paramref name="bytes"/> at CS:IP=0
        /// and return the cycle count <see cref="Cpu8086.ExecuteOne"/> reports.
        /// </summary>
        /// <param name="bytes">The instruction bytes to place at CS:0000.</param>
        /// <returns>The cycle count returned by the single executed instruction.</returns>
        private static int RunOne(params byte[] bytes)
        {
            return RunOneLevel(CpuLevel.Intel8086, bytes);
        }

        /// <summary>
        /// Run one instruction at CS:IP=0 on a CPU of the given silicon level
        /// and return the cycle count reported.
        /// </summary>
        /// <param name="level">Silicon variant whose timing table to exercise.</param>
        /// <param name="bytes">The instruction bytes to place at CS:0000.</param>
        /// <returns>The cycle count returned by the single executed instruction.</returns>
        private static int RunOneLevel(CpuLevel level, params byte[] bytes)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x0000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x0000;
            // BX = 0x0100 so a [BX] memory operand resolves to a valid low cell.
            cpu.Registers.State.BX = 0x0100;
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[i] = bytes[i];
            }
            return cpu.ExecuteOne();
        }

        /// <summary>
        /// The cheap prefetch/instruction-fetch correction added once per
        /// instruction: <c>base + bytes * perByte</c> for the given level.
        /// Computed from the SAME public constants the core uses, so these
        /// tests stay valid when the constants are tuned.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <param name="bytes">Instruction length in bytes.</param>
        /// <returns>The fetch-cost cycles added to the EU cost.</returns>
        private static int Floor(CpuLevel level, int bytes)
        {
            return CycleTiming.CycleTables.PrefetchBaseFor(level)
                 + bytes * CycleTiming.CycleTables.PrefetchPerByteFor(level);
        }

        [Test]
        public void Nop_EuPlusFloor()
        {
            // 0x90 NOP (1 byte): EU cost 3 + fetch floor. 3 is what the 8086 Family User's
            // Manual (9800722-03) Table 2-21 page 2-62 prints and what a real 8086 measures;
            // this test said 2 until 2026-11-11.
            Assert.That(RunOne(0x90), Is.EqualTo(3 + Floor(CpuLevel.Intel8086, 1)));
        }

        [Test]
        public void AddRegReg_EuPlusFloor()
        {
            // ADD AX,AX (0x01 0xC0, 2 bytes): EU AluRR16 3 + floor.
            Assert.That(RunOne(0x01, 0xC0), Is.EqualTo(3 + Floor(CpuLevel.Intel8086, 2)));
        }

        [Test]
        public void AddRegMem_Base_Plus_Ea_Plus_Floor()
        {
            // ADD AX,[BX] (0x03 0x07, 2 bytes): EU AluRM16 9 + EA[BX] 5 + floor.
            Assert.That(RunOne(0x03, 0x07), Is.EqualTo(9 + 5 + Floor(CpuLevel.Intel8086, 2)));
        }

        [Test]
        public void MovRegImm16_EuPlusFloor()
        {
            // 0xB8 MOV AX,imm16 (3 bytes): EU MovRI16 4 + floor.
            Assert.That(RunOne(0xB8, 0x34, 0x12), Is.EqualTo(4 + Floor(CpuLevel.Intel8086, 3)));
        }

        [Test]
        public void IncReg16_EuPlusFloor()
        {
            // 0x40 INC AX (1 byte): EU IncDecR16 2 + floor.
            Assert.That(RunOne(0x40), Is.EqualTo(2 + Floor(CpuLevel.Intel8086, 1)));
        }

        [Test]
        public void MulReg8_GroupSubOp_EuPlusFloor()
        {
            // MUL BL (0xF6 0xE3, 2 bytes) group sub-op: EU MulR8 70 + floor.
            Assert.That(RunOne(0xF6, 0xE3), Is.EqualTo(70 + Floor(CpuLevel.Intel8086, 2)));
        }

        [Test]
        public void SegmentOverride_Adds_2_Plus_Floor()
        {
            // DS: (0x3E) prefix on ADD AX,[BX] (3 bytes): EU 9 + EA 5 +
            // override 2 + floor.
            Assert.That(RunOne(0x3E, 0x03, 0x07), Is.EqualTo(9 + 5 + 2 + Floor(CpuLevel.Intel8086, 3)));
        }

        // ── Per-CPU tables: the same opcode's EU cost differs by silicon ──
        // level (the floor differs too; both are pulled from the constants).

        [Test]
        public void AddRegReg_Eu_Differs_By_Cpu()
        {
            // ADD AX,AX (2 bytes), EU AluRR16: 8086=3, 80186=3, 80286=2.
            Assert.That(RunOneLevel(CpuLevel.Intel8086, 0x01, 0xC0), Is.EqualTo(3 + Floor(CpuLevel.Intel8086, 2)));
            Assert.That(RunOneLevel(CpuLevel.Intel80186, 0x01, 0xC0), Is.EqualTo(3 + Floor(CpuLevel.Intel80186, 2)));
            Assert.That(RunOneLevel(CpuLevel.Intel80286, 0x01, 0xC0), Is.EqualTo(2 + Floor(CpuLevel.Intel80286, 2)));
        }

        [Test]
        public void AddRegMem_Ea_Model_Differs_By_Cpu()
        {
            // ADD AX,[BX] (2 bytes): 8086 EU 9 + EA 5; 286 EU 7 + EA 0 (near-free).
            Assert.That(RunOneLevel(CpuLevel.Intel8086, 0x03, 0x07), Is.EqualTo(9 + 5 + Floor(CpuLevel.Intel8086, 2)));
            Assert.That(RunOneLevel(CpuLevel.Intel80286, 0x03, 0x07), Is.EqualTo(7 + 0 + Floor(CpuLevel.Intel80286, 2)));
        }

        [Test]
        public void MulReg8_Eu_Differs_By_Cpu()
        {
            // MUL BL (2 bytes) group sub-op EU MulR8: 8086=70, 80186=26, 80286=13.
            Assert.That(RunOneLevel(CpuLevel.Intel8086, 0xF6, 0xE3), Is.EqualTo(70 + Floor(CpuLevel.Intel8086, 2)));
            Assert.That(RunOneLevel(CpuLevel.Intel80186, 0xF6, 0xE3), Is.EqualTo(26 + Floor(CpuLevel.Intel80186, 2)));
            Assert.That(RunOneLevel(CpuLevel.Intel80286, 0xF6, 0xE3), Is.EqualTo(13 + Floor(CpuLevel.Intel80286, 2)));
        }
    }
}
