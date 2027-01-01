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
    /// What a change of process does to the address translations. The buffer has process numbers of three bits and the microprogram has a list for them (012341B to 012355B), but every change of process
    /// goes through 011500B, which throws away all translations and clears the list (010346B). So the list never holds more than one process, and its branch for a full list (012346B) cannot run.
    /// Also here: a call to another domain, which this microprogram does not have.
    /// </summary>
    [TestFixture]
    public sealed class ProcessesAndDomainsTests
    {
        private const int IdleLow = 0x120C;                 // 011014B
        private const int IdleHigh = 0x1211;                // 011021B
        private const int ClearTranslations = 0x10E6;       // 010346B
        private const int NoDomainCall = 0xFDC;             // 007734B
        private const int Taken = 0xF78;                    // 007570B
        private const uint Message = 0x40;
        private const uint Program = 0x1800;

        /// <summary>
        /// Ten processes that all read the same logical address, each with pages of its own, started one after the other, twice. Each has to get its own word every time.
        /// </summary>
        [Test]
        public void EachProcessReadsItsOwnPage()
        {
            const int Processes = 10;
            (CpuND500UC cpu, Nd3022Model card, ArrayMicroMemory memory) = Machine();

            // W1 := the word at 10H of segment 1, and an illegal code, which stops the process
            byte[] program = [0x0C, 0xC4, 0x08, 0x00, 0x00, 0x10, 0x00];
            program.CopyTo(memory.Bytes, (int)Program);
            for (uint i = 1; i <= Processes; i++)
            {
                uint capabilities = 40 + i;
                uint index = 60 + i;
                uint data = 80 + i;
                memory.Write(i * 2, 2, capabilities);
                memory.Write((20 + i) * 2, 2, 0x4000 | index);
                memory.Write(capabilities * 2048 + 66, 2, 0x8000 | (20 + i));
                memory.Write(index * 2048, 2, data);
                memory.Write(data * 2048 + 0x10, 4, 0x1000 + i);

                uint context = (i + 1) * 0x100;
                memory.Write(context, 4, Program);
                memory.Write(context + 18 * 4, 4, (MmsChannel.ProccPon << 16) | i);
            }

            int before = cpu.ExecCount[ClearTranslations];
            for (int round = 0; round < 2; round++)
            {
                for (uint i = 1; i <= Processes; i++)
                {
                    memory.Write((i + 1) * 0x100, 4, Program);
                    memory.Write((i + 1) * 0x100 + 16 * 4, 8, 0);
                    Start(cpu, card, (ushort)i);
                    Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 60000), Is.True, $"stands at {Convert.ToString(cpu.State.Mpc, 8)}B");
                    Assert.That((card.Nd100Memory[Message + 14], cpu.Regs.X[0]), Is.EqualTo(((ushort)33, 0x1000 + i)), $"round {round}, process {i}");
                }
            }

            Assert.That(cpu.ExecCount[ClearTranslations] - before, Is.EqualTo(2 * Processes), "times the translations were thrown away");
        }

        /// <summary>
        /// A call to a segment whose capability names another domain. The top bit says "indirect"; with the next bit on it is a monitor call, without it a domain in this machine. This microprogram has
        /// no such call: 002361B goes by 012454B to 007734B, a word that jumps to itself.
        /// </summary>
        [Test]
        public void CallOfAnotherDomain()
        {
            (CpuND500UC cpu, Nd3022Model card, ArrayMicroMemory memory) = Machine();
            const uint Capabilities = 41;
            const uint Index = 61;
            const uint Pages = 81;
            const uint Context = 0x200;

            // CALL 08000004H, no arguments
            byte[] program = [0xC3, 0x08, 0x00, 0x00, 0x04, 0x00];
            program.CopyTo(memory.Bytes, (int)(Pages * 2048));
            memory.Write(2, 2, Capabilities);
            memory.Write(21 * 2, 2, 0x4000 | Index);
            memory.Write(Index * 2048, 2, Pages);
            memory.Write(Capabilities * 2048, 2, 21);       // program segment 0
            memory.Write(Capabilities * 2048 + 2, 2, 0x8005); // program segment 1: domain 5
            memory.Write(Context, 4, 0);
            memory.Write(Context + 18 * 4, 4, (MmsChannel.ProccPon << 24) | 1);
            Start(cpu, card, 1);
            Assert.That(cpu.RunUntil(NoDomainCall, NoDomainCall, 60000), Is.True, $"stands at {Convert.ToString(cpu.State.Mpc, 8)}B, message {card.Nd100Memory[Message + 14]}");
            cpu.Run(20);
            Assert.That(cpu.State.Mpc, Is.EqualTo(NoDomainCall));
        }

        /// <summary>
        /// CES=: and CAS=: store the number of the segment that the program is in. The microprogram takes it from P (012560B), for both (000511B and 000512B).
        /// </summary>
        /// <remarks>
        /// 000511B and 000512B are the same word: P to AM#20. 012560B shifts it with <c>EX,SHL</c> and the count 177745B, which is 27 places to the right, so
        /// bits 27 to 31 of P are left as a number from 0 to 31. 012561B stores that word and saves the status.
        /// </remarks>
        /// <param name="number">
        /// The segment the program runs in.
        /// </param>
        [TestCase(3u)]
        [TestCase(2u)]
        [TestCase(30u)]
        public void ExecutingSegment(uint number)
        {
            (CpuND500UC cpu, Nd3022Model card, ArrayMicroMemory memory) = Machine();
            const uint Capabilities = 41;
            const uint Index = 61;
            const uint Pages = 81;
            const uint Context = 0x200;
            uint Segment = number;

            // CES=: R1, CAS=: R2 and an illegal code, which stops the process
            byte[] program = [0xFE, 0x56, 0xD0, 0xFE, 0x57, 0xD1, 0x00];
            program.CopyTo(memory.Bytes, (int)(Pages * 2048));
            memory.Write(2, 2, Capabilities);
            memory.Write(21 * 2, 2, 0x4000 | Index);
            memory.Write(Index * 2048, 2, Pages);
            memory.Write(Capabilities * 2048 + Segment * 2, 2, 21);
            memory.Write(Context, 4, Segment << 27);
            memory.Write(Context + 18 * 4, 4, (MmsChannel.ProccPon << 24) | 1);
            Start(cpu, card, 1);
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 60000), Is.True, $"stands at {Convert.ToString(cpu.State.Mpc, 8)}B");
            Assert.That((card.Nd100Memory[Message + 14], cpu.Regs.X[0], cpu.Regs.X[1]), Is.EqualTo(((ushort)33, Segment, Segment)));
        }

        // The CPU in the idle loop, with empty memory
        private static (CpuND500UC Cpu, Nd3022Model Card, ArrayMicroMemory Memory) Machine()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Nd3022Model card = new Nd3022Model();
            cpu.IoSink = card;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "the microprogram did not reach IDLE");
            cpu.Run(10);
            ArrayMicroMemory memory = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = memory;
            return (cpu, card, memory);
        }

        // The ND-100 sends the message that starts a process
        private static void Start(CpuND500UC cpu, Nd3022Model card, ushort process)
        {
            ushort[] m = card.Nd100Memory;
            m[Message] = 0xFFFF;
            m[Message + 1] = 0xFFFF;
            m[Message + 2] = 1;
            m[Message + 4] = process;
            m[Message + 6] = 0x13;                          // 23B, start
            card.Activate(Message);
            cpu.Regs.S2 = 1u << 5;
            for (int left = 20; cpu.State.Mpc != Taken; left--)
            {
                Assert.That(left, Is.Positive, "the message was not taken");
                cpu.Tick();
            }
        }
    }
}
