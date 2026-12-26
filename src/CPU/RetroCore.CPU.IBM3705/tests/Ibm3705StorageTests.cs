//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>The loads and stores (GC30-3004-6 pages 4-9 to 4-13).</summary>
    [TestFixture]
    public sealed class Ibm3705StorageTests
    {
        /// <summary>IC 3(N),5(4): the address, the byte and the latches (C for even parity).</summary>
        [TestCase(0x4B05, 0x7F, 0x1AA7Fu, 0u)]
        [TestCase(0x4A05, 0x7E, 0x17EAAu, 2u)]
        [TestCase(0x4B05, 0x00, 0x1AA00u, 3u)]
        public void IC(int op, int data, uint after, uint latches)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(4, 0x22000);
            f.Set(3, 0x1AAAA);
            f.Memory[0x22005] = (byte)data;
            f.Cpu.Registers.FLAGS = latches ^ 3;
            f.Run(op);
            Assert.That(f.Reg(3), Is.EqualTo(after));
            Assert.That(f.Cz, Is.EqualTo(latches));
        }

        /// <summary>STC 3(N),5(4).</summary>
        [TestCase(0x4B85, 0x34)]
        [TestCase(0x4A85, 0x12)]
        public void STC(int op, int data)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(4, 0x22000);
            f.Set(3, 0x11234);
            f.Cpu.Registers.FLAGS = 3;
            f.Run(op);
            Assert.That(f.Memory[0x22005], Is.EqualTo(data));
            Assert.That(f.Memory[0x22004], Is.Zero);
            Assert.That(f.Memory[0x22006], Is.Zero);
            Assert.That(f.Cz, Is.EqualTo(3u));
        }

        /// <summary>ICT 3(N),6: the byte at register 6, which counts up; byte X of the result stays; no latches.</summary>
        [TestCase(0x6310, 0x1AA99u)]
        [TestCase(0x6210, 0x199AAu)]
        public void ICT(int op, uint after)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(6, 0x22001);
            f.Set(3, 0x1AAAA);
            f.Memory[0x22001] = 0x99;
            f.Cpu.Registers.FLAGS = 3;
            f.Run(op);
            Assert.That(f.Reg(3), Is.EqualTo(after));
            Assert.That(f.Reg(6), Is.EqualTo(0x22002u));
            Assert.That(f.Cz, Is.EqualTo(3u));
        }

        /// <summary>R = B: counted first, so byte 1 is the byte read and byte 0 keeps the count (page 4-9 note 2).</summary>
        [TestCase(0x3310, 0x22099u)]
        [TestCase(0x3210, 0x29900u)]
        public void ICT_into_its_own_base(int op, uint after)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(3, 0x21FFF);
            f.Memory[0x21FFF] = 0x99;
            f.Run(op);
            Assert.That(f.Reg(3), Is.EqualTo(after));
        }

        /// <summary>STCT 3(N),6.</summary>
        [TestCase(0x6330, 0x34)]
        [TestCase(0x6230, 0x12)]
        public void STCT(int op, int data)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(6, 0x22001);
            f.Set(3, 0x11234);
            f.Cpu.Registers.FLAGS = 3;
            f.Run(op);
            Assert.That(f.Memory[0x22001], Is.EqualTo(data));
            Assert.That(f.Reg(6), Is.EqualTo(0x22002u));
            Assert.That(f.Cz, Is.EqualTo(3u));
        }

        /// <summary>R = B: the count comes first, the counted byte is stored at the old address (page 4-13 note 2).</summary>
        [Test]
        public void STCT_of_its_own_base()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(3, 0x21FFF);
            f.Run(0x3330);
            Assert.That(f.Memory[0x21FFF], Is.EqualTo(0x00));
            Assert.That(f.Reg(3), Is.EqualTo(0x22000u));
        }

        /// <summary>LH 3,6(4): byte X is cleared, the low address bit ignored, the CRC remainder loaded.</summary>
        [TestCase(0x8001, 0x08001u, 2u)]
        [TestCase(0x0000, 0x00000u, 1u)]
        public void LH(int data, uint after, uint latches)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(4, 0x22001);
            f.Set(3, 0x1AAAA);
            f.Load(0x22006, data);
            f.State.CrcRemainder = 0x5555;
            f.Cpu.Registers.FLAGS = latches ^ 3;
            f.Run(0x4307);
            Assert.That(f.Reg(3), Is.EqualTo(after));
            Assert.That(f.Cz, Is.EqualTo(latches));
            Assert.That(f.State.CrcRemainder, Is.EqualTo(data));
        }

        /// <summary>STH 3,6(4).</summary>
        [Test]
        public void STH()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(4, 0x22001);
            f.Set(3, 0x11234);
            f.Cpu.Registers.FLAGS = 3;
            f.Run(0x4387);
            Assert.That(f.Half(0x22006), Is.EqualTo(0x1234));
            Assert.That(f.Half(0x22004), Is.Zero);
            Assert.That(f.Half(0x22008), Is.Zero);
            Assert.That(f.Cz, Is.EqualTo(3u));
        }

        /// <summary>L 3,8(4): 18 bits of a fullword on a halfword boundary.</summary>
        [TestCase(0xFFFD, 0x1234, 0x11234u, 2u)]
        [TestCase(0xFFFE, 0x0000, 0x20000u, 2u)]
        [TestCase(0xFFFC, 0x0000, 0x00000u, 1u)]
        public void L(int high, int low, uint after, uint latches)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(4, 0x22003);
            f.Load(0x2200A, high, low);
            f.Cpu.Registers.FLAGS = latches ^ 3;
            f.Run(0x430A);
            Assert.That(f.Reg(3), Is.EqualTo(after));
            Assert.That(f.Cz, Is.EqualTo(latches));
        }

        /// <summary>Twenty bits on models J to L.</summary>
        [Test]
        public void L_and_ST_of_twenty_bits()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(Ibm3705Model.Ibm3705IIModelsJToL, 512 * 1024);
            f.Set(4, 0x62000);
            f.Load(0x62008, 0xFFFD, 0x1234);
            f.Run(0x430A);
            Assert.That(f.Reg(3), Is.EqualTo(0xD1234u));
            f.Set(3, 0xA5678);
            f.Run(0x438A);
            Assert.That(f.Half(0x62008), Is.EqualTo(0xFFFA));
            Assert.That(f.Half(0x6200A), Is.EqualTo(0x5678));
        }

        /// <summary>ST 3,8(4): the 14 high-order bits in storage stay.</summary>
        [Test]
        public void ST()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(4, 0x22003);
            f.Set(3, 0x21234);
            f.Load(0x2200A, 0xFFFD, 0xFFFF, 0xFFFF);
            f.Cpu.Registers.FLAGS = 3;
            f.Run(0x438A);
            Assert.That(f.Half(0x2200A), Is.EqualTo(0xFFFE));
            Assert.That(f.Half(0x2200C), Is.EqualTo(0x1234));
            Assert.That(f.Half(0x2200E), Is.EqualTo(0xFFFF));
            Assert.That(f.Cz, Is.EqualTo(3u));
        }

        /// <summary>Without Extended Addressing: the low-order halfword only (page 4-10 note 4, page 4-12 note 5).</summary>
        [Test]
        public void L_and_ST_of_sixteen_bits()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(Ibm3705Model.Ibm3704, 65536);
            f.Set(4, 0x2000);
            f.Load(0x2008, 0x7777, 0x1234);
            f.Run(0x430A);
            Assert.That(f.Reg(3), Is.EqualTo(0x1234u));
            f.Set(3, 0x5678);
            f.Run(0x438A);
            Assert.That(f.Half(0x2008), Is.EqualTo(0x7777));
            Assert.That(f.Half(0x200A), Is.EqualTo(0x5678));
        }

        /// <summary>B = 0: X'0680' for bytes, X'0700' for halfwords, X'0780' for fullwords (page 4-4).</summary>
        [Test]
        public void Base_zero_is_direct_addressing()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Memory[0x06FF] = 0x11;
            f.Run(0x0B7F);
            Assert.That(f.Reg(3), Is.EqualTo(0x11u), "IC 3(1),127(0)");
            f.Run(0x0BFE);
            Assert.That(f.Memory[0x06FE], Is.EqualTo(0x11), "STC 3(1),126(0)");
            f.Load(0x077E, 0x2222);
            f.Run(0x037F);
            Assert.That(f.Reg(3), Is.EqualTo(0x2222u), "LH 3,126(0)");
            f.Run(0x03FD);
            Assert.That(f.Half(0x077C), Is.EqualTo(0x2222), "STH 3,124(0)");
            f.Load(0x07FC, 1, 0x3333);
            f.Run(0x037E);
            Assert.That(f.Reg(3), Is.EqualTo(0x13333u), "L 3,124(0)");
            f.Run(0x03FA);
            Assert.That(f.Half(0x07FA), Is.EqualTo(0x3333), "ST 3,120(0)");
        }

        /// <summary>ICT with B = 0 takes register 0 itself (page 4-4 gives direct addressing only to the RS format).</summary>
        [Test]
        public void ICT_with_base_zero_uses_the_instruction_address()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Memory[0x1002] = 0x99;
            f.Run(0x0310);
            Assert.That(f.Reg(3), Is.EqualTo(0x99u));
            Assert.That(f.Reg(0), Is.EqualTo(0x1003u));
        }

        /// <summary>STH and ST with R = 0 store zeros.</summary>
        [Test]
        public void Storing_register_zero_stores_zeros()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Load(0x0780, 0xFFFF, 0xFFFF);
            f.Load(0x0700, 0xFFFF);
            f.Run(0x0081);
            Assert.That(f.Half(0x0700), Is.Zero);
            f.Run(0x0082);
            Assert.That(f.Half(0x0780), Is.EqualTo(0xFFFC));
            Assert.That(f.Half(0x0782), Is.Zero);
        }

        /// <summary>LH and L into register 0 are branches and leave the latches.</summary>
        [TestCase(0x4001)]
        [TestCase(0x4002)]
        public void Loading_register_zero_is_a_branch(int op)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(4, 0x2000);
            f.Load(0x2000, op == 0x4001 ? 0x3456 : 0, 0x3456);
            f.Cpu.Registers.FLAGS = 3;
            f.Run(op);
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(0x3456u));
            Assert.That(f.Cz, Is.EqualTo(3u));
        }

        /// <summary>Addresses wrap at the width of the model (page 3-1).</summary>
        [Test]
        public void Addresses_wrap()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(4, 0x3FFFF);
            f.Memory[4] = 0x77;
            f.Run(0x4B05);
            Assert.That(f.Reg(3), Is.EqualTo(0x77u));
        }
    }
}
