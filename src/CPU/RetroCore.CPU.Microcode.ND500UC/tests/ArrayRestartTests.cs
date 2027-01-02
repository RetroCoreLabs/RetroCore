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
    /// An array instruction that a page fault stops in the middle goes on where it was.
    /// </summary>
    /// <remarks>
    /// The microprogram sets "part done" in S1 when it has started, keeps its counters in registers that are saved with the process, and takes
    /// the way for a restart when it finds the bit set (<c>COND,PDONE</c>; guide ND-05.012.01, 16.3). Every vector here lies over a page
    /// border with its second page missing. The test does the ND-100's part: it brings in the page of the fault message and continues the
    /// process, straight away or after another process has run and has had all registers for itself. The result must be the same, word for word, as with all pages in memory from the start. Many of the functions work in the
    /// place of their operand, or add up, so an element that is done twice, or not at all, shows.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.Children)]
    public sealed class ArrayRestartTests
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
        private const uint A = 0x3000 - 5 * 4;              // the first 5 elements in page 5, the rest in page 6
        private const uint B = 0x4000 - 3 * 4;              // 3 in page 7, the rest in page 8
        private const uint C = 0x5000 - 7 * 4;              // 7 in page 9, the rest in page 10
        private const uint N = 12;

        private static uint F(double value) => Float500.FromDouble(value, out _, out _);

        // Gives the CPU a message and runs it until it has answered.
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

        // The number of page faults, and all data when the program is at its end.
        private static byte[] Run(ushort opcode, uint function, uint[] block, bool missing, bool between, out int faults, uint[]? a = null, uint[]? b = null)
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
                if (!missing || page is not (6 or 8 or 10))
                {
                    memory.Write(IndexPage * 2048 + page * 2, 2, page + Moved);
                }
            }

            memory.Write(Context, 4, Program);
            memory.Write(Context + 2 * 4, 4, Frame);
            memory.Write(Context + 3 * 4, 4, function);     // R
            memory.Write(Context + 18 * 4, 4, (MmsChannel.ProccPon << 16) | 1);
            for (uint i = 0; i < 4; i++)
            {
                memory.Write(Context + (4 + i) * 4, 4, 0x11111111 * (i + 1));
            }

            memory.Write(Program, 2, opcode);
            memory.Write(Program + 2, 2, 0x4500);           // B.24B, and an instruction that does not exist

            for (uint i = 0; i < block.Length; i++)
            {
                memory.Write(Moved * 2048 + Frame + 0x14 + i * 4, 4, block[i]);
            }

            for (uint i = 0; i < N * 2; i++)
            {
                memory.Write(Moved * 2048 + A + i * 4, 4, F((i & 1) == 0 ? i + 1.5 : -0.25 * i));
                memory.Write(Moved * 2048 + B + i * 4, 4, F((i % 3) == 0 ? -2.5 - i : i + 0.5));
                memory.Write(Moved * 2048 + C + i * 4, 4, F(100 + i));
            }

            // A function that needs numbers of a kind of its own gets them in the place of the ones above.
            for (uint i = 0; a != null && i < a.Length; i++)
            {
                memory.Write(Moved * 2048 + A + i * 4, 4, a[i]);
            }

            for (uint i = 0; b != null && i < b.Length; i++)
            {
                memory.Write(Moved * 2048 + B + i * 4, 4, b[i]);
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
                uint address = ((uint)m[Message + 15] << 16) | m[Message + 16];
                uint missed = address >> 11;
                Assert.That(missed, Is.AnyOf(6u, 8u, 10u), $"page fault at {address:X}");
                Assert.That(memory.Read(IndexPage * 2048 + missed * 2, 2), Is.Zero, "a fault for a page that is there");
                memory.Write(IndexPage * 2048 + missed * 2, 2, missed + Moved);
                faults++;
                if (between)
                {
                    Send(cpu, card, OtherMessage, X5Cpu + 1, 0x13);
                    Assert.That(m[OtherMessage + 14], Is.EqualTo(IllegalInstruction), "the other process did not run");
                    Assert.That(m[OtherMessage + 13], Is.EqualTo(OtherProgram), "P of the other process");
                }

                Send(cpu, card, Message, X5Cpu, 0x15);      // 25B, continue
            }

            Assert.That(m[Message + 14], Is.EqualTo(IllegalInstruction), "the program did not get to its end");
            Assert.That(((uint)m[Message + 12] << 16) | m[Message + 13], Is.EqualTo(Program + 3), "P");
            return memory.Bytes[(int)((FirstPage + Moved) * 2048)..(int)((FirstPage + Moved + Pages) * 2048)];
        }

        /// <summary>
        /// The same with and without page faults.
        /// </summary>
        /// <param name="function">
        /// The number of the function.
        /// </param>
        /// <param name="faults">
        /// How many of the pages it needs: one for each vector.
        /// </param>
        /// <param name="block">
        /// The block of parameters.
        /// </param>
        [TestCase(0x01u, 2, new uint[] { A, 1, B, 1, A, 1, N }, Description = "VADD in the place of A")]
        [TestCase(0x01u, 3, new uint[] { A, 1, B, 2, C, 1, N }, Description = "VADD")]
        [TestCase(0x02u, 2, new uint[] { A, 1, B, 1, B, 1, N }, Description = "VSUB in the place of B")]
        [TestCase(0x03u, 2, new uint[] { A, 1, B, 1, A, 1, N }, Description = "VMUL in the place of A")]
        [TestCase(0x04u, 2, new uint[] { A, 1, B, 1, B, 1, N }, Description = "VDIV in the place of B")]
        [TestCase(0x05u, 3, new uint[] { A, 1, B, 1, C, 1, N }, Description = "VMAX")]
        [TestCase(0x06u, 3, new uint[] { A, 1, B, 1, C, 1, N }, Description = "VMIN")]
        [TestCase(0x07u, 3, new uint[] { A, 1, B, 1, C, 1, N }, Description = "VMAXMG")]
        [TestCase(0x08u, 3, new uint[] { A, 1, B, 1, C, 1, N }, Description = "VMINMG")]
        [TestCase(0x09u, 1, new uint[] { A, 1, A, 1, N }, Description = "VSSQ in place")]
        [TestCase(0x0Au, 2, new uint[] { A, 1, C, 1, N }, Description = "VABS")]
        [TestCase(0x0Bu, 2, new uint[] { A, 2, C, 1, N }, Description = "VSQRT")]
        [TestCase(0x0Cu, 1, new uint[] { A, 1, A, 1, N }, Description = "VSIN in place")]
        [TestCase(0x0Du, 1, new uint[] { A, 1, A, 1, N }, Description = "VCOS in place")]
        [TestCase(0x0Eu, 2, new uint[] { A, 1, C, 2, N }, Description = "VMOV")]
        [TestCase(0x0Fu, 1, new uint[] { A, 1, A, 1, N }, Description = "NDFPCV in place")]
        [TestCase(0x10u, 1, new uint[] { A, 1, A, 1, N }, Description = "IBMFPCV in place")]
        [TestCase(0x11u, 1, new uint[] { A, 1, C, N }, Description = "SVE")]
        [TestCase(0x12u, 1, new uint[] { A, 1, C, N }, Description = "SVS")]
        [TestCase(0x13u, 1, new uint[] { A, 1, C, N }, Description = "VAVGABS")]
        [TestCase(0x14u, 1, new uint[] { A, 1, C, N }, Description = "MAXV")]
        [TestCase(0x15u, 1, new uint[] { A, 1, C, N }, Description = "MINV")]
        [TestCase(0x16u, 1, new uint[] { A, 1, C, N }, Description = "MAXMGV")]
        [TestCase(0x17u, 1, new uint[] { A, 1, C, N }, Description = "MINMGV")]
        [TestCase(0x18u, 1, new uint[] { A, 1, C, N }, Description = "MAXMIN")]
        [TestCase(0x19u, 1, new uint[] { A, 1, C, N }, Description = "MXMNMG")]
        [TestCase(0x1Au, 1, new uint[] { A, 1, B, A, 1, N }, Description = "VSADD in place")]
        [TestCase(0x1Bu, 1, new uint[] { A, 1, B, A, 1, N }, Description = "VSMUL in place")]
        [TestCase(0x1Cu, 1, new uint[] { A, 1, B, A, 1, N }, Description = "VDIVS in place")]
        [TestCase(0x1Du, 2, new uint[] { A, 1, B, 1, C, N }, Description = "DOTPR")]
        [TestCase(0x1Eu, 1, new uint[] { C, 1, N }, Description = "VCLR")]
        [TestCase(0x1Fu, 3, new uint[] { A, 1, B, 1, C, 1, N, 5 }, Description = "CONV")]
        [TestCase(0x20u, 2, new uint[] { A, 2, B, 2, A, 2, 6, 1 }, Description = "CVMUL in the place of A")]
        [TestCase(0x21u, 1, new uint[] { A, A, N, 1 }, Description = "VTAPER in place")]
        [TestCase(0x22u, 1, new uint[] { A, 1, A, 1, N }, Description = "VSQ in place")]
        [TestCase(0x23u, 1, new uint[] { 0x40400000, 0x40000000, C, 1, N }, Description = "VGEN")]
        [TestCase(0x26u, 2, new uint[] { A, C, 14, N }, Description = "PREDICT")]
        [TestCase(0x29u, 1, new uint[] { A, C, C + 4, N }, Description = "VFLNZ")]
        [TestCase(0x2Bu, 2, new uint[] { A, 1, 0x40C00000, B, 1, B, 1, N }, Description = "VSMADD in the place of B")]
        [TestCase(0x30u, 1, new uint[] { A, A, 2, N }, Description = "APMOVE in place")]
        [TestCase(0x33u, 2, new uint[] { A, 1, C, 1, N }, Description = "VSWAP")]
        [TestCase(0x34u, 1, new uint[] { A, 1, A, 1, N }, Description = "VNEG in place")]
        [TestCase(0x35u, 1, new uint[] { A, 1, C, N }, Description = "SVEMG")]
        [TestCase(0x36u, 1, new uint[] { A, 1, C, N }, Description = "SVESQ")]
        [TestCase(0x37u, 3, new uint[] { A, 1, B, 1, C, 1, N, 5 }, Description = "CONV, the second form")]
        public void GoesOnWhereItWas(uint function, int faults, uint[] block)
        {
            byte[] expected = Run(0xFF4F, function, block, false, false, out int none);
            Assert.That(none, Is.Zero);
            Compare(Run(0xFF4F, function, block, true, false, out int count), expected, count, faults, "");
            Compare(Run(0xFF4F, function, block, true, true, out count), expected, count, faults, ", with another process in between");
        }

        /// <summary>
        /// The same with and without page faults, for the functions that take places or pairs and so need numbers of their own: the two
        /// interpolations, the expansion, the two picture functions of 177507B and the division by the count. Each has a way of its own past its first words when it is
        /// started again (014717B, 015021B, 015225B, 015306B, 015350B, 015761B).
        /// </summary>
        /// <param name="name">
        /// The function.
        /// </param>
        /// <param name="faults">
        /// The number of page faults.
        /// </param>
        [TestCase("linear interpolation", 3)]
        [TestCase("sinc interpolation", 3)]
        [TestCase("expand", 2)]
        [TestCase("swath to scan", 2)]
        [TestCase("image build", 2)]
        [TestCase("divide by the count", 1)]
        public void GoesOnWhereItWas_WithNumbersOfItsOwn(string name, int faults)
        {
            ushort opcode = 0xFF4F;
            uint function;
            uint[] block;
            uint[] a = new uint[N];
            for (int i = 0; i < a.Length; i++)
            {
                a[i] = F((i + 1) * (i + 1));
            }

            // Places that go up, one that goes down, one between two eighths and one above the table.
            uint[] b = [F(5.5), F(6.5), F(4.5), F(6.5), F(5.25), F(4.75), F(9.5), F(3.125), F(1.5), F(7.875), F(12), F(2)];
            switch (name)
            {
                case "linear interpolation":
                    function = 0x24;
                    block = [A, B, C, 10, N];
                    break;
                case "sinc interpolation":
                    function = 0x25;
                    block = new uint[5 + 7 * 16];
                    block[0] = A;
                    block[1] = B;
                    block[2] = C;
                    block[3] = 10;
                    block[4] = N;
                    for (int row = 0; row < 7; row++)
                    {
                        for (int i = 0; i < 8; i++)
                        {
                            block[5 + row * 16 + i] = F(i == 3 ? 1 - (row + 1) / 8.0 : i == 4 ? (row + 1) / 8.0 : 0);
                        }
                    }

                    break;
                case "expand":
                    function = 0x2A;
                    block = [A, C, 8, Frame + 0x400];
                    a = [F(1), F(10), F(4), F(40), F(9), F(65), F(12), F(80)];
                    break;
                case "swath to scan":
                    // 177507B with 1 in R: 32 lines of 32 points are turned a quarter. The block holds the two addresses, the count and one mask for each bit.
                    opcode = 0xFF47;
                    function = 1;
                    block = new uint[3 + 32];
                    block[0] = A;
                    block[1] = C;
                    block[2] = 32;
                    a = new uint[32];
                    for (int i = 0; i < 32; i++)
                    {
                        block[3 + i] = 0x80000000u >> i;
                        a[i] = 0x9E3779B9u * (uint)(i + 1);
                    }

                    break;
                case "divide by the count":
                    // Function 57B, the last step of a transform back: every one of the count pairs is divided by the count. The count is word 44 (260B).
                    function = 0x2F;
                    block = new uint[45];
                    block[0] = A;
                    block[44] = N;
                    a = new uint[2 * N];
                    for (int i = 0; i < a.Length; i++)
                    {
                        a[i] = F((i + 1) * 12);
                    }

                    break;
                default:
                    // 177507B with 2 in R: runs of points are set in a picture. The block holds places, counts, the count of runs, the picture and 33 masks.
                    opcode = 0xFF47;
                    function = 2;
                    block = new uint[4 + 33];
                    block[0] = A;
                    block[1] = B;
                    block[2] = 8;
                    block[3] = C;
                    for (int i = 1; i < 33; i++)
                    {
                        block[4 + i] = uint.MaxValue << (32 - i);
                    }

                    a = [4, 28, 40, 70, 100, 130, 230, 290];
                    b = [8, 8, 5, 3, 9, 1, 20, 6];
                    break;
            }

            byte[] expected = Run(opcode, function, block, false, false, out int none, a, b);
            Assert.That(none, Is.Zero);
            Compare(Run(opcode, function, block, true, false, out int count, a, b), expected, count, faults, "");
            Compare(Run(opcode, function, block, true, true, out count, a, b), expected, count, faults, ", with another process in between");
        }

        private static void Compare(byte[] result, byte[] expected, int count, int faults, string how)
        {
            Assert.That(count, Is.EqualTo(faults), "page faults" + how);
            for (int i = 0; i < expected.Length; i += 4)
            {
                Assert.That(Convert.ToHexString(result, i, 4), Is.EqualTo(Convert.ToHexString(expected, i, 4)), $"the word at {FirstPage * 2048 + i:X}{how}");
            }
        }
    }
}
