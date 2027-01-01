// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The floating point unit inside a 68060 can be switched off with bit DFP (bit 1) of the processor
    /// configuration register. Each floating point instruction then takes the "floating-point disabled" exception.
    /// </summary>
    /// <remarks>
    /// M68060 User's Manual: section 3.2.2.5 (the register, "This bit is cleared at reset"), section 8.2.4 (vector
    /// 11, the stacked PC is the next instruction) and section 8.4.4 (the frame of format 4: the effective address
    /// at +8 and the address of the instruction at +12).
    /// </remarks>
    [TestFixture]
    [Timeout(5000)]
    public class Mc68060FloatingPointOffTests
    {
        private const uint Program = 0x1000;
        private const uint Handler = 0x5000;
        private const uint StackTop = 0x10000;
        private const uint Identity = 0x0430_0000;
        private const uint Dfp = 2;
        private const ushort MovecToControl = 0x4E7B;
        private const ushort D0ToPcr = 0x0808;

        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _bus.WriteLong(0, StackTop);
            _bus.WriteLong(4, Program);
            _bus.WriteLong(11 * 4, Handler);
            _cpu = new MC68KCpu(_bus, CpuLevel.M68060);
            _cpu.Reset();
        }

        private void WritePcr(uint value)
        {
            uint pc = _cpu.State.PC;
            _cpu.State.D0 = value;
            _bus.WriteWord(pc, MovecToControl);
            _bus.WriteWord(pc + 2, D0ToPcr);
            _cpu.ExecuteOneSafe();
            Assert.That(_cpu.State.PC, Is.EqualTo(pc + 4), "MOVEC to the PCR ran");
        }

        // Puts the words at the program counter and runs one instruction. Returns where it was.
        private uint Run(params ushort[] words)
        {
            uint pc = _cpu.State.PC;
            for (int i = 0; i < words.Length; i++) _bus.WriteWord(pc + (uint)(i * 2), words[i]);
            _cpu.ExecuteOneSafe();
            return pc;
        }

        private uint Frame32(uint offset) => _bus.ReadMemory32(_cpu.State.SSP + offset);

        private ushort Frame16(uint offset) => _bus.ReadMemory16(_cpu.State.SSP + offset);

        private void AssertFrame(uint instruction, uint next, uint address)
        {
            Assert.That(_cpu.State.PC, Is.EqualTo(Handler), "vector 11");
            Assert.That(_cpu.State.SSP, Is.EqualTo(StackTop - 16), "a frame of eight words");
            Assert.That(Frame32(2), Is.EqualTo(next), "the stacked PC is the next instruction");
            Assert.That(Frame16(6), Is.EqualTo(0x402C), "format 4, vector offset $2C");
            Assert.That(Frame32(8), Is.EqualTo(address), "effective address");
            Assert.That(Frame32(12), Is.EqualTo(instruction), "PC of the instruction");
        }

        /// <summary>
        /// FNOP with the unit off: no memory operand.
        /// </summary>
        [Test]
        public void Dfp_MakesFnopTakeTheDisabledException()
        {
            WritePcr(Dfp);
            Assert.That(_cpu.State.PCR, Is.EqualTo(Identity | Dfp));
            uint at = Run(0xF280, 0x0000);
            AssertFrame(at, at + 4, 0);
        }

        /// <summary>
        /// FMOVE.L (16,A0),FP0: the frame holds the address of the memory operand.
        /// </summary>
        [Test]
        public void TheFrame_HoldsTheAddressOfTheMemoryOperand()
        {
            WritePcr(Dfp);
            _cpu.State.A0 = 0x2000;
            uint at = Run(0xF228, 0x4000, 0x0010);
            AssertFrame(at, at + 6, 0x2010);
        }

        /// <summary>
        /// FMOVE.D #data,FP0: the eight bytes of the number belong to the instruction.
        /// </summary>
        [Test]
        public void AnImmediateDouble_IsSteppedOver()
        {
            WritePcr(Dfp);
            uint at = Run(0xF23C, 0x5400, 0x3FF0, 0, 0, 0);
            AssertFrame(at, at + 12, 0);
        }

        /// <summary>
        /// FBcc has a displacement of one or of two words.
        /// </summary>
        [TestCase((ushort)0xF281, 4u)]
        [TestCase((ushort)0xF2C1, 6u)]
        public void ABranch_IsSteppedOver(ushort opcode, uint length)
        {
            WritePcr(Dfp);
            uint at = Run(opcode, 0x0000, 0x0020);
            AssertFrame(at, at + length, 0);
        }

        /// <summary>
        /// FRESTORE (A0)+ and FMOVE.L FP0,-(A1): the address registers keep their values.
        /// </summary>
        [Test]
        public void AddressRegisters_AreNotStepped()
        {
            WritePcr(Dfp);
            _cpu.State.A0 = 0x2000;
            uint at = Run(0xF358);
            AssertFrame(at, at + 2, 0x2000);
            Assert.That(_cpu.State.A0, Is.EqualTo(0x2000u));

            _cpu.Reset();
            WritePcr(Dfp);
            _cpu.State.A1 = 0x3000;
            at = Run(0xF221, 0x6000);
            AssertFrame(at, at + 4, 0x3000 - 4);
            Assert.That(_cpu.State.A1, Is.EqualTo(0x3000u));
        }

        /// <summary>
        /// FMOVE.X FP0,-(A1): the operand has 12 bytes, and the frame holds the address 4 below the register.
        /// </summary>
        /// <remarks>
        /// Not in the manual, which only says "calculated effective address of memory operand".
        /// </remarks>
        [Test]
        public void AnExtendedOperandBelowTheRegister_GivesTheAddressFourBelow()
        {
            WritePcr(Dfp);
            _cpu.State.A1 = 0x3000;
            uint at = Run(0xF221, 0x6800);
            AssertFrame(at, at + 4, 0x3000 - 4);
        }

        /// <summary>
        /// RTE takes the frame of format 4 off the stack and goes on after the instruction.
        /// </summary>
        [Test]
        public void Rte_ReturnsToTheNextInstruction()
        {
            WritePcr(Dfp);
            uint at = Run(0xF280, 0x0000);
            Run(0x4E73);
            Assert.That(_cpu.State.PC, Is.EqualTo(at + 4));
            Assert.That(_cpu.State.SSP, Is.EqualTo(StackTop));
        }

        /// <summary>
        /// Clearing the bit, or a reset, switches the unit on again.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TheUnit_ComesBack(bool byReset)
        {
            WritePcr(Dfp);
            if (byReset) _cpu.Reset();
            else WritePcr(0);
            Assert.That(_cpu.State.PCR, Is.EqualTo(Identity));
            _cpu.State.Fpu.FP0 = 1.0;
            _cpu.State.Fpu.FP1 = 2.0;
            uint at = Run(0xF200, 0x0422);
            Assert.That(_cpu.State.PC, Is.EqualTo(at + 4));
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(3.0));
        }

        /// <summary>
        /// The machine can set the bit, as the start code of a processor card does.
        /// </summary>
        [Test]
        public void TheMachine_CanSwitchTheUnitOff()
        {
            _cpu.SwitchFloatingPointUnit(false);
            Assert.That(_cpu.State.PCR, Is.EqualTo(Identity | Dfp));
            uint at = Run(0xF280, 0x0000);
            AssertFrame(at, at + 4, 0);
        }

        /// <summary>
        /// A processor without the register has nothing to switch.
        /// </summary>
        [Test]
        public void A68040_HasNoSuchSwitch()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68040);
            Assert.That(() => cpu.SwitchFloatingPointUnit(false), Throws.InvalidOperationException);
        }
    }
}
