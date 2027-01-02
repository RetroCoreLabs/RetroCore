//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Norsk Data's own array library, ND-500-APF-LIB-E, run on the microprogram it was delivered with: both files are from floppy ND-210412F.
    /// </summary>
    /// <remarks>
    /// Here are the routines that need more than one array instruction, or instructions that are described nowhere else: the Fourier transforms
    /// (functions 54B-57B, 61B, 62B and the instruction 177516B), the Wiener filter (47B, 50B), DMXB (177505B, 177506B) and the convolution
    /// with many elements (67B). The right answers are worked out in double precision from the FORTRAN listings in ND-805013-3.
    /// The library is loaded by the rules for the relocatable format in ND-860289-2, appendix D.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.Children)]
    public sealed class ArrayLibraryTests
    {
        private const int MemorySize = 4 * 1024 * 1024;
        private const uint Caller = 0x5000;
        private const uint LibraryProgram = 0x10000;
        private const uint LibraryData = 0x40000;
        private const uint Arguments = 0x6000;              // the scalars, one word each
        private const uint Vectors = 0x160000;              // the vectors, 64 Kbytes each
        private const uint VectorSize = 0x10000;

        // With paging: the data is 2 Mbytes further on in memory than its address, and one page of the index says which pages are there.
        private const uint Moved = 0x200000;
        private const uint IndexPage = 1;
        private const uint CapabilityPage = 2;
        private const uint PhysicalSegment = 3;
        private const uint Message = 0x40;
        private const ushort X5Cpu = 2;
        private const uint Context = (X5Cpu + 1) * 0x100;

        private static readonly Lazy<Library> s_library = new Lazy<Library>(Load);

        private static double Value(uint word) => Float500.ToDouble(word);

        private static uint Word(double value) => Float500.FromDouble(value, out _, out _);

        private static uint[] Words(double[] values)
        {
            uint[] words = new uint[values.Length];
            for (int i = 0; i < words.Length; i++)
            {
                words[i] = Word(values[i]);
            }

            return words;
        }

        private static double[] Values(uint[] words)
        {
            double[] values = new double[words.Length];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = Value(words[i]);
            }

            return values;
        }

        // Numbers with nothing regular about them, the same in every run, between -1 and 1.
        private static double[] Noise(int count, int seed)
        {
            Random random = new Random(seed);
            double[] values = new double[count];
            for (int i = 0; i < count; i++)
            {
                values[i] = (float)(random.NextDouble() * 2 - 1);
            }

            return values;
        }

        private static void Near(double[] result, double[] expected, double within)
        {
            Assert.That(result, Has.Length.EqualTo(expected.Length));
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(result[i], Is.EqualTo(expected[i]).Within(within), "element " + i);
            }
        }

        /// <summary>
        /// A transform goes over all its elements once for each power of 2 and rounds them every time. The average error, against the average
        /// element, may be one rounding of 24 bits for each pass.
        /// </summary>
        /// <param name="result">
        /// What the routine gave.
        /// </param>
        /// <param name="expected">
        /// The right values.
        /// </param>
        /// <param name="passes">
        /// How many times it went over the elements.
        /// </param>
        private static void NearByRounding(double[] result, double[] expected, int passes)
        {
            Assert.That(result, Has.Length.EqualTo(expected.Length));
            double errors = 0;
            double values = 0;
            for (int i = 0; i < expected.Length; i++)
            {
                double error = result[i] - expected[i];
                errors += error * error;
                values += expected[i] * expected[i];
            }

            Assert.That(Math.Sqrt(errors / values), Is.LessThan(passes * Math.Pow(2, -24)), "average error, for the average element");
        }

        /// <summary>
        /// Puts the library in memory.
        /// </summary>
        /// <returns>
        /// The memory and the address of every routine.
        /// </returns>
        private static Library Load()
        {
            byte[] file = File.ReadAllBytes(RetroCore.Testing.TestDataFiles.Require("Nd500Microcode", "ND-500-APF-LIB-E.NRF"));
            byte[] memory = new byte[MemorySize];
            Dictionary<string, uint> symbols = new Dictionary<string, uint>();
            uint program = LibraryProgram;
            uint data = LibraryData;
            uint free = 0;
            int mode = 0;                                   // 0 program, 1 data, 2 free
            uint repeat = 1;
            int at = 0;
            while (at < file.Length)
            {
                int control = file[at] >> 3;
                int length = file[at] & 7;
                ReadOnlySpan<byte> number = file.AsSpan(at + 1, length);
                at += 1 + length;
                int value = 0;
                for (int i = 0; i < length; i++)
                {
                    value = i == 0 ? (sbyte)number[0] : (value << 8) | number[i];
                }

                string name = "";
                if (control is >= 4 and <= 11 or 15 or 24 or 25)
                {
                    name = Encoding.ASCII.GetString(file, at + 1, file[at]);
                    at += 1 + file[at];
                }

                uint here = mode == 0 ? program : mode == 1 ? data : free;
                uint times = repeat;
                repeat = 1;
                switch (control)
                {
                    case 0:                                 // NUL
                    case 1:                                 // BEG
                    case 2:                                 // END
                    case 4:                                 // LIB
                    case 25:                                // MSG
                        continue;
                    case 5:                                 // DEF
                        symbols.TryAdd(name, program);
                        continue;
                    case 8:                                 // DDF
                        symbols.TryAdd(name, data);
                        continue;
                    case 10:                                // RMV
                        symbols.Remove(name);
                        continue;
                    case 13:                                // PMO
                        mode = 0;
                        program += (uint)value;
                        continue;
                    case 14:                                // DMO
                        mode = 1;
                        data += (uint)value;
                        continue;
                    case 15:                                // FMO
                        Assert.That(name, Is.Empty);
                        mode = 2;
                        free = here + (uint)value;
                        continue;
                    case 16:                                // REP
                        repeat = (uint)value;
                        continue;
                    case 6:                                 // REF
                        Assert.That(length, Is.Zero);
                        BinaryPrimitives.WriteUInt32BigEndian(memory.AsSpan((int)here), symbols[name]);
                        here += 4;
                        break;
                    case 12:                                // AJS
                        here += (uint)value;
                        break;
                    case 17:                                // LDI
                        for (uint i = 0; i < times; i++)
                        {
                            number.CopyTo(memory.AsSpan((int)here));
                            here += (uint)length;
                        }

                        break;
                    case 19:                                // APA
                        BinaryPrimitives.WriteUInt32BigEndian(memory.AsSpan((int)here), program + (uint)value);
                        here += 4;
                        break;
                    case 20:                                // ADA
                        BinaryPrimitives.WriteUInt32BigEndian(memory.AsSpan((int)here), data + (uint)value);
                        here += 4;
                        break;
                    default:
                        throw new InvalidDataException($"control number {control} at byte {at} of the library is not one it is known to use");
                }

                if (mode == 0)
                {
                    program = here;
                }
                else if (mode == 1)
                {
                    data = here;
                }
                else
                {
                    free = here;
                }
            }

            Assert.That(program, Is.LessThan(LibraryData));
            Assert.That(data, Is.LessThan(Vectors));
            return new Library(memory, symbols);
        }

        /// <summary>
        /// Calls a routine of the library.
        /// </summary>
        /// <param name="routine">
        /// Its name.
        /// </param>
        /// <param name="arguments">
        /// A <c>uint[]</c> is a vector, which the routine may write in, and an <c>int</c> or a <c>double</c> is a scalar.
        /// </param>
        private static void Call(string routine, params object[] arguments) => Call(false, routine, arguments);

        /// <summary>
        /// Calls a routine of the library, with or without paging.
        /// </summary>
        /// <param name="paged">
        /// Whether the data is paged. Then no page of it is in memory at the start, and each one comes with its page fault.
        /// </param>
        /// <param name="routine">
        /// Its name.
        /// </param>
        /// <param name="arguments">
        /// The arguments.
        /// </param>
        /// <returns>
        /// The number of page faults.
        /// </returns>
        private static int Call(bool paged, string routine, object[] arguments)
        {
            uint data = paged ? Moved : 0;
            int faults = 0;
            Library library = s_library.Value;
            ArrayMicroMemory memory = new ArrayMicroMemory(MemorySize);
            library.Memory.AsSpan(0, (int)LibraryData).CopyTo(memory.Bytes);
            library.Memory.AsSpan((int)LibraryData, (int)(Vectors - LibraryData)).CopyTo(memory.Bytes.AsSpan((int)(data + LibraryData)));

            // CALL routine, the number of arguments, and the address of each.
            uint p = Caller;
            memory.Bytes[p++] = 0xC3;
            memory.Write(p, 4, library.Symbols[routine]);
            p += 4;
            memory.Bytes[p++] = (byte)arguments.Length;
            for (uint i = 0; i < arguments.Length; i++)
            {
                uint address = Arguments + i * 4;
                if (arguments[i] is uint[] vector)
                {
                    address = Vectors + i * VectorSize;
                    for (uint n = 0; n < vector.Length; n++)
                    {
                        memory.Write(data + address + n * 4, 4, vector[n]);
                    }
                }
                else
                {
                    memory.Write(data + address, 4, arguments[i] is int number ? (uint)number : Word((double)arguments[i]));
                }

                memory.Bytes[p++] = 0xC4;
                memory.Write(p, 4, address);
                p += 4;
            }

            memory.Bytes.AsSpan((int)p, 16).Fill(paged ? (byte)0 : (byte)0x03);     // an instruction that does not exist, or NOOP

            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Assert.That(cpu.RunUntil(0x120C, 0x1211, 200), Is.True, "the microprogram did not reach IDLE");
            cpu.Run(10);
            cpu.Memory = memory;
            if (paged)
            {
                faults = RunPaged(cpu, memory, p);
            }
            else
            {
                RunToTheEnd(cpu, p);
            }

            for (uint i = 0; i < arguments.Length; i++)
            {
                if (arguments[i] is uint[] vector)
                {
                    for (uint n = 0; n < vector.Length; n++)
                    {
                        vector[n] = memory.Read(data + Vectors + i * VectorSize + n * 4, 4);
                    }
                }
            }

            return faults;
        }

        private static void RunToTheEnd(CpuND500UC cpu, uint p)
        {
            cpu.Regs.P = Caller;
            cpu.State.Mpc = 0x12FF;                         // 011377B, the end of the start of a process
            // The call and the entry of the routine count as one instruction, and P goes back to the list of arguments in the middle of it.
            int left = 20_000_000;
            do
            {
                long done = cpu.Prefetch.InstructionsCompleted;
                while (cpu.Prefetch.InstructionsCompleted == done)
                {
                    cpu.Tick();
                    Assert.That(--left, Is.Positive, "the routine did not come back");
                }
            }
            while (cpu.Regs.P < Caller || cpu.Regs.P > p + 16);
        }

        // The start of a process, and the ND-100's part when a page is missing: bring it in and continue.
        private static int RunPaged(CpuND500UC cpu, ArrayMicroMemory memory, uint p)
        {
            memory.Write(1 * 2, 2, CapabilityPage);
            memory.Write(PhysicalSegment * 2, 2, 0x4000 | IndexPage);
            memory.Write(CapabilityPage * 2048 + 64, 2, 0x8000 | PhysicalSegment);
            memory.Write(Context, 4, Caller);
            memory.Write(Context + 18 * 4, 4, (MmsChannel.ProccPon << 16) | 1);

            Nd3022Model card = new Nd3022Model();
            cpu.IoSink = card;
            ushort[] m = card.Nd100Memory;
            m[Message] = 0xFFFF;
            m[Message + 1] = 0xFFFF;
            m[Message + 4] = X5Cpu;
            m[Message + 6] = 0x13;                          // 23B, start
            for (int faults = 0; ; faults++)
            {
                m[Message + 2] = 1;
                card.Activate(Message);
                cpu.Regs.S2 = 1u << 5;
                int left = 20;
                while (cpu.State.Mpc != 0xF78)              // 007570B, where the activate goes
                {
                    cpu.Tick();
                    Assert.That(--left, Is.Positive, "the message was not taken");
                }

                Assert.That(cpu.RunUntil(0x120C, 0x1211, 20_000_000), Is.True, $"stands at {Convert.ToString(cpu.State.Mpc, 8)}B");
                if (m[Message + 14] != 0x26)                // 46B, page fault
                {
                    Assert.That(m[Message + 14], Is.EqualTo(0x21), "the trap, and not the illegal instruction after the call");
                    Assert.That(((uint)m[Message + 12] << 16) | m[Message + 13], Is.EqualTo(p), "P");
                    return faults;
                }

                uint entry = IndexPage * 2048 + ((((uint)m[Message + 15] << 16) | m[Message + 16]) >> 11) * 2;
                Assert.That(memory.Read(entry, 2), Is.Zero, "a fault for a page that is there");
                memory.Write(entry, 2, (entry - IndexPage * 2048) / 2 + Moved / 2048);
                m[Message + 6] = 0x15;                      // 25B, continue
            }
        }

        // The transform of the listing, by its definition: element k is the sum of element j times e to the power i 2 pi j k / n, or -i.
        private static double[] Transform(double[] c, int direction)
        {
            int n = c.Length / 2;
            double[] result = new double[c.Length];
            for (int k = 0; k < n; k++)
            {
                for (int j = 0; j < n; j++)
                {
                    double angle = direction * 2 * Math.PI * ((long)j * k % n) / n;
                    (double sin, double cos) = Math.SinCos(angle);
                    result[2 * k] += c[2 * j] * cos - c[2 * j + 1] * sin;
                    result[2 * k + 1] += c[2 * j] * sin + c[2 * j + 1] * cos;
                }
            }

            if (direction > 0)
            {
                for (int i = 0; i < result.Length; i++)
                {
                    result[i] /= n;
                }
            }

            return result;
        }

        /// <summary>
        /// CFFTXXX: the complex transform both ways, with the numbers of elements that take each of its paths.
        /// </summary>
        /// <remarks>
        /// With 2 elements the library has no table of sines and uses function 55B, where the microprogram works out the sine and the cosine of each
        /// step itself (015570B, 015613B to 015624B, 016104B). With more it fills a table with the SIN instruction and uses the instruction 177516B.
        /// </remarks>
        /// <param name="count">
        /// The number of complex elements.
        /// </param>
        /// <param name="direction">
        /// 1 or -1.
        /// </param>
        [Test]
        public void ComplexTransform([Values(2, 4, 8, 32, 128, 1024)] int count, [Values(1, -1)] int direction)
        {
            uint[] c = Words(Noise(2 * count, count));
            double[] expected = Transform(Values(c), direction);
            Call("CFFTXXX", c, count, direction);
            NearByRounding(Values(c), expected, BitOperations.Log2((uint)count));
        }

        /// <summary>
        /// RFFTXXX: from real numbers to their spectrum with -1, and back with 1.
        /// </summary>
        /// <remarks>
        /// The spectrum is packed in the place of the numbers: the first two words are the elements 0 and n/2, which are real, and then come the
        /// complex elements 1 to n/2 - 1. The listing in the manual has the complex transform first in both directions, and that gives no
        /// inverse. The library has it first with -1 and last with 1. The spectrum is twice the sum, and the way back is not scaled: the manual says
        /// that the result is to be multiplied by 1/2n.
        /// </remarks>
        /// <param name="count">
        /// The number of real elements.
        /// </param>
        [TestCase(4)]
        [TestCase(8)]
        [TestCase(16)]
        [TestCase(64)]
        [TestCase(1024)]
        public void RealTransform(int count)
        {
            uint[] words = Words(Noise(count, count + 1));
            double[] numbers = Values(words);
            double[] spectrum = new double[count];
            for (int k = 0; k <= count / 2; k++)
            {
                double re = 0;
                double im = 0;
                for (int j = 0; j < count; j++)
                {
                    (double sin, double cos) = Math.SinCos(-2 * Math.PI * ((long)j * k % count) / count);
                    re += 2 * numbers[j] * cos;
                    im += 2 * numbers[j] * sin;
                }

                if (k == count / 2)
                {
                    spectrum[1] = re;
                }
                else
                {
                    spectrum[2 * k] = re;
                    if (k != 0)
                    {
                        spectrum[2 * k + 1] = im;
                    }
                }
            }

            Call("RFFTXXX", words, count, -1);
            NearByRounding(Values(words), spectrum, BitOperations.Log2((uint)count));
            Call("RFFTXXX", words, count, 1);
            double[] back = Values(words);
            for (int i = 0; i < count; i++)
            {
                back[i] /= 2 * count;
            }

            NearByRounding(back, numbers, 2 * BitOperations.Log2((uint)count));
        }

        /// <summary>
        /// The transforms work in the place of their numbers. With every page missing at first the result is the same, word for word.
        /// </summary>
        /// <param name="routine">
        /// The routine.
        /// </param>
        /// <param name="count">
        /// The number of elements.
        /// </param>
        /// <param name="direction">
        /// 1 or -1.
        /// </param>
        [Test]
        public void Transform_WithPageFaults([Values("CFFTXXX", "RFFTXXX")] string routine, [Values(1024, 4096)] int count, [Values(1, -1)] int direction)
        {
            uint[] c = Words(Noise(2 * count, count));
            uint[] same = (uint[])c.Clone();
            Call(false, routine, [same, count, direction]);
            int faults = Call(true, routine, [c, count, direction]);
            Assert.That(faults, Is.GreaterThan(count * (routine[0] == 'C' ? 8 : 4) / 2048), "page faults");
            Assert.That(c, Is.EqualTo(same));
        }

        /// <summary>
        /// WIENERX: the filter and the prediction error operators, by the listing.
        /// </summary>
        /// <param name="length">
        /// The length of the filter.
        /// </param>
        /// <param name="general">
        /// 1 for all of it, 0 for the prediction error operators only.
        /// </param>
        [Test]
        public void WienerFilter([Values(2, 3, 4, 5, 12, 81)] int length, [Values(1, 0)] int general)
        {
            double[] r = new double[length + 2];            // from 1, as in FORTRAN
            double[] g = new double[length + 2];
            double[] noise = Noise(length + 2, length);
            for (int i = 1; i < r.Length; i++)
            {
                r[i] = (float)(Math.Pow(0.6, i - 1) * Math.Cos(0.7 * (i - 1)));
                g[i] = noise[i];
            }

            double[] f = new double[length + 1];
            double[] a = new double[length + 1];
            double v = r[1];
            double d = r[2];
            a[1] = 1;
            f[1] = g[1] / v;
            double q = f[1] * r[2];
            for (int l = 2; l <= length; l++)
            {
                double al = a[l] = -d / v;
                if (general == 0)
                {
                    f[l] = v;
                }

                v += al * d;
                d = r[l + 1] + al * r[2];
                int l2 = l / 2;
                for (int j = 2; j <= l2 && l > 3; j++)
                {
                    int k = l - j + 1;
                    double hold = a[j];
                    a[j] += al * a[k];
                    d += a[j] * r[k + 1];
                    a[k] += al * hold;
                    d += a[k] * r[j + 1];
                }

                if (2 * l2 != l)
                {
                    int lh = l2 + 1;
                    a[lh] += al * a[lh];
                    d += a[lh] * r[lh + 1];
                }

                if (general != 0)
                {
                    double fl = f[l] = (g[l] - q) / v;
                    q = fl * r[2];
                    for (int j = 1; j < l; j++)
                    {
                        int k = l - j + 1;
                        f[j] += fl * a[k];
                        q += f[j] * r[k + 1];
                    }
                }
            }

            uint[] filter = new uint[length];
            uint[] operators = new uint[length];
            Call("WIENERX", length, Words(r[1..]), Words(g[1..]), filter, operators, general, 0.0, new uint[1]);
            Near(Values(operators), a[1..], 2e-6);
            Near(Values(filter), f[1..], 5e-6);
        }

        /// <summary>
        /// DMXB: samples of 16 bits with a gain of 4 bits in a scan of 24 bytes; an odd place is the high half of its byte.
        /// </summary>
        /// <param name="place">
        /// The place of the gain, from 1.
        /// </param>
        /// <param name="fixedGain">
        /// The gain that comes on top.
        /// </param>
        [TestCase(1, 0)]
        [TestCase(2, 0)]
        [TestCase(5, 3)]
        [TestCase(8, 16)]
        public void Demultiplex(int place, int fixedGain)
        {
            const int Scan = 24;
            const int Samples = 20;
            byte[] tape = new byte[Scan * Samples + 4];
            new Random(place).NextBytes(tape);
            uint[] input = new uint[tape.Length / 4];
            for (int i = 0; i < input.Length; i++)
            {
                input[i] = BinaryPrimitives.ReadUInt32BigEndian(tape.AsSpan(i * 4));
            }

            double[] expected = new double[Samples];
            for (int i = 0; i < Samples; i++)
            {
                byte pair = tape[i * Scan + (place - 1) / 2];
                int gain = fixedGain + ((place & 1) != 0 ? pair >> 4 : pair & 15);
                expected[i] = BinaryPrimitives.ReadInt16BigEndian(tape.AsSpan(i * Scan)) * Math.Pow(2, -gain - 2);
            }

            uint[] output = new uint[Samples];
            Call("DMXB", input, (uint[])input.Clone(), output, fixedGain, place, Scan, Samples);
            Near(Values(output), expected, 0);

            // With every page missing at first the result is the same, word for word.
            uint[] paged = new uint[Samples];
            int faults = Call(true, "DMXB", [input, (uint[])input.Clone(), paged, fixedGain, place, Scan, Samples]);
            Assert.That(faults, Is.GreaterThan(2), "page faults");
            Assert.That(paged, Is.EqualTo(output));
        }

        /// <summary>
        /// CONVXXX goes over to its second form, 67B, with more than 1000 elements.
        /// </summary>
        /// <param name="results">
        /// The number of results.
        /// </param>
        /// <param name="factors">
        /// The number of factors of the filter.
        /// </param>
        [TestCase(40, 9)]
        [TestCase(1200, 9)]
        [TestCase(5, 1200)]
        public void Convolution(int results, int factors)
        {
            double[] a = Noise(results + factors, 1);
            double[] b = Noise(factors, 2);
            double[] expected = new double[results];
            for (int i = 0; i < results; i++)
            {
                for (int j = 0; j < factors; j++)
                {
                    expected[i] += a[i + j] * b[j];
                }
            }

            uint[] c = new uint[results];
            Call("CONVXXX", Words(a), 1, Words(b), 1, c, 1, results, factors);
            Near(Values(c), expected, 1e-6 * factors);
        }

        private sealed class Library
        {
            public readonly byte[] Memory;
            public readonly Dictionary<string, uint> Symbols;

            public Library(byte[] memory, Dictionary<string, uint> symbols)
            {
                Memory = memory;
                Symbols = symbols;
            }
        }
    }
}
