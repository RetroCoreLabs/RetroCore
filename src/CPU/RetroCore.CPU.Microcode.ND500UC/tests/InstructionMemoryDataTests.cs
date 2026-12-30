//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The registers for data: data-in on the slice, the constant register, and the bus from instruction memory.
    /// </summary>
    /// <remarks>
    /// Sources: 5111 sheet 1 (control 1) has the bus to instruction memory, <c>ID(0-31)</c>, active low, behind
    /// drivers that do not invert (28A to 34A, F245). So the microprogram sees the complement of the memory, and gives
    /// the complement when it writes. The constant register (28C to 34C, F374) is another chip and does not invert.
    /// The microprogram agrees: 007557B moves the memory data to the constant register, 007560B takes the complement
    /// of it, and 007563B writes the complement. 5108 sheet 2 has one data-in register (20B), for memory data and
    /// for <c>D,DATAIN</c>.
    /// </remarks>
    [TestFixture]
    public class InstructionMemoryDataTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;
        private const uint BufferBase = 0x200;      // ND-100 word address
        private const uint ProgramBase = 0x600;     // ND-500 byte address
        private const uint Marker = 0x5A5A1234;

        private static CpuND500UC Booted(out Nd3022Model nd3022, out ArrayMicroMemory mem)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "the start of the microprogram reaches IDLE");
            cpu.Run(10);
            mem = new ArrayMicroMemory(16 * 1024);
            cpu.Memory = mem;
            for (uint i = 0; i < 32; i++)
            {
                mem.Bytes[ProgramBase + i] = (byte)(0xA1 + i);
            }

            return cpu;
        }

        // Sends message function 34B or 35B (ND-05.012.01, 13.21 and 13.22) and runs until IDLE.
        private static void Send(CpuND500UC cpu, Nd3022Model nd3022, ushort function, uint address, ushort bytes)
        {
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;
            m[MsgBase + 4] = 2;
            m[MsgBase + 6] = function;
            m[MsgBase + 7] = (ushort)(address >> 16);
            m[MsgBase + 8] = (ushort)address;
            m[MsgBase + 9] = 0;
            m[MsgBase + 10] = (ushort)BufferBase;
            m[MsgBase + 11] = bytes;
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            cpu.Run(20);
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 20000), Is.True, "back in IDLE");
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "the message is answered without an error");
        }

        /// <summary>The words that read instruction memory: 007555B to 007560B.</summary>
        [Test]
        public void ReadWords_DataGoesThroughTheConstantRegister_AndNotThroughDataIn()
        {
            CpuND500UC cpu = Booted(out _, out _);
            cpu.Regs.Mmod = 0x20;
            cpu.Regs.Am[17] = ProgramBase + 4;
            cpu.Regs.MemData = Marker;
            cpu.State.Mpc = 0xF6D;                  // 007555B
            cpu.Run(4);
            Assert.That(cpu.Regs.Am[16], Is.EqualTo(0xA5A6A7A8u), "the program word");
            Assert.That(cpu.Regs.Constant, Is.EqualTo(~0xA5A6A7A8u), "the bus is active low");
            Assert.That(cpu.Regs.MemData, Is.EqualTo(Marker), "data-in belongs to the data memory");
        }

        /// <summary>The words that write instruction memory: 007561B to 007563B.</summary>
        [Test]
        public void WriteWords_StoreTheWord()
        {
            CpuND500UC cpu = Booted(out _, out ArrayMicroMemory mem);
            cpu.Regs.Mmod = 0x20;
            cpu.Regs.Am[17] = ProgramBase + 4;
            cpu.Regs.Am[16] = 0x01234567;
            cpu.State.Mpc = 0xF71;                  // 007561B
            cpu.Run(3);
            Assert.That(mem.Read(ProgramBase + 4, 4), Is.EqualTo(0x01234567u));
            Assert.That(mem.Read(ProgramBase, 4), Is.EqualTo(0xA1A2A3A4u), "the word before");
            Assert.That(mem.Read(ProgramBase + 8, 4), Is.EqualTo(0xA9AAABACu), "the word after");
        }

        /// <summary>
        /// Message function 34B, logical instruction memory read, with every length of the last part.
        /// </summary>
        /// <param name="bytes">Number of bytes.</param>
        [TestCase((ushort)4)]
        [TestCase((ushort)8)]
        [TestCase((ushort)5)]
        [TestCase((ushort)6)]
        [TestCase((ushort)7)]
        public void Message34_ReadsProgramMemory(ushort bytes)
        {
            CpuND500UC cpu = Booted(out Nd3022Model nd3022, out _);
            Send(cpu, nd3022, 0x1C, ProgramBase, bytes);
            for (int i = 0; i < bytes; i++)
            {
                ushort word = nd3022.Nd100Memory[BufferBase + i / 2];
                Assert.That((byte)((i & 1) == 0 ? word >> 8 : word), Is.EqualTo((byte)(0xA1 + i)), $"byte {i}");
            }
        }

        /// <summary>
        /// Message function 35B, logical instruction memory write, with every length of the last part: the bytes
        /// after the last one keep their value.
        /// </summary>
        /// <param name="bytes">Number of bytes.</param>
        [TestCase((ushort)4)]
        [TestCase((ushort)8)]
        [TestCase((ushort)5)]
        [TestCase((ushort)6)]
        [TestCase((ushort)7)]
        public void Message35_WritesProgramMemory(ushort bytes)
        {
            CpuND500UC cpu = Booted(out Nd3022Model nd3022, out ArrayMicroMemory mem);
            for (int i = 0; i < 8; i++)
            {
                nd3022.Nd100Memory[BufferBase + i] = (ushort)(0x1112 + 0x0202 * i);
            }

            Send(cpu, nd3022, 0x1D, ProgramBase, bytes);
            for (int i = 0; i < 12; i++)
            {
                byte expected = (byte)(i < bytes ? 0x11 + i : 0xA1 + i);
                Assert.That(mem.Bytes[ProgramBase + i], Is.EqualTo(expected), $"byte {i}");
            }
        }

        /// <summary>
        /// 005352B puts a value in data-in with <c>D,DATAIN</c>, and 005347B reads it with <c>A,DATA</c>, as it does
        /// after a read from memory: one register.
        /// </summary>
        [Test]
        public void DataIn_IsOneRegister()
        {
            CpuND500UC cpu = Booted(out _, out _);
            cpu.Regs.Am[9] = Marker;                // AM#11
            cpu.State.Mpc = 0xAEA;                  // 005352B
            cpu.Run(1);
            Assert.That(cpu.Regs.MemData, Is.EqualTo(Marker));
        }
    }
}
