//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The index scaling trap, bit 0 of S2 (ND-05.009.4, 6.5.3.2; trap board 5109, sheet 6).
    /// </summary>
    [TestFixture]
    public sealed class IndexScalingTrapTests
    {
        private const uint Local = 0x2000;
        private const uint IndexScalingError = 1u << 0;
        private const int TrapEntry = 0x197;                // 000627B
        private const int PRestored = 0x123F;               // 011077B, the word after P is put back

        // Address codes: B.8, B.0(R3) with a byte displacement, R1, and the DESC prefix with R4.
        private const byte M8 = 0x42;
        private const byte Indexed = 0xD6;
        private const byte R1 = 0xD0;
        private const byte Desc4 = 0xF3;

        /// <summary>The trap comes before anything is read or stored, with P at the instruction.</summary>
        /// <param name="code">The instruction.</param>
        /// <param name="index">R3.</param>
        [TestCase(new byte[] { 0x0C, Indexed, 0x00 }, 0x40000000u, Description = "W1 := B.0(R3), TST24 of the hardware test program (ND-30.013.02, 14.4.22)")]
        [TestCase(new byte[] { 0x0C, Indexed, 0x00 }, 0x20000000u, Description = "the smallest index that does not fit")]
        [TestCase(new byte[] { 0x08, Indexed, 0x00 }, 0x40000000u, Description = "H1 := B.0(R3)")]
        [TestCase(new byte[] { 0x14, Indexed, 0x00 }, 0x10000000u, Description = "D1 := B.0(R3)")]
        [TestCase(new byte[] { 0x20, Indexed, 0x00 }, 0x40000000u, Description = "W1 =: B.0(R3)")]
        [TestCase(new byte[] { 0xFD, 0x3C, Indexed, 0x00 }, 0x40000000u, Description = "the address")]
        [TestCase(new byte[] { 0x04, Desc4, Indexed, 0x00 }, 0x10000000u, Description = "BY1 := DESC(B.0(R3))(R4), an array of descriptors")]
        [TestCase(new byte[] { 0x53, Indexed, 0x00, R1 }, 0x40000000u, Description = "ADD2, the first operand")]
        [TestCase(new byte[] { 0x53, M8, Indexed, 0x00 }, 0x40000000u, Description = "ADD2, the second operand")]
        [TestCase(new byte[] { 0x53, R1, Indexed, 0x00 }, 0x40000000u, Description = "ADD2 to R1, the second operand")]
        [TestCase(new byte[] { 0x1A, M8, Indexed, 0x00 }, 0x40000000u, Description = "MOVE, the destination")]
        [TestCase(new byte[] { 0xFC, 0x69, M8, M8, Indexed, 0x00 }, 0x40000000u, Description = "ADD3, the third operand")]
        public void Traps_AndNothingIsStored(byte[] code, uint index)
        {
            bool trapped = false;
            bool restored = false;
            uint status = 0;
            uint p = 0;
            uint register = 0;
            uint cell = 0;
            CpuND500UC? engine = null;
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = 0x0BAD0001;
            seed.X[2] = index;
            try
            {
                OracleRunner.RunMicroOnly(code, seed, [new OracleRunner.MemCell(Local + 8, 4, 0x11223344)], null, out _,
                    microSetup: cpu => engine = cpu,
                    microPerTick: cpu =>
                    {
                        if (!trapped && cpu.ExecCount[TrapEntry] != 0)
                        {
                            trapped = true;
                            status = cpu.Regs.S2;
                            register = cpu.Regs.X[0];
                            cell = cpu.Memory!.Read(Local + 8, 4);
                        }

                        // When the stopped word has PRF,EOP, P moves although the word is stopped (PEOP in the trap information), and the
                        // trap routine puts P back from saved P (011072B to 011076B).
                        if (!restored && cpu.ExecCount[PRestored] != 0)
                        {
                            restored = true;
                            p = cpu.Regs.P;
                        }
                    });
            }
            catch (Exception) when (trapped)
            {
                // The trap has no handler in this set-up: the instruction never ends, or the trap routine
                // reports to the ND-100, which is not there.
            }

            Assert.That(engine!.Prefetch.Board.InstructionsTaken, Is.GreaterThan(0), "instructions on the prefetch board");
            Assert.That((trapped, status & 0xFFu, p), Is.EqualTo((true, IndexScalingError, OracleRunner.Program)));
            Assert.That((register, cell), Is.EqualTo((0x0BAD0001u, 0x11223344u)));
        }
    }
}
