//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// SETE, CLTE, OTE1:= and OTE2:= against the trap enable modification mask (TEMM).
    /// ND-05.009.4 16.5 / 16.6: "If a bit in this mask is set, the corresponding bit in the local
    /// trap enable register is modifiable. An attempt to modify a non-modifiable bit will cause an
    /// illegal operand value trap condition." 16.7 says the same for loading OTE.
    /// IOV is ST bit 16; with OTE clear the trap is not taken, so the bit stays set in ST and the
    /// trap enable register keeps its old value.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_TemmGating
    {
        private const uint IovBit = 1u << 16;

        private static TestResult Run(int[] bytes, ND500RegisterState initial, ND500RegisterState final)
        {
            initial.PC = 0x1000;
            ND500Test test = new ND500Test
            {
                Name = "temm",
                Bytes = bytes,
                Initial = new ND500State { Regs = initial },
                Final = new ND500State { Regs = final },
            };
            return ND500OpcodeTester.ExecuteTest(test, 0);
        }

        /// <summary>
        /// The ND-5000 reads the mask from the domain's table (ND-05.009.4, Table 6) when the instruction runs: bit 29 is allowed there.
        /// OTE1:= R2 and SETE 29 turn it on.
        /// </summary>
        /// <param name="bytes">
        /// The instruction.
        /// </param>
        /// <param name="allowed">
        /// The mask in the table.
        /// </param>
        /// <param name="ote1">
        /// OTE1 afterwards.
        /// </param>
        [TestCase(new byte[] { 0xFD, 0xBB, 0xD1 }, 0x20000000u, 0x20000000u)]
        [TestCase(new byte[] { 0xFD, 0x39, 0x1D }, 0x20000000u, 0x20000000u)]
        [TestCase(new byte[] { 0xFD, 0xBB, 0xD1 }, 0xDFFFFFFFu, 0u)]
        public void TheMaskComesFromTheTableOfTheDomain(byte[] bytes, uint allowed, uint ote1)
        {
            const uint Table = 0x100000;
            const uint Domain = 2;
            var bus = TestMemory.Create(0x200000);
            CpuND500 cpu = new CpuND500(new Registers(), bus);
            cpu.Generation = Servicer.Nd500Generation.ND5000;
            cpu.Reset();
            cpu.regs.DITBASE = Table;
            cpu.regs.DitConfigured = true;
            cpu.regs.CED = Domain;
            cpu.regs.I2 = 0x20000000;
            for (uint i = 0; i < 4; i++)
            {
                bus.WriteMemory(Table + Domain * 256 + 174 + i, (byte)(allowed >> (int)(24 - 8 * i)));
            }
            for (uint i = 0; i < bytes.Length; i++)
            {
                bus.WriteMemory(0x1000 + i, bytes[i]);
            }

            cpu.regs.PC = 0x1000;
            cpu.ExecuteOne();
            Assert.That(cpu.regs.OTE1, Is.EqualTo(ote1));
            Assert.That(cpu.regs.ST.IOV, Is.EqualTo(ote1 == 0));
        }

        [Test]
        public void Sete_BitNotInTemm_TrapsIov_OteUnchanged()
        {
            // FD 39 03 = SETE 3
            TestResult r = Run(new[] { 0xFD, 0x39, 0x03 },
                new ND500RegisterState { TEMM1 = 0xFFFFFFF7u, TEMM2 = 0xFFFFFFFFu },
                new ND500RegisterState { ST = IovBit, OTE1 = 0 });
            Assert.That(r.Passed, Is.True, r.ToString());
        }

        [Test]
        public void Sete_BitInTemm_SetsBit()
        {
            TestResult r = Run(new[] { 0xFD, 0x39, 0x03 },
                new ND500RegisterState { TEMM1 = 0x00000008u },
                new ND500RegisterState { ST = 0, OTE1 = 0x00000008u });
            Assert.That(r.Passed, Is.True, r.ToString());
        }

        [Test]
        public void Ote1Load_ChangedBitNotInTemm_TrapsIov_OteUnchanged()
        {
            // FD BB 40 = OTE1:= B.0; B.0 holds 0x00000001, TEMM1 allows nothing
            ND500RegisterState init = new ND500RegisterState { B = 0x2000 };
            ND500Test test = new ND500Test
            {
                Name = "ote1",
                Bytes = new[] { 0xFD, 0xBB, 0x40 },
                Initial = new ND500State { Regs = init, Ram = new[] { new[] { 0x2000, 0 }, new[] { 0x2001, 0 }, new[] { 0x2002, 0 }, new[] { 0x2003, 1 } } },
                Final = new ND500State { Regs = new ND500RegisterState { ST = IovBit, OTE1 = 0 } },
            };
            init.PC = 0x1000;
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, r.ToString());
        }

        /// <summary>
        /// A load that is refused leaves the data status bits alone (6.5.3.1: the instruction "will be terminated (act as a NOOP
        /// instruction)"): neither the status of the operand nor that of the register that stayed.
        /// </summary>
        /// <param name="second">
        /// The second byte of the instruction: BB for OTE1:=, BC for OTE2:=.
        /// </param>
        /// <param name="top">
        /// The most significant byte of the operand at B.0; the other three are zero. 80 would give S, 00 would give Z.
        /// </param>
        /// <param name="before">
        /// What the register holds before, so that the load would change a bit. 0 would give Z.
        /// </param>
        [TestCase(0xBB, 0x80, 0u)]
        [TestCase(0xBB, 0x00, 4u)]
        [TestCase(0xBC, 0x80, 0u)]
        [TestCase(0xBC, 0x00, 4u)]
        public void OteLoad_Refused_LeavesTheStatusAlone(int second, int top, uint before)
        {
            ND500RegisterState init = new ND500RegisterState { B = 0x2000 };
            ND500RegisterState final = new ND500RegisterState { ST = IovBit };
            if (second == 0xBB)
            {
                init.OTE1 = before;
                final.OTE1 = before;
            }
            else
            {
                init.OTE2 = before;
                final.OTE2 = before;
            }

            ND500Test test = new ND500Test
            {
                Name = "ote load refused",
                Bytes = new[] { 0xFD, second, 0x40 },
                Initial = new ND500State { Regs = init, Ram = new[] { new[] { 0x2000, top }, new[] { 0x2001, 0 }, new[] { 0x2002, 0 }, new[] { 0x2003, 0 } } },
                Final = new ND500State { Regs = final },
            };
            init.PC = 0x1000;
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, r.ToString());
        }
    }
}
