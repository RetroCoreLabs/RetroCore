//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>The RR instructions (GC30-3004-6 pages 4-7 to 4-16).</summary>
    [TestFixture]
    public sealed class Ibm3705RegisterTests
    {
        /// <summary>R1 is 3(N1), R2 is 5(N2): X'43nn' 3(1),5(0); X'53nn' 3(1),5(1); X'42nn' 3(0),5(0); X'52nn' 3(0),5(1).</summary>
        [TestCase("LCR", 0x5308, 0x1AAAAu, 0x3007Fu, 0x1AA7Fu, 0u)]
        [TestCase("LCR", 0x4208, 0x1AAAAu, 0x37E00u, 0x17EAAu, 2u)]
        [TestCase("LCR", 0x5308, 0x1AAAAu, 0x3FF00u, 0x1AA00u, 3u)]
        [TestCase("ACR", 0x5318, 0x1FFFFu, 0x3FF01u, 0x20000u, 3u)]
        [TestCase("ACR", 0x4318, 0x10001u, 0x31000u, 0x10011u, 0u)]
        [TestCase("ACR", 0x5218, 0x1F0AAu, 0x30020u, 0x210AAu, 2u)]
        [TestCase("SCR", 0x5328, 0x10000u, 0x30001u, 0x0FFFFu, 2u)]
        [TestCase("SCR", 0x4328, 0x10010u, 0x31000u, 0x10000u, 1u)]
        [TestCase("SCR", 0x5228, 0x120AAu, 0x30010u, 0x110AAu, 0u)]
        [TestCase("CCR", 0x5338, 0x1AA10u, 0x30011u, 0x1AA10u, 2u)]
        [TestCase("CCR", 0x4238, 0x111AAu, 0x31100u, 0x111AAu, 1u)]
        [TestCase("CCR", 0x4338, 0x100AAu, 0x31100u, 0x100AAu, 0u)]
        [TestCase("XCR", 0x5348, 0x1AA3Cu, 0x3000Fu, 0x1AA33u, 2u)]
        [TestCase("XCR", 0x4248, 0x1AA3Cu, 0x3AA00u, 0x1003Cu, 1u)]
        [TestCase("OCR", 0x5358, 0x1AA30u, 0x3000Fu, 0x1AA3Fu, 2u)]
        [TestCase("OCR", 0x4258, 0x100FFu, 0x300FFu, 0x100FFu, 1u)]
        [TestCase("OCR", 0x5358, 0x1AA5Au, 0x300C3u, 0x1AADBu, 2u)]
        [TestCase("NCR", 0x5368, 0x1AA3Cu, 0x3000Fu, 0x1AA0Cu, 2u)]
        [TestCase("NCR", 0x4268, 0x1AA3Cu, 0x35500u, 0x1003Cu, 1u)]
        [TestCase("LCOR", 0x5378, 0x1AAAAu, 0x300FFu, 0x1AA7Fu, 2u)]
        [TestCase("LCOR", 0x4278, 0x1AAAAu, 0x38000u, 0x140AAu, 0u)]
        [TestCase("LCOR", 0x5378, 0x1AAAAu, 0x30001u, 0x1AA00u, 3u)]
        public void Bytes(string name, int op, uint first, uint second, uint after, uint latches) => Check(name, op, first, second, after, latches);

        /// <summary>R1 is 3, R2 is 5: X'53nn'. Halfword instructions leave byte X alone and do not look at it.</summary>
        [TestCase("LHR", 0x5380, 0x1AAAAu, 0x25555u, 0x15555u, 2u)]
        [TestCase("LHR", 0x5380, 0x1AAAAu, 0x20000u, 0x10000u, 1u)]
        [TestCase("AHR", 0x5390, 0x1FFFFu, 0x20001u, 0x10000u, 3u)]
        [TestCase("AHR", 0x5390, 0x18000u, 0x28001u, 0x10001u, 2u)]
        [TestCase("AHR", 0x5390, 0x10001u, 0x20002u, 0x10003u, 0u)]
        [TestCase("AHR", 0x5390, 0x14000u, 0x24000u, 0x18000u, 0u)]
        [TestCase("SHR", 0x53A0, 0x10001u, 0x20002u, 0x1FFFFu, 2u)]
        [TestCase("SHR", 0x53A0, 0x15000u, 0x25000u, 0x10000u, 1u)]
        [TestCase("SHR", 0x53A0, 0x15001u, 0x25000u, 0x10001u, 0u)]
        [TestCase("CHR", 0x53B0, 0x30001u, 0x00002u, 0x30001u, 2u)]
        [TestCase("CHR", 0x53B0, 0x30002u, 0x00002u, 0x30002u, 1u)]
        [TestCase("CHR", 0x53B0, 0x00003u, 0x30002u, 0x00003u, 0u)]
        [TestCase("XHR", 0x53C0, 0x1F0F0u, 0x2FFFFu, 0x10F0Fu, 2u)]
        [TestCase("XHR", 0x53C0, 0x1F0F0u, 0x2F0F0u, 0x10000u, 1u)]
        [TestCase("OHR", 0x53D0, 0x1F0F0u, 0x20F00u, 0x1FFF0u, 2u)]
        [TestCase("OHR", 0x53D0, 0x10000u, 0x20000u, 0x10000u, 1u)]
        [TestCase("OHR", 0x53D0, 0x15A5Au, 0x2C3C3u, 0x1DBDBu, 2u)]
        [TestCase("NHR", 0x53E0, 0x1F0F0u, 0x2F00Fu, 0x1F000u, 2u)]
        [TestCase("NHR", 0x53E0, 0x1F0F0u, 0x20F0Fu, 0x10000u, 1u)]
        [TestCase("LHOR", 0x53F0, 0x1AAAAu, 0x38001u, 0x14000u, 2u)]
        [TestCase("LHOR", 0x53F0, 0x1AAAAu, 0x20002u, 0x10001u, 0u)]
        [TestCase("LHOR", 0x53F0, 0x1AAAAu, 0x20001u, 0x10000u, 3u)]
        public void Halfwords(string name, int op, uint first, uint second, uint after, uint latches) => Check(name, op, first, second, after, latches);

        /// <summary>The whole register, byte X too.</summary>
        [TestCase("LR", 0x5388, 0x1AAAAu, 0x25555u, 0x25555u, 2u)]
        [TestCase("LR", 0x5388, 0x1AAAAu, 0x20000u, 0x20000u, 2u)]
        [TestCase("LR", 0x5388, 0x1AAAAu, 0x00000u, 0x00000u, 1u)]
        [TestCase("AR", 0x5398, 0x1FFFFu, 0x00001u, 0x20000u, 0u)]
        [TestCase("AR", 0x5398, 0x3FFFFu, 0x00001u, 0x00000u, 3u)]
        [TestCase("AR", 0x5398, 0x3FFFFu, 0x00003u, 0x00002u, 2u)]
        [TestCase("SR", 0x53A8, 0x20000u, 0x00001u, 0x1FFFFu, 0u)]
        [TestCase("SR", 0x53A8, 0x10000u, 0x20000u, 0x30000u, 2u)]
        [TestCase("SR", 0x53A8, 0x10000u, 0x10000u, 0x00000u, 1u)]
        [TestCase("CR", 0x53B8, 0x10002u, 0x20001u, 0x10002u, 2u)]
        [TestCase("CR", 0x53B8, 0x20001u, 0x20001u, 0x20001u, 1u)]
        [TestCase("CR", 0x53B8, 0x20001u, 0x10002u, 0x20001u, 0u)]
        [TestCase("XR", 0x53C8, 0x1F0F0u, 0x2FFFFu, 0x30F0Fu, 2u)]
        [TestCase("XR", 0x53C8, 0x1F0F0u, 0x1F0F0u, 0x00000u, 1u)]
        [TestCase("OR", 0x53D8, 0x1F0F0u, 0x20F00u, 0x3FFF0u, 2u)]
        [TestCase("OR", 0x53D8, 0x00000u, 0x00000u, 0x00000u, 1u)]
        [TestCase("OR", 0x53D8, 0x15A5Au, 0x3C3C3u, 0x3DBDBu, 2u)]
        [TestCase("NR", 0x53E8, 0x3F0F0u, 0x2F00Fu, 0x2F000u, 2u)]
        [TestCase("NR", 0x53E8, 0x1F0F0u, 0x20F0Fu, 0x00000u, 1u)]
        [TestCase("LOR", 0x53F8, 0x1AAAAu, 0x30001u, 0x18000u, 2u)]
        [TestCase("LOR", 0x53F8, 0x1AAAAu, 0x20000u, 0x10000u, 0u)]
        [TestCase("LOR", 0x53F8, 0x1AAAAu, 0x00001u, 0x00000u, 3u)]
        public void Whole_registers(string name, int op, uint first, uint second, uint after, uint latches) => Check(name, op, first, second, after, latches);

        /// <summary>Without Extended Addressing a whole-register instruction is the halfword one (page 4-7).</summary>
        [TestCase("AR", 0x5398, 0xFFFFu, 0x0001u, 0x0000u, 3u)]
        [TestCase("SR", 0x53A8, 0x0000u, 0x0001u, 0xFFFFu, 2u)]
        public void Sixteen_bit_registers(string name, int op, uint first, uint second, uint after, uint latches)
        {
            Check(Ibm3705TestFixture.Create(Ibm3705Model.Ibm3704, 65536), name, op, first, second, after, latches);
        }

        /// <summary>The carry of the widest registers comes out of bit 4 of byte X.</summary>
        [Test]
        public void Twenty_bit_registers()
        {
            Check(Ibm3705TestFixture.Create(Ibm3705Model.Ibm3705IIModelsJToL, 512 * 1024), "AR", 0x5398, 0xFFFFF, 1, 0, 3);
            Check(Ibm3705TestFixture.Create(Ibm3705Model.Ibm3705IIModelsJToL, 512 * 1024), "AR", 0x5398, 0x3FFFF, 1, 0x40000, 0);
        }

        /// <summary>R1 = 0: a branch to the result, and the latches stay (page 4-7). Register 0 is the next address, X'1002'.</summary>
        [TestCase(0x5080, 0x2000u)]
        [TestCase(0x5090, 0x3002u)]
        [TestCase(0x50A0, 0xF002u)]
        [TestCase(0x50C0, 0x3002u)]
        [TestCase(0x50D0, 0x3002u)]
        [TestCase(0x50E0, 0x0000u)]
        [TestCase(0x50F0, 0x1000u)]
        [TestCase(0x5088, 0x2000u)]
        [TestCase(0x5098, 0x3002u)]
        [TestCase(0x50A8, 0x3F002u)]
        [TestCase(0x50C8, 0x3002u)]
        [TestCase(0x50D8, 0x3002u)]
        [TestCase(0x50E8, 0x0000u)]
        [TestCase(0x50F8, 0x1000u)]
        public void Register_zero_is_a_branch(int op, uint target)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(5, 0x2000);
            f.Cpu.Registers.FLAGS = 3;
            f.Run(op);
            Assert.That(f.Reg(0), Is.EqualTo(target));
            Assert.That(f.Cz, Is.EqualTo(3u));
        }

        /// <summary>R2 = 0 is the address of the next instruction.</summary>
        [Test]
        public void Register_zero_as_the_second_operand_is_the_next_address()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Run(0x0388);
            Assert.That(f.Reg(3), Is.EqualTo(0x1002u));
        }

        private static void Check(string name, int op, uint first, uint second, uint after, uint latches) =>
            Check(Ibm3705TestFixture.Create(), name, op, first, second, after, latches);

        private static void Check(Ibm3705TestFixture f, string name, int op, uint first, uint second, uint after, uint latches)
        {
            f.Set(3, first);
            f.Set(5, second);
            f.Cpu.Registers.FLAGS = latches ^ 3;
            f.Run(op);
            Assert.That(f.Cpu.Instructionset.Lookup((uint)op).OpCodeName, Is.EqualTo(name));
            Assert.That(f.Reg(3), Is.EqualTo(after), "register 3");
            Assert.That(f.Reg(5), Is.EqualTo(second), "register 5");
            Assert.That(f.Cz, Is.EqualTo(latches), "latches");
            Assert.That(f.Reg(0), Is.EqualTo(0x1002u));
        }
    }
}
