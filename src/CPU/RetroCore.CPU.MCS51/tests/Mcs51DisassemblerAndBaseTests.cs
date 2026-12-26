//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// The disassembler, in the manual's assembler syntax.
    /// </summary>
    [TestFixture]
    public class Mcs51DisassemblerTests : Mcs51TestFixture
    {
        [TestCase(new byte[] { 0x00 }, "NOP")]
        [TestCase(new byte[] { 0x74, 0x12 }, "MOV A,#12h")]
        [TestCase(new byte[] { 0x74, 0xFF }, "MOV A,#0FFh")]
        [TestCase(new byte[] { 0xE5, 0x90 }, "MOV A,P1")]
        [TestCase(new byte[] { 0xE5, 0x30 }, "MOV A,30h")]
        [TestCase(new byte[] { 0x85, 0x90, 0xA0 }, "MOV P2,P1")]
        [TestCase(new byte[] { 0x75, 0x89, 0x21 }, "MOV TMOD,#21h")]
        [TestCase(new byte[] { 0x90, 0x12, 0x34 }, "MOV DPTR,#1234h")]
        [TestCase(new byte[] { 0xD2, 0x8C }, "SETB TR0")]
        [TestCase(new byte[] { 0xC2, 0xD7 }, "CLR CY")]
        [TestCase(new byte[] { 0xB2, 0x97 }, "CPL P1.7")]
        [TestCase(new byte[] { 0xD2, 0x0B }, "SETB 21h.3")]
        [TestCase(new byte[] { 0xB0, 0x00 }, "ANL C,/20h.0")]
        [TestCase(new byte[] { 0x80, 0xFE }, "SJMP 0000h")]
        [TestCase(new byte[] { 0x02, 0xAB, 0xCD }, "LJMP 0ABCDh")]
        [TestCase(new byte[] { 0x51, 0x20 }, "ACALL 0220h")]
        [TestCase(new byte[] { 0x20, 0x00, 0x05 }, "JB 20h.0,0008h")]
        [TestCase(new byte[] { 0xBF, 0x60, 0x10 }, "CJNE R7,#60h,0013h")]
        [TestCase(new byte[] { 0xD5, 0x40, 0xFD }, "DJNZ 40h,0000h")]
        [TestCase(new byte[] { 0xE6 }, "MOV A,@R0")]
        [TestCase(new byte[] { 0x07 }, "INC @R1")]
        [TestCase(new byte[] { 0x1D }, "DEC R5")]
        [TestCase(new byte[] { 0xC6 }, "XCH A,@R0")]
        [TestCase(new byte[] { 0xF7 }, "MOV @R1,A")]
        [TestCase(new byte[] { 0xA6, 0x40 }, "MOV @R0,40h")]
        [TestCase(new byte[] { 0x93 }, "MOVC A,@A+DPTR")]
        [TestCase(new byte[] { 0xF2 }, "MOVX @R0,A")]
        [TestCase(new byte[] { 0xA5 }, "DB A5h")]
        public void Disassemble(byte[] program, string expected)
        {
            Load(program);
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0), Is.EqualTo(expected));
        }

        /// <summary>
        /// The block form steps by instruction length.
        /// </summary>
        [Test]
        public void Disassemble_Block_StepsByLength()
        {
            Load(0x74, 0x01, 0x00, 0x90, 0x12, 0x34, 0x22);
            Dictionary<uint, string> lines = Cpu.Disassembler.Disassemble(0, 6);
            Assert.That(lines.Count, Is.EqualTo(4));
            Assert.That(lines[3], Is.EqualTo("MOV DPTR,#1234h"));
            Assert.That(lines[6], Is.EqualTo("RET"));
        }

        /// <summary>
        /// The bare mnemonic.
        /// </summary>
        [Test]
        public void MnemonicOnly()
        {
            Load(0x75, 0x89, 0x21);
            Assert.That(Cpu.Disassembler.GetMnemonicOnly(0), Is.EqualTo("MOV"));
        }

        /// <summary>
        /// Disassembly reads with no side effect: P0 keeps its latch for an address above the internal ROM.
        /// </summary>
        [Test]
        public void Disassemble_NoSideEffect()
        {
            Cpu.WriteDirect(Mcs51Sfr.P0, 0x12);
            Cpu.Disassembler.DisassembleSingleInstruction(0x2000);
            Assert.That(Cpu.GetPortLatch(0), Is.EqualTo(0x12));
        }
    }

    /// <summary>
    /// The CpuBase contract.
    /// </summary>
    [TestFixture]
    public class Mcs51InheritanceTests : Mcs51TestFixture
    {
        /// <summary>
        /// The core is a CpuBase on the bus it was given.
        /// </summary>
        [Test]
        public void IsCpuBase_OnItsBus()
        {
            Assert.That(Cpu, Is.InstanceOf<CpuBase>());
            Assert.That(Cpu.Bus, Is.SameAs(Bus));
            Assert.That(Cpu.CpuRegisters, Is.SameAs(Cpu.Registers));
            Assert.That(Cpu.DebuggerDisassembler, Is.SameAs(Cpu.Disassembler));
        }

        /// <summary>
        /// A bus without two memory spaces is refused.
        /// </summary>
        [Test]
        public void FlatBus_Refused()
        {
            RetroCore.SystemBus.SystemBus flat = new RetroCore.SystemBus.MachineBuilder()
                .Memory().Ram(0, 0xFFFF, "ram").Build();
            Assert.Throws<System.ArgumentException>(() => new Mcs51Cpu(flat));
        }

        /// <summary>
        /// Reset gives the values of Table 3 (page 3-27) and keeps internal RAM.
        /// </summary>
        [Test]
        public void Reset_Values()
        {
            S.ACC = 0x12;
            S.SP = 0x40;
            S.PC = 0x1234;
            S.IE = 0x82;
            S.Ram[0x30] = 0x77;
            Cpu.Reset();
            Assert.That(S.PC, Is.EqualTo(0));
            Assert.That(S.ACC, Is.EqualTo(0));
            Assert.That(S.SP, Is.EqualTo(0x07));
            Assert.That(S.IE, Is.EqualTo(0));
            Assert.That(S.P3, Is.EqualTo(0xFF));
            Assert.That(S.Ram[0x30], Is.EqualTo(0x77));
            Assert.That(Cpu.TotalInstructionsExecuted, Is.EqualTo(0));
        }

        /// <summary>
        /// The registers are found by reflection, in their groups.
        /// </summary>
        [Test]
        public void Registers_Discovered()
        {
            RegisterInfo info = Cpu.Registers.GetRegisterInfo();
            Assert.That(info.Flags, Is.EqualTo("cafop RB0"));
            RegisterLayout layout = Cpu.Registers.GetRegisterLayout();
            Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
            Assert.That(layout.Groups[1].GroupName, Is.EqualTo("Main"));
        }

        /// <summary>
        /// The flag string round-trips, bank included.
        /// </summary>
        [Test]
        public void Flags_RoundTrip()
        {
            Cpu.Registers.SetFlagsFromString("CaFo RB2");
            Assert.That(Cpu.Registers.CY, Is.True);
            Assert.That(Cpu.Registers.F0, Is.True);
            Assert.That(Cpu.Registers.AC, Is.False);
            Assert.That(Cpu.Registers.RegisterBank, Is.EqualTo(2));
            Assert.That(Cpu.Registers.GetFlagsAsString(), Is.EqualTo("CaFop RB2"));
        }

        /// <summary>
        /// R0-R7 properties follow the selected bank.
        /// </summary>
        [Test]
        public void RegisterProperties_FollowBank()
        {
            Cpu.Registers.RegisterBank = 1;
            Cpu.Registers.R3 = 0x5A;
            Assert.That(S.Ram[0x0B], Is.EqualTo(0x5A));
        }
    }
}
