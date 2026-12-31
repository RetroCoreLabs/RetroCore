//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// SMOVE and SMOVN of all six data types against the operation in ND-05.009.4 (14.2 and 14.7): each mix of lengths, pointers and number of elements, with strings that overlap in both
    /// directions, also by a part of an element.
    /// </summary>
    /// <remarks>
    /// The answer is worked out here from the manual: the elements are taken from the source as it was before the instruction ("overlap is taken care of"), and when two reasons to stop come together
    /// the first in the list of the manual counts. A number of zero elements is "m items moved".
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.Children)]
    public sealed class StringMoveModelTests
    {
        private const uint Local = 0x2000;
        private const uint Area = 0x3000;                   // everything that can change
        private const int AreaBytes = 160;
        private const int SourceAt = 40;
        private const uint DescriptorRange = (uint)S1Status.DescriptorRange;

        private static readonly int[] s_bits = [1, 8, 16, 32, 32, 64];

        private struct Answer
        {
            public uint First;
            public uint Second;
            public bool K;
            public bool Z;
            public bool Outside;
        }

        /// <summary>
        /// SMOVE on the microcode.
        /// </summary>
        /// <param name="type">
        /// The data type, from bits (0) to 64-bit numbers (5).
        /// </param>
        [Test]
        public void Move([Range(0, 5)] int type)
        {
            Check(type, counted: false, ordinary: false);
        }

        /// <summary>
        /// SMOVN on the microcode.
        /// </summary>
        /// <param name="type">
        /// The data type, from bits (0) to 64-bit numbers (5).
        /// </param>
        [Test]
        public void MoveCounted([Range(0, 5)] int type)
        {
            Check(type, counted: true, ordinary: false);
        }

        /// <summary>
        /// SMOVE on the ordinary processor.
        /// </summary>
        /// <param name="type">
        /// The data type, from bits (0) to 64-bit numbers (5).
        /// </param>
        [Test]
        public void Move_OrdinaryProcessor([Range(0, 5)] int type)
        {
            Check(type, counted: false, ordinary: true);
        }

        /// <summary>
        /// SMOVN on the ordinary processor.
        /// </summary>
        /// <param name="type">
        /// The data type, from bits (0) to 64-bit numbers (5).
        /// </param>
        [Test]
        public void MoveCounted_OrdinaryProcessor([Range(0, 5)] int type)
        {
            Check(type, counted: true, ordinary: true);
        }

        private static void Check(int type, bool counted, bool ordinary)
        {
            int bits = s_bits[type];
            int bytes = Math.Max(1, bits / 8);
            int scale = type == 0 ? 5 : 1;                  // bit strings long enough to cross a byte
            ReadOnlySpan<int> distances = [64, 0, 1, -1, bytes, -bytes, 2 * bytes];
            ReadOnlySpan<uint> lengths = [0, 1, 3, 4];
            ReadOnlySpan<uint> pointers = [0, 1, 3];
            ReadOnlySpan<uint> numbers = counted ? [0, 1, 2, 4, 9] : [0];
            StringBuilder wrong = new StringBuilder();
            int count = 0;
            int differ = 0;
            for (int d = 0; d < distances.Length; d++)
            {
                for (int l = 0; l < lengths.Length * lengths.Length; l++)
                {
                    for (int p = 0; p < pointers.Length * pointers.Length; p++)
                    {
                        for (int n = 0; n < numbers.Length; n++)
                        {
                            uint sourceLength = lengths[l / lengths.Length] * (uint)scale;
                            uint destinationLength = lengths[l % lengths.Length] * (uint)scale;
                            uint first = pointers[p / pointers.Length] * (uint)scale;
                            uint second = pointers[p % pointers.Length];
                            uint number = numbers[n] * (uint)scale;
                            if ((d != 0 || n > 1) && (first >= sourceLength || second >= destinationLength))
                            {
                                continue;                   // outside a string nothing is moved: the distance and the number do not matter
                            }

                            count++;
                            string text = One(type, counted, ordinary, distances[d], sourceLength, destinationLength, first, second, number);
                            if (text.Length != 0 && ++differ <= 12)
                            {
                                wrong.Append(text).Append('\n');
                            }
                        }
                    }
                }
            }

            Assert.That(differ, Is.Zero, $"{differ} of {count} differ\n{wrong}");
        }

        // Runs one instruction. Gives an empty text when the answer is right.
        private static string One(int type, bool counted, bool ordinary, int distance, uint sourceLength, uint destinationLength, uint first, uint second, uint number)
        {
            byte[] expected = new byte[AreaBytes];
            OracleRunner.MemCell[] seeds = new OracleRunner.MemCell[4 + AreaBytes / 4];
            OracleRunner.MemCell[] check = new OracleRunner.MemCell[AreaBytes / 4];
            for (int i = 0; i < AreaBytes; i++)
            {
                expected[i] = (byte)(i * 37 + 11);
            }

            for (int i = 0; i < check.Length; i++)
            {
                uint word = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(expected.AsSpan(i * 4));
                check[i] = new OracleRunner.MemCell(Area + (uint)i * 4, 4, 0);
                seeds[4 + i] = new OracleRunner.MemCell(Area + (uint)i * 4, 4, word);
            }

            seeds[0] = new OracleRunner.MemCell(Local + 8, 4, sourceLength);
            seeds[1] = new OracleRunner.MemCell(Local + 12, 4, Area + SourceAt);
            seeds[2] = new OracleRunner.MemCell(Local + 16, 4, destinationLength);
            seeds[3] = new OracleRunner.MemCell(Local + 20, 4, (uint)(Area + SourceAt + distance));
            Answer answer = Manual(expected, s_bits[type], counted, SourceAt * 8, (SourceAt + distance) * 8, sourceLength, destinationLength, first, second, number);

            OracleState seed = new OracleState { B = Local };
            seed.X[0] = first;
            seed.X[1] = second;
            seed.K = 1;
            seed.Zro = 1;
            seed.Cry = 1;
            seed.Sgn = 1;
            seed.Ovfl = 1;
            byte[] code = counted ? [0xFD, (byte)(0x76 + type), 0x42, 0x44, (byte)number] : [0xFD, (byte)(0x66 + type), 0x42, 0x44];
            uint status = answer.Outside ? DescriptorRange : 0;
            OracleState end = ordinary
                ? OracleRunner.RunFunctionalOnly(code, seed, seeds, check, out uint[] memory)
                : OracleRunner.RunMicroOnly(code, seed, seeds, check, out memory, budgetOverride: 5000, microInspect: cpu => status = cpu.Regs.S1);
            byte[] found = new byte[AreaBytes];
            for (int i = 0; i < memory.Length; i++)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(found.AsSpan(i * 4), memory[i]);
            }

            bool right = found.AsSpan().SequenceEqual(expected) && end.X[0] == answer.First && end.X[1] == answer.Second && end.K != 0 == answer.K && end.Zro != 0 == answer.Z
                && end.Cry == 0 && end.Sgn == 0 && end.Ovfl == 0 && (status & DescriptorRange) != 0 == answer.Outside;
            return right ? "" : $"distance {distance} lengths {sourceLength} {destinationLength} pointers {first} {second} number {number}: I1 {end.X[0]} I2 {end.X[1]} K {end.K} Z {end.Zro} C {end.Cry} S {end.Sgn} "
                + $"O {end.Ovfl} DR {(status & DescriptorRange) != 0}, expected {answer.First} {answer.Second} K {answer.K} Z {answer.Z} DR {answer.Outside}, memory {(found.AsSpan().SequenceEqual(expected) ? "right" : "wrong")}";
        }

        // The operation of the manual on the bytes of the area. The places are in bits, counted from the left.
        private static Answer Manual(byte[] area, int bits, bool counted, int source, int destination, uint sourceLength, uint destinationLength, uint first, uint second, uint number)
        {
            Answer answer = new Answer { First = first, Second = second };
            if (first >= sourceLength || second >= destinationLength)
            {
                answer.Outside = true;
                answer.K = first < sourceLength;
                return answer;
            }

            byte[] before = (byte[])area.Clone();
            uint moved = 0;
            while (answer.First < sourceLength && answer.Second < destinationLength && (!counted || moved < number))
            {
                for (int i = 0; i < bits; i++)
                {
                    int from = source + (int)answer.First * bits + i;
                    int to = destination + (int)answer.Second * bits + i;
                    int mask = 0x80 >> (to & 7);
                    bool on = (before[from >> 3] & (0x80 >> (from & 7))) != 0;
                    area[to >> 3] = (byte)(on ? area[to >> 3] | mask : area[to >> 3] & ~mask);
                }

                answer.First++;
                answer.Second++;
                moved++;
            }

            answer.Z = counted && moved == number;
            answer.K = !answer.Z && answer.First < sourceLength;
            return answer;
        }
    }
}
