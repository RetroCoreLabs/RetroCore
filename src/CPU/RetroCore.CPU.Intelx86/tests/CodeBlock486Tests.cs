//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.SystemBus;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// The 486 executes the bytes its prefetch unit took: a write into the 16-byte block being executed is
    /// seen after a jump, not before.
    /// </summary>
    /// <remarks>
    /// i486 Processor Programmer's Reference Manual 1990, section 12.2.3, page 12-3: "if the instruction was
    /// prefetched before the write, the old version of the instruction could be the one executed. To prevent
    /// this, flush the instruction prefetch unit by coding a jump instruction immediately after any write that
    /// modifies an instruction." Embedded Intel486 Processor Family Developer's Manual (273021-001, 1997),
    /// section 3.3, page 3-13: the unit reads 16-byte blocks and is flushed "during jumps, task switches,
    /// exceptions, and interrupts". Every case runs with and without a
    /// watcher of the bus: a watched program must run the same.
    /// </remarks>
    [TestFixture(CpuLevel.Intel80486, false)]
    [TestFixture(CpuLevel.Intel80486, true)]
    [TestFixture(CpuLevel.Intel80386, false)]
    [TestFixture(CpuLevel.Intel80386, true)]
    public sealed class CodeBlock486Tests
    {
        private const uint CodeBase = 0x10000;
        private const uint HandlerBase = 0x20000;
        private const byte IncAx = 0x40;
        private const byte IncBx = 0x43;
        private const byte Nop = 0x90;
        private const byte Iret = 0xCF;
        private const byte Vector = 0x40;

        private readonly CpuLevel _level;
        private readonly bool _watched;
        private RetroCore.SystemBus.SystemBus _bus = null!;
        private Cpu8086 _cpu = null!;
        private int _codeReads;

        /// <summary>
        /// Makes the tests of one processor.
        /// </summary>
        /// <param name="level">The processor.</param>
        /// <param name="watched">True when something watches every memory access.</param>
        public CodeBlock486Tests(CpuLevel level, bool watched)
        {
            _level = level;
            _watched = watched;
        }

        private bool Keeps => _level == CpuLevel.Intel80486;

        private void Start(params byte[] code)
        {
            _bus = new RetroCore.SystemBus.SystemBus();
            _bus.InstallFastMemory(0, 0xFFFFF, new byte[0x100000], false, "RAM");
            for (int i = 0; i < code.Length; i++) _bus.WriteMemory(CodeBase + (uint)i, code[i]);
            _codeReads = 0;
            _cpu = new Cpu8086(_bus, _level);
            if (_watched) _bus.MemoryAccessed += CountCodeReads;
            _cpu.Reset();
            _cpu.Registers.CS = (ushort)(CodeBase >> 4);
            _cpu.Registers.State.CsShadowSelector = _cpu.Registers.CS;
            _cpu.Registers.State.CsBase = CodeBase;
            _cpu.Registers.State.CsLimit = 0xFFFF;
            _cpu.Registers.DS = _cpu.Registers.CS;
            _cpu.Registers.SS = 0x3000;
            _cpu.Registers.SP = 0x1000;
            _cpu.Registers.IP = 0;
            _cpu.Registers.AX = 0;
            _cpu.Registers.BX = 0;
        }

        private void CountCodeReads(uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type)
        {
            if (!isWrite && address >= CodeBase && address < CodeBase + 0x100) _codeReads++;
        }

        private void Run(int instructions)
        {
            for (int i = 0; i < instructions; i++) _cpu.ExecuteOne();
        }

        // The byte at the place written was INC AX and is now INC BX: which of the two ran?
        private void AssertRan(bool old, string what)
        {
            Assert.That(_cpu.Registers.AX, Is.EqualTo(old ? 1 : 0), what + ": the old instruction");
            Assert.That(_cpu.Registers.BX, Is.EqualTo(old ? 0 : 1), what + ": the new instruction");
        }

        /// <summary>
        /// The next instruction of the same block, overwritten by the program, is still the old one.
        /// </summary>
        [Test]
        public void Write_IntoTheBlock_IsNotSeen()
        {
            Start(0xC6, 0x06, 0x05, 0x00, IncBx, IncAx);

            Run(2);

            AssertRan(Keeps, "no jump");
        }

        /// <summary>
        /// A jump to the very next byte empties the prefetch unit, and the write is seen.
        /// </summary>
        [Test]
        public void Write_IntoTheBlock_IsSeenAfterAJump()
        {
            Start(0xC6, 0x06, 0x07, 0x00, IncBx, 0xEB, 0x00, IncAx);

            Run(3);

            AssertRan(false, "after JMP $+2");
        }

        /// <summary>
        /// A write into the block after the current one is seen.
        /// </summary>
        [Test]
        public void Write_IntoTheNextBlock_IsSeen()
        {
            var code = new byte[17];
            Array.Fill(code, Nop);
            new byte[] { 0xC6, 0x06, 0x10, 0x00, IncBx }.CopyTo(code, 0);
            code[16] = IncAx;
            Start(code);

            Run(1 + 11 + 1);

            AssertRan(false, "next block");
        }

        /// <summary>
        /// An immediate operand comes from the same bytes as its opcode.
        /// </summary>
        [Test]
        public void Write_IntoAnImmediate_IsNotSeen()
        {
            // MOV BYTE [6],55h; MOV AX,1234h
            Start(0xC6, 0x06, 0x06, 0x00, 0x55, 0xB8, 0x34, 0x12);

            Run(2);

            Assert.That(_cpu.Registers.AX, Is.EqualTo(Keeps ? 0x1234 : 0x1255));
        }

        /// <summary>
        /// Another bus master's write, such as DMA, does not empty the prefetch unit either: it is not among
        /// the causes Intel lists. It is seen after a jump.
        /// </summary>
        /// <param name="protectedMode">True to run in protected mode, where the code goes through the segmenter.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void DmaWrite_IntoTheBlock_IsSeenAfterAJump(bool protectedMode)
        {
            Start(Nop, IncAx, 0xEB, 0xFD);     // JMP back to the INC
            if (protectedMode) _cpu.Registers.State.CR0 |= 1u;
            Run(1);
            _bus.WriteMemory(CodeBase + 1, IncBx);
            _cpu.InvalidateCacheLine(CodeBase + 1);

            Run(1);
            AssertRan(Keeps, "at once");

            _cpu.Registers.AX = 0;
            _cpu.Registers.BX = 0;
            Run(2);
            AssertRan(false, "after the jump");
        }

        /// <summary>
        /// A byte the debugger patches into the block is executed at once, on every processor.
        /// </summary>
        [Test]
        public void DebuggerWrite_IntoTheBlock_IsSeenAtOnce()
        {
            Start(Nop, IncAx);
            Run(1);

            _cpu.WriteByteForDebugger(CodeBase + 1, IncBx);
            Run(1);

            AssertRan(false, "patched");
        }

        /// <summary>
        /// A breakpoint set inside the block while the processor stands in it stops it there, and it goes on.
        /// </summary>
        [Test]
        public void Breakpoint_SetInsideTheBlock_Stops()
        {
            Start(Nop, Nop, IncAx, Nop);
            Run(1);
            _cpu.Debugger = new SingleAddressDebuggerHost(CodeBase + 2);

            Run(2);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_cpu.Registers.IP, Is.EqualTo(2));
            Assert.That(_cpu.Registers.AX, Is.EqualTo(0), "not run yet");

            _cpu.ClearStopMode();
            Run(1);
            Assert.That(_cpu.Registers.AX, Is.EqualTo(1));
            Assert.That(_cpu.Registers.IP, Is.EqualTo(3));
        }

        /// <summary>
        /// A copy of the processor's state taken in the middle of a block holds the block's bytes: set back,
        /// it runs on with them.
        /// </summary>
        [Test]
        public void State_TakenInsideTheBlock_RunsOnTheSame()
        {
            Start(Nop, IncAx, 0xEB, 0xFD);
            Run(1);
            CpuState8086 saved = _cpu.Registers.State;
            Run(1);
            _bus.WriteMemory(CodeBase + 1, IncBx);
            Run(2);
            Assert.That((_cpu.Registers.AX, _cpu.Registers.BX), Is.EqualTo(((ushort)1, (ushort)1)), "ran on");

            _cpu.Registers.State = saved;
            Run(1);

            AssertRan(Keeps, "set back");
        }

        /// <summary>
        /// An interrupt between two instructions of a block empties the prefetch unit: what its handler writes
        /// into the block is seen when it returns, and the program goes on at the right place.
        /// </summary>
        [Test]
        public void Interrupt_InsideTheBlock_ReturnsToTheNewBytes()
        {
            Start(Nop, IncAx, Nop);
            // MOV BYTE [1],43h, with DS the code segment; IRET
            byte[] handler = { 0xC6, 0x06, 0x01, 0x00, IncBx, Iret };
            for (int i = 0; i < handler.Length; i++) _bus.WriteMemory(HandlerBase + (uint)i, handler[i]);
            _bus.WriteMemory16(Vector * 4u, 0);
            _bus.WriteMemory16(Vector * 4u + 2u, (ushort)(HandlerBase >> 4));
            _cpu.OnInterruptAcknowledge = () => Vector;
            _cpu.Registers.EFLAGS |= 0x200;
            Run(1);

            _cpu.SetInterruptLine(true);
            Run(1);
            _cpu.SetInterruptLine(false);
            for (int i = 0; i < 8 && _cpu.Registers.State.CsBase != CodeBase; i++) Run(1);
            Assert.That(_cpu.Registers.IP, Is.EqualTo(1), "back between the two instructions");
            Run(1);

            AssertRan(false, "after IRET");
        }

        /// <summary>
        /// Who watches the bus sees what the prefetch unit reads: on a 486 the 16 bytes of the block, once, also
        /// after the watcher came; on a 386 the bytes executed and no other.
        /// </summary>
        [Test]
        public void Watcher_SeesTheBlockBeingRead()
        {
            Start(Nop, 0xB8, 0x34, 0x12, IncAx);

            Run(3);

            Assert.That(_cpu.Registers.AX, Is.EqualTo(0x1235));
            Assert.That(_codeReads, Is.EqualTo(!_watched ? 0 : Keeps ? 16 : 5));
        }

        /// <summary>
        /// The bytes executed are those the bus read gave, not a second look at the memory.
        /// </summary>
        [Test]
        public void TheBytesOfTheBusRead_AreExecuted()
        {
            Start(Nop, IncAx);
            Swap swap = new Swap(CodeBase + 1, IncBx);
            _bus.SetMemoryIntercept(swap);

            Run(2);

            AssertRan(false, "the read gave INC BX");
        }

        // Gives another byte to a read of one address than a debugger's look finds there.
        private sealed class Swap : IMemoryIntercept
        {
            private readonly uint _address;
            private readonly byte _value;

            public Swap(uint address, byte value)
            {
                _address = address;
                _value = value;
            }

            public bool TryReadMemory(uint address, out byte value)
            {
                value = _value;
                return address == _address;
            }

            public bool TryPeekMemory(uint address, out byte value)
            {
                value = 0;
                return false;
            }

            public bool TryWriteMemory(uint address, byte value) => false;
        }
    }
}
