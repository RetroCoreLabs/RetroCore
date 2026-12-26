//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// System/360 USASCII-8 mode, PSW bit 12 (A22-6821-7 page 71; codes page 36): plus 1010,
    /// minus 1011, zone 0101 in the results of AP, SP, ZAP, MP, DP, CVD (sign) and UNPK, ED,
    /// EDMK (zone). PACK and sign recognition are unchanged.
    /// </summary>
    [TestFixture]
    public sealed class S370UsAscii8Tests
    {
        private const uint Code = 0x1000;

        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System360);
            R.SetGeneral(6, 0x3000);                              // base register of the operands
        }

        [Test]
        public void AP_gives_sign_1010_for_plus_and_1011_for_minus()
        {
            S370TestFixture.Load(_mem, 0x3000, 0x12, 0x3C);       // +123
            S370TestFixture.Load(_mem, 0x3010, 0x00, 0x1C);       // +1
            Run(true, 0xFA, 0x11, 0x60, 0x00, 0x60, 0x10);         // AP 0(2,6),10(2,6)
            Assert.That(_mem[0x3001], Is.EqualTo(0x4A), "+124");

            S370TestFixture.Load(_mem, 0x3010, 0x99, 0x9D);       // -999
            Run(true, 0xFA, 0x11, 0x60, 0x00, 0x60, 0x10);
            Assert.That(_mem[0x3000], Is.EqualTo(0x87));
            Assert.That(_mem[0x3001], Is.EqualTo(0x5B), "-875");
        }

        [Test]
        public void EBCDIC_mode_keeps_1100_and_1101()
        {
            S370TestFixture.Load(_mem, 0x3000, 0x12, 0x3A);       // +123 with an ASCII plus
            S370TestFixture.Load(_mem, 0x3010, 0x00, 0x1A);
            Run(false, 0xFA, 0x11, 0x60, 0x00, 0x60, 0x10);
            Assert.That(_mem[0x3001], Is.EqualTo(0x4C));
        }

        [Test]
        public void ZAP_and_CVD_use_the_USASCII8_signs()
        {
            S370TestFixture.Load(_mem, 0x3010, 0x05, 0x0D);       // -50
            Run(true, 0xF8, 0x11, 0x60, 0x00, 0x60, 0x10);         // ZAP
            Assert.That(_mem[0x3001], Is.EqualTo(0x0B));

            R.SetGeneral(1, unchecked((uint)-7));
            R.SetGeneral(6, 0x3020);
            Run(true, 0x4E, 0x10, 0x60, 0x00);                     // CVD 1,0(6)
            Assert.That(_mem[0x3027], Is.EqualTo(0x7B));
        }

        [Test]
        public void UNPK_supplies_zone_0101()
        {
            S370TestFixture.Load(_mem, 0x3010, 0x12, 0x3C);
            Run(true, 0xF3, 0x21, 0x60, 0x00, 0x60, 0x10);         // UNPK 0(3),10(2)
            Assert.That(_mem[0x3000], Is.EqualTo(0x51));
            Assert.That(_mem[0x3001], Is.EqualTo(0x52));
            Assert.That(_mem[0x3002], Is.EqualTo(0xC3), "the sign byte is moved unchanged");
        }

        [Test]
        public void ED_supplies_zone_0101_for_digits()
        {
            S370TestFixture.Load(_mem, 0x3000, 0x40, 0x21, 0x20);  // fill, significance starter, digit selector
            S370TestFixture.Load(_mem, 0x3010, 0x12);
            Run(true, 0xDE, 0x02, 0x60, 0x00, 0x60, 0x10);         // ED 0(3),10
            Assert.That(_mem[0x3001], Is.EqualTo(0x51));
            Assert.That(_mem[0x3002], Is.EqualTo(0x52));
        }

        [Test]
        public void PACK_is_the_same_in_both_modes()
        {
            S370TestFixture.Load(_mem, 0x3010, 0x51, 0x52, 0x53);
            Run(true, 0xF2, 0x12, 0x60, 0x00, 0x60, 0x10);         // PACK 0(2),10(3)
            Assert.That(_mem[0x3000], Is.EqualTo(0x12));
            Assert.That(_mem[0x3001], Is.EqualTo(0x35));
        }

        /// <summary>Run one instruction at <see cref="Code"/> with PSW bit 12 as given.</summary>
        private void Run(bool ascii, params byte[] instruction)
        {
            S370TestFixture.Load(_mem, Code, instruction);
            R.Psw = (ascii ? 0x0008000000000000ul : 0ul) | Code;
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + (uint)instruction.Length), "no interruption");
        }
    }
}
