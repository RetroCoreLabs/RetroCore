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
    /// SSPAR outside its string, and the four string compares against the operation in ND-05.009.4 (14.10 to 14.13): each mix of lengths and pointers, with bytes from a small set so that strings are often equal for a while, and with
    /// the pad byte among them.
    /// </summary>
    /// <remarks>
    /// The answer is worked out here from the manual. With a pad byte the shorter string goes on as pad bytes and its pointer stands still.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.Children)]
    public sealed class StringCompareModelTests
    {
        private const uint Local = 0x2000;
        private const uint First = 0x3000;
        private const uint Second = 0x3101;                 // not at the same place in a word as the first
        private const uint Table = 0x3200;
        private const byte Pad = 0x20;
        private const int Longest = 6;
        private const uint DescriptorRange = (uint)S1Status.DescriptorRange;

        private static readonly byte[] s_bytes = [0x41, 0x61, Pad, 0x00, 0xC1, 0x41];

        private struct Answer
        {
            public uint First;
            public uint Second;
            public bool K;
            public bool Z;
            public bool S;
            public bool Outside;
        }

        /// <summary>
        /// One kind of compare on the microcode.
        /// </summary>
        /// <param name="translated">
        /// The bytes go through a table first.
        /// </param>
        /// <param name="padded">
        /// The shorter string is made longer with pad bytes.
        /// </param>
        [Test]
        public void Compare([Values] bool translated, [Values] bool padded)
        {
            Check(translated, padded, ordinary: false);
        }

        /// <summary>
        /// One kind of compare on the ordinary processor.
        /// </summary>
        /// <param name="translated">
        /// The bytes go through a table first.
        /// </param>
        /// <param name="padded">
        /// The shorter string is made longer with pad bytes.
        /// </param>
        [Test]
        public void Compare_OrdinaryProcessor([Values] bool translated, [Values] bool padded)
        {
            Check(translated, padded, ordinary: true);
        }

        /// <summary>
        /// SSPAR with a pointer at the end of the string or past it. The manual (14.1) says that no element is touched, and the microprogram tests it before the first byte (004623B): nothing changes,
        /// the pointer included, and there is a descriptor range trap condition.
        /// </summary>
        /// <param name="pointer">
        /// The pointer; the string has 4 bytes.
        /// </param>
        /// <param name="mode">
        /// What to do with the parity bit.
        /// </param>
        [Test]
        public void SetParity_OutsideTheString([Values(4u, 5u, 0x80000000u, uint.MaxValue)] uint pointer, [Range(0, 3)] int mode)
        {
            OracleRunner.MemCell[] seeds =
            [
                new OracleRunner.MemCell(Local + 8, 4, 4), new OracleRunner.MemCell(Local + 12, 4, First),
                new OracleRunner.MemCell(First - 4, 4, 0x01C2C3C4), new OracleRunner.MemCell(First, 4, 0xC1424344), new OracleRunner.MemCell(First + 4, 4, 0x45C6C7C8),
            ];
            OracleRunner.MemCell[] check = [new OracleRunner.MemCell(First - 4, 4, 0), new OracleRunner.MemCell(First, 4, 0), new OracleRunner.MemCell(First + 4, 4, 0)];
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = pointer;
            byte[] code = [0xFD, 0xB4, 0x42, (byte)mode];
            uint status = 0;
            OracleState micro = OracleRunner.RunMicroOnly(code, seed, seeds, check, out uint[] memory, budgetOverride: 2000, microInspect: cpu => status = cpu.Regs.S1);
            OracleState ordinary = OracleRunner.RunFunctionalOnly(code, seed, seeds, check, out uint[] ordinaryMemory);
            uint[] same = [0x01C2C3C4, 0xC1424344, 0x45C6C7C8];
            Assert.Multiple(() =>
            {
                Assert.That(memory, Is.EqualTo(same), "memory, on the microcode");
                Assert.That((micro.X[0], micro.K, status & DescriptorRange), Is.EqualTo((pointer, 1, DescriptorRange)), "on the microcode");
                Assert.That(ordinaryMemory, Is.EqualTo(same), "memory, on the ordinary processor");
                Assert.That((ordinary.X[0], ordinary.K), Is.EqualTo((pointer, 1)), "on the ordinary processor");
            });
        }

        private static void Check(bool translated, bool padded, bool ordinary)
        {
            ReadOnlySpan<uint> lengths = [0, 1, 2, 5, Longest];
            ReadOnlySpan<uint> pointers = [0, 1, 4, 7];
            StringBuilder wrong = new StringBuilder();
            byte[] first = new byte[8];
            byte[] second = new byte[8];
            uint random = 1;
            int count = 0;
            int differ = 0;
            for (int l = 0; l < lengths.Length * lengths.Length; l++)
            {
                for (int p = 0; p < pointers.Length * pointers.Length; p++)
                {
                    for (int variant = 0; variant < 4; variant++)
                    {
                        uint i1 = pointers[p / pointers.Length];
                        uint i2 = pointers[p % pointers.Length];
                        for (int i = 0; i < first.Length; i++)
                        {
                            random = random * 1103515245 + 12345;
                            first[i] = s_bytes[(random >> 16) % s_bytes.Length];
                            // Mostly the byte that the first string has at the same distance from its pointer; the other two variants end in pad bytes
                            int same = i - (int)i2 + (int)i1;
                            second[i] = same >= 0 && same <= i && (random >> 24) % 5 != 0 ? first[same] : s_bytes[(random >> 20) % s_bytes.Length];
                        }

                        if (variant == 2)
                        {
                            first.AsSpan(3).Fill(Pad);
                        }
                        else if (variant == 3)
                        {
                            second.AsSpan(3).Fill(Pad);
                        }

                        count++;
                        string text = One(translated, padded, ordinary, first, second, lengths[l / lengths.Length], lengths[l % lengths.Length], i1, i2);
                        if (text.Length != 0 && ++differ <= 12)
                        {
                            wrong.Append(text).Append('\n');
                        }
                    }
                }
            }

            Assert.That(differ, Is.Zero, $"{differ} of {count} differ\n{wrong}");
        }

        // Runs one instruction. Gives an empty text when the answer is right.
        private static string One(bool translated, bool padded, bool ordinary, byte[] first, byte[] second, uint firstLength, uint secondLength, uint i1, uint i2)
        {
            OracleRunner.MemCell[] seeds = new OracleRunner.MemCell[4 + first.Length + second.Length + (translated ? 256 : 0)];
            seeds[0] = new OracleRunner.MemCell(Local + 8, 4, firstLength);
            seeds[1] = new OracleRunner.MemCell(Local + 12, 4, First);
            seeds[2] = new OracleRunner.MemCell(Local + 16, 4, secondLength);
            seeds[3] = new OracleRunner.MemCell(Local + 20, 4, Second);
            int at = 4;
            for (int i = 0; i < first.Length; i++)
            {
                seeds[at++] = new OracleRunner.MemCell(First + (uint)i, 1, first[i]);
                seeds[at++] = new OracleRunner.MemCell(Second + (uint)i, 1, second[i]);
            }

            for (int i = 0; at < seeds.Length; i++)
            {
                seeds[at++] = new OracleRunner.MemCell(Table + (uint)i, 1, Translate((byte)i));
            }

            byte[] code = (translated, padded) switch
            {
                (false, false) => [0xFD, 0xAC, 0x42, 0x44],
                (true, false) => [0xFD, 0xAD, 0x42, 0x44, 0xC4, 0x00, 0x00, 0x32, 0x00],
                (false, true) => [0xFD, 0xBE, 0x42, 0x44, 0xCD, Pad],
                (true, true) => [0xFD, 0xBF, 0x42, 0x44, 0xC4, 0x00, 0x00, 0x32, 0x00, 0xCD, Pad],
            };
            Answer answer = Manual(translated, padded, first, second, firstLength, secondLength, i1, i2);
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = i1;
            seed.X[1] = i2;
            seed.K = answer.K ? 0 : 1;
            seed.Zro = answer.Z ? 0 : 1;
            seed.Sgn = answer.S ? 0 : 1;
            seed.Cry = 1;
            seed.Ovfl = 1;
            uint status = answer.Outside ? DescriptorRange : 0;
            OracleState end = ordinary
                ? OracleRunner.RunFunctionalOnly(code, seed, seeds, null, out _)
                : OracleRunner.RunMicroOnly(code, seed, seeds, null, out _, budgetOverride: 5000, microInspect: cpu => status = cpu.Regs.S1);
            bool right = end.X[0] == answer.First && end.X[1] == answer.Second && end.K != 0 == answer.K && end.Zro != 0 == answer.Z && end.Sgn != 0 == answer.S
                && end.Cry == 0 && end.Ovfl == 0 && (status & DescriptorRange) != 0 == answer.Outside;
            return right ? "" : $"{Convert.ToHexString(first)} {Convert.ToHexString(second)} lengths {firstLength} {secondLength} pointers {i1} {i2}: I1 {end.X[0]} I2 {end.X[1]} K {end.K} Z {end.Zro} S {end.Sgn} "
                + $"C {end.Cry} O {end.Ovfl} DR {(status & DescriptorRange) != 0}, expected {answer.First} {answer.Second} K {answer.K} Z {answer.Z} S {answer.S} DR {answer.Outside}";
        }

        // Capital and small letters are the same, and so are the pad byte and 0
        private static byte Translate(byte value)
        {
            return (byte)((value & 0xDF) ^ 0x55);
        }

        // The operation of the manual
        private static Answer Manual(bool translated, bool padded, byte[] first, byte[] second, uint firstLength, uint secondLength, uint i1, uint i2)
        {
            Answer answer = new Answer { First = i1, Second = i2, Outside = i1 >= firstLength || i2 >= secondLength };
            while (true)
            {
                bool firstEnds = answer.First >= firstLength;
                bool secondEnds = answer.Second >= secondLength;
                if (firstEnds && secondEnds)
                {
                    answer.Z = true;
                    return answer;
                }

                if (!padded && (firstEnds || secondEnds))
                {
                    answer.S = firstEnds;                   // the other one is longer
                    return answer;
                }

                byte left = firstEnds ? Pad : first[answer.First];
                byte right = secondEnds ? Pad : second[answer.Second];
                if (translated)
                {
                    left = Translate(left);
                    right = Translate(right);
                }

                if (left != right)
                {
                    answer.K = true;
                    answer.S = left < right;
                    return answer;
                }

                answer.First += firstEnds ? 0u : 1;
                answer.Second += secondEnds ? 0u : 1;
            }
        }
    }
}
