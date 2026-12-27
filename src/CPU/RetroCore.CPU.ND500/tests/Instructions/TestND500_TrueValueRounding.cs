//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// The owner's decisions of 2026-11-24, run through the real decoder:
    /// (1) INTR (ND-05.009.4 10.35) and WCONR, BYCONR, HCONR (15.3) say "The result is rounded";
    /// the rule is 7.2.7 applied at the integer position ("if G=1 and (St=1 or L=1) then add one"),
    /// worked on the magnitude, so 0.5 gives 0, 1.5 gives 2, 2.5 gives 2, -1.5 gives -2.
    /// (2) The mathematical functions of chapter 12 give the true value rounded once by 7.2.7.
    /// </summary>
    /// <remarks>
    /// Every expected math value comes from <c>tools/nd500_true_value.py</c> (Python decimal at
    /// 200 digits, the "near" column), not from either emulator. Operands are encoded with the
    /// ABSOLUTE address code 0C4H aa aa aa aa; opcodes are the n = 1 codes of each section.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Float")]
    [Category("Instructions")]
    public class TestND500_TrueValueRounding
    {
        private const uint CodeAddress = 0x1000;
        private const uint Arg1Address = 0x8000;
        private const uint Arg2Address = 0x8010;

        // ---- (1) rounding to a whole number ----------------------------------------------------

        /// <summary>F1 INTR (0FE68H), 10.35: the rounded integer part, in float format, into F1.</summary>
        [TestCase(0x40000000u, 0x00000000u, TestName = "F_INTR_0_5_gives_0")]
        [TestCase(0x40600000u, 0x40800000u, TestName = "F_INTR_1_5_gives_2")]
        [TestCase(0x40900000u, 0x40800000u, TestName = "F_INTR_2_5_gives_2")]
        [TestCase(0x40B00000u, 0x40C00000u, TestName = "F_INTR_3_5_gives_4")]
        [TestCase(0x40880000u, 0x40800000u, TestName = "F_INTR_2_25_gives_2")]
        [TestCase(0x40200000u, 0x40400000u, TestName = "F_INTR_0_75_gives_1")]
        [TestCase(0xC0000000u, 0x00000000u, TestName = "F_INTR_minus_0_5_gives_0")]
        [TestCase(0xC0600000u, 0xC0800000u, TestName = "F_INTR_minus_1_5_gives_minus_2")]
        [TestCase(0xC0900000u, 0xC0800000u, TestName = "F_INTR_minus_2_5_gives_minus_2")]
        public void F_Intr(uint x, uint expected)
        {
            Run(0xFE68, false, x, 0, false, out ulong a1, out _, out bool z, out bool s);
            Assert.That((uint)a1, Is.EqualTo(expected), $"F1 = {(uint)a1:X8}");
            Assert.That(z, Is.EqualTo(expected == 0), "Z");
            Assert.That(s, Is.EqualTo((expected & 0x80000000u) != 0), "S");
        }

        /// <summary>D1 INTR (0FE6CH): the same rule on the 55-bit format.</summary>
        [TestCase(0x4000000000000000ul, 0x0000000000000000ul, TestName = "D_INTR_0_5_gives_0")]
        [TestCase(0x4090000000000000ul, 0x4080000000000000ul, TestName = "D_INTR_2_5_gives_2")]
        [TestCase(0xC060000000000000ul, 0xC080000000000000ul, TestName = "D_INTR_minus_1_5_gives_minus_2")]
        [TestCase(0x4090000000000001ul, 0x40A0000000000000ul, TestName = "D_INTR_just_above_2_5_gives_3")]
        public void D_Intr(ulong x, ulong expected)
        {
            Run(0xFE6C, false, x, 0, true, out ulong a1, out _, out bool z, out _);
            Assert.That(a1, Is.EqualTo(expected), $"D1 = {a1:X16}");
            Assert.That(z, Is.EqualTo(expected == 0), "Z");
        }

        /// <summary>F WCONR (0FE74H), F HCONR (0FE72H), F BYCONR (0FE70H), 15.3, into a memory operand.</summary>
        [TestCase(0xFE74, 4, 0x40000000u, 0L, TestName = "F_WCONR_0_5_gives_0")]
        [TestCase(0xFE74, 4, 0x40600000u, 2L, TestName = "F_WCONR_1_5_gives_2")]
        [TestCase(0xFE74, 4, 0x40900000u, 2L, TestName = "F_WCONR_2_5_gives_2")]
        [TestCase(0xFE74, 4, 0x40700000u, 2L, TestName = "F_WCONR_1_75_gives_2")]
        [TestCase(0xFE74, 4, 0xC0600000u, -2L, TestName = "F_WCONR_minus_1_5_gives_minus_2")]
        [TestCase(0xFE74, 4, 0xC0900000u, -2L, TestName = "F_WCONR_minus_2_5_gives_minus_2")]
        [TestCase(0xFE72, 2, 0x40600000u, 2L, TestName = "F_HCONR_1_5_gives_2")]
        [TestCase(0xFE72, 2, 0x40900000u, 2L, TestName = "F_HCONR_2_5_gives_2")]
        [TestCase(0xFE70, 1, 0x40600000u, 2L, TestName = "F_BYCONR_1_5_gives_2")]
        [TestCase(0xFE70, 1, 0xC0B00000u, -4L, TestName = "F_BYCONR_minus_3_5_gives_minus_4")]
        public void F_Conr(int opcode, int bytes, uint x, long expected)
        {
            Run((ushort)opcode, true, x, 0, false, out _, out ulong dest, out bool z, out bool s);
            ulong mask = bytes == 8 ? ulong.MaxValue : (1ul << (8 * bytes)) - 1;
            ulong got = (dest >> (8 * (8 - bytes))) & mask;       // the destination is read back as 8 bytes, big-endian
            Assert.That(got, Is.EqualTo((ulong)expected & mask), $"dest = {got:X}");
            Assert.That(z, Is.EqualTo(expected == 0), "Z");
            Assert.That(s, Is.EqualTo(expected < 0), "S");
        }

        /// <summary>D WCONR (0FE75H): 2.5 gives 2, 3.5 gives 4.</summary>
        [TestCase(0x4090000000000000ul, 2L, TestName = "D_WCONR_2_5_gives_2")]
        [TestCase(0x40B0000000000000ul, 4L, TestName = "D_WCONR_3_5_gives_4")]
        [TestCase(0xC060000000000000ul, -2L, TestName = "D_WCONR_minus_1_5_gives_minus_2")]
        public void D_Wconr(ulong x, long expected)
        {
            Run(0xFE75, true, x, 0, true, out _, out ulong dest, out _, out _);
            Assert.That((uint)(dest >> 32), Is.EqualTo((uint)expected), $"dest = {(uint)(dest >> 32):X8}");
        }

        // ---- (2) the true value of the mathematical functions ---------------------------------

        /// <summary>
        /// F forms. The first eight rows are the cases the B30-style code got one last bit wrong
        /// (CORPUS-FAILURES.md R4 sixth pass, ATAN 100 and the held acos/atan 0.5 cases).
        /// </summary>
        [TestCase("ACOS", 0xFF64, 0x40000000u, 0x40430549u, TestName = "F_ACOS_0_5")]
        [TestCase("ATAN", 0xFF6C, 0x40000000u, 0x3FF6B19Cu, TestName = "F_ATAN_0_5")]
        [TestCase("ASIN", 0xFF5C, 0x401A7EFAu, 0x402482FBu, TestName = "F_ASIN_0_707")]
        [TestCase("EXP", 0xFF74, 0xC0400000u, 0x3FDE2D59u, TestName = "F_EXP_minus_1")]
        [TestCase("COS", 0xFF60, 0x40400000u, 0x400528A0u, TestName = "F_COS_1")]
        [TestCase("TAN", 0xFF68, 0x40030549u, 0x4009E69Du, TestName = "F_TAN_0_5236")]
        [TestCase("ALOG10", 0xFF80, 0x42BD0000u, 0x40A00000u, TestName = "F_ALOG10_1000")]
        [TestCase("ATAN", 0xFF6C, 0x41E40000u, 0x4063E418u, TestName = "F_ATAN_100")]
        [TestCase("ATAN", 0xFF6C, 0x41C80000u, 0x4063A463u, TestName = "F_ATAN_72")]
        [TestCase("SIN", 0xFF58, 0x40800000u, 0x403463DCu, TestName = "F_SIN_2")]
        [TestCase("ALOG", 0xFF78, 0x40800000u, 0x4018B90Cu, TestName = "F_ALOG_2")]
        [TestCase("ALOG2", 0xFF7C, 0x40600000u, 0x400AE00Du, TestName = "F_ALOG2_1_5")]
        public void F_Math_TrueValue(string name, int opcode, uint x, uint expected)
        {
            Run((ushort)opcode, false, x, 0, false, out ulong a1, out _, out _, out _);
            Assert.That((uint)a1, Is.EqualTo(expected), $"{name} F1 = {(uint)a1:X8}");
        }

        /// <summary>D forms (opcode = F opcode + 2CH), the 55-bit true value rounded by 7.2.7.</summary>
        [TestCase("ACOS", 0xFF90, 0x4000000000000000ul, 0x40430548E0B5CD96ul, TestName = "D_ACOS_0_5")]
        [TestCase("ATAN", 0xFF98, 0x4000000000000000ul, 0x3FF6B19C1586ED3Eul, TestName = "D_ATAN_0_5")]
        [TestCase("ASIN", 0xFF88, 0x401A7EFA00000000ul, 0x402482FAD727B980ul, TestName = "D_ASIN_0_707")]
        [TestCase("EXP", 0xFFA0, 0xC040000000000000ul, 0x3FDE2D58D8B3BCDFul, TestName = "D_EXP_minus_1")]
        [TestCase("COS", 0xFF8C, 0x4040000000000000ul, 0x400528A03ED41A2Eul, TestName = "D_COS_1")]
        [TestCase("TAN", 0xFF94, 0x4003054900000000ul, 0x4009E69D3FF90FAFul, TestName = "D_TAN_0_5236")]
        [TestCase("TAN", 0xFF94, 0x408D17B800000000ul, 0xC0331D648C67056Ful, TestName = "D_TAN_2_409")]
        [TestCase("TAN", 0xFF94, 0x402487ED5110B460ul, 0x403FFFFFFFFFFFFEul, TestName = "D_TAN_just_below_pi_4")]
        [TestCase("ALOG10", 0xFFAC, 0x42BD000000000000ul, 0x40A0000000000000ul, TestName = "D_ALOG10_1000")]
        [TestCase("ATAN", 0xFF98, 0x41C8000000000000ul, 0x4063A462D6FB8DB8ul, TestName = "D_ATAN_72")]
        [TestCase("SIN", 0xFF84, 0x4080000000000000ul, 0x403463DBAB46D117ul, TestName = "D_SIN_2")]
        [TestCase("ALOG", 0xFFA4, 0x4080000000000000ul, 0x4018B90BFBE8E7BDul, TestName = "D_ALOG_2")]
        [TestCase("ALOG2", 0xFFA8, 0x4060000000000000ul, 0x400AE00D1CFDEB44ul, TestName = "D_ALOG2_1_5")]
        public void D_Math_TrueValue(string name, int opcode, ulong x, ulong expected)
        {
            Run((ushort)opcode, false, x, 0, true, out ulong a1, out _, out _, out _);
            Assert.That(a1, Is.EqualTo(expected), $"{name} D1 = {a1:X16}");
        }

        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// One instruction: opcode, ABSOLUTE operand 1 (the source, at <see cref="Arg1Address"/>) and,
        /// when <paramref name="twoOperands"/>, ABSOLUTE operand 2 (a memory destination at
        /// <see cref="Arg2Address"/>, read back as 8 bytes big-endian into <paramref name="dest"/>).
        /// </summary>
        private static void Run(ushort opcode, bool twoOperands, ulong a1, ulong a2, bool isDouble,
            out ulong result, out ulong dest, out bool z, out bool s)
        {
            var mem = new GenericMachineMemory(512 * 1024);
            var cpu = new CpuND500(new Registers(), new SystemBusAdapter(mem));
            uint p = CodeAddress;
            mem.WriteMemory(p++, (byte)(opcode >> 8));
            mem.WriteMemory(p++, (byte)opcode);
            p = WriteAbsolute(mem, p, Arg1Address);
            if (twoOperands)
            {
                WriteAbsolute(mem, p, Arg2Address);
            }
            WriteValue(mem, Arg1Address, a1, isDouble ? 8 : 4);
            WriteValue(mem, Arg2Address, a2, 8);

            cpu.regs.PC = CodeAddress;
            long cycles = 0;
            do
            {
                cpu.ExecuteOneClockCycle(false);
                if (++cycles > 100000)
                {
                    Assert.Fail($"instruction did not finish, PC=0x{cpu.regs.PC:X8}");
                }
            }
            while (cpu.regs.Cycles > 0);

            result = isDouble ? ((ulong)cpu.regs.A1 << 32) | cpu.regs.E1 : cpu.regs.A1;
            dest = 0;
            for (int i = 0; i < 8; i++)
            {
                dest = (dest << 8) | mem.ReadMemory(Arg2Address + (uint)i);
            }
            z = cpu.regs.ST.Z;
            s = cpu.regs.ST.S;
        }

        private static uint WriteAbsolute(GenericMachineMemory mem, uint p, uint address)
        {
            mem.WriteMemory(p++, 0xC4);
            for (int i = 3; i >= 0; i--)
            {
                mem.WriteMemory(p++, (byte)(address >> (8 * i)));
            }
            return p;
        }

        private static void WriteValue(GenericMachineMemory mem, uint address, ulong v, int bytes)
        {
            for (int i = 0; i < bytes; i++)
            {
                mem.WriteMemory(address + (uint)i, (byte)(v >> (8 * (bytes - 1 - i))));
            }
        }
    }
}
