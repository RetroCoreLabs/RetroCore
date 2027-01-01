//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// LREGBL and SREGBL with a logical address, LCNTXT and SCNTXT with a physical one (ND-05.009.4, 16.27), with memory management on.
    /// </summary>
    /// <remarks>
    /// Domain 1 has data segment 5 on page 100H and domain 3 has it on page 200H. Instructions are fetched without memory management.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("MMU")]
    public sealed class TestND500_RegisterBlock
    {
        private const uint Segment = 5;
        private const uint Page1 = 0x100;
        private const uint Page3 = 0x200;
        private const uint Data1 = Page1 << 11;             // physical addresses
        private const uint Data3 = Page3 << 11;
        private const uint Start = Segment << 27;           // logical address of the page, in both domains
        private const uint Code = 0x1000;
        private const byte Lregbl = 0xF6;
        private const byte Sregbl = 0xF7;
        private const byte Lcntxt = 0xF8;
        private const byte Scntxt = 0xF9;
        private const uint Privileged = 1u << 1;

        private RetroCore.SystemBus.SystemBus _memory;
        private CpuND500 _cpu;
        private Sink _sink;

        /// <summary>
        /// Takes the traps that no handler takes.
        /// </summary>
        private sealed class Sink : IMonitorCallSink, ITrapSink
        {
            public int Number;

            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
            {
                return true;
            }

            public bool OnUnhandledTrap(ushort trapNumber, uint trappingPc, uint trapAddress)
            {
                Number = trapNumber;
                return true;
            }
        }

        [SetUp]
        public void SetUp()
        {
            _memory = TestMemory.Create(16 * 1024 * 1024);
            _cpu = new CpuND500(new Registers(), _memory);
            _cpu.SetupPSTEntry(20, (byte)CpuND500.PS_AZI, Page1);
            _cpu.SetupPSTEntry(21, (byte)CpuND500.PS_AZI, Page3);
            _cpu.SetupDomainCapability(1, Segment, 20, writable: true);
            _cpu.SetupDomainCapability(3, Segment, 21, writable: true);
            _cpu.regs.CED = 1;
            _cpu.regs.CAD = 1;
            _cpu.EnableDataMMU();
            _sink = new Sink();
            _cpu.MonitorCallSink = _sink;
            _cpu.TrapSink = _sink;
            _cpu.regs.I1 = 0x0BAD0001;
            _cpu.regs.PS = 0;
            _cpu.regs.ST.ST1 = Privileged;
        }

        private void Put(uint physical, uint value)
        {
            for (int i = 0; i < 4; i++)
            {
                _memory.WriteMemory(physical + (uint)i, (byte)(value >> (24 - 8 * i)));
            }
        }

        private uint Get(uint physical)
        {
            uint value = 0;
            for (uint i = 0; i < 4; i++)
            {
                value = value << 8 | _memory.ReadMemory(physical + i);
            }
            return value;
        }

        private void Run(byte instruction, uint mask, uint address)
        {
            _memory.WriteMemory(Code, 0xFF);
            _memory.WriteMemory(Code + 1, instruction);
            _memory.WriteMemory(Code + 2, 0xCF);
            Put(Code + 3, mask);
            _memory.WriteMemory(Code + 7, 0xCF);
            Put(Code + 8, address);
            _memory.WriteMemory(Code + 12, 0);              // the process number of LCNTXT
            _cpu.regs.PC = Code;
            _cpu.ExecuteOne();
        }

        /// <summary>
        /// LCNTXT and SCNTXT are privileged: trap 33, and nothing is moved.
        /// </summary>
        /// <param name="instruction">
        /// The second byte of the instruction code.
        /// </param>
        [TestCase(Lcntxt)]
        [TestCase(Scntxt)]
        public void ContextBlock_InOrdinaryMode_IllegalInstruction(byte instruction)
        {
            Put(Data1 + 16, 0x11112222);
            _cpu.regs.ST.ST1 = 0;
            Run(instruction, 1u << 4, Data1);
            Assert.That((_sink.Number, _cpu.regs.I1, Get(Data1 + 16)), Is.EqualTo((33, 0x0BAD0001u, 0x11112222u)));
        }

        /// <summary>
        /// The block of LCNTXT is at a physical address, also with memory management on.
        /// </summary>
        [Test]
        public void LoadContext_PhysicalAddress()
        {
            Put(Data1 + 16, 0x11112222);
            Run(Lcntxt, 1u << 4, Data1);
            Assert.That((_sink.Number, _cpu.regs.I1), Is.EqualTo((0, 0x11112222u)));
        }

        /// <summary>
        /// The block of SCNTXT is at a physical address, also with memory management on.
        /// </summary>
        [Test]
        public void SaveContext_PhysicalAddress()
        {
            Run(Scntxt, 1u << 4, Data1);
            Assert.That((_sink.Number, Get(Data1 + 16)), Is.EqualTo((0, 0x0BAD0001u)));
        }

        /// <summary>
        /// LREGBL and SREGBL have a logical address.
        /// </summary>
        [Test]
        public void RegisterBlock_LogicalAddress()
        {
            Run(Sregbl, 1u << 4, Start + 0x100);
            Put(Data1 + 16, 0x11112222);
            Assert.That((_sink.Number, Get(Data1 + 0x110)), Is.EqualTo((0, 0x0BAD0001u)));
            Run(Lregbl, 1u << 4, Start);
            Assert.That((_sink.Number, _cpu.regs.I1), Is.EqualTo((0, 0x11112222u)));
        }

        /// <summary>
        /// A block that loads CED and CAD is read in the old domain to its end.
        /// </summary>
        [Test]
        public void LoadsTheDomain_ReadInTheOldOne()
        {
            Put(Data1 + 23 * 4, 3);
            Put(Data1 + 24 * 4, 1);
            Put(Data3 + 24 * 4, 2);
            Run(Lregbl, 1u << 22 | 1u << 23, Start);
            Assert.That((_sink.Number, (uint)_cpu.regs.CED, (uint)_cpu.regs.CAD), Is.EqualTo((0, 3u, 1u)));
        }

        /// <summary>
        /// In ordinary mode LREGBL leaves out PS, THA, CED, CAD, CTE, MTE and TEMM (MICRO-5800-B30, 011371B), and loads the rest.
        /// </summary>
        /// <param name="bit">
        /// The bit of the mask.
        /// </param>
        /// <param name="word">
        /// The first word it selects.
        /// </param>
        /// <param name="taken">
        /// True when the register is loaded.
        /// </param>
        [TestCase(1, 1, true, TestName = "OrdinaryMode_L")]
        [TestCase(15, 15, true, TestName = "OrdinaryMode_E4")]
        [TestCase(17, 18, false, TestName = "OrdinaryMode_PS")]
        [TestCase(18, 19, true, TestName = "OrdinaryMode_TOS")]
        [TestCase(20, 21, true, TestName = "OrdinaryMode_HL")]
        [TestCase(21, 22, false, TestName = "OrdinaryMode_THA")]
        [TestCase(22, 23, false, TestName = "OrdinaryMode_CED")]
        [TestCase(23, 24, false, TestName = "OrdinaryMode_CAD")]
        [TestCase(25, 29, true, TestName = "OrdinaryMode_OTE")]
        [TestCase(26, 31, false, TestName = "OrdinaryMode_CTE")]
        [TestCase(27, 33, false, TestName = "OrdinaryMode_MTE")]
        [TestCase(28, 35, false, TestName = "OrdinaryMode_TEMM")]
        public void OrdinaryMode(int bit, int word, bool taken)
        {
            const uint value = 2;
            _cpu.regs.ST.ST1 = 0;
            uint before = Register(word);
            Assert.That(before, Is.Not.EqualTo(value));
            Put(Data1 + (uint)word * 4, value);
            Run(Lregbl, 1u << bit, Start);
            Assert.That((_sink.Number, Register(word)), Is.EqualTo((0, taken ? value : before)));

            // The same with the privilege: every one is loaded.
            _cpu.regs.ST.ST1 = Privileged;
            _cpu.regs.CED = 1;
            Run(Lregbl, 1u << bit, Start);
            Assert.That((_sink.Number, Register(word)), Is.EqualTo((0, value)));
        }

        private uint Register(int word)
        {
            switch (word)
            {
                case 1: return _cpu.regs.L;
                case 15: return _cpu.regs.E4;
                case 18: return _cpu.regs.PS;
                case 19: return _cpu.regs.TOS;
                case 21: return _cpu.regs.HL;
                case 22: return _cpu.regs.THA;
                case 23: return _cpu.regs.CED;
                case 24: return _cpu.regs.CAD;
                case 29: return _cpu.regs.OTE1;
                case 31: return _cpu.regs.CTE1;
                case 33: return _cpu.regs.MTE1;
                case 35: return _cpu.regs.TEMM1;
                default: throw new System.ArgumentOutOfRangeException(nameof(word));
            }
        }
    }
}
