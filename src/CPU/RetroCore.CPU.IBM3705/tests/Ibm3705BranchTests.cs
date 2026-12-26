//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>The branches, EXIT, IN and OUT (GC30-3004-6 pages 4-5 to 4-7, 4-11, 4-17 and 4-18).</summary>
    [TestFixture]
    public sealed class Ibm3705BranchTests
    {
        /// <summary>B, BCL, BZL: next address plus or minus T halfwords.</summary>
        [TestCase(0xA800, 0u, 0x1002u)]
        [TestCase(0xA803, 0u, 0x1000u)]
        [TestCase(0xA808, 0u, 0x100Au)]
        [TestCase(0xAFFE, 0u, 0x1800u)]
        [TestCase(0xAFFF, 0u, 0x0804u)]
        [TestCase(0x9808, 1u, 0x1002u)]
        [TestCase(0x9808, 2u, 0x100Au)]
        [TestCase(0x9809, 2u, 0x0FFAu)]
        [TestCase(0x8808, 2u, 0x1002u)]
        [TestCase(0x8808, 1u, 0x100Au)]
        [TestCase(0x8809, 1u, 0x0FFAu)]
        public void B_BCL_BZL(int op, uint latches, uint target)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Cpu.Registers.FLAGS = latches;
            f.Run(op);
            Assert.That(f.Reg(0), Is.EqualTo(target));
            Assert.That(f.Cz, Is.EqualTo(latches));
        }

        /// <summary>BB 3(N,M),T: every bit of both bytes; M is bits 2, 3 and 8.</summary>
        [Test]
        public void BB_tests_each_bit()
        {
            for (int n = 0; n < 2; n++)
            {
                for (int m = 0; m < 8; m++)
                {
                    int op = 0xCA08 | (n << 8) | ((m & 4) << 11) | ((m & 2) << 11) | ((m & 1) << 7);
                    uint bit = 0x8000u >> ((8 * n) + m);
                    Ibm3705TestFixture f = Ibm3705TestFixture.Create();
                    f.Set(3, bit);
                    f.Run(op);
                    Assert.That(f.Reg(0), Is.EqualTo(0x100Au), "on, N=" + n + " M=" + m);
                    f = Ibm3705TestFixture.Create();
                    f.Set(3, 0x3FFFF & ~bit);
                    f.Run(op | 1);
                    Assert.That(f.Reg(0), Is.EqualTo(0x1002u), "off, N=" + n + " M=" + m);
                }
            }
        }

        /// <summary>BCT 3(N),T: the count, and the branch while it is not zero.</summary>
        [TestCase(0xBB88, 0x10002u, 0x10001u, 0x100Au)]
        [TestCase(0xBB89, 0x10002u, 0x10001u, 0x0FFAu)]
        [TestCase(0xBB88, 0x10001u, 0x10000u, 0x1002u)]
        [TestCase(0xBB88, 0x10000u, 0x1FFFFu, 0x100Au)]
        [TestCase(0xBA88, 0x102AAu, 0x101AAu, 0x100Au)]
        [TestCase(0xBA88, 0x101AAu, 0x100AAu, 0x1002u)]
        [TestCase(0xBA88, 0x100AAu, 0x1FFAAu, 0x100Au)]
        public void BCT(int op, uint before, uint after, uint target)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(3, before);
            f.Cpu.Registers.FLAGS = 2;
            f.Run(op);
            Assert.That(f.Reg(3), Is.EqualTo(after));
            Assert.That(f.Reg(0), Is.EqualTo(target));
            Assert.That(f.Cz, Is.EqualTo(2u));
        }

        /// <summary>BAL 4,X'2ABCD' links the address after its second halfword.</summary>
        [Test]
        public void BAL()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Run(0xBC02, 0xABCC);
            Assert.That(f.Reg(4), Is.EqualTo(0x1004u));
            Assert.That(f.Reg(0), Is.EqualTo(0x2ABCCu));
        }

        /// <summary>Without Extended Addressing the four bits are ignored; register 0 gets no link.</summary>
        [Test]
        public void BAL_of_sixteen_bits_without_link()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(Ibm3705Model.Ibm3704, 65536);
            f.Run(0xB80F, 0xABCC);
            Assert.That(f.Reg(0), Is.EqualTo(0xABCCu));
        }

        /// <summary>BALR: link and branch, the branch address fetched first; R1=0 no link, R2=0 no branch.</summary>
        [TestCase(0x5440, 0x1002u, 0x2000u)]
        [TestCase(0x5540, 0x0000u, 0x2000u)]
        [TestCase(0x5040, 0x0000u, 0x2000u)]
        [TestCase(0x0440, 0x1002u, 0x1002u)]
        public void BALR(int op, uint link, uint target)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(5, 0x2000);
            f.Run(op);
            Assert.That(f.Reg(4), Is.EqualTo(link));
            Assert.That(f.Reg(0), Is.EqualTo(target));
            if (op == 0x5540) Assert.That(f.Reg(5), Is.EqualTo(0x1002u));
        }

        /// <summary>LA 4,X'21234'; register 0 is a branch; the latches stay.</summary>
        [Test]
        public void LA()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Cpu.Registers.FLAGS = 3;
            f.Run(0xBC22, 0x1234);
            Assert.That(f.Reg(4), Is.EqualTo(0x21234u));
            Assert.That(f.Reg(0), Is.EqualTo(0x1004u));
            f.Run(0xB822, 0x3456);
            Assert.That(f.Reg(0), Is.EqualTo(0x23456u));
            Assert.That(f.Cz, Is.EqualTo(3u));
        }

        /// <summary>EXIT resets the entered latch of its level only.</summary>
        [Test]
        public void EXIT_leaves_a_level()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(5);
            f.State.Masks = 0;
            f.Cpu.ForceLevel(3, 0x1000);
            f.State.Entered |= 1 << 4;
            f.State.General[16] = 0x2000;
            f.Run(0xB840);
            Assert.That(f.State.Level, Is.EqualTo(4));
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(0x2000u));
            Assert.That(f.State.Entered, Is.EqualTo(1 << 4));
        }

        /// <summary>EXIT at level 5 is the supervisor call to level 4.</summary>
        [Test]
        public void EXIT_at_level_five_calls_level_four()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.State.Masks = 0;
            f.Run(0xB840);
            Assert.That(f.State.Requests7F, Is.EqualTo(Ibm3705Requests.SvcL4));
            Assert.That(f.State.Level, Is.EqualTo(4));
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(0x0180u));
            Assert.That(f.State.General[24], Is.EqualTo(0x1002u));
        }

        /// <summary>IN R,E of a general register takes all its bits; E is bits 1-3 and 8-11.</summary>
        [Test]
        public void IN_reads_every_general_register()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(2);
            for (int i = 8; i < 32; i++)
            {
                f.State.General[i] = (uint)(0x30000 + i);
                Assert.That(f.In(i), Is.EqualTo((uint)(0x30000 + i)));
            }
        }

        /// <summary>IN into register 0 is a branch; the latches stay.</summary>
        [Test]
        public void IN_into_register_zero_branches()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(2);
            f.State.General[24] = 0x2345A;
            f.Cpu.Registers.FLAGS = 3;
            f.Run(0x108C);
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(0x2345Au));
            Assert.That(f.Cz, Is.EqualTo(3u));
        }

        /// <summary>OUT to a general register writes all its bits.</summary>
        [Test]
        public void OUT_writes_every_general_register()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(2);
            for (int i = 8; i < 32; i++)
            {
                f.Out(i, (uint)(0x30000 + i));
                Assert.That(f.State.General[i], Is.EqualTo((uint)(0x30000 + i)));
            }
        }

        /// <summary>OUT to register 0 of the active group branches (page 4-18 note 1); from register 0 it changes nothing (note 4).</summary>
        [Test]
        public void OUT_with_register_zero()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(3);
            f.State.General[24] = 0x777;
            f.Run(0x1084);
            Assert.That(f.State.General[24], Is.EqualTo(0x777u));
            f.Out(8, 0x23450);
            Assert.That(f.Cpu.Registers.PC, Is.EqualTo(0x23450u));
        }

        /// <summary>OUT loads the CRC data register with byte 1.</summary>
        [Test]
        public void OUT_loads_the_crc_data_register()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(4);
            f.Out(0x76, 0x1239E);
            Assert.That(f.State.CrcData, Is.EqualTo(0x9E));
        }
    }
}
