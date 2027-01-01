//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// The way of a trap to the mother domain in a machine with a domain information table (ND-05.009.4 6.3; ND-5000 microprogram 013730B to 014007B,
    /// RETT 014435B to 014463B).
    /// </summary>
    /// <remarks>
    /// The program runs in domain 3. Its mother is 2, hers is 1, and 1 is the top. Each domain has its own handler table and its own handler (ENTT, RETT).
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Trap")]
    public class TestND500_MotherDomain
    {
        private const uint Program = 0x2000;
        private const uint Table = 0x40000;
        private const uint Child = 3;
        private const uint Mother = 2;
        private const uint Top = 1;
        private const int Overflow = 9;
        private const int IllegalCode = 33;
        private const uint ChildEnable = 158;
        private const uint MotherEnable = 166;
        private const uint HandlerTableAddress = 182;
        private const uint MotherNumber = 186;
        private const uint InHandler = 187;

        private sealed class Nd100 : ITrapSink
        {
            public int Trap;
            public uint TrappingP;

            public bool OnUnhandledTrap(ushort trapNumber, uint trappingPc, uint trapAddress)
            {
                Trap = trapNumber;
                TrappingP = trappingPc;
                return true;
            }
        }

        private RetroCore.SystemBus.SystemBus memory;
        private CpuND500 cpu;

        private static uint Entry(uint domain) => Table + domain * 256;
        private static uint Vectors(uint domain) => 0x10000 + domain * 0x1000;
        private static uint Handler(uint domain) => 0x20000 + domain * 0x100;

        private void Word(uint address, uint value)
        {
            for (int i = 0; i < 4; i++)
            {
                memory.WriteMemory(address + (uint)i, (byte)(value >> (24 - 8 * i)));
            }
        }

        private void Enable(uint domain, uint mask, int trap) => Word(Entry(domain) + mask + (uint)(trap / 32 * 4), 1u << (trap % 32));

        /// <summary>
        /// Builds the three domains. The mother of the program has the trap enabled for it.
        /// </summary>
        /// <param name="trap">
        /// The number of the trap.
        /// </param>
        private void Build(int trap)
        {
            memory = TestMemory.Create(0x100000);
            cpu = new CpuND500(new Registers(), memory);
            cpu.Generation = Nd500Generation.ND5000;
            byte[] handler = { 0xBC, 0xCD, 0x7F, 0xCD, 0x7F, 0x83 };    // ENTT, RETT
            for (uint domain = Top; domain <= Child; domain++)
            {
                Word(Vectors(domain) + (uint)trap * 4, Handler(domain));
                for (uint i = 0; i < handler.Length; i++)
                {
                    memory.WriteMemory(Handler(domain) + i, handler[i]);
                }

                Word(Entry(domain) + HandlerTableAddress, Vectors(domain));
                memory.WriteMemory(Entry(domain) + MotherNumber, (byte)(domain == Top ? Top : domain - 1));
            }

            // W1 NEG, twice: the negation of the largest negative number overflows. 01 is no instruction.
            memory.WriteMemory(Program, trap == Overflow ? (byte)0x90 : (byte)0x01);
            memory.WriteMemory(Program + 1, 0x90);
            Enable(Child, MotherEnable, trap);
            cpu.regs.DITBASE = Table;
            cpu.regs.DitConfigured = true;
            cpu.regs.CED = Child;
            cpu.regs.CAD = Child;
            cpu.regs.MTE1 = trap < 32 ? 1u << trap : 0;
            cpu.regs.MTE2 = trap < 32 ? 0 : 1u << (trap - 32);
            cpu.regs.THA = Vectors(Child);
            cpu.regs.ST.ST1 = 0;
            cpu.regs.TOS = 0x30000;
            cpu.regs.I1 = 0x80000000;
            cpu.regs.PC = Program;
        }

        /// <summary>
        /// The mother handles the trap with her own handler table, and RETT comes back to the child.
        /// </summary>
        /// <param name="trap">
        /// The number of the trap.
        /// </param>
        /// <param name="after">
        /// How far the program is then: the overflow is taken after its instruction, the illegal code instead of it.
        /// </param>
        [TestCase(Overflow, 1u)]
        [TestCase(IllegalCode, 0u)]
        public void TheMotherHandlesIt(int trap, uint after)
        {
            Build(trap);
            Enable(Mother, ChildEnable, trap);
            Enable(Top, ChildEnable, trap);
            cpu.ExecuteOne();
            Assert.That(cpu.regs.CED, Is.EqualTo(Mother), "the mother executes");
            Assert.That(cpu.regs.CAD, Is.EqualTo(Child), "the child is the alternative domain");
            Assert.That(cpu.regs.PC, Is.EqualTo(Handler(Mother)), "through the handler table of her table entry");
            Assert.That(memory.ReadMemory(Entry(Mother) + InHandler), Is.EqualTo(1), "she is in a handler");
            cpu.ExecuteOne();
            Assert.That(cpu.regs.B, Is.EqualTo(Vectors(Mother) + 256), "the frame is hers");
            cpu.ExecuteOne();
            Assert.That(cpu.regs.CED, Is.EqualTo(Child), "back in the child");
            Assert.That(cpu.regs.PC, Is.EqualTo(Program + after));
            Assert.That(memory.ReadMemory(Entry(Mother) + InHandler), Is.EqualTo(0), "the mother is not in a handler any more");
            Assert.That(cpu.regs.THA, Is.EqualTo(Vectors(Child)), "the child has its own handler table again");
        }

        /// <summary>
        /// A mother that has not enabled the trap for her children, or is in a handler, is passed over.
        /// </summary>
        /// <param name="motherInHandler">
        /// True when she has enabled it and is in a handler.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void TheNextOneUpHandlesIt(bool motherInHandler)
        {
            Build(Overflow);
            Enable(Top, ChildEnable, Overflow);
            if (motherInHandler)
            {
                Enable(Mother, ChildEnable, Overflow);
                memory.WriteMemory(Entry(Mother) + InHandler, 1);
            }

            cpu.ExecuteOne();
            Assert.That(cpu.regs.CED, Is.EqualTo(Top));
            Assert.That(cpu.regs.PC, Is.EqualTo(Handler(Top)));
        }

        /// <summary>
        /// The own enable of the program goes before that of its mother.
        /// </summary>
        [Test]
        public void TheChildHandlesItItself()
        {
            Build(Overflow);
            Enable(Mother, ChildEnable, Overflow);
            cpu.regs.OTE1 = 1u << Overflow;
            cpu.ExecuteOne();
            Assert.That(cpu.regs.CED, Is.EqualTo(Child));
            Assert.That(cpu.regs.PC, Is.EqualTo(Handler(Child)));
        }

        /// <summary>
        /// When no domain up the chain has it enabled for its children, the trap is reported and the program stops. Its own handler is not used.
        /// </summary>
        [Test]
        public void NobodyHandlesIt_ItIsReported()
        {
            Build(Overflow);
            Nd100 nd100 = new Nd100();
            cpu.TrapSink = nd100;
            cpu.ExecuteOne();
            Assert.That(nd100.Trap, Is.EqualTo(Overflow), "the ND-100 is told");
            Assert.That(nd100.TrappingP, Is.EqualTo(Program));
            Assert.That(cpu.regs.CED, Is.EqualTo(Child));
        }
    }
}
