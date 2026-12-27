//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Common.SoftFloat.Tests
{
    /// <summary>
    /// Runs every Berkeley TestFloat vector through the C# translation and compares the result
    /// bits and all five flags exactly.
    /// </summary>
    /// <remarks>
    /// The vectors are made by testfloat_gen linked against Berkeley SoftFloat with the RISC-V
    /// specialization, both pinned by commit (build-guests.ps1 -Only testfloat), and live in the
    /// RiscV media root under softfloat/. One gzipped file per function, rounding mode and level
    /// (and, for conversions to an integer, with and without the inexact flag). Each line is the
    /// operands, the expected result and the expected flags, all in hex.
    /// The tests run only when asked for, because of the size of the files (about 1.2 GB). A run that
    /// finds a file missing makes them first (<see cref="TestFloatVectorFiles"/>).
    /// The list of files here matches the lists in src/eng/scripts/riscv/build-guests.sh.
    /// </remarks>
    [TestFixture]
    [Explicit("100 million TestFloat vectors, about 1.2 GB of files; the run downloads and makes them when they are missing")]
    public class TestFloatVectorTests
    {
        private static readonly string[] ModeNames = { "near_even", "minMag", "min", "max", "near_maxMag" };

        private static readonly RoundingMode[] Modes =
        {
            RoundingMode.NearEven, RoundingMode.MinMag, RoundingMode.Min, RoundingMode.Max, RoundingMode.NearMaxMag,
        };

        private static Dictionary<string, long>? counts;

        private const string BuildCommand = "made by src/eng/scripts/riscv/build-guests (testfloat)";
        private const int MismatchesShown = 8;

        /// <summary>
        /// The vector files, one test case each.
        /// </summary>
        /// <returns>
        /// The test cases: file name, function, rounding mode, exact.
        /// </returns>
        public static List<TestCaseData> VectorFiles()
        {
            List<TestCaseData> cases = new List<TestCaseData>();
            string[] rounding2 =
            {
                "f32_add", "f32_sub", "f32_mul", "f32_div", "f32_mulAdd", "f64_add", "f64_sub", "f64_mul", "f64_div", "f64_mulAdd",
                "f16_add", "f16_sub", "f16_mul", "f16_div", "f16_mulAdd",
            };
            Fn[] rounding2Fn =
            {
                Fn.F32Add, Fn.F32Sub, Fn.F32Mul, Fn.F32Div, Fn.F32MulAdd, Fn.F64Add, Fn.F64Sub, Fn.F64Mul, Fn.F64Div, Fn.F64MulAdd,
                Fn.F16Add, Fn.F16Sub, Fn.F16Mul, Fn.F16Div, Fn.F16MulAdd,
            };
            string[] rounding1 =
            {
                "f32_sqrt", "f64_sqrt", "f64_to_f32", "i32_to_f32", "ui32_to_f32", "i64_to_f32", "ui64_to_f32", "i64_to_f64", "ui64_to_f64",
                "f16_sqrt", "f32_to_f16", "f64_to_f16", "i32_to_f16", "ui32_to_f16", "i64_to_f16", "ui64_to_f16",
            };
            Fn[] rounding1Fn =
            {
                Fn.F32Sqrt, Fn.F64Sqrt, Fn.F64ToF32, Fn.I32ToF32, Fn.UI32ToF32, Fn.I64ToF32, Fn.UI64ToF32, Fn.I64ToF64, Fn.UI64ToF64,
                Fn.F16Sqrt, Fn.F32ToF16, Fn.F64ToF16, Fn.I32ToF16, Fn.UI32ToF16, Fn.I64ToF16, Fn.UI64ToF16,
            };
            string[] toInt =
            {
                "f32_to_i32", "f32_to_ui32", "f32_to_i64", "f32_to_ui64", "f64_to_i32", "f64_to_ui32", "f64_to_i64", "f64_to_ui64",
                "f16_to_i32", "f16_to_ui32", "f16_to_i64", "f16_to_ui64",
            };
            Fn[] toIntFn =
            {
                Fn.F32ToI32, Fn.F32ToUI32, Fn.F32ToI64, Fn.F32ToUI64, Fn.F64ToI32, Fn.F64ToUI32, Fn.F64ToI64, Fn.F64ToUI64,
                Fn.F16ToI32, Fn.F16ToUI32, Fn.F16ToI64, Fn.F16ToUI64,
            };
            string[] exact1 = { "f32_to_f64", "i32_to_f64", "ui32_to_f64", "f16_to_f32", "f16_to_f64" };
            Fn[] exact1Fn = { Fn.F32ToF64, Fn.I32ToF64, Fn.UI32ToF64, Fn.F16ToF32, Fn.F16ToF64 };
            string[] compare =
            {
                "f32_eq", "f32_lt", "f32_le", "f32_eq_signaling", "f32_lt_quiet", "f32_le_quiet",
                "f64_eq", "f64_lt", "f64_le", "f64_eq_signaling", "f64_lt_quiet", "f64_le_quiet",
                "f16_eq", "f16_lt", "f16_le", "f16_eq_signaling", "f16_lt_quiet", "f16_le_quiet",
            };
            Fn[] compareFn =
            {
                Fn.F32Eq, Fn.F32Lt, Fn.F32Le, Fn.F32EqSignaling, Fn.F32LtQuiet, Fn.F32LeQuiet,
                Fn.F64Eq, Fn.F64Lt, Fn.F64Le, Fn.F64EqSignaling, Fn.F64LtQuiet, Fn.F64LeQuiet,
                Fn.F16Eq, Fn.F16Lt, Fn.F16Le, Fn.F16EqSignaling, Fn.F16LtQuiet, Fn.F16LeQuiet,
            };

            for (int f = 0; f < rounding2.Length; f++)
            {
                for (int m = 0; m < Modes.Length; m++)
                {
                    Add(cases, rounding2[f] + "-" + ModeNames[m] + "-l1.tv.gz", rounding2Fn[f], Modes[m], false);
                }
            }

            for (int level = 1; level <= 2; level++)
            {
                for (int f = 0; f < rounding1.Length; f++)
                {
                    for (int m = 0; m < Modes.Length; m++)
                    {
                        Add(cases, rounding1[f] + "-" + ModeNames[m] + "-l" + level + ".tv.gz", rounding1Fn[f], Modes[m], false);
                    }
                }

                for (int f = 0; f < toInt.Length; f++)
                {
                    for (int m = 0; m < Modes.Length; m++)
                    {
                        Add(cases, toInt[f] + "-" + ModeNames[m] + "-exact-l" + level + ".tv.gz", toIntFn[f], Modes[m], true);
                        Add(cases, toInt[f] + "-" + ModeNames[m] + "-notexact-l" + level + ".tv.gz", toIntFn[f], Modes[m], false);
                    }
                }

                for (int f = 0; f < exact1.Length; f++)
                {
                    Add(cases, exact1[f] + "-l" + level + ".tv.gz", exact1Fn[f], RoundingMode.NearEven, false);
                }
            }

            for (int f = 0; f < compare.Length; f++)
            {
                Add(cases, compare[f] + "-l1.tv.gz", compareFn[f], RoundingMode.NearEven, false);
            }

            return cases;
        }

        /// <summary>
        /// Makes the vector files when one is missing. A failure here fails every test of the class with the reason.
        /// </summary>
        [OneTimeSetUp]
        public void MakeVectorFilesWhenMissing()
        {
            List<TestCaseData> cases = VectorFiles();
            string[] files = new string[cases.Count];
            for (int i = 0; i < files.Length; i++)
            {
                files[i] = (string)cases[i].Arguments[0]!;
            }

            TestFloatVectorFiles.MakeWhenMissing(RetroCorePaths.GetMachineHome("RiscV"), files,
                TestFloatVectorFiles.ScriptFolder(), TestContext.Progress.WriteLine);
        }

        [TestCaseSource(nameof(VectorFiles))]
        public void Vectors(string file, Fn fn, RoundingMode mode, bool exact)
        {
            string folder = Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), TestFloatVectorFiles.FolderName);
            string path = Path.Combine(folder, file);
            Assert.That(File.Exists(path), Is.True, "vector file missing: " + path + " - " + BuildCommand);

            long vectors = 0;
            long mismatches = 0;
            StringBuilder shown = new StringBuilder();
            ulong[] tokens = new ulong[5];
            using (FileStream stream = File.OpenRead(path))
            using (GZipStream gzip = new GZipStream(stream, CompressionMode.Decompress))
            {
                VectorReader reader = new VectorReader(gzip);
                int count;
                while ((count = reader.ReadLine(tokens)) != 0)
                {
                    vectors++;
                    int operands = count - 2;
                    ulong expected = tokens[count - 2];
                    ExceptionFlags expectedFlags = (ExceptionFlags)tokens[count - 1];
                    SoftFloatState state = new SoftFloatState(mode);
                    ulong got = Evaluate(fn, tokens[0], tokens[1], tokens[2], mode, exact, ref state);
                    if (got != expected || state.ExceptionFlags != expectedFlags)
                    {
                        mismatches++;
                        if (mismatches <= MismatchesShown)
                        {
                            shown.Append("  line ").Append(vectors).Append(':');
                            for (int i = 0; i < operands; i++)
                            {
                                shown.Append(' ').Append(tokens[i].ToString("X"));
                            }

                            shown.Append(" -> expected ").Append(expected.ToString("X"))
                                .Append(" flags ").Append(((byte)expectedFlags).ToString("X2"))
                                .Append(", got ").Append(got.ToString("X"))
                                .Append(" flags ").Append(((byte)state.ExceptionFlags).ToString("X2"))
                                .Append('\n');
                        }
                    }
                }
            }

            Assert.That(vectors, Is.GreaterThan(0), "no vectors in " + path + " - " + BuildCommand);
            long listed = ListedCount(folder, file);
            Assert.That(vectors, Is.EqualTo(listed), "vectors read from " + file + " against COUNTS.txt");
            Assert.That(mismatches, Is.EqualTo(0), mismatches + " of " + vectors + " vectors differ in " + file + " (mode " + mode + (exact ? ", exact" : string.Empty) + "); first ones:\n" + shown);
        }

        private static void Add(List<TestCaseData> cases, string file, Fn fn, RoundingMode mode, bool exact)
        {
            cases.Add(new TestCaseData(file, fn, mode, exact).SetName("Vectors(" + file + ")"));
        }

        // The number of vectors build-guests.sh counted in each file, from COUNTS.txt.
        private static long ListedCount(string folder, string file)
        {
            if (counts == null)
            {
                string countsPath = Path.Combine(folder, TestFloatVectorFiles.CountsFile);
                Assert.That(File.Exists(countsPath), Is.True, "missing: " + countsPath + " - " + BuildCommand);
                Dictionary<string, long> read = new Dictionary<string, long>();
                string[] lines = File.ReadAllLines(countsPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string[] parts = lines[i].Split(' ', 3);
                    if (parts.Length >= 2)
                    {
                        read[parts[0]] = long.Parse(parts[1]);
                    }
                }

                counts = read;
            }

            Assert.That(counts.TryGetValue(file, out long listed), Is.True, file + " is not in COUNTS.txt - " + BuildCommand);
            return listed;
        }

        // Runs one vector. Integer operands and results are carried as their bit patterns
        // (two's complement for the signed ones); a comparison gives 0 or 1.
        private static ulong Evaluate(Fn fn, ulong a, ulong b, ulong c, RoundingMode mode, bool exact, ref SoftFloatState s)
        {
            switch (fn)
            {
                case Fn.F32Add: return F32.Add((uint)a, (uint)b, ref s);
                case Fn.F32Sub: return F32.Sub((uint)a, (uint)b, ref s);
                case Fn.F32Mul: return F32.Mul((uint)a, (uint)b, ref s);
                case Fn.F32Div: return F32.Div((uint)a, (uint)b, ref s);
                case Fn.F32MulAdd: return F32.MulAdd((uint)a, (uint)b, (uint)c, ref s);
                case Fn.F64Add: return F64.Add(a, b, ref s);
                case Fn.F64Sub: return F64.Sub(a, b, ref s);
                case Fn.F64Mul: return F64.Mul(a, b, ref s);
                case Fn.F64Div: return F64.Div(a, b, ref s);
                case Fn.F64MulAdd: return F64.MulAdd(a, b, c, ref s);
                case Fn.F32Sqrt: return F32.Sqrt((uint)a, ref s);
                case Fn.F64Sqrt: return F64.Sqrt(a, ref s);
                case Fn.F64ToF32: return F64.ToF32(a, ref s);
                case Fn.I32ToF32: return F32.FromI32((int)(uint)a, ref s);
                case Fn.UI32ToF32: return F32.FromUI32((uint)a, ref s);
                case Fn.I64ToF32: return F32.FromI64((long)a, ref s);
                case Fn.UI64ToF32: return F32.FromUI64(a, ref s);
                case Fn.I64ToF64: return F64.FromI64((long)a, ref s);
                case Fn.UI64ToF64: return F64.FromUI64(a, ref s);
                case Fn.F32ToI32: return (uint)F32.ToI32((uint)a, mode, exact, ref s);
                case Fn.F32ToUI32: return F32.ToUI32((uint)a, mode, exact, ref s);
                case Fn.F32ToI64: return (ulong)F32.ToI64((uint)a, mode, exact, ref s);
                case Fn.F32ToUI64: return F32.ToUI64((uint)a, mode, exact, ref s);
                case Fn.F64ToI32: return (uint)F64.ToI32(a, mode, exact, ref s);
                case Fn.F64ToUI32: return F64.ToUI32(a, mode, exact, ref s);
                case Fn.F64ToI64: return (ulong)F64.ToI64(a, mode, exact, ref s);
                case Fn.F64ToUI64: return F64.ToUI64(a, mode, exact, ref s);
                case Fn.F32ToF64: return F32.ToF64((uint)a, ref s);
                case Fn.I32ToF64: return F64.FromI32((int)(uint)a);
                case Fn.UI32ToF64: return F64.FromUI32((uint)a);
                case Fn.F32Eq: return F32.Eq((uint)a, (uint)b, ref s) ? 1UL : 0UL;
                case Fn.F32Lt: return F32.Lt((uint)a, (uint)b, ref s) ? 1UL : 0UL;
                case Fn.F32Le: return F32.Le((uint)a, (uint)b, ref s) ? 1UL : 0UL;
                case Fn.F32EqSignaling: return F32.EqSignaling((uint)a, (uint)b, ref s) ? 1UL : 0UL;
                case Fn.F32LtQuiet: return F32.LtQuiet((uint)a, (uint)b, ref s) ? 1UL : 0UL;
                case Fn.F32LeQuiet: return F32.LeQuiet((uint)a, (uint)b, ref s) ? 1UL : 0UL;
                case Fn.F64Eq: return F64.Eq(a, b, ref s) ? 1UL : 0UL;
                case Fn.F64Lt: return F64.Lt(a, b, ref s) ? 1UL : 0UL;
                case Fn.F64Le: return F64.Le(a, b, ref s) ? 1UL : 0UL;
                case Fn.F64EqSignaling: return F64.EqSignaling(a, b, ref s) ? 1UL : 0UL;
                case Fn.F64LtQuiet: return F64.LtQuiet(a, b, ref s) ? 1UL : 0UL;
                case Fn.F64LeQuiet: return F64.LeQuiet(a, b, ref s) ? 1UL : 0UL;
                case Fn.F16Add: return F16.Add((ushort)a, (ushort)b, ref s);
                case Fn.F16Sub: return F16.Sub((ushort)a, (ushort)b, ref s);
                case Fn.F16Mul: return F16.Mul((ushort)a, (ushort)b, ref s);
                case Fn.F16Div: return F16.Div((ushort)a, (ushort)b, ref s);
                case Fn.F16MulAdd: return F16.MulAdd((ushort)a, (ushort)b, (ushort)c, ref s);
                case Fn.F16Sqrt: return F16.Sqrt((ushort)a, ref s);
                case Fn.F32ToF16: return F32.ToF16((uint)a, ref s);
                case Fn.F64ToF16: return F64.ToF16(a, ref s);
                case Fn.I32ToF16: return F16.FromI32((int)(uint)a, ref s);
                case Fn.UI32ToF16: return F16.FromUI32((uint)a, ref s);
                case Fn.I64ToF16: return F16.FromI64((long)a, ref s);
                case Fn.UI64ToF16: return F16.FromUI64(a, ref s);
                case Fn.F16ToI32: return (uint)F16.ToI32((ushort)a, mode, exact, ref s);
                case Fn.F16ToUI32: return F16.ToUI32((ushort)a, mode, exact, ref s);
                case Fn.F16ToI64: return (ulong)F16.ToI64((ushort)a, mode, exact, ref s);
                case Fn.F16ToUI64: return F16.ToUI64((ushort)a, mode, exact, ref s);
                case Fn.F16ToF32: return F16.ToF32((ushort)a, ref s);
                case Fn.F16ToF64: return F16.ToF64((ushort)a, ref s);
                case Fn.F16Eq: return F16.Eq((ushort)a, (ushort)b, ref s) ? 1UL : 0UL;
                case Fn.F16Lt: return F16.Lt((ushort)a, (ushort)b, ref s) ? 1UL : 0UL;
                case Fn.F16Le: return F16.Le((ushort)a, (ushort)b, ref s) ? 1UL : 0UL;
                case Fn.F16EqSignaling: return F16.EqSignaling((ushort)a, (ushort)b, ref s) ? 1UL : 0UL;
                case Fn.F16LtQuiet: return F16.LtQuiet((ushort)a, (ushort)b, ref s) ? 1UL : 0UL;
                case Fn.F16LeQuiet: return F16.LeQuiet((ushort)a, (ushort)b, ref s) ? 1UL : 0UL;
                default: throw new System.ArgumentOutOfRangeException(nameof(fn), fn, "no case for this function");
            }
        }

        /// <summary>
        /// The functions the vector files cover, in TestFloat's order.
        /// </summary>
        public enum Fn
        {
            F32Add,
            F32Sub,
            F32Mul,
            F32Div,
            F32MulAdd,
            F64Add,
            F64Sub,
            F64Mul,
            F64Div,
            F64MulAdd,
            F32Sqrt,
            F64Sqrt,
            F64ToF32,
            I32ToF32,
            UI32ToF32,
            I64ToF32,
            UI64ToF32,
            I64ToF64,
            UI64ToF64,
            F32ToI32,
            F32ToUI32,
            F32ToI64,
            F32ToUI64,
            F64ToI32,
            F64ToUI32,
            F64ToI64,
            F64ToUI64,
            F32ToF64,
            I32ToF64,
            UI32ToF64,
            F32Eq,
            F32Lt,
            F32Le,
            F32EqSignaling,
            F32LtQuiet,
            F32LeQuiet,
            F64Eq,
            F64Lt,
            F64Le,
            F64EqSignaling,
            F64LtQuiet,
            F64LeQuiet,
            F16Add,
            F16Sub,
            F16Mul,
            F16Div,
            F16MulAdd,
            F16Sqrt,
            F32ToF16,
            F64ToF16,
            I32ToF16,
            UI32ToF16,
            I64ToF16,
            UI64ToF16,
            F16ToI32,
            F16ToUI32,
            F16ToI64,
            F16ToUI64,
            F16ToF32,
            F16ToF64,
            F16Eq,
            F16Lt,
            F16Le,
            F16EqSignaling,
            F16LtQuiet,
            F16LeQuiet,
        }

        /// <summary>
        /// Reads the hex numbers of a vector file a line at a time, straight from the bytes.
        /// </summary>
        private sealed class VectorReader
        {
            private readonly Stream _stream;
            private readonly byte[] _buffer = new byte[1 << 16];
            private int _length;
            private int _position;

            public VectorReader(Stream stream)
            {
                _stream = stream;
            }

            // Fills tokens with the numbers on the next line; returns how many, or 0 at the end.
            public int ReadLine(ulong[] tokens)
            {
                int count = 0;
                ulong value = 0;
                bool inToken = false;
                while (true)
                {
                    if (_position == _length)
                    {
                        _length = _stream.Read(_buffer, 0, _buffer.Length);
                        _position = 0;
                        if (_length == 0)
                        {
                            if (inToken)
                            {
                                tokens[count++] = value;
                            }

                            return count;
                        }
                    }

                    byte ch = _buffer[_position++];
                    int digit = HexDigit(ch);
                    if (digit >= 0)
                    {
                        value = (value << 4) | (uint)digit;
                        inToken = true;
                        continue;
                    }

                    if (inToken)
                    {
                        if (count == tokens.Length)
                        {
                            throw new InvalidDataException("more than " + tokens.Length + " numbers on a line");
                        }

                        tokens[count++] = value;
                        value = 0;
                        inToken = false;
                    }

                    if (ch == (byte)'\n' && count != 0)
                    {
                        return count;
                    }
                }
            }

            private static int HexDigit(byte ch)
            {
                if (ch >= (byte)'0' && ch <= (byte)'9')
                {
                    return ch - '0';
                }

                if (ch >= (byte)'A' && ch <= (byte)'F')
                {
                    return ch - 'A' + 10;
                }

                if (ch >= (byte)'a' && ch <= (byte)'f')
                {
                    return ch - 'a' + 10;
                }

                return -1;
            }
        }
    }
}
