//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Ballpark check of the ND-500 mathematical functions (ND-05.009.4 chapter 12: SQRT 12.4, SIN 12.5,
    /// ASIN 12.6, COS 12.7, ACOS 12.8, TAN 12.9, ATAN 12.10, ATAN2 12.11, EXP 12.12, ALOG 12.13,
    /// ALOG2 12.14, ALOG10 12.15), F and D forms, run through the real decoder on many inputs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// THE HOST VALUE IS A BALLPARK REFERENCE ONLY, NOT THE SPEC. The manual gives no algorithm and no
    /// rounding rule for these functions, so the host's System.Math (IEEE double) can only say whether
    /// the ND-500 result is in the right place to within a few last-place units. Agreement here does not
    /// prove the last bit; a difference of one or two last-place units is not a fault by itself.
    /// </para>
    /// <para>
    /// Host types are not the machine's types: an ND-500 D value has 55 significant bits (hidden bit +
    /// 54), a host double 53. The host value is therefore itself up to half a double ulp = 2 D ulps off
    /// before the library error (about one double ulp = 4 D ulps) is added; that is why the D bound is
    /// wider. An F value has 23 significant bits, so the host double is far finer than F.
    /// The difference is computed exactly (BigInteger) between the ND-500 value and the host double; only
    /// the host double is rounded.
    /// </para>
    /// <para>
    /// Inputs are made exactly representable in the ND-500 format first (F: cut to 23 significant bits;
    /// D: a host double fits exactly), and the host function is evaluated at that exact input.
    /// </para>
    /// <para>
    /// What is a fault (asserted): more than <see cref="FBoundUlps"/> / <see cref="DBoundUlps"/> last-place
    /// units from the host value, a wrong sign, Z not equal to "result = 0" or S not equal to the result's
    /// sign bit (each function's data status list), and invalid-operation handling that differs from the
    /// function's section (IVO set or not, and the register value the section names).
    /// </para>
    /// <para>
    /// Operands are encoded by hand with the ABSOLUTE address code 0C4H aa aa aa aa (ND-05.009.4 appendix
    /// B, address code table), so the test does not depend on the assembler's operand syntax. Opcodes
    /// are the "Fn"/"Dn" codes of each section for n = 1.
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Float")]
    [Category("Instructions")]
    public class TestND500_FloatMathBallpark
    {
        /// <summary>
        /// F bound in F last-place units: "a few", the owner's line between ballpark agreement and a
        /// fault (2026-11-23). The host reference is far finer than F.
        /// </summary>
        private const double FBoundUlps = 3.0;

        /// <summary>D bound in D last-place units: 2 for the host's rounding to 53 bits, 4 for its library, 2 spare.</summary>
        private const double DBoundUlps = 8.0;

        private const uint CodeAddress = 0x1000;
        private const uint Arg1Address = 0x8000;
        private const uint Arg2Address = 0x8010;

        private const ulong DLargest = 0x7FFFFFFFFFFFFFFFul;
        private const ulong DMostNegative = 0xFFFFFFFFFFFFFFFFul;

        /// <summary>What the manual says an invalid operand gives.</summary>
        private enum Invalid
        {
            Zero,
            Largest,
            MostNegative,
        }

        private sealed class Fn
        {
            public string Name;
            public ushort FOpcode;
            public ushort DOpcode;
            public Func<double, double, double> Host;
            public bool TwoArgs;
            public Func<double, double, bool> IsInvalid;
            public Invalid InvalidResult;
        }

        // ND-05.009.4 chapter 12 hex codes and invalid-operand rules.
        private static readonly Fn[] Functions =
        {
            new Fn { Name = "SQRT", FOpcode = 0xFCD4, DOpcode = 0xFCD8, Host = (x, _) => Math.Sqrt(x),
                     IsInvalid = (x, _) => x < 0, InvalidResult = Invalid.Zero },
            new Fn { Name = "SIN", FOpcode = 0xFF58, DOpcode = 0xFF84, Host = (x, _) => Math.Sin(x),
                     IsInvalid = (x, _) => Math.Abs(x) > 65536.0, InvalidResult = Invalid.Zero },
            new Fn { Name = "ASIN", FOpcode = 0xFF5C, DOpcode = 0xFF88, Host = (x, _) => Math.Asin(x),
                     IsInvalid = (x, _) => Math.Abs(x) > 1.0, InvalidResult = Invalid.Zero },
            new Fn { Name = "COS", FOpcode = 0xFF60, DOpcode = 0xFF8C, Host = (x, _) => Math.Cos(x),
                     IsInvalid = (x, _) => Math.Abs(x) > 65536.0, InvalidResult = Invalid.Zero },
            new Fn { Name = "ACOS", FOpcode = 0xFF64, DOpcode = 0xFF90, Host = (x, _) => Math.Acos(x),
                     IsInvalid = (x, _) => Math.Abs(x) > 1.0, InvalidResult = Invalid.Zero },
            new Fn { Name = "TAN", FOpcode = 0xFF68, DOpcode = 0xFF94, Host = (x, _) => Math.Tan(x),
                     IsInvalid = (x, _) => Math.Abs(x) > 65536.0, InvalidResult = Invalid.Zero },
            new Fn { Name = "ATAN", FOpcode = 0xFF6C, DOpcode = 0xFF98, Host = (x, _) => Math.Atan(x),
                     IsInvalid = (x, _) => false, InvalidResult = Invalid.Zero },
            new Fn { Name = "ATAN2", FOpcode = 0xFF70, DOpcode = 0xFF9C, Host = (y, x) => Math.Atan2(y, x), TwoArgs = true,
                     IsInvalid = (y, x) => y == 0 && x == 0, InvalidResult = Invalid.Zero },
            new Fn { Name = "EXP", FOpcode = 0xFF74, DOpcode = 0xFFA0, Host = (x, _) => Math.Exp(x),
                     IsInvalid = (x, _) => x > 255 * Math.Log(2), InvalidResult = Invalid.Largest },
            new Fn { Name = "ALOG", FOpcode = 0xFF78, DOpcode = 0xFFA4, Host = (x, _) => Math.Log(x),
                     IsInvalid = (x, _) => x <= 0, InvalidResult = Invalid.MostNegative },
            new Fn { Name = "ALOG2", FOpcode = 0xFF7C, DOpcode = 0xFFA8, Host = (x, _) => Math.Log2(x),
                     IsInvalid = (x, _) => x <= 0, InvalidResult = Invalid.MostNegative },
            new Fn { Name = "ALOG10", FOpcode = 0xFF80, DOpcode = 0xFFAC, Host = (x, _) => Math.Log10(x),
                     IsInvalid = (x, _) => x <= 0, InvalidResult = Invalid.MostNegative },
        };

        private static readonly double[] TrigInputs =
        {
            0, 1e-30, -1e-30, 1e-8, -1e-8, 1e-4, 0.01, 0.1, -0.1, 0.25, 0.5, -0.5, 0.75, 0.785, 1, -1, 1.2, 1.5,
            1.5707, 1.5708, -1.5708, 2, 2.5, 3, 3.1415, 3.1416, -3.1416, 4, 4.7, 5, 6, 6.28, 6.2832, 7, 10, -10,
            12.5, 100, -100, 1000, 12345.678, 30000, 65535.5, 65536, -65536, 65537, -65537, 1e6, 1e20,
        };

        private static readonly double[] ArcInputs =
        {
            0, 1e-30, -1e-30, 1e-8, -1e-8, 1e-4, -1e-4, 0.01, 0.1, -0.1, 0.125, -0.125, 0.25, 0.4, 0.49, 0.5, -0.5,
            0.5000001, 0.51, -0.51, 0.6, 0.7, 0.707, 0.75, 0.8, 0.9, -0.9, 0.99, 0.999, 0.9999999, -0.9999999,
            1, -1, 1.0000002, -1.0000002, 1.5, -2, 1e10, 3.9e25,
        };

        private static readonly double[] AtanInputs =
        {
            0, 1e-60, 1e-30, -1e-30, 1e-8, 1e-4, 0.01, 0.1, -0.1, 0.125, 0.25, 0.2679, 0.268, 0.4, 0.5, -0.5,
            0.57735, 0.6, 0.75, 0.9, 1, -1, 1.1, 1.5, 1.732, 2, -2, 3.7320, 3.733, 5, 10, -10, 100, 1e4, 1e8,
            -1e8, 1e20, 3.9e25, -1.2e26, 1e70,
        };

        private static readonly double[] ExpInputs =
        {
            0, 1e-30, -1e-30, 1e-10, 1e-5, 0.01, -0.01, 0.1, 0.3465, 0.35, 0.5, -0.5, 0.6931, 0.6932, 1, -1, 2,
            -2, 3, 5, 10, -10, 20, 50, -50, 100, -100, 150, 176, 176.7, -176, -176.7, 176.76, 177, -177, -180,
            200, -300,
        };

        private static readonly double[] LogInputs =
        {
            1e-75, 1e-30, 1e-10, 0.001, 0.1, 0.25, 0.5, 0.7, 0.7071, 0.7072, 0.9, 0.99, 0.999999, 1, 1.000001,
            1.01, 1.1, 1.4142, 1.4143, 2, 2.718281828459045, 3, 4, 8, 10, 100, 1000, 1e10, 1e30, 1e70, 5e76,
            0, -1, -1e-30,
        };

        private static readonly double[] SqrtInputs =
        {
            0, 1e-75, 1e-30, 1e-10, 0.01, 0.1, 0.25, 0.5, 0.9999, 1, 1.0001, 2, 3, 4, 10, 100, 12345.678, 1e10,
            1e30, 1e70, 5e76, -1, -1e-30, -100,
        };

        private static readonly (double y, double x)[] Atan2Inputs =
        {
            (0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (-1, 1), (1, -1), (-1, -1), (0.5, 1), (1, 0.5), (-0.5, 1),
            (1, -0.5), (3, 4), (-3, -4), (4, -3), (1e-30, 1), (1, 1e-30), (1e-30, -1), (2, 3.4641), (0.2679, 1),
            (1e30, 1e-30), (123.456, -789.012), (-0.001, -1000), (5, 5), (-5, 5), (5, -5), (0, 0),
        };

        private static double[] InputsFor(string name) => name switch
        {
            "SQRT" => SqrtInputs,
            "SIN" or "COS" or "TAN" => TrigInputs,
            "ASIN" or "ACOS" => ArcInputs,
            "ATAN" => AtanInputs,
            "EXP" => ExpInputs,
            _ => LogInputs,
        };

        private static IEnumerable<TestCaseData> Cases()
        {
            for (int i = 0; i < Functions.Length; i++)
            {
                yield return new TestCaseData(Functions[i].Name, false).SetName($"Ballpark_F_{Functions[i].Name}");
                yield return new TestCaseData(Functions[i].Name, true).SetName($"Ballpark_D_{Functions[i].Name}");
            }
        }

        /// <summary>
        /// Runs one function at one width on every input and compares with the host ballpark value.
        /// Prints a line per input and the largest difference; fails on any fault listed in the class remarks.
        /// </summary>
        [TestCaseSource(nameof(Cases))]
        public void Ballpark(string name, bool isDouble)
        {
            Fn fn = null;
            for (int i = 0; i < Functions.Length; i++)
            {
                if (Functions[i].Name == name)
                {
                    fn = Functions[i];
                }
            }

            var faults = new StringBuilder();
            var lines = new StringBuilder();
            double worst = 0;
            string worstAt = "-";

            int count = fn.TwoArgs ? Atan2Inputs.Length : InputsFor(name).Length;
            for (int i = 0; i < count; i++)
            {
                double y = fn.TwoArgs ? Atan2Inputs[i].y : InputsFor(name)[i];
                double x2 = fn.TwoArgs ? Atan2Inputs[i].x : 0;

                ulong a1 = ToNd(y, isDouble, out double exactA1);
                ulong a2 = fn.TwoArgs ? ToNd(x2, isDouble, out double exactA2) : 0;
                double exactX2 = fn.TwoArgs ? NdToDouble(a2, isDouble) : 0;

                Run(isDouble ? fn.DOpcode : fn.FOpcode, fn.TwoArgs, a1, a2, isDouble, out ulong result, out bool z, out bool s, out bool ivo);

                string where = fn.TwoArgs ? $"({exactA1:R}, {exactX2:R})" : $"{exactA1:R}";
                bool invalid = fn.IsInvalid(exactA1, exactX2);
                ulong resultD = isDouble ? result : (ulong)result << 32;
                bool resultZero = ((resultD >> 54) & 0x1FF) == 0;
                bool signBit = (resultD & 0x8000000000000000ul) != 0;

                if (resultZero && (resultD & 0x7FFFFFFFFFFFFFFFul) != 0)
                {
                    faults.AppendLine($"  {where}: result 0x{result:X} has exponent 0 but other bits set");
                }
                if (z != resultZero)
                {
                    faults.AppendLine($"  {where}: Z={z} but result 0x{result:X} {(resultZero ? "is" : "is not")} zero (\"result = 0 -> Z\")");
                }
                if (name != "SQRT" && name != "EXP" && s != signBit)
                {
                    faults.AppendLine($"  {where}: S={s} but result sign bit is {signBit} (\"result.signbit -> S\")");
                }
                if (name == "EXP" && s)
                {
                    faults.AppendLine($"  {where}: S set; 12.12 says \"0 -> S\"");
                }

                if (invalid)
                {
                    ulong want = fn.InvalidResult switch
                    {
                        Invalid.Largest => DLargest,
                        Invalid.MostNegative => DMostNegative,
                        _ => 0,
                    };
                    ulong wantBits = isDouble ? want : want >> 32;
                    lines.AppendLine($"  {where,-28} INVALID  result 0x{result:X} IVO={ivo}");
                    if (!ivo)
                    {
                        faults.AppendLine($"  {where}: invalid by 12.x but IVO not set");
                    }
                    if (result != wantBits)
                    {
                        faults.AppendLine($"  {where}: invalid result 0x{result:X}, section says 0x{wantBits:X} ({fn.InvalidResult})");
                    }
                    continue;
                }

                if (name == "EXP" && exactA1 < -255 * Math.Log(2))
                {
                    // 12.12: "An <argument> value less than -255*ln(2) will give a result value of zero."
                    lines.AppendLine($"  {where,-28} below -255 ln 2, result 0x{result:X}");
                    if (result != 0 || ivo)
                    {
                        faults.AppendLine($"  {where}: EXP below -255 ln 2 must give 0 without IVO (12.12): 0x{result:X} IVO={ivo}");
                    }
                    continue;
                }

                double host = fn.Host(exactA1, exactX2);
                bool hostOutOfRange = host != 0 && Math.Abs(host) < Math.ScaleB(1.0, -257);
                if (ivo)
                {
                    faults.AppendLine($"  {where}: IVO set on a valid operand (result 0x{result:X})");
                }
                if (hostOutOfRange)
                {
                    lines.AppendLine($"  {where,-28} host {host:R} below ND-500 range, result 0x{result:X}");
                    if (!resultZero)
                    {
                        faults.AppendLine($"  {where}: host {host:R} is below the ND-500 range but result 0x{result:X} is not zero");
                    }
                    continue;
                }

                double ulps = UlpDiff(resultD, host, isDouble);
                lines.AppendLine($"  {where,-28} nd 0x{result:X}  host {host:R}  diff {ulps:F3} ulp");
                if (host != 0 && !resultZero && (host < 0) != signBit)
                {
                    faults.AppendLine($"  {where}: wrong sign: host {host:R}, result 0x{result:X}");
                }
                if (Math.Abs(ulps) > Math.Abs(worst) || double.IsNaN(ulps))
                {
                    worst = ulps;
                    worstAt = where;
                }
                double bound = isDouble ? DBoundUlps : FBoundUlps;
                if (!(Math.Abs(ulps) <= bound))
                {
                    faults.AppendLine($"  {where}: {ulps:F3} last-place units from the host ballpark (bound {bound}): nd 0x{result:X}, host {host:R}");
                }
            }

            TestContext.Out.WriteLine($"{(isDouble ? "D" : "F")} {name}: largest difference {worst:F3} ulp at {worstAt}");
            TestContext.Out.Write(lines.ToString());
            Assert.That(faults.Length, Is.EqualTo(0), $"{(isDouble ? "D" : "F")} {name} faults:\n{faults}");
        }

        /// <summary>
        /// D ATAN of the short constant 1 (corpus case "D1 atan $1", bytes FF98 01): ND-05.009.4 Table 13
        /// (8.12) converts the :S constant to double float 1.0 (CDF), and arctan(1.0) = pi/4 is not zero,
        /// so A1:E1 must hold about pi/4 and Z must be clear (12.10 "result = 0 -> Z").
        /// </summary>
        [Test]
        public void D_Atan_ShortConstant_One_GivesPiOver4()
        {
            var cpu = MakeCpu(out GenericMachineMemory mem);
            mem.WriteMemory(CodeAddress, 0xFF);
            mem.WriteMemory(CodeAddress + 1, 0x98);
            mem.WriteMemory(CodeAddress + 2, 0x01);
            Step(cpu);
            ulong r = ((ulong)cpu.regs.A1 << 32) | cpu.regs.E1;
            double v = NdToDouble(r, true);
            Assert.That(Math.Abs(v - Math.PI / 4), Is.LessThan(1e-15), $"A1:E1 = 0x{r:X16} ({v:R})");
            Assert.That(cpu.regs.ST.Z, Is.False, "Z");
            Assert.That(cpu.regs.ST.S, Is.False, "S");
        }

        // ------------------------------------------------------------------------------------------

        private static CpuND500 MakeCpu(out GenericMachineMemory mem)
        {
            mem = new GenericMachineMemory(512 * 1024);
            var cpu = new CpuND500(new Registers(), new SystemBusAdapter(mem));
            cpu.regs.PC = CodeAddress;
            return cpu;
        }

        private static void Step(CpuND500 cpu)
        {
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
        }

        private static void Run(ushort opcode, bool twoArgs, ulong a1, ulong a2, bool isDouble,
            out ulong result, out bool z, out bool s, out bool ivo)
        {
            var cpu = MakeCpu(out GenericMachineMemory mem);
            uint p = CodeAddress;
            mem.WriteMemory(p++, (byte)(opcode >> 8));
            mem.WriteMemory(p++, (byte)opcode);
            p = WriteAbsolute(mem, p, Arg1Address);
            if (twoArgs)
            {
                WriteAbsolute(mem, p, Arg2Address);
            }
            WriteValue(mem, Arg1Address, a1, isDouble);
            WriteValue(mem, Arg2Address, a2, isDouble);

            Step(cpu);

            result = isDouble ? ((ulong)cpu.regs.A1 << 32) | cpu.regs.E1 : cpu.regs.A1;
            z = cpu.regs.ST.Z;
            s = cpu.regs.ST.S;
            ivo = cpu.regs.ST.IVO;
        }

        /// <summary>ABSOLUTE address code 0C4H followed by the 4-byte address.</summary>
        private static uint WriteAbsolute(GenericMachineMemory mem, uint p, uint address)
        {
            mem.WriteMemory(p++, 0xC4);
            for (int i = 3; i >= 0; i--)
            {
                mem.WriteMemory(p++, (byte)(address >> (8 * i)));
            }
            return p;
        }

        private static void WriteValue(GenericMachineMemory mem, uint address, ulong v, bool isDouble)
        {
            int bytes = isDouble ? 8 : 4;
            for (int i = 0; i < bytes; i++)
            {
                mem.WriteMemory(address + (uint)i, (byte)(v >> (8 * (bytes - 1 - i))));
            }
        }

        /// <summary>
        /// A host double as an ND-500 value. D: exact (53 bits fit in 55). F: cut to 23 significant
        /// bits. <paramref name="exact"/> is the value the ND-500 bits stand for.
        /// </summary>
        private static ulong ToNd(double v, bool isDouble, out double exact)
        {
            if (v == 0)
            {
                exact = 0;
                return 0;
            }
            long bits = BitConverter.DoubleToInt64Bits(v);
            bool neg = bits < 0;
            int e2 = (int)((bits >> 52) & 0x7FF) - 1022;       // v = 0.1mmm (binary) x 2^e2
            ulong m53 = ((ulong)bits & 0xFFFFFFFFFFFFFul) | (1ul << 52);
            ulong exp = (ulong)(e2 + 256);
            ulong d = (neg ? 0x8000000000000000ul : 0) | (exp << 54) | ((m53 << 2) & 0x3FFFFFFFFFFFFFul);
            if (!isDouble)
            {
                d &= 0xFFFFFFFF00000000ul;   // F: the high word only, 22 mantissa bits
                exact = NdToDouble(d, true);
                return d >> 32;
            }
            exact = v;
            return d;
        }

        private static double NdToDouble(ulong v, bool isDouble)
        {
            ulong d = isDouble ? v : v << 32;
            int e = (int)((d >> 54) & 0x1FF);
            if (e == 0)
            {
                return 0;
            }
            ulong m = (d & 0x3FFFFFFFFFFFFFul) | (1ul << 54);
            double r = Math.ScaleB((double)m, e - 256 - 55);
            return (d & 0x8000000000000000ul) != 0 ? -r : r;
        }

        /// <summary>
        /// (ND-500 value - host value) in last-place units of the ND-500 format, exact except for the
        /// final conversion of the ratio to a double. A zero ND-500 result is measured in the units of
        /// the host value's place.
        /// </summary>
        private static double UlpDiff(ulong resultD, double host, bool isDouble)
        {
            int frac = isDouble ? 55 : 23;
            int e = (int)((resultD >> 54) & 0x1FF);
            BigInteger nd = BigInteger.Zero;
            int ndExp = 0;
            if (e != 0)
            {
                ulong m = (resultD & 0x3FFFFFFFFFFFFFul) | (1ul << 54);
                nd = new BigInteger(m);
                if ((resultD & 0x8000000000000000ul) != 0)
                {
                    nd = -nd;
                }
                ndExp = e - 256 - 55;
            }

            BigInteger h = BigInteger.Zero;
            int hExp = 0;
            int hostE = 0;
            if (host != 0)
            {
                long bits = BitConverter.DoubleToInt64Bits(host);
                hostE = (int)((bits >> 52) & 0x7FF) - 1022 + 256;
                h = new BigInteger(((ulong)bits & 0xFFFFFFFFFFFFFul) | (1ul << 52));
                if (bits < 0)
                {
                    h = -h;
                }
                hExp = (int)((bits >> 52) & 0x7FF) - 1075;
            }
            if (e == 0 && host == 0)
            {
                return 0;
            }

            int ulpExp = (e != 0 ? e : hostE) - 256 - frac;
            int common = Math.Min(e != 0 ? ndExp : hExp, host != 0 ? hExp : ndExp);
            BigInteger diff = (nd << (ndExp - common)) - (h << (hExp - common));
            if (e == 0)
            {
                diff = -(h << (hExp - common));
            }
            if (host == 0)
            {
                diff = nd << (ndExp - common);
            }
            return Math.ScaleB((double)diff, common - ulpExp);
        }
    }
}
