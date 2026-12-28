//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// <see cref="Mcs51Cpu.Wait"/> passes a program's waiting loop in one step and leaves the core exactly
    /// as running the loop does.
    /// </summary>
    [TestFixture]
    public sealed class Mcs51WaitTests : Mcs51TestFixture
    {
        // MOV TMOD,#t / MOV TCON,#c / MOV SCON,#s / MOV PCON,#p / MOV TH0,#h0 / MOV TL0,#l0 / MOV TH1,#h1 /
        // MOV TL1,#l1 / MOV IE,#i / JNB P2.7,$ (or JB); interrupts count in R0 and R1 and return.
        private void Load(byte tmod, byte tcon, byte scon, byte pcon, byte th0, byte tl0, byte th1, byte tl1, byte ie, byte jump)
        {
            Array.Clear(Code);
            byte[] main =
            {
                0x75, 0x89, tmod, 0x75, 0x98, scon, 0x75, 0x87, pcon, 0x75, 0x8C, th0, 0x75, 0x8A, tl0,
                0x75, 0x8D, th1, 0x75, 0x8B, tl1, 0x75, 0x88, tcon, 0x75, 0xA8, ie, jump, 0xA7, 0xFD, 0x80, 0xFE,
            };
            Code[0] = 0x02;
            Code[1] = 0x01;
            Array.Copy(main, 0, Code, 0x100, main.Length);
            Code[0x0B] = 0x08;      // timer 0: INC R0 / RETI
            Code[0x0C] = 0x32;
            Code[0x1B] = 0x09;      // timer 1: INC R1 / RETI
            Code[0x1C] = 0x32;
            Cpu.Reset();
            Cpu.SetPortInput(2, jump == 0x30 ? (byte)0x7F : (byte)0xFF);
        }

        // The state, without its copy of the core's instruction count, which goes on over both runs.
        private byte[] Snapshot()
        {
            CpuStateMcs51 state = S;
            state.TotalInstructionsExecuted = 0;
            return MemoryMarshal.AsBytes(new ReadOnlySpan<CpuStateMcs51>(ref state)).ToArray();
        }

        /// <summary>
        /// Random timer modes, reload values, serial modes and interrupt enables: at every point where the
        /// core says it waits, waiting any part of that time in one step gives the state, byte for byte, and
        /// the counts of cycles and instructions that running the loop gives.
        /// </summary>
        [Test]
        public void Waiting_in_one_step_leaves_the_state_of_running_the_loop()
        {
            var random = new Random(8051);
            int waits = 0;
            for (int round = 0; round < 3_000; round++)
            {
                byte tcon = (byte)(random.Next(256) & 0x55);
                byte ie = random.Next(3) == 0 ? (byte)0x8A : (byte)random.Next(0x20);
                Load((byte)random.Next(256), tcon, (byte)random.Next(256), (byte)(random.Next(2) << 7), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), ie, random.Next(2) == 0 ? (byte)0x20 : (byte)0x30);
                for (int step = 0; step < 120; step++)
                {
                    int most = Cpu.WaitCycles();
                    if (most > 0)
                    {
                        Assert.That(most % 2, Is.Zero);
                        int cycles = 2 * random.Next(1, Math.Min(most, 600) / 2 + 1);
                        CpuStateMcs51 before = S;
                        long total = Cpu.TotalCycles;
                        long instructions = Cpu.TotalInstructionsExecuted;
                        for (int i = 0; i < cycles; i += 2) Assert.That(Cpu.ExecuteOne(), Is.EqualTo(2));
                        byte[] ran = Snapshot();
                        Assert.That(Cpu.TotalCycles, Is.EqualTo(total + cycles));

                        S = before;
                        Cpu.Wait(cycles);
                        Assert.That(Snapshot(), Is.EqualTo(ran), "round " + round + ", step " + step + ", " + cycles + " of " + most + " cycles");
                        Assert.That(Cpu.TotalCycles, Is.EqualTo(total + 2 * cycles), "the loop, then the wait");
                        Assert.That(Cpu.TotalInstructionsExecuted, Is.EqualTo(instructions + cycles));
                        waits++;
                    }
                    Cpu.ExecuteOne();
                }
            }

            Assert.That(waits, Is.GreaterThan(20_000), "the core waits often enough to compare");
        }

        /// <summary>
        /// A program that does something else, and a loop whose bit has changed, do not wait.
        /// </summary>
        [Test]
        public void Program_that_goes_on_does_not_wait()
        {
            Load(0x22, 0x00, 0x42, 0x00, 0, 0, 0, 0, 0, 0x30);
            for (int i = 0; i < 10; i++)
            {
                Assert.That(Cpu.WaitCycles(), Is.Zero, "instruction " + i);
                Cpu.ExecuteOne();
            }
            for (int i = 0; i < 3; i++) Cpu.ExecuteOne();
            Assert.That(Cpu.WaitCycles(), Is.GreaterThan(0), "it stands on the JNB");

            Cpu.SetPortInput(2, 0xFF);
            Assert.That(Cpu.WaitCycles(), Is.Zero, "the pin will let it go on");
            Cpu.ExecuteOne();
            Assert.That(Cpu.WaitCycles(), Is.Zero, "the pin let it go on");
        }
    }
}
