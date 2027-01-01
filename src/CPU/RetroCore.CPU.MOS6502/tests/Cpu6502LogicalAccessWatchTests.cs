//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// What <see cref="CpuMOS6502.WatchLogicalAccesses"/> tells of: the data an instruction is there for, and not the
    /// instruction's own bytes or the accesses that only fill a clock.
    /// </summary>
    [TestFixture]
    public sealed class Cpu6502LogicalAccessWatchTests
    {
        private const ushort Program = 0x0200;

        /// <summary>
        /// One instruction, on the normal path and with every access in its own clock.
        /// </summary>
        /// <param name="clocked">
        /// True for the path of the C64 and the C128.
        /// </param>
        /// <param name="instruction">
        /// The instruction.
        /// </param>
        [Test]
        public void OneInstruction([Values] bool clocked, [Values] Instruction instruction)
        {
            (string code, string accesses) = Expected(instruction);
            TestBus6502 bus = new TestBus6502();
            CpuMOS6502 cpu = new CpuMOS6502(bus);
            bus.Load(Program, Convert.FromHexString(code));
            bus.Load(0x0010, 0xF0, 0x04);           // pointer to $04F0
            bus.Load(0x0300, 0x77);
            bus.Load(0x0510, 0x55);                 // $04F0 + $20
            bus.Load(0x01FE, 0x34, 0x12);
            bus.Load(0xFFFE, 0x00, 0x20);
            cpu.Registers.State.PC = Program;
            cpu.Registers.State.A = 0x33;
            cpu.Registers.State.X = 0x20;
            cpu.Registers.State.Y = 0x20;
            cpu.Registers.State.SP = 0xFD;
            if (clocked) cpu.AttachBusClock(new TestBusClock());
            LogicalAccessNotes notes = new LogicalAccessNotes();
            cpu.WatchLogicalAccesses(notes.Note);

            cpu.ExecuteOne();

            Assert.That(notes.Take(), Is.EqualTo(accesses));

            cpu.WatchLogicalAccesses(null);
            cpu.Registers.State.PC = Program;
            cpu.ExecuteOne();
            Assert.That(notes.Take(), Is.Empty, "nothing is told after the end");
        }

        /// <summary>
        /// The instructions of <see cref="OneInstruction"/>.
        /// </summary>
        public enum Instruction
        {
            LoadImmediate,
            LoadAbsolute,
            LoadIndexedOverAPage,
            LoadIndirectOverAPage,
            Store,
            StoreIndexed,
            Increment,
            ShiftOfTheAccumulator,
            Push,
            Jump,
            JumpIndirect,
            Call,
            Return,
            Branch,
            Break,
        }

        private static (string Code, string Accesses) Expected(Instruction instruction)
        {
            switch (instruction)
            {
                case Instruction.LoadImmediate: return ("A944", "");
                case Instruction.LoadAbsolute: return ("AD0003", "R0300=77");
                case Instruction.LoadIndexedOverAPage: return ("BDF004", "R0510=55");
                case Instruction.LoadIndirectOverAPage: return ("B110", "R0010=F0 R0011=04 R0510=55");
                case Instruction.Store: return ("8D0004", "W0400=33");
                case Instruction.StoreIndexed: return ("9DF004", "W0510=33");
                case Instruction.Increment: return ("EE0003", "R0300=77 W0300=78");
                case Instruction.ShiftOfTheAccumulator: return ("0A", "");
                case Instruction.Push: return ("48", "W01FD=33");
                case Instruction.Jump: return ("4C0003", "");
                case Instruction.JumpIndirect: return ("6C1000", "R0010=F0 R0011=04");
                case Instruction.Call: return ("200003", "W01FD=02 W01FC=02");
                case Instruction.Return: return ("60", "R01FE=34 R01FF=12");
                case Instruction.Branch: return ("9010", "");
                default: return ("00", "W01FD=02 W01FC=02 W01FB=30 RFFFE=00 RFFFF=20");
            }
        }

        /// <summary>
        /// A jump does not read the place it goes to: on a real 6502 those bytes are only fetched as code.
        /// </summary>
        /// <param name="opcode">
        /// JMP or JSR.
        /// </param>
        [TestCase((byte)0x4C)]
        [TestCase((byte)0x20)]
        public void AJump_DoesNotReadItsTarget(byte opcode)
        {
            TestBus6502 bus = new TestBus6502();
            CpuMOS6502 cpu = new CpuMOS6502(bus);
            bus.Load(Program, opcode, 0x00, 0x03);
            cpu.Registers.State.PC = Program;
            bool read = false;
            bus.OnAccess = address => read |= address == 0x0300;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.PC, Is.EqualTo(0x0300));
            Assert.That(read, Is.False);
        }
    }
}
