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
    /// DAA, DAS, AAA and AAS against a table worked out from Intel's written steps: every AL value
    /// with CF and AF clear and set, for each processor level, and against results recorded from real chips.
    /// </summary>
    /// <remarks>
    /// <para>The steps are those of the Intel SDM Vol. 2A, instructions AAA, AAS, DAA and DAS, done here one
    /// by one as they are printed. Where the 8086 and 8088 do something else, the table says so and names the
    /// recorded data (SingleStepTests 8088 and 8086).</para>
    /// <para>OF after all four, and SF, ZF and PF after AAA and AAS, are undefined in the manuals. They are
    /// checked only for the processors that have been recorded: 8086, 8088, 80286 and 80386.</para>
    /// </remarks>
    [TestFixture]
    public class BcdManualTests
    {
        private const int CodeBase = 0x10000;
        private const byte Daa = 0x27;
        private const byte Das = 0x2F;
        private const byte Aaa = 0x37;
        private const byte Aas = 0x3F;

        // FLAGS bits, from the 8086 Family User's Manual.
        private const int FlagCarry = 0x0001;
        private const int FlagParity = 0x0004;
        private const int FlagAuxiliary = 0x0010;
        private const int FlagZero = 0x0040;
        private const int FlagSign = 0x0080;
        private const int FlagOverflow = 0x0800;
        private const int AllSix = FlagCarry | FlagParity | FlagAuxiliary | FlagZero | FlagSign | FlagOverflow;

        /// <summary>
        /// AH values for the whole-AX checks: both ends, where a count up or down wraps, and one in between.
        /// </summary>
        private static readonly byte[] s_highBytes = { 0x00, 0x01, 0x12, 0xFE, 0xFF };

        /// <summary>
        /// What the instruction must leave behind.
        /// </summary>
        private struct Expected
        {
            public int Ax;
            public int Flags;
        }

        // ── All inputs ───────────────────────────────────────────────────

        /// <summary>
        /// All 256 AL values, CF and AF clear and set, five AH values: AX and the flags the manual defines.
        /// </summary>
        [Test]
        public void EveryInput_GivesWhatTheStepsGive(
            [Values(CpuLevel.Intel8086, CpuLevel.Intel8088, CpuLevel.Intel80186, CpuLevel.Intel80286,
                CpuLevel.Intel80386, CpuLevel.Intel80486, CpuLevel.Intel80486DX)] CpuLevel level,
            [Values(Daa, Das, Aaa, Aas)] byte opcode)
        {
            // DAA and DAS define all but OF; AAA and AAS define only AF and CF.
            int defined = opcode == Daa || opcode == Das ? AllSix & ~FlagOverflow : FlagCarry | FlagAuxiliary;
            CheckEveryInput(level, opcode, defined);
        }

        /// <summary>
        /// The same inputs, with the flags the manual leaves undefined, for the processors that were recorded.
        /// </summary>
        [Test]
        public void EveryInput_UndefinedFlagsAreThoseOfTheByteAddition(
            [Values(CpuLevel.Intel8086, CpuLevel.Intel8088, CpuLevel.Intel80286, CpuLevel.Intel80386)] CpuLevel level,
            [Values(Daa, Das, Aaa, Aas)] byte opcode)
        {
            CheckEveryInput(level, opcode, AllSix);
        }

        // ── What the instructions are for ────────────────────────────────

        /// <summary>
        /// ADD and then DAA on every pair of two-digit decimal numbers gives the decimal sum, with CF as the hundreds.
        /// </summary>
        [Test]
        public void AddThenDaa_AddsDecimalNumbers([Values(CpuLevel.Intel8086, CpuLevel.Intel80286)] CpuLevel level)
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(level);
            bus.Memory[CodeBase] = 0x00;        // ADD AL, BL
            bus.Memory[CodeBase + 1] = 0xD8;
            bus.Memory[CodeBase + 2] = Daa;
            for (int a = 0; a < 100; a++)
            {
                for (int b = 0; b < 100; b++)
                {
                    RunTwo(cpu, Packed(a), Packed(b));
                    int sum = a + b;
                    Assert.That((int)cpu.Registers.AL, Is.EqualTo(Packed(sum % 100)), $"{a} + {b}");
                    Assert.That(cpu.Registers.CF, Is.EqualTo(sum > 99), $"CF of {a} + {b}");
                }
            }
        }

        /// <summary>
        /// SUB and then DAS on every pair of two-digit decimal numbers gives the decimal difference, with CF as the borrow.
        /// </summary>
        [Test]
        public void SubThenDas_SubtractsDecimalNumbers([Values(CpuLevel.Intel8086, CpuLevel.Intel80286)] CpuLevel level)
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(level);
            bus.Memory[CodeBase] = 0x28;        // SUB AL, BL
            bus.Memory[CodeBase + 1] = 0xD8;
            bus.Memory[CodeBase + 2] = Das;
            for (int a = 0; a < 100; a++)
            {
                for (int b = 0; b < 100; b++)
                {
                    RunTwo(cpu, Packed(a), Packed(b));
                    Assert.That((int)cpu.Registers.AL, Is.EqualTo(Packed((a - b + 100) % 100)), $"{a} - {b}");
                    Assert.That(cpu.Registers.CF, Is.EqualTo(a < b), $"CF of {a} - {b}");
                }
            }
        }

        /// <summary>
        /// ADD then AAA, and SUB then AAS, on every pair of digits: one digit in AL, the carry or borrow in AH and CF.
        /// </summary>
        [Test]
        public void AsciiAdjust_WorksOnEveryPairOfDigits([Values(CpuLevel.Intel8086, CpuLevel.Intel80286)] CpuLevel level)
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(level);
            bus.Memory[CodeBase + 1] = 0xD8;
            for (int a = 0; a < 10; a++)
            {
                for (int b = 0; b < 10; b++)
                {
                    bus.Memory[CodeBase] = 0x00;        // ADD AL, BL
                    bus.Memory[CodeBase + 2] = Aaa;
                    RunTwo(cpu, 0x0500 | a, b);
                    Assert.That((int)cpu.Registers.AX, Is.EqualTo(0x0500 + (((a + b) / 10) << 8) + ((a + b) % 10)), $"{a} + {b}");
                    Assert.That(cpu.Registers.CF, Is.EqualTo(a + b > 9), $"CF of {a} + {b}");

                    bus.Memory[CodeBase] = 0x28;        // SUB AL, BL
                    bus.Memory[CodeBase + 2] = Aas;
                    RunTwo(cpu, 0x0500 | a, b);
                    Assert.That((int)cpu.Registers.AX, Is.EqualTo(0x0500 - (a < b ? 0x0100 : 0) + ((a - b + 10) % 10)), $"{a} - {b}");
                    Assert.That(cpu.Registers.CF, Is.EqualTo(a < b), $"CF of {a} - {b}");
                }
            }
        }

        // ── Recorded from real chips ─────────────────────────────────────

        /// <summary>
        /// Single results recorded from real chips: AX, CF and AF before, AX and the six result flags after.
        /// </summary>
        /// <remarks>
        /// From SingleStepTests 8088 (v2), 80286 (v1_real_mode) and 80386 (v1_ex_real_mode); the file is the
        /// opcode, and "case" in the test name is the place in that file, counted from 0. Chosen where the
        /// processors differ from each other, and where OF is set.
        /// </remarks>
        [TestCase(CpuLevel.Intel8088, 0x27, 0x949A, false, true, 0x94A0, 0x0094, TestName = "Recorded_DAA_Intel8088_case518")]
        [TestCase(CpuLevel.Intel8088, 0x27, 0x989B, false, true, 0x98A1, 0x0090, TestName = "Recorded_DAA_Intel8088_case1035")]
        [TestCase(CpuLevel.Intel8088, 0x27, 0x3C9C, false, true, 0x3CA2, 0x0090, TestName = "Recorded_DAA_Intel8088_case1172")]
        [TestCase(CpuLevel.Intel8088, 0x27, 0x451A, true, false, 0x4580, 0x0891, TestName = "Recorded_DAA_Intel8088_case67")]
        [TestCase(CpuLevel.Intel8088, 0x27, 0xDC03, false, false, 0xDC03, 0x0004, TestName = "Recorded_DAA_Intel8088_case894")]
        [TestCase(CpuLevel.Intel80286, 0x27, 0xDC9A, false, true, 0xDC00, 0x0055, TestName = "Recorded_DAA_Intel80286_case81")]
        [TestCase(CpuLevel.Intel80286, 0x27, 0xFE9B, false, true, 0xFE01, 0x0011, TestName = "Recorded_DAA_Intel80286_case789")]
        [TestCase(CpuLevel.Intel80286, 0x27, 0xE69C, false, true, 0xE602, 0x0011, TestName = "Recorded_DAA_Intel80286_case3119")]
        [TestCase(CpuLevel.Intel80286, 0x27, 0xDC1A, true, false, 0xDC80, 0x0891, TestName = "Recorded_DAA_Intel80286_case1036")]
        [TestCase(CpuLevel.Intel80286, 0x27, 0x9303, false, false, 0x9303, 0x0004, TestName = "Recorded_DAA_Intel80286_case2646")]
        [TestCase(CpuLevel.Intel80386, 0x27, 0x249A, false, true, 0x2400, 0x0055, TestName = "Recorded_DAA_Intel80386_case683")]
        [TestCase(CpuLevel.Intel80386, 0x27, 0xFE9B, false, true, 0xFE01, 0x0011, TestName = "Recorded_DAA_Intel80386_case1129")]
        [TestCase(CpuLevel.Intel80386, 0x27, 0xB09C, false, true, 0xB002, 0x0011, TestName = "Recorded_DAA_Intel80386_case2290")]
        [TestCase(CpuLevel.Intel80386, 0x27, 0xCF1A, true, true, 0xCF80, 0x0891, TestName = "Recorded_DAA_Intel80386_case2479")]
        [TestCase(CpuLevel.Intel80386, 0x27, 0x8B03, false, false, 0x8B03, 0x0004, TestName = "Recorded_DAA_Intel80386_case2359")]
        [TestCase(CpuLevel.Intel8088, 0x2F, 0x7300, false, true, 0x73FA, 0x0094, TestName = "Recorded_DAS_Intel8088_case1751")]
        [TestCase(CpuLevel.Intel8088, 0x2F, 0xEA01, false, true, 0xEAFB, 0x0090, TestName = "Recorded_DAS_Intel8088_case15")]
        [TestCase(CpuLevel.Intel8088, 0x2F, 0x5802, false, true, 0x58FC, 0x0094, TestName = "Recorded_DAS_Intel8088_case40")]
        [TestCase(CpuLevel.Intel8088, 0x2F, 0x1780, false, true, 0x177A, 0x0810, TestName = "Recorded_DAS_Intel8088_case4328")]
        [TestCase(CpuLevel.Intel8088, 0x2F, 0x9103, false, false, 0x9103, 0x0004, TestName = "Recorded_DAS_Intel8088_case78")]
        [TestCase(CpuLevel.Intel80286, 0x2F, 0x0000, false, true, 0x00FA, 0x0095, TestName = "Recorded_DAS_Intel80286_case46")]
        [TestCase(CpuLevel.Intel80286, 0x2F, 0x0001, false, true, 0x00FB, 0x0091, TestName = "Recorded_DAS_Intel80286_case1418")]
        [TestCase(CpuLevel.Intel80286, 0x2F, 0x1F02, false, true, 0x1FFC, 0x0095, TestName = "Recorded_DAS_Intel80286_case2625")]
        [TestCase(CpuLevel.Intel80286, 0x2F, 0x3D80, false, true, 0x3D7A, 0x0810, TestName = "Recorded_DAS_Intel80286_case323")]
        [TestCase(CpuLevel.Intel80286, 0x2F, 0x9303, false, false, 0x9303, 0x0004, TestName = "Recorded_DAS_Intel80286_case2582")]
        [TestCase(CpuLevel.Intel80386, 0x2F, 0x0000, false, true, 0x00FA, 0x0095, TestName = "Recorded_DAS_Intel80386_case42")]
        [TestCase(CpuLevel.Intel80386, 0x2F, 0x0001, false, true, 0x00FB, 0x0091, TestName = "Recorded_DAS_Intel80386_case14")]
        [TestCase(CpuLevel.Intel80386, 0x2F, 0x0002, false, true, 0x00FC, 0x0095, TestName = "Recorded_DAS_Intel80386_case559")]
        [TestCase(CpuLevel.Intel80386, 0x2F, 0x8080, false, true, 0x807A, 0x0810, TestName = "Recorded_DAS_Intel80386_case124")]
        [TestCase(CpuLevel.Intel80386, 0x2F, 0x8B03, false, false, 0x8B03, 0x0004, TestName = "Recorded_DAS_Intel80386_case2423")]
        [TestCase(CpuLevel.Intel8088, 0x37, 0x02FA, true, false, 0x0300, 0x0055, TestName = "Recorded_AAA_Intel8088_case2986")]
        [TestCase(CpuLevel.Intel8088, 0x37, 0x03FB, true, false, 0x0401, 0x0011, TestName = "Recorded_AAA_Intel8088_case442")]
        [TestCase(CpuLevel.Intel8088, 0x37, 0x0AFA, false, false, 0x0B00, 0x0055, TestName = "Recorded_AAA_Intel8088_case9952")]
        [TestCase(CpuLevel.Intel8088, 0x37, 0x007B, true, false, 0x0101, 0x0895, TestName = "Recorded_AAA_Intel8088_case5996")]
        [TestCase(CpuLevel.Intel8088, 0x37, 0x0086, false, false, 0x0006, 0x0080, TestName = "Recorded_AAA_Intel8088_case403")]
        [TestCase(CpuLevel.Intel80286, 0x37, 0x01FF, true, false, 0x0305, 0x0015, TestName = "Recorded_AAA_Intel80286_case1660")]
        [TestCase(CpuLevel.Intel80286, 0x37, 0x02FA, true, false, 0x0400, 0x0055, TestName = "Recorded_AAA_Intel80286_case651")]
        [TestCase(CpuLevel.Intel80286, 0x37, 0x04FF, true, false, 0x0605, 0x0015, TestName = "Recorded_AAA_Intel80286_case4610")]
        [TestCase(CpuLevel.Intel80286, 0x37, 0x007A, false, false, 0x0100, 0x0891, TestName = "Recorded_AAA_Intel80286_case3117")]
        [TestCase(CpuLevel.Intel80286, 0x37, 0x0005, false, false, 0x0005, 0x0004, TestName = "Recorded_AAA_Intel80286_case1876")]
        [TestCase(CpuLevel.Intel80386, 0x37, 0x00FE, false, false, 0x0204, 0x0011, TestName = "Recorded_AAA_Intel80386_case186")]
        [TestCase(CpuLevel.Intel80386, 0x37, 0x00FE, true, false, 0x0204, 0x0011, TestName = "Recorded_AAA_Intel80386_case1115")]
        [TestCase(CpuLevel.Intel80386, 0x37, 0x00FF, false, false, 0x0205, 0x0015, TestName = "Recorded_AAA_Intel80386_case1765")]
        [TestCase(CpuLevel.Intel80386, 0x37, 0x007F, false, true, 0x0105, 0x0891, TestName = "Recorded_AAA_Intel80386_case2385")]
        [TestCase(CpuLevel.Intel80386, 0x37, 0x0001, true, false, 0x0001, 0x0000, TestName = "Recorded_AAA_Intel80386_case71")]
        [TestCase(CpuLevel.Intel8088, 0x3F, 0x0105, false, true, 0x000F, 0x0095, TestName = "Recorded_AAS_Intel8088_case484")]
        [TestCase(CpuLevel.Intel8088, 0x3F, 0x0203, false, true, 0x010D, 0x0091, TestName = "Recorded_AAS_Intel8088_case5708")]
        [TestCase(CpuLevel.Intel8088, 0x3F, 0x0401, false, true, 0x030B, 0x0091, TestName = "Recorded_AAS_Intel8088_case4243")]
        [TestCase(CpuLevel.Intel8088, 0x3F, 0x0085, false, true, 0xFF0F, 0x0811, TestName = "Recorded_AAS_Intel8088_case9693")]
        [TestCase(CpuLevel.Intel8088, 0x3F, 0x0042, false, false, 0x0002, 0x0004, TestName = "Recorded_AAS_Intel8088_case2754")]
        [TestCase(CpuLevel.Intel80286, 0x3F, 0x0000, false, true, 0xFE0A, 0x0095, TestName = "Recorded_AAS_Intel80286_case80")]
        [TestCase(CpuLevel.Intel80286, 0x3F, 0x0000, true, true, 0xFE0A, 0x0095, TestName = "Recorded_AAS_Intel80286_case53")]
        [TestCase(CpuLevel.Intel80286, 0x3F, 0x0001, false, true, 0xFE0B, 0x0091, TestName = "Recorded_AAS_Intel80286_case1290")]
        [TestCase(CpuLevel.Intel80286, 0x3F, 0x0081, false, true, 0xFF0B, 0x0815, TestName = "Recorded_AAS_Intel80286_case1844")]
        [TestCase(CpuLevel.Intel80286, 0x3F, 0x0005, false, false, 0x0005, 0x0004, TestName = "Recorded_AAS_Intel80286_case1812")]
        [TestCase(CpuLevel.Intel80386, 0x3F, 0x0000, false, true, 0xFE0A, 0x0095, TestName = "Recorded_AAS_Intel80386_case80")]
        [TestCase(CpuLevel.Intel80386, 0x3F, 0x0000, true, true, 0xFE0A, 0x0095, TestName = "Recorded_AAS_Intel80386_case53")]
        [TestCase(CpuLevel.Intel80386, 0x3F, 0x0001, false, true, 0xFE0B, 0x0091, TestName = "Recorded_AAS_Intel80386_case142")]
        [TestCase(CpuLevel.Intel80386, 0x3F, 0x0080, true, true, 0xFF0A, 0x0811, TestName = "Recorded_AAS_Intel80386_case591")]
        [TestCase(CpuLevel.Intel80386, 0x3F, 0x0001, true, false, 0x0001, 0x0000, TestName = "Recorded_AAS_Intel80386_case7")]
        public void RecordedResult(CpuLevel level, int opcode, int ax, bool cf, bool af, int axAfter, int flagsAfter)
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(level);
            bus.Memory[CodeBase] = (byte)opcode;
            RunOne(cpu, ax, cf, af);
            Assert.That((int)cpu.Registers.AX, Is.EqualTo(axAfter), "AX");
            Assert.That(ResultFlags(cpu), Is.EqualTo(flagsAfter), "flags");
        }

        // ── Everything else stays as it was ──────────────────────────────

        /// <summary>
        /// Only AX and the six result flags change: not the top half of EAX, the other registers, TF, IF, DF or memory.
        /// </summary>
        [Test]
        public void NothingElseChanges([Values(Daa, Das, Aaa, Aas)] byte opcode)
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(CpuLevel.Intel80386);
            bus.Memory[CodeBase] = opcode;
            cpu.Registers.State.EAX = 0xABCD12FF;
            cpu.Registers.State.EBX = 0x11111111;
            cpu.Registers.State.ECX = 0x22222222;
            cpu.Registers.State.EDX = 0x33333333;
            cpu.Registers.State.DF = true;
            cpu.Registers.State.IF = true;
            byte[] before = (byte[])bus.Memory.Clone();

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX >> 16, Is.EqualTo(0xABCDu));
            Assert.That(cpu.Registers.State.EBX, Is.EqualTo(0x11111111u));
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0x22222222u));
            Assert.That(cpu.Registers.State.EDX, Is.EqualTo(0x33333333u));
            Assert.That(cpu.Registers.State.DF, Is.True);
            Assert.That(cpu.Registers.State.IF, Is.True);
            Assert.That(cpu.Registers.State.TF, Is.False);
            Assert.That((int)cpu.Registers.IP, Is.EqualTo(1));
            Assert.That(bus.Memory.AsSpan().SequenceEqual(before), Is.True, "memory");
        }

        // ── The table, step by step ──────────────────────────────────────

        private static Expected Steps(CpuLevel level, int opcode, int ax, bool cf, bool af)
        {
            bool from286 = level >= CpuLevel.Intel80286;
            return opcode == Daa || opcode == Das
                ? DecimalSteps(from286, opcode == Das, ax, cf, af)
                : AsciiSteps(from286, opcode == Aas, ax, af);
        }

        /// <summary>
        /// SDM Vol. 2A, "DAA" and "DAS", Operation.
        /// </summary>
        private static Expected DecimalSteps(bool from286, bool subtract, int ax, bool cf, bool af)
        {
            int oldAl = ax & 0xFF;              // old_AL := AL
            bool oldCf = cf;                    // old_CF := CF
            bool oldAf = af;
            int al = oldAl;
            int taken = 0;                      // the whole correction, for OF
            cf = false;                         // CF := 0

            if ((al & 0x0F) > 9 || af)
            {
                int wide = subtract ? al - 6 : al + 6;
                al = wide & 0xFF;
                taken += 6;
                cf = oldCf || wide < 0 || wide > 0xFF;
                // 8086 and 8088: the borrow of the low digit does not reach CF (SingleStepTests 8088, file 2F).
                if (!from286) cf = false;
                af = true;
            }
            else
            {
                af = false;
            }

            bool high = oldAl > 0x99 || oldCf;
            // 8086 and 8088: AL = 9AH-9FH with AF set is left alone (SingleStepTests 8088, files 27 and 2F).
            if (!from286 && oldAf && !oldCf && oldAl >= 0x9A && oldAl <= 0x9F) high = false;
            if (high)
            {
                al = (subtract ? al - 0x60 : al + 0x60) & 0xFF;
                taken += 0x60;
                cf = true;
            }
            else if (!subtract)
            {
                cf = false;                     // only the steps of DAA have this ELSE
            }

            return Result((ax & 0xFF00) | al, al, cf, af, oldAl, subtract ? -taken : taken);
        }

        /// <summary>
        /// SDM Vol. 2A, "AAA" and "AAS", Operation; for the 8086 the 80C186XL User's Manual, table C-4.
        /// </summary>
        private static Expected AsciiSteps(bool from286, bool subtract, int ax, bool af)
        {
            int oldAl = ax & 0xFF;
            int sign = subtract ? -1 : 1;
            bool adjust = (oldAl & 0x0F) > 9 || af;
            int alBeforeMask = oldAl;
            if (adjust)
            {
                alBeforeMask = (oldAl + 6 * sign) & 0xFF;
                if (from286)
                {
                    ax = (ax + 0x106 * sign) & 0xFFFF;              // AX := AX + 106H, or AX - 6 and AH - 1
                }
                else
                {
                    int ah = ((ax >> 8) + sign) & 0xFF;             // AL and AH each on its own
                    ax = (ah << 8) | alBeforeMask;
                }
            }

            return Result(ax & 0xFF0F, alBeforeMask, adjust, adjust, oldAl, adjust ? 6 * sign : 0);
        }

        /// <summary>
        /// Puts AX and the flags together. OF: the signed sum of the old AL and the correction does not fit in a byte.
        /// </summary>
        private static Expected Result(int ax, int flagByte, bool cf, bool af, int oldAl, int correction)
        {
            int signedSum = (sbyte)oldAl + correction;
            int ones = 0;
            for (int bit = 0; bit < 8; bit++) ones += (flagByte >> bit) & 1;

            int flags = 0;
            if (cf) flags |= FlagCarry;
            if ((ones & 1) == 0) flags |= FlagParity;
            if (af) flags |= FlagAuxiliary;
            if (flagByte == 0) flags |= FlagZero;
            if (flagByte >= 0x80) flags |= FlagSign;
            if (signedSum < -128 || signedSum > 127) flags |= FlagOverflow;
            return new Expected { Ax = ax, Flags = flags };
        }

        // ── Running the processor ────────────────────────────────────────

        private static void CheckEveryInput(CpuLevel level, byte opcode, int flagMask)
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(level);
            bus.Memory[CodeBase] = opcode;
            int wrong = 0;
            string first = string.Empty;
            for (int high = 0; high < s_highBytes.Length; high++)
            {
                for (int input = 0; input < 256 * 4; input++)
                {
                    int ax = (s_highBytes[high] << 8) | (input & 0xFF);
                    bool cf = (input & 0x100) != 0;
                    bool af = (input & 0x200) != 0;
                    Expected want = Steps(level, opcode, ax, cf, af);

                    RunOne(cpu, ax, cf, af);

                    int gotFlags = ResultFlags(cpu) & flagMask;
                    if (cpu.Registers.AX == want.Ax && gotFlags == (want.Flags & flagMask)) continue;
                    if (wrong++ == 0)
                    {
                        first = $"AX={ax:X4} CF={cf} AF={af}: AX {cpu.Registers.AX:X4}, flags {gotFlags:X4}; "
                            + $"wanted {want.Ax:X4}, {want.Flags & flagMask:X4}";
                    }
                }
            }

            Assert.That(wrong, Is.Zero, $"{level}, opcode {opcode:X2}. First: {first}");
        }

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(CpuLevel level)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            return (cpu, bus);
        }

        private static void RunOne(Cpu8086 cpu, int ax, bool cf, bool af)
        {
            cpu.Registers.IP = 0;
            cpu.Registers.AX = (ushort)ax;
            cpu.Registers.CF = cf;
            cpu.Registers.AF = af;
            cpu.ExecuteOne();
        }

        /// <summary>
        /// Runs the two instructions at the start of the code with AX and BL set.
        /// </summary>
        private static void RunTwo(Cpu8086 cpu, int ax, int bl)
        {
            cpu.Registers.BX = (ushort)bl;
            RunOne(cpu, ax, cf: false, af: false);
            cpu.ExecuteOne();
        }

        private static int ResultFlags(Cpu8086 cpu) => (int)cpu.Registers.FLAGS & AllSix;

        private static int Packed(int number) => ((number / 10) << 4) | (number % 10);
    }
}
