//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// A block move or a string instruction that a page fault stops in the middle goes on where it was.
    /// </summary>
    /// <remarks>
    /// The microprogram has a way of its own for the restart: it sets "part done" in S1 when it has started, and with that bit on it takes its counters from the registers of the process
    /// (BY BMOVE: 003067B to 003101B; BY SMOVE: 003453B to 003460B). Both strings and the table lie over a page border or in a page of their own. The test does the ND-100's part: it brings in the
    /// page of the fault message and continues the process, straight away or after another process has had all registers. Memory, registers and status must be the same as with all pages there.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.Children)]
    public sealed class StringRestartTests
    {
        private const int IdleLow = 0x120C;                 // 011014B
        private const int IdleHigh = 0x1211;                // 011021B
        private const uint Message = 0x40;
        private const ushort X5Cpu = 2;
        private const uint Context = (X5Cpu + 1) * 0x100;
        private const uint Program = 0x600;                 // instructions are not paged
        private const uint OtherMessage = 0x80;
        private const uint OtherContext = Context + 0x100;
        private const uint OtherProgram = 0x700;
        private const ushort PageFault = 0x26;              // 46B
        private const ushort IllegalInstruction = 0x21;     // 41B, the end of the program

        // The tables of the memory management: process segment 1, the capabilities in page 2, data segment 0 with its index in page 1.
        private const uint IndexPage = 1;
        private const uint CapabilityPage = 2;
        private const uint PhysicalSegment = 3;
        private const uint FirstPage = 4;                   // of the data, and page 12 in memory
        private const uint Moved = 8;
        private const uint Pages = 8;

        private const uint Frame = 0x2000;                  // page 4, always there
        private const uint FirstBorder = 0x3000;            // 5 elements in page 5, the rest in page 6
        private const uint SecondBorder = 0x4000;           // 3 elements in page 7, the rest in page 8
        private const uint Table = 0x4800;                  // page 9
        private const int Saved = 17;                       // P, L, B, R, the index registers, A, E and S1

        // Which pages are not there at the start, one bit for each.
        private static readonly uint[] Missing = [1u << 6 | 1u << 8, 1u << 5 | 1u << 7, 1u << 5 | 1u << 6 | 1u << 7 | 1u << 8 | 1u << 9];

        private static void Send(CpuND500UC cpu, Nd3022Model card, uint message, ushort process, ushort function)
        {
            ushort[] m = card.Nd100Memory;
            m[message] = 0xFFFF;
            m[message + 1] = 0xFFFF;
            m[message + 2] = 1;
            m[message + 4] = process;
            m[message + 6] = function;
            card.Activate(message);
            cpu.Regs.S2 = 1u << 5;
            int left = 20;
            while (cpu.State.Mpc != 0xF78)                  // 007570B, where the activate goes
            {
                cpu.Tick();
                Assert.That(--left, Is.Positive, "the message was not taken");
            }

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 60000), Is.True, $"stands at {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        private static void Word(List<byte> bytes, uint value)
        {
            bytes.Add(0xC4);
            bytes.Add((byte)(value >> 24));
            bytes.Add((byte)(value >> 16));
            bytes.Add((byte)(value >> 8));
            bytes.Add((byte)value);
        }

        // The end of the program as text: the data in lines of 16 bytes, then the registers.
        private static string Run(string code, int size, string first, string second, int overlap, uint index, uint missing, bool between, out int faults)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Nd3022Model card = new Nd3022Model();
            cpu.IoSink = card;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "the microprogram did not reach IDLE");
            cpu.Run(10);
            ArrayMicroMemory memory = new ArrayMicroMemory(64 * 1024);
            cpu.Memory = memory;

            memory.Write(1 * 2, 2, CapabilityPage);
            memory.Write(PhysicalSegment * 2, 2, 0x4000 | IndexPage);
            memory.Write(CapabilityPage * 2048 + 64, 2, 0x8000 | PhysicalSegment);
            for (uint page = FirstPage; page < FirstPage + Pages; page++)
            {
                if ((missing >> (int)page & 1) == 0)
                {
                    memory.Write(IndexPage * 2048 + page * 2, 2, page + Moved);
                }
            }

            uint bytesOfElement = size == 0 ? 1 : (uint)size;               // 0 is a bit; its strings are counted in bits
            uint a = FirstBorder - 5 * bytesOfElement;
            uint b = overlap == 0 ? SecondBorder - 3 * bytesOfElement : (uint)(a + overlap * bytesOfElement);
            for (uint i = 0; i < Pages * 2048; i++)
            {
                memory.Bytes[(FirstPage + Moved) * 2048 + i] = (byte)(i * 7);
            }

            for (uint i = 0; i < 256; i++)
            {
                memory.Bytes[Moved * 2048 + Table + i] = (byte)(i is >= 'A' and <= 'Z' ? i + 32 : i == '#' ? 0 : i);
            }

            if (overlap == 0)
            {
                for (int i = 0; i < second.Length; i++)
                {
                    memory.Bytes[Moved * 2048 + b + i] = (byte)second[i];
                }
            }

            for (int i = 0; i < first.Length; i++)
            {
                memory.Bytes[Moved * 2048 + a + i] = (byte)first[i];
            }

            memory.Write(Moved * 2048 + Frame + 8, 4, (uint)(size == 0 ? first.Length * 8 : first.Length / size));
            memory.Write(Moved * 2048 + Frame + 12, 4, a);
            memory.Write(Moved * 2048 + Frame + 16, 4, (uint)(size == 0 ? second.Length * 8 : second.Length / size));
            memory.Write(Moved * 2048 + Frame + 20, 4, b);

            for (uint i = 0; i < 16; i++)
            {
                memory.Write(Context + i * 4, 4, 0x11223344 + i * 0x01010101);
            }

            memory.Write(Context, 4, Program);
            memory.Write(Context + 2 * 4, 4, Frame);
            memory.Write(Context + 4 * 4, 4, index);
            memory.Write(Context + 5 * 4, 4, 1);
            memory.Write(Context + 18 * 4, 4, (MmsChannel.ProccPon << 16) | 1);

            List<byte> program = [];
            string[] parts = code.Split(' ');
            for (int i = 0; i < parts.Length; i++)
            {
                switch (parts[i])
                {
                    case "FIRST":
                        Word(program, a);
                        break;
                    case "SECOND":
                        Word(program, b);
                        break;
                    case "TABLE":
                        Word(program, Table);
                        break;
                    default:
                        program.Add(Convert.ToByte(parts[i], 16));
                        break;
                }
            }

            for (int i = 0; i < program.Count; i++)
            {
                memory.Bytes[Program + i] = program[i];     // and 0 after them, an instruction that does not exist
            }

            // The other process has something else in every register, and an instruction that does not exist.
            for (uint i = 0; i < 29; i++)
            {
                memory.Write(OtherContext + i * 4, 4, 0x22 * i);
            }

            memory.Write(OtherContext, 4, OtherProgram);
            memory.Write(OtherContext + 16 * 4, 4, 0);      // S1
            memory.Write(OtherContext + 17 * 4, 4, 0);      // S2
            memory.Write(OtherContext + 18 * 4, 4, (MmsChannel.ProccPon << 16) | 1);

            ushort[] m = card.Nd100Memory;
            Send(cpu, card, Message, X5Cpu, 0x13);          // 23B, start
            faults = 0;
            while (m[Message + 14] == PageFault)
            {
                uint page = (((uint)m[Message + 15] << 16) | m[Message + 16]) >> 11;
                Assert.That(page < 32 && (missing >> (int)page & 1) != 0 && memory.Read(IndexPage * 2048 + page * 2, 2) == 0, Is.True, $"a fault for page {page}, which is there");
                memory.Write(IndexPage * 2048 + page * 2, 2, page + Moved);
                faults++;
                if (between)
                {
                    Send(cpu, card, OtherMessage, X5Cpu + 1, 0x13);
                    Assert.That(m[OtherMessage + 14], Is.EqualTo(IllegalInstruction), "the other process did not run");
                }

                Send(cpu, card, Message, X5Cpu, 0x15);      // 25B, continue
            }

            Assert.That(m[Message + 14], Is.EqualTo(IllegalInstruction), "the program did not get to its end");
            Assert.That(((uint)m[Message + 12] << 16) | m[Message + 13], Is.EqualTo(Program + (uint)program.Count), "P");

            // The registers are only written to memory when another process gets the CPU.
            Send(cpu, card, OtherMessage, X5Cpu + 1, 0x13);
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < Pages * 2048; i += 16)
            {
                text.Append($"{FirstPage * 2048 + i:X}: ").AppendLine(Convert.ToHexString(memory.Bytes, (int)((FirstPage + Moved) * 2048) + i, 16));
            }

            for (uint i = 0; i < Saved; i++)
            {
                text.Append($"register {i}: ").AppendLine(memory.Read(Context + i * 4, 4).ToString("X8"));
            }

            return text.ToString();
        }

        /// <summary>
        /// The same with and without page faults.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction in hexadecimal, with FIRST, SECOND and TABLE for the three addresses.
        /// </param>
        /// <param name="size">
        /// The bytes of an element, 0 for bits.
        /// </param>
        /// <param name="first">
        /// The first string; 5 elements are before the page border.
        /// </param>
        /// <param name="second">
        /// The second string; 3 elements are before the page border.
        /// </param>
        /// <param name="overlap">
        /// Where the second string starts, in elements from the start of the first; 0 when it has a place of its own.
        /// </param>
        /// <param name="index">
        /// The first index register, or the value for a fill.
        /// </param>
        [TestCase("BY BMOVE", "FD 20 FIRST SECOND 17", 1, "AFKPUZEJOTYDINSXCHMRWBG", "", 0, 0x1u, TestName = "BY_BMOVE")]
        [TestCase("BY BMOVE, overlap upwards", "FD 20 FIRST SECOND 17", 1, "AFKPUZEJOTYDINSXCHMRWBG", "", 2, 0x1u, TestName = "BY_BMOVE_overlap_upwards")]
        [TestCase("BY BMOVE, overlap downwards", "FD 20 FIRST SECOND 17", 1, "AFKPUZEJOTYDINSXCHMRWBG", "", -2, 0x1u, TestName = "BY_BMOVE_overlap_downwards")]
        [TestCase("BY BMOVE of a register", "FD 20 D1 SECOND 17", 1, "", "", 0, 0x1u, TestName = "BY_BMOVE_of_a_register")]
        [TestCase("H BMOVE", "FE 78 FIRST SECOND 0C", 2, "AFKPUZEJOTYDINSXCHMRWBGL", "", 0, 0x1u, TestName = "H_BMOVE")]
        [TestCase("H BMOVE, overlap upwards", "FE 78 FIRST SECOND 0C", 2, "AFKPUZEJOTYDINSXCHMRWBGL", "", 2, 0x1u, TestName = "H_BMOVE_overlap_upwards")]
        [TestCase("H BMOVE, overlap downwards", "FE 78 FIRST SECOND 0C", 2, "AFKPUZEJOTYDINSXCHMRWBGL", "", -2, 0x1u, TestName = "H_BMOVE_overlap_downwards")]
        [TestCase("H BMOVE of a register", "FE 78 D1 SECOND 0C", 2, "", "", 0, 0x1u, TestName = "H_BMOVE_of_a_register")]
        [TestCase("W BMOVE", "FE 79 FIRST SECOND 09", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "", 0, 0x1u, TestName = "W_BMOVE")]
        [TestCase("W BMOVE, overlap upwards", "FE 79 FIRST SECOND 09", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "", 2, 0x1u, TestName = "W_BMOVE_overlap_upwards")]
        [TestCase("W BMOVE, overlap downwards", "FE 79 FIRST SECOND 09", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "", -2, 0x1u, TestName = "W_BMOVE_overlap_downwards")]
        [TestCase("W BMOVE of a register", "FE 79 D1 SECOND 09", 4, "", "", 0, 0x1u, TestName = "W_BMOVE_of_a_register")]
        [TestCase("F BMOVE", "FE 7A FIRST SECOND 09", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "", 0, 0x1u, TestName = "F_BMOVE")]
        [TestCase("F BMOVE, overlap upwards", "FE 7A FIRST SECOND 09", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "", 2, 0x1u, TestName = "F_BMOVE_overlap_upwards")]
        [TestCase("F BMOVE, overlap downwards", "FE 7A FIRST SECOND 09", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "", -2, 0x1u, TestName = "F_BMOVE_overlap_downwards")]
        [TestCase("F BMOVE of a register", "FE 7A D1 SECOND 09", 4, "", "", 0, 0x1u, TestName = "F_BMOVE_of_a_register")]
        [TestCase("D BMOVE", "FE 7B FIRST SECOND 09", 8, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", "", 0, 0x1u, TestName = "D_BMOVE")]
        [TestCase("D BMOVE, overlap upwards", "FE 7B FIRST SECOND 09", 8, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", "", 2, 0x1u, TestName = "D_BMOVE_overlap_upwards")]
        [TestCase("D BMOVE, overlap downwards", "FE 7B FIRST SECOND 09", 8, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", "", -2, 0x1u, TestName = "D_BMOVE_overlap_downwards")]
        [TestCase("D BMOVE of a register", "FE 7B D1 SECOND 09", 8, "", "", 0, 0x1u, TestName = "D_BMOVE_of_a_register")]
        [TestCase("BI SMOVE", "FD 66 42 44", 0, "AFKPUZEJO", "AFKPUZEJO", 0, 0x1u, TestName = "BI_SMOVE")]
        [TestCase("BI SMOVN", "FD 76 42 44 CD 3E", 0, "AFKPUZEJO", "AFKPUZEJO", 0, 0x1u, TestName = "BI_SMOVN")]
        [TestCase("BI SMOVE, overlap upwards", "FD 66 42 44", 0, "AFKPUZEJO", "AFKPUZEJO", 2, 0x1u, TestName = "BI_SMOVE_overlap_upwards")]
        [TestCase("BI SMOVN, overlap upwards", "FD 76 42 44 CD 3E", 0, "AFKPUZEJO", "AFKPUZEJO", 2, 0x1u, TestName = "BI_SMOVN_overlap_upwards")]
        [TestCase("BI SMOVE, overlap downwards", "FD 66 42 44", 0, "AFKPUZEJO", "AFKPUZEJO", -2, 0x1u, TestName = "BI_SMOVE_overlap_downwards")]
        [TestCase("BI SMOVN, overlap downwards", "FD 76 42 44 CD 3E", 0, "AFKPUZEJO", "AFKPUZEJO", -2, 0x1u, TestName = "BI_SMOVN_overlap_downwards")]
        [TestCase("BI SFILL", "FD 7C 44", 0, "", "AFKPUZEJO", 0, 0x11223345u, TestName = "BI_SFILL")]
        [TestCase("BI SFILLN", "FD 94 44 CD 3E", 0, "", "AFKPUZEJO", 0, 0x11223345u, TestName = "BI_SFILLN")]
        [TestCase("BY SMOVE", "FD 67 42 44", 1, "AFKPUZEJOTYDINSXCHMRWBG", "AFKPUZEJOTYDINSXCHMRWBG", 0, 0x1u, TestName = "BY_SMOVE")]
        [TestCase("BY SMOVN", "FD 77 42 44 15", 1, "AFKPUZEJOTYDINSXCHMRWBG", "AFKPUZEJOTYDINSXCHMRWBG", 0, 0x1u, TestName = "BY_SMOVN")]
        [TestCase("BY SMOVE, overlap upwards", "FD 67 42 44", 1, "AFKPUZEJOTYDINSXCHMRWBG", "AFKPUZEJOTYDINSXCHMRWBG", 2, 0x1u, TestName = "BY_SMOVE_overlap_upwards")]
        [TestCase("BY SMOVN, overlap upwards", "FD 77 42 44 15", 1, "AFKPUZEJOTYDINSXCHMRWBG", "AFKPUZEJOTYDINSXCHMRWBG", 2, 0x1u, TestName = "BY_SMOVN_overlap_upwards")]
        [TestCase("BY SMOVE, overlap downwards", "FD 67 42 44", 1, "AFKPUZEJOTYDINSXCHMRWBG", "AFKPUZEJOTYDINSXCHMRWBG", -2, 0x1u, TestName = "BY_SMOVE_overlap_downwards")]
        [TestCase("BY SMOVN, overlap downwards", "FD 77 42 44 15", 1, "AFKPUZEJOTYDINSXCHMRWBG", "AFKPUZEJOTYDINSXCHMRWBG", -2, 0x1u, TestName = "BY_SMOVN_overlap_downwards")]
        [TestCase("BY SFILL", "FD 80 44", 1, "", "AFKPUZEJOTYDINSXCHMRWBG", 0, 0x11223345u, TestName = "BY_SFILL")]
        [TestCase("BY SFILLN", "FD 98 44 15", 1, "", "AFKPUZEJOTYDINSXCHMRWBG", 0, 0x11223345u, TestName = "BY_SFILLN")]
        [TestCase("H SMOVE", "FD 68 42 44", 2, "AFKPUZEJOTYDINSXCHMRWBGL", "AFKPUZEJOTYDINSXCHMRWBGL", 0, 0x1u, TestName = "H_SMOVE")]
        [TestCase("H SMOVN", "FD 78 42 44 0A", 2, "AFKPUZEJOTYDINSXCHMRWBGL", "AFKPUZEJOTYDINSXCHMRWBGL", 0, 0x1u, TestName = "H_SMOVN")]
        [TestCase("H SMOVE, overlap upwards", "FD 68 42 44", 2, "AFKPUZEJOTYDINSXCHMRWBGL", "AFKPUZEJOTYDINSXCHMRWBGL", 2, 0x1u, TestName = "H_SMOVE_overlap_upwards")]
        [TestCase("H SMOVN, overlap upwards", "FD 78 42 44 0A", 2, "AFKPUZEJOTYDINSXCHMRWBGL", "AFKPUZEJOTYDINSXCHMRWBGL", 2, 0x1u, TestName = "H_SMOVN_overlap_upwards")]
        [TestCase("H SMOVE, overlap downwards", "FD 68 42 44", 2, "AFKPUZEJOTYDINSXCHMRWBGL", "AFKPUZEJOTYDINSXCHMRWBGL", -2, 0x1u, TestName = "H_SMOVE_overlap_downwards")]
        [TestCase("H SMOVN, overlap downwards", "FD 78 42 44 0A", 2, "AFKPUZEJOTYDINSXCHMRWBGL", "AFKPUZEJOTYDINSXCHMRWBGL", -2, 0x1u, TestName = "H_SMOVN_overlap_downwards")]
        [TestCase("H SFILL", "FD 84 44", 2, "", "AFKPUZEJOTYDINSXCHMRWBGL", 0, 0x11223345u, TestName = "H_SFILL")]
        [TestCase("H SFILLN", "FD 9C 44 0A", 2, "", "AFKPUZEJOTYDINSXCHMRWBGL", 0, 0x11223345u, TestName = "H_SFILLN")]
        [TestCase("W SMOVE", "FD 69 42 44", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 0, 0x1u, TestName = "W_SMOVE")]
        [TestCase("W SMOVN", "FD 79 42 44 07", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 0, 0x1u, TestName = "W_SMOVN")]
        [TestCase("W SMOVE, overlap upwards", "FD 69 42 44", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 2, 0x1u, TestName = "W_SMOVE_overlap_upwards")]
        [TestCase("W SMOVN, overlap upwards", "FD 79 42 44 07", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 2, 0x1u, TestName = "W_SMOVN_overlap_upwards")]
        [TestCase("W SMOVE, overlap downwards", "FD 69 42 44", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", -2, 0x1u, TestName = "W_SMOVE_overlap_downwards")]
        [TestCase("W SMOVN, overlap downwards", "FD 79 42 44 07", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", -2, 0x1u, TestName = "W_SMOVN_overlap_downwards")]
        [TestCase("W SFILL", "FD 88 44", 4, "", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 0, 0x11223345u, TestName = "W_SFILL")]
        [TestCase("W SFILLN", "FD A0 44 07", 4, "", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 0, 0x11223345u, TestName = "W_SFILLN")]
        [TestCase("F SMOVE", "FD 6A 42 44", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 0, 0x1u, TestName = "F_SMOVE")]
        [TestCase("F SMOVN", "FD 7A 42 44 07", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 0, 0x1u, TestName = "F_SMOVN")]
        [TestCase("F SMOVE, overlap upwards", "FD 6A 42 44", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 2, 0x1u, TestName = "F_SMOVE_overlap_upwards")]
        [TestCase("F SMOVN, overlap upwards", "FD 7A 42 44 07", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 2, 0x1u, TestName = "F_SMOVN_overlap_upwards")]
        [TestCase("F SMOVE, overlap downwards", "FD 6A 42 44", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", -2, 0x1u, TestName = "F_SMOVE_overlap_downwards")]
        [TestCase("F SMOVN, overlap downwards", "FD 7A 42 44 07", 4, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", -2, 0x1u, TestName = "F_SMOVN_overlap_downwards")]
        [TestCase("F SFILL", "FD 8C 44", 4, "", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 0, 0x11223345u, TestName = "F_SFILL")]
        [TestCase("F SFILLN", "FD A4 44 07", 4, "", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOT", 0, 0x11223345u, TestName = "F_SFILLN")]
        [TestCase("D SMOVE", "FD 6B 42 44", 8, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", 0, 0x1u, TestName = "D_SMOVE")]
        [TestCase("D SMOVN", "FD 7B 42 44 07", 8, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", 0, 0x1u, TestName = "D_SMOVN")]
        [TestCase("D SMOVE, overlap upwards", "FD 6B 42 44", 8, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", 2, 0x1u, TestName = "D_SMOVE_overlap_upwards")]
        [TestCase("D SMOVN, overlap upwards", "FD 7B 42 44 07", 8, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", 2, 0x1u, TestName = "D_SMOVN_overlap_upwards")]
        [TestCase("D SMOVE, overlap downwards", "FD 6B 42 44", 8, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", -2, 0x1u, TestName = "D_SMOVE_overlap_downwards")]
        [TestCase("D SMOVN, overlap downwards", "FD 7B 42 44 07", 8, "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", -2, 0x1u, TestName = "D_SMOVN_overlap_downwards")]
        [TestCase("D SFILL", "FD 90 44", 8, "", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", 0, 0x11223345u, TestName = "D_SFILL")]
        [TestCase("D SFILLN", "FD A8 44 07", 8, "", "AFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMRWBGLQVAFKPUZEJOTYDINSXCHMR", 0, 0x11223345u, TestName = "D_SFILLN")]
        [TestCase("BY SMVWH", "FD 72 42 44 CD 40 CD 40", 1, "AAAAAAAAAAAAAAAAAAAA1CD", ".......................", 0, 0x0u, TestName = "BY_SMVWH")]
        [TestCase("BY SMVUN", "FD 73 42 44 CD 40 CD 00", 1, "ABCDEFGHIJKLMNOPQRST1UV", ".......................", 0, 0x0u, TestName = "BY_SMVUN")]
        [TestCase("BY SMVTR", "FD 74 42 44 TABLE", 1, "ABCDEFGHIJKLMNOPQRSTUVW", "ABCDEFGHIJKLMNOPQRSTUVW", 0, 0x1u, TestName = "BY_SMVTR")]
        [TestCase("BY SMVTR, overlap upwards", "FD 74 42 44 TABLE", 1, "ABCDEFGHIJKLMNOPQRSTUVW", "ABCDEFGHIJKLMNOPQRSTUVW", 2, 0x1u, TestName = "BY_SMVTR_overlap_upwards")]
        [TestCase("BY SMVTR, overlap downwards", "FD 74 42 44 TABLE", 1, "ABCDEFGHIJKLMNOPQRSTUVW", "ABCDEFGHIJKLMNOPQRSTUVW", -2, 0x1u, TestName = "BY_SMVTR_overlap_downwards")]
        [TestCase("BY SMVTU", "FD 75 42 44 TABLE", 1, "ABCDEFGHIJKLMNOPQRST#XY", ".......................", 0, 0x0u, TestName = "BY_SMVTU")]
        [TestCase("BY SCOMP", "FD AC 42 44", 1, "ABCDEFGHIJKLMNOPQRSTUVW", "ABCDEFGHIJKLMNOPQRSTUVW", 0, 0x1u, TestName = "BY_SCOMP")]
        [TestCase("BY SCOMP, not equal", "FD AC 42 44", 1, "ABCDEFGHIJKLMNOPQRSTUVW", "ABCDEFGHIJKLMNOPQRSTZZZ", 0, 0x1u, TestName = "BY_SCOMP_not_equal")]
        [TestCase("BY SCOTR", "FD AD 42 44 TABLE", 1, "ABCDEFGHIJKLMNOPQRSTUVW", "abcdefghijklmnopqrstuvw", 0, 0x1u, TestName = "BY_SCOTR")]
        [TestCase("BY SCOPA", "FD BE 42 44 CD 20", 1, "ABCDEFGHIJKLMNO        ", "ABCDEFGHIJKLMNO", 0, 0x1u, TestName = "BY_SCOPA")]
        [TestCase("BY SCOPT", "FD BF 42 44 TABLE CD 20", 1, "ABCDEFGHIJKLMNO        ", "abcdefghijklmno", 0, 0x1u, TestName = "BY_SCOPT")]
        [TestCase("BY SSKIP", "FD AE 42 CD 41", 1, "AAAAAAAAAAAAAAAAAAAABCD", "", 0, 0x1u, TestName = "BY_SSKIP")]
        [TestCase("BY SLOCA", "FD B0 42 CD 57", 1, "ABCDEFGHIJKLMNOPQRSTUVW", "", 0, 0x1u, TestName = "BY_SLOCA")]
        [TestCase("BI SLOCA", "FD AF 42 00", 0, "\u00FF\u00FF\u00FF\u00FF\u00FF\u00FF\u00FF\u00FF\u00FE", "", 0, 0x1u, TestName = "BI_SLOCA")]
        [TestCase("BY SSCAN", "FD B1 42 CD 80 TABLE", 1, "ABCDEFGHIJKLMNOPQRSTUVW", "", 0, 0x1u, TestName = "BY_SSCAN")]
        [TestCase("BY SSPAN", "FD B2 42 CD 60 TABLE", 1, "ABCDEFGHIJKLMNOPQRSTUVW", "", 0, 0x1u, TestName = "BY_SSPAN")]
        [TestCase("BY SMATCH", "FD B3 42 44", 1, "QRSTUV", "ABCDEFGHIJKLMNOPQRSTUVW", 0, 0x0u, TestName = "BY_SMATCH")]
        [TestCase("BY SSPAR", "FD B4 42 02", 1, "ABCDEFGHIJKLMNOPQRSTUVW", "", 0, 0x1u, TestName = "BY_SSPAR")]
        [TestCase("BY SCHPAR", "FD B5 42 03", 1, "\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1\u00C1B", "", 0, 0x1u, TestName = "BY_SCHPAR")]
        // Five levels: from 2FEC to 3FF4, 3000, 4000, 2FF0 and 2FF4. With seven, the chain ends at 2FF4, which holds 0.
        [TestCase("W CHAIN, 5 levels", "FD 6C FIRST 00 05", 4, "\u0000\u0000\u003F\u00F4\u0000\u0000\u002F\u00F4\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0040\u0000", "\u0000\u0000\u0030\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u002F\u00F0", 0, 0x1u, TestName = "W_CHAIN_5_levels")]
        [TestCase("W CHAIN, 7 levels", "FD 6C FIRST 00 07", 4, "\u0000\u0000\u003F\u00F4\u0000\u0000\u002F\u00F4\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0040\u0000", "\u0000\u0000\u0030\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u002F\u00F0", 0, 0x1u, TestName = "W_CHAIN_7_levels")]
        public void GoesOnWhereItWas(string name, string code, int size, string first, string second, int overlap, uint index)
        {
            string[] expected = Run(code, size, first, second, overlap, index, 0, false, out int none).Split(Environment.NewLine);
            Assert.That(none, Is.Zero);
            StringBuilder wrong = new StringBuilder();
            for (int variant = 0; variant < Missing.Length * 2; variant++)
            {
                string how = $"{name}, pages missing {Missing[variant / 2]:X}, {(variant & 1)} process between: ";
                try
                {
                    string[] result = Run(code, size, first, second, overlap, index, Missing[variant / 2], (variant & 1) != 0, out int faults).Split(Environment.NewLine);
                    if (faults == 0)
                    {
                        wrong.Append(how).AppendLine("no page fault");
                    }

                    for (int i = 0; i < expected.Length; i++)
                    {
                        if (result[i] != expected[i])
                        {
                            wrong.Append(how).Append(result[i]).Append(", expected ").AppendLine(expected[i]);
                        }
                    }
                }
                catch (InvalidOperationException e)
                {
                    wrong.Append(how).AppendLine(e.Message);
                }
            }

            Assert.That(wrong.ToString(), Is.Empty);
        }
    }
}
