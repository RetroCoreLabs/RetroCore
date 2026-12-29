//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// What <see cref="Cpu8086.WatchLogicalAccesses"/> tells of: the data an instruction is there for, by linear
    /// address, and not the instruction's own bytes.
    /// </summary>
    [TestFixture(CpuLevel.Intel8088)]
    [TestFixture(CpuLevel.Intel80286)]
    [TestFixture(CpuLevel.Intel80386)]
    [TestFixture(CpuLevel.Intel80486)]
    public sealed class Cpu8086LogicalAccessWatchTests
    {
        private const uint CodeBase = 0x10000;
        private const uint DataBase = 0x20000;

        private readonly CpuLevel _level;
        private RetroCore.SystemBus.SystemBus _bus = null!;
        private Cpu8086 _cpu = null!;
        private LogicalAccessNotes _notes = null!;

        /// <summary>
        /// Makes the tests of one processor.
        /// </summary>
        /// <param name="level">
        /// The processor.
        /// </param>
        public Cpu8086LogicalAccessWatchTests(CpuLevel level)
        {
            _level = level;
        }

        /// <summary>
        /// A processor in real mode with the board's memory window open, as in the PC/AT.
        /// </summary>
        [SetUp]
        public void Setup()
        {
            _bus = new RetroCore.SystemBus.SystemBus();
            _bus.InstallFastMemory(0, 0xFFFFF, new byte[0x100000], false, "RAM");
            _bus.WriteMemory(DataBase + 0x300, 0x77);
            _bus.WriteMemory(DataBase + 0x301, 0x66);
            _bus.WriteMemory(DataBase + 0x302, 0x55);
            _bus.WriteMemory(DataBase + 0x303, 0x44);
            _bus.WriteMemory(0x86, 0x50);
            _cpu = new Cpu8086(_bus, _level);
            _cpu.AttachPagedMemoryWindow(_bus.OpenPagedMemoryWindow(0xFFFFF));
            _notes = new LogicalAccessNotes();
        }

        private void Place(string code)
        {
            byte[] bytes = Convert.FromHexString(code);
            for (int i = 0; i < bytes.Length; i++) _bus.WriteMemory(CodeBase + (uint)i, bytes[i]);
            _cpu.Reset();
            _cpu.Registers.CS = (ushort)(CodeBase >> 4);
            _cpu.Registers.DS = (ushort)(DataBase >> 4);
            _cpu.Registers.ES = 0x4000;
            _cpu.Registers.SS = 0x3000;
            _cpu.Registers.SP = 0x100;
            _cpu.Registers.IP = 0;
            _cpu.Registers.AX = 0x1122;
            _cpu.Registers.SI = 0x300;
            _cpu.Registers.DI = 0x400;
        }

        /// <summary>
        /// One instruction, watched and then no longer watched.
        /// </summary>
        /// <param name="code">
        /// The instruction in hexadecimal digits.
        /// </param>
        /// <param name="accesses">
        /// What is told, in order.
        /// </param>
        [TestCase("B044", "")]   // MOV AL,44h
        [TestCase("A00003", "R20300=77")]   // MOV AL,[300h]
        [TestCase("A10003", "R20300=77 R20301=66")]   // MOV AX,[300h]
        [TestCase("A30004", "W20400=22 W20401=11")]   // MOV [400h],AX
        [TestCase("FE060003", "R20300=77 W20300=78")]   // INC BYTE PTR [300h]
        [TestCase("50", "W300FE=22 W300FF=11")]   // PUSH AX
        [TestCase("E80010", "W300FE=03 W300FF=00")]   // CALL near
        [TestCase("EBFE", "")]   // JMP short
        [TestCase("A4", "R20300=77 W40400=77")]   // MOVSB
        public void OneInstruction(string code, string accesses)
        {
            Place(code);
            _cpu.WatchLogicalAccesses(_notes.Note);

            _cpu.ExecuteOne();

            Assert.That(_notes.Take(), Is.EqualTo(accesses));

            _cpu.WatchLogicalAccesses(null);
            Place(code);
            _cpu.ExecuteOne();
            Assert.That(_notes.Take(), Is.Empty, "nothing is told after the end");
        }

        /// <summary>
        /// A software interrupt writes its stack frame and reads its vector.
        /// </summary>
        [Test]
        public void AnInterrupt_WritesTheStackAndReadsTheVector()
        {
            Place("CD21");   // INT 21h
            _cpu.WatchLogicalAccesses(_notes.Note);

            _cpu.ExecuteOne();

            string told = _notes.Take();
            Assert.That(told, Does.StartWith("W300FE="));
            Assert.That(told, Does.EndWith("W300FC=00 W300FD=10 W300FA=02 W300FB=00 R0084=00 R0085=00 R0086=50 R0087=00"));
        }

        /// <summary>
        /// A reset and a new memory window leave the watch as it is.
        /// </summary>
        [Test]
        public void Reset_KeepsTheWatch()
        {
            _cpu.WatchLogicalAccesses(_notes.Note);
            _cpu.AttachPagedMemoryWindow(_bus.OpenPagedMemoryWindow(0xFFFFF));
            Place("A00003");   // resets the processor

            _cpu.ExecuteOne();

            Assert.That(_notes.Take(), Is.EqualTo("R20300=77"));
        }

        /// <summary>
        /// With a physical bus attached the watch is refused.
        /// </summary>
        [Test]
        public void WithAPhysicalBus_TheWatchIsRefused()
        {
            _cpu.AttachTranslator(null, _bus);

            Assert.That(_cpu.WatchLogicalAccesses(_notes.Note), Is.False);
            Assert.That(_cpu.WatchLogicalAccesses(null), Is.True, "the end is never refused");
        }
    }
}
