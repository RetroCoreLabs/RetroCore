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
    /// The ALT prefix with two domains. Only the last access, to the data itself, goes to the alternative domain; an indirect address and a descriptor come
    /// from the current one (ND-05.009.4, 8.14 and 14.1).
    /// </summary>
    /// <remarks>
    /// The current domain is 1 and the alternative one 3. Both have data segment 5, each on a page of its own, so an access in the wrong domain finds other data.
    /// Instructions are fetched without memory management.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("MMU")]
    public sealed class TestND500_AlternativeDomain
    {
        private const uint CurrentDomain = 1;
        private const uint OtherDomain = 3;
        private const uint Segment = 5;
        private const uint CurrentSegment = 20;             // physical segments
        private const uint OtherSegment = 21;
        private const uint CurrentPage = 0x100;
        private const uint OtherPage = 0x200;
        private const uint CurrentData = CurrentPage << 11; // physical addresses
        private const uint OtherData = OtherPage << 11;
        private const uint Start = Segment << 27;           // logical address of the page, in both domains
        private const uint Code = 0x1000;
        private const byte Alt = 0xC8;

        private RetroCore.SystemBus.SystemBus _memory;
        private CpuND500 _cpu;
        private Sink _sink;

        /// <summary>
        /// Takes the traps that no handler takes.
        /// </summary>
        private sealed class Sink : IMonitorCallSink, ITrapSink
        {
            public int Traps;
            public ushort Number;
            public uint Address;

            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
            {
                return true;
            }

            public bool OnUnhandledTrap(ushort trapNumber, uint trappingPc, uint trapAddress)
            {
                Traps++;
                Number = trapNumber;
                Address = trapAddress;
                return true;
            }
        }

        [SetUp]
        public void SetUp()
        {
            _memory = TestMemory.Create(16 * 1024 * 1024);
            _cpu = new CpuND500(new Registers(), _memory);
            _cpu.SetupPSTEntry(CurrentSegment, (byte)CpuND500.PS_AZI, CurrentPage);
            _cpu.SetupPSTEntry(OtherSegment, (byte)CpuND500.PS_AZI, OtherPage);
            _cpu.SetupDomainCapability(CurrentDomain, Segment, CurrentSegment, writable: true);
            _cpu.SetupDomainCapability(OtherDomain, Segment, OtherSegment, writable: true, userAccessible: true);
            _cpu.regs.CED = CurrentDomain;
            _cpu.regs.CAD = OtherDomain;
            _cpu.EnableDataMMU();
            _sink = new Sink();
            _cpu.MonitorCallSink = _sink;
            _cpu.TrapSink = _sink;
            _cpu.regs.B = Start;
            _cpu.regs.I1 = 0x0BAD0001;
            _cpu.regs.I3 = 1;

            // B.8 in the current domain: a descriptor of three words at 40H, and after it the address of the second of them.
            Put(CurrentData + 8, 3);
            Put(CurrentData + 12, Start + 0x40);
            Put(CurrentData + 16, Start + 0x44);
            Put(CurrentData + 0x40, 0x0C0C0C0C);
            Put(CurrentData + 0x44, 0x0D0D0D0D);

            // The same places in the other domain: an access to them would lead to 200H, where there is nothing.
            Put(OtherData + 8, 3);
            Put(OtherData + 12, Start + 0x200);
            Put(OtherData + 16, Start + 0x200);
            Put(OtherData + 0x40, 0x11223344);
            Put(OtherData + 0x44, 0x40800000);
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

        private void Run(params byte[] code)
        {
            for (int i = 0; i < code.Length; i++)
            {
                _memory.WriteMemory(Code + (uint)i, code[i]);
            }
            _cpu.regs.PC = Code;
            _cpu.ExecuteOne();
        }

        /// <summary>
        /// W1 := ALT(operand): direct, through an indirect address and through a descriptor.
        /// </summary>
        /// <param name="operand">
        /// The operand specifier after the prefix.
        /// </param>
        /// <param name="expected">
        /// The word of the other domain.
        /// </param>
        /// <param name="index">
        /// R3 after the instruction.
        /// </param>
        [TestCase(new byte[] { 0xC1, 0x40 }, 0x11223344u, 1u, TestName = "Load_Direct")]
        [TestCase(new byte[] { 0xC5, 0x10 }, 0x40800000u, 1u, TestName = "Load_Indirect")]
        [TestCase(new byte[] { 0xF2, 0x42 }, 0x40800000u, 2u, TestName = "Load_Descriptor")]
        public void Load(byte[] operand, uint expected, uint index)
        {
            Run([0x0C, Alt, .. operand]);
            Assert.That((_sink.Traps, _cpu.regs.I1, _cpu.regs.I3), Is.EqualTo((0, expected, index)));
        }

        /// <summary>
        /// W1 =: ALT(operand), and nothing is written in the current domain.
        /// </summary>
        /// <param name="operand">
        /// The operand specifier after the prefix.
        /// </param>
        /// <param name="place">
        /// Where the word goes.
        /// </param>
        [TestCase(new byte[] { 0xC1, 0x40 }, 0x40u, TestName = "Store_Direct")]
        [TestCase(new byte[] { 0xC5, 0x10 }, 0x44u, TestName = "Store_Indirect")]
        [TestCase(new byte[] { 0xF2, 0x42 }, 0x44u, TestName = "Store_Descriptor")]
        public void Store(byte[] operand, uint place)
        {
            Run([0x20, Alt, .. operand]);
            Assert.That(_sink.Traps, Is.Zero);
            Assert.That(Get(OtherData + place), Is.EqualTo(0x0BAD0001u));
            Assert.That((Get(CurrentData + 0x40), Get(CurrentData + 0x44)), Is.EqualTo((0x0C0C0C0Cu, 0x0D0D0D0Du)));
        }

        /// <summary>
        /// W INCR ALT(IND(B.16)) reads and writes in the other domain, and the next instruction, without the prefix, is back in the current one.
        /// </summary>
        [Test]
        public void ReadAndWrite_AndTheNextInstruction()
        {
            Run(0x4F, Alt, 0xC5, 0x10);
            Assert.That(Get(OtherData + 0x44), Is.EqualTo(0x40800001u));
            Run(0x0C, 0xC5, 0x10);
            Assert.That(_cpu.regs.I1, Is.EqualTo(0x0D0D0D0Du));
        }

        /// <summary>
        /// A capability without bit 14, parameter access, stops an ALT access: trap 36, and the reason is the alternative domain (code 1). Without the prefix the
        /// bit does not matter.
        /// </summary>
        [Test]
        public void WithoutParameterAccess_ProtectViolation()
        {
            _cpu.SetupDomainCapability(OtherDomain, Segment, OtherSegment, writable: true, userAccessible: false);
            Run(0x0C, Alt, 0xC1, 0x40);
            Assert.That((_sink.Traps, _sink.Number, _sink.Address, _cpu.MmuFaultWhereLatched, _cpu.regs.I1), Is.EqualTo((1, (ushort)36, Start + 0x40, 1u, 0x0BAD0001u)));
        }

        [Test]
        public void WithoutThePrefix_ParameterAccessIsNotAsked()
        {
            Run(0x0C, 0xC1, 0x40);
            Assert.That((_sink.Traps, _cpu.regs.I1), Is.EqualTo((0, 0x0C0C0C0Cu)));
        }

        /// <summary>
        /// BY SMOVE: the descriptors are in the current domain, only the bytes of the operand with the prefix in the other one.
        /// </summary>
        /// <param name="from">
        /// True for the prefix on the source.
        /// </param>
        /// <param name="to">
        /// True for the prefix on the destination.
        /// </param>
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void StringMove(bool from, bool to)
        {
            Put(CurrentData + 0x20, 4);
            Put(CurrentData + 0x24, Start + 0x40);
            Put(CurrentData + 0x28, 4);
            Put(CurrentData + 0x2C, Start + 0x80);
            _cpu.regs.I1 = 0;
            _cpu.regs.I2 = 0;
            byte[] source = from ? [Alt, 0xC1, 0x20] : [0xC1, 0x20];
            byte[] destination = to ? [Alt, 0xC1, 0x28] : [0xC1, 0x28];
            Run([0xFD, 0x67, .. source, .. destination]);
            uint moved = from ? 0x11223344u : 0x0C0C0C0Cu;
            Assert.That(_sink.Traps, Is.Zero);
            Assert.That((Get(CurrentData + 0x80), Get(OtherData + 0x80)), Is.EqualTo((to ? 0u : moved, to ? moved : 0u)));
        }

        /// <summary>
        /// BY SMVTR: the translation table is addressed directly, so with the prefix it is read in the other domain.
        /// </summary>
        /// <param name="alternative">
        /// True for the prefix on the table.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void StringMoveTranslated_Table(bool alternative)
        {
            Put(CurrentData + 0x20, 4);
            Put(CurrentData + 0x24, Start + 0x30);
            Put(CurrentData + 0x28, 4);
            Put(CurrentData + 0x2C, Start + 0x80);
            Put(CurrentData + 0x30, 0x00010203);
            Put(CurrentData + 0x100, 0x41424344);
            Put(OtherData + 0x100, 0x61626364);
            _cpu.regs.I1 = 0;
            _cpu.regs.I2 = 0;
            byte[] table = alternative ? [Alt, 0xC2, 0x01, 0x00] : [0xC2, 0x01, 0x00];
            Run([0xFD, 0x74, 0xC1, 0x20, 0xC1, 0x28, .. table]);
            Assert.That(_sink.Traps, Is.Zero);
            Assert.That(Get(CurrentData + 0x80), Is.EqualTo(alternative ? 0x61626364u : 0x41424344u));
        }

        /// <summary>
        /// BY BMOVE of four bytes from one domain to the other.
        /// </summary>
        [Test]
        public void BlockMove()
        {
            Run(0xFD, 0x20, 0xC1, 0x40, Alt, 0xC1, 0x80, 4);
            Assert.That(_sink.Traps, Is.Zero);
            Assert.That((Get(CurrentData + 0x80), Get(OtherData + 0x80)), Is.EqualTo((0u, 0x0C0C0C0Cu)));
        }

        /// <summary>
        /// PADD with the first number in the other domain: 11 + 22. The descriptors, three digits each, are in the current domain.
        /// </summary>
        [Test]
        public void PackedAdd()
        {
            Put(CurrentData + 0x20, 3);
            Put(CurrentData + 0x24, Start + 0x90);
            Put(CurrentData + 0x28, 3);
            Put(CurrentData + 0x2C, Start + 0x94);
            Put(CurrentData + 0x30, 3);
            Put(CurrentData + 0x34, Start + 0x98);
            Put(CurrentData + 0x90, 0x099C0000);
            Put(OtherData + 0x90, 0x011C0000);
            Put(CurrentData + 0x94, 0x022C0000);
            Run(0xFE, 0xB0, Alt, 0xC1, 0x20, 0xC1, 0x28, 0xC1, 0x30);
            Assert.That(_sink.Traps, Is.Zero);
            Assert.That(Get(CurrentData + 0x98), Is.EqualTo(0x033C0000u));
        }
    }
}
