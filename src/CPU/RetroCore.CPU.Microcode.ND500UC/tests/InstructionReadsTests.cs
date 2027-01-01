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
    /// The prefetch reads each byte of the program once.
    /// </summary>
    /// <remarks>
    /// The prefetch board takes the bytes of the program one after the other through its own memory channel, and its counter goes on by what it
    /// has taken (NEC-01, the prefetch processor). A byte that is read twice is a second memory request that the machine does not make.
    /// </remarks>
    [TestFixture]
    public sealed class InstructionReadsTests
    {
        private const uint Program = 0x5000;
        private const uint Routine = 0x5100;
        private const uint Local = 0x2000;
        private const int DispatchEntry = 0x12FF;           // 011377B: DP := P, PRF,START, JMPMAP

        private static readonly byte[] s_code =
        [
            0x0C, 0x05,                                     // W1 := 5
            0x54, 0xD0,                                     // W1 + R1
            0x0D, 0x07,                                     // W2 := 7
            0x54, 0xD1,                                     // W1 + R2
            0x0E, 0x01,                                     // W3 := 1
            0x0E, 0x02,                                     // W3 := 2
            0x0E, 0x03,                                     // W3 := 3
        ];

        // Each loop ends with GO:B back to its start. The displacement counts from the GO.
        private static readonly byte[] s_jumpLoop =
        [
            0x0C, 0x05,                                     // W1 := 5
            0x54, 0xD0,                                     // W1 + R1
            0xC0, 0xFC,                                     // GO to the start
        ];

        private static readonly byte[] s_callLoop =
        [
            0xC3, 0x00, 0x00, 0x51, 0x00, 0x00,             // CALL the routine, no arguments
            0xC0, 0xFA,                                     // GO to the start
        ];

        private static readonly byte[] s_routine = [0x9C, 0x0C, 0x07, 0x82];    // ENTD, W1 := 7, RETD

        /// <summary>
        /// Instructions that follow each other: every byte of the second, third and fourth is read once.
        /// </summary>
        [Test]
        public void EachByteOfAnInstruction_IsReadOnce()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            cpu.Run(200);                                   // to IDLE
            CountingMemory memory = new CountingMemory(64 * 1024);
            s_code.CopyTo(memory.Bytes, (int)Program);
            cpu.Memory = memory;
            cpu.Regs.P = Program;
            cpu.State.Mpc = DispatchEntry;
            long before = cpu.Prefetch.InstructionsCompleted;
            for (int word = 0; word < 100 && cpu.Prefetch.InstructionsCompleted - before < 4; word++)
            {
                cpu.Tick();
            }

            Assert.That(cpu.Prefetch.InstructionsCompleted - before, Is.EqualTo(4), "four instructions ran");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(17u), "W1 = 5 + 5 + 7");
            for (uint address = Program + 2; address < Program + 8; address++)
            {
                Assert.That(memory.Reads[address], Is.EqualTo(1), $"reads of the byte at {address:X}");
            }
        }

        /// <summary>
        /// A loop that runs many times: every byte of the program is read once in each pass. The instruction after a jump, a call and a
        /// return is started by the microprogram (PRF,START), and its bytes are read once too.
        /// </summary>
        /// <param name="loop">
        /// The name of the loop.
        /// </param>
        [TestCase("Jump")]
        [TestCase("Call")]
        public void EachByteOfALoop_IsReadOnceInEachPass(string loop)
        {
            byte[] code = loop == "Jump" ? s_jumpLoop : s_callLoop;
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            cpu.Run(200);                                   // to IDLE
            CountingMemory memory = new CountingMemory(64 * 1024);
            code.CopyTo(memory.Bytes, (int)Program);
            s_routine.CopyTo(memory.Bytes, (int)Routine);
            cpu.Memory = memory;
            cpu.Regs.P = Program;
            cpu.Regs.B = Local;
            cpu.State.Mpc = DispatchEntry;
            cpu.Run(1000);
            Assert.That(cpu.Regs.S2, Is.Zero, "no trap came");

            // The last byte of the loop says how many passes there were. The prefetch is ahead of the microprogram, so a byte before it may have one more.
            int passes = memory.Reads[Program + code.Length - 1];
            string counts = string.Join(" ", memory.Reads.AsSpan((int)Program, code.Length).ToArray())
                + ", routine " + string.Join(" ", memory.Reads.AsSpan((int)Routine, s_routine.Length).ToArray());
            Assert.That(passes, Is.GreaterThan(20), "the loop ran");
            for (int i = 0; i < code.Length; i++)
            {
                Assert.That(memory.Reads[Program + i], Is.InRange(passes, passes + 1), $"reads of byte {i} of the loop: {counts}");
            }

            if (loop == "Call")
            {
                for (int i = 0; i < s_routine.Length; i++)
                {
                    Assert.That(memory.Reads[Routine + i], Is.InRange(passes, passes + 1), $"reads of byte {i} of the routine: {counts}");
                }
            }
        }

        // A memory that counts how often each byte is read.
        private sealed class CountingMemory : IMicroMemory
        {
            public readonly byte[] Bytes;
            public readonly int[] Reads;

            public CountingMemory(int size)
            {
                Bytes = new byte[size];
                Reads = new int[size];
            }

            public uint Read(uint byteAddress, int byteWidth)
            {
                uint value = 0;
                for (int i = 0; i < byteWidth; i++)
                {
                    Reads[byteAddress + (uint)i]++;
                    value = (value << 8) | Bytes[byteAddress + (uint)i];
                }

                return value;
            }

            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                for (int i = byteWidth - 1; i >= 0; i--)
                {
                    Bytes[byteAddress + (uint)i] = (byte)value;
                    value >>= 8;
                }
            }
        }
    }
}
