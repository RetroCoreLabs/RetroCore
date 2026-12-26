//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Sun;
using RetroCore.CPU.SPARC;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The 89C105 (SLAVIO) address decoder on the LX and the SS5: a CPU read of a size the range
    /// does not take gets the SBus error acknowledge before the device sees it (NCR89C105
    /// chip-level address map, Table 6-9), and an LDD is one two-word burst (the SBus interface
    /// text). The SFSR then has BE and FT 5, and the data access error trap (0x29) is taken.
    /// </summary>
    [TestFixture]
    public sealed class Sun4mSlavioDecoderTests
    {
        private const uint SccA = 0x7110_0000u;            // byte only
        private const uint InterruptTarget = 0x71E1_0000u;  // word only (system interrupt target)
        private const uint SfsrBusError = 1u << 10;          // BE
        private const uint TrapDataAccessError = 0x29u;

        // Boot mode, PC 0: set ET (and PIL 15), point %g1 at the address, then one ASI 0x20 load.
        private const uint WrPsr = 0x8188_2FA0u;   // wr %g0, 0xFA0, %psr
        private const uint Nop = 0x0100_0000u;
        private const uint Lduba = 0xC488_4400u;  // lduba [%g1] 0x20, %g2
        private const uint Lda = 0xC480_4400u;    // lda   [%g1] 0x20, %g2
        private const uint Ldda = 0xC498_4400u;   // ldda  [%g1] 0x20, %g2

        [TestCase("lx")]
        [TestCase("ss5")]
        public void AWordReadOfAnScc_IsAnErrorAcknowledge(string model)
        {
            Run(model, SccA, Lda, out uint pc, out uint sfsr);

            Assert.That(pc, Is.EqualTo(TrapDataAccessError << 4), "the data access error trap");
            Assert.That(sfsr & SfsrBusError, Is.Not.Zero, "BE");
            Assert.That((sfsr >> 2) & 7u, Is.EqualTo(5u), "FT 5");
        }

        [TestCase("lx")]
        [TestCase("ss5")]
        public void AByteReadOfAnScc_IsTaken(string model)
        {
            Run(model, SccA, Lduba, out uint pc, out uint sfsr);

            Assert.That(pc, Is.EqualTo(0x18u), "no trap: the PC is past the load");
            Assert.That(sfsr & SfsrBusError, Is.Zero);
        }

        [TestCase("lx")]
        [TestCase("ss5")]
        public void AnLddOfTheInterruptController_IsOneBurst_AndAnErrorAcknowledge(string model)
        {
            Run(model, InterruptTarget, Ldda, out uint pc, out uint sfsr);

            Assert.That(pc, Is.EqualTo(TrapDataAccessError << 4), "a two-word burst is refused");
            Assert.That(sfsr & SfsrBusError, Is.Not.Zero);
        }

        [TestCase("lx")]
        [TestCase("ss5")]
        public void AWordReadOfTheInterruptController_IsTaken(string model)
        {
            Run(model, InterruptTarget, Lda, out uint pc, out _);

            Assert.That(pc, Is.EqualTo(0x18u), "no trap: the PC is past the load");
        }

        private static void Run(string model, uint address, uint load, out uint pc, out uint sfsr)
        {
            uint sethi = 0x0300_0000u | (address >> 10);   // sethi %hi(address), %g1
            byte[] prom = Prom(WrPsr, Nop, Nop, Nop, sethi, load, Nop, Nop);
            if (model == "lx")
            {
                Sun4mLxMachine lx = new Sun4mLxMachine(prom);
                Step(lx.Sparc, 6, lx.Step);
                pc = lx.Sparc.State.PC;
                sfsr = lx.Mmu.FaultStatus;
            }
            else
            {
                Sun4mSs5Machine ss5 = new Sun4mSs5Machine(prom);
                Step(ss5.Sparc, 6, ss5.Step);
                pc = ss5.Sparc.State.PC;
                sfsr = ss5.Mmu.FaultStatus;
            }
        }

        private delegate void StepOne();

        private static void Step(SPARCCpu cpu, int count, StepOne step)
        {
            for (int i = 0; i < count; i++)
            {
                step();
            }
        }

        private static byte[] Prom(params uint[] words)
        {
            byte[] prom = new byte[0x1000];
            for (int i = 0; i < words.Length; i++)
            {
                prom[i * 4] = (byte)(words[i] >> 24);
                prom[(i * 4) + 1] = (byte)(words[i] >> 16);
                prom[(i * 4) + 2] = (byte)(words[i] >> 8);
                prom[(i * 4) + 3] = (byte)words[i];
            }
            return prom;
        }
    }
}
