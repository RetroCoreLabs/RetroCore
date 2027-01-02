//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// CALLM and RTM of the 68020, against appendix D.1 and D.2 of the "MC68020 32-Bit Microprocessor User's Manual" (1984)
    /// and their pages in the "M68000 Family Programmer's Reference Manual".
    /// </summary>
    [TestFixture]
    public sealed class ModuleCall68020Tests
    {
        private const uint Program = 0x1000;
        private const uint FormatErrorHandler = 0x7000;
        private const uint Descriptor = 0x2000;
        private const uint Module = 0x3000;
        private const uint ModuleData = 0x0012_3456;
        private const uint Stack = 0x5000;
        private const uint FrameBytes = 24;
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        /// <summary>
        /// A 68020 with a module that wants its data area in A4, and eight bytes of arguments on the stack.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            for (uint vector = 2; vector < 64; vector++) _bus.WriteMemory32(vector * 4, 0x6000);
            _bus.WriteMemory32(0, Stack);
            _bus.WriteMemory32(4, Program);
            _bus.WriteMemory32((uint)TrapVector.FormatError * 4, FormatErrorHandler);
            _cpu = new MC68KCpu(_bus, CpuLevel.M68020);
            _cpu.Reset();
            _cpu.State.A0 = Descriptor;
            _cpu.State.A4 = 0xAAAA_BBBB;
            _bus.WriteMemory32(Descriptor + 4, Module);
            _bus.WriteMemory32(Descriptor + 8, ModuleData);
            _bus.WriteMemory16(Module, 0xC000);                              // D/A set, register 4
            _bus.WriteMemory16(Program, 0x06D0);                             // CALLM #8,(A0)
            _bus.WriteMemory16(Program + 2, 8);
        }

        private uint StackPointer => RegisterAccess.ReadA(ref _cpu.State, 7);

        /// <summary>
        /// The frame (figure D-3), the register of the entry word with the data area, and the program behind the entry word.
        /// </summary>
        /// <param name="control">
        /// The first long of the descriptor: options 000 and 100, type $00.
        /// </param>
        [TestCase(0x0000_0000u)]
        [TestCase(0x8000_0000u)]
        public void Call_MakesTheFrame_AndStartsBehindTheEntryWord(uint control)
        {
            _bus.WriteMemory32(Descriptor, control);
            SRHelpers.SetCCR(ref _cpu.State, 0x15);
            _cpu.ExecuteOne();

            uint frame = Stack - FrameBytes;
            Assert.That(StackPointer, Is.EqualTo(frame));
            Assert.That(_cpu.State.PC, Is.EqualTo(Module + 2));
            Assert.That(_cpu.State.A4, Is.EqualTo(ModuleData));
            Assert.That(SRHelpers.GetCCR(ref _cpu.State), Is.EqualTo(0x15), "the codes do not change");
            Assert.That(_bus.ReadMemory16(frame), Is.EqualTo(control >> 16), "options and type");
            Assert.That(_bus.ReadMemory16(frame + 2), Is.EqualTo(0x15), "condition codes");
            Assert.That(_bus.ReadMemory16(frame + 4), Is.EqualTo(8), "bytes of arguments");
            Assert.That(_bus.ReadMemory32(frame + 8), Is.EqualTo(Descriptor));
            Assert.That(_bus.ReadMemory32(frame + 12), Is.EqualTo(Program + 4), "the instruction behind the call");
            Assert.That(_bus.ReadMemory32(frame + 16), Is.EqualTo(0xAAAA_BBBB), "what the register held");
            Assert.That(_bus.ReadMemory32(frame + 20), Is.EqualTo(Stack), "the stack pointer before");
        }

        /// <summary>
        /// RTM gives back the codes, the register and the program, and takes the arguments off the stack.
        /// </summary>
        [Test]
        public void Return_GivesAllBack_AndDropsTheArguments()
        {
            SRHelpers.SetCCR(ref _cpu.State, 0x15);
            _bus.WriteMemory16(Module + 2, 0x06CC);                          // RTM A4
            _cpu.ExecuteOne();
            SRHelpers.SetCCR(ref _cpu.State, 0);
            _cpu.ExecuteOne();
            Assert.That(_cpu.State.PC, Is.EqualTo(Program + 4));
            Assert.That(_cpu.State.A4, Is.EqualTo(0xAAAA_BBBB));
            Assert.That(SRHelpers.GetCCR(ref _cpu.State), Is.EqualTo(0x15));
            Assert.That(StackPointer, Is.EqualTo(Stack + 8));
        }

        /// <summary>
        /// A module that does not want its data area names A7, which ends with the right stack pointer all the same.
        /// </summary>
        [Test]
        public void A7_InTheEntryWord_KeepsTheStackPointer()
        {
            _bus.WriteMemory16(Module, 0xF000);
            _bus.WriteMemory16(Module + 2, 0x06CF);                          // RTM A7
            _cpu.ExecuteOne();
            Assert.That(StackPointer, Is.EqualTo(Stack - FrameBytes));
            _cpu.ExecuteOne();
            Assert.That(StackPointer, Is.EqualTo(Stack + 8));
        }

        /// <summary>
        /// Other options and types give a format error, and so does type $01 when no access control hardware answers.
        /// </summary>
        /// <param name="control">
        /// The first long of the descriptor.
        /// </param>
        [TestCase(0x2000_0000u)]
        [TestCase(0x0100_0000u)]
        [TestCase(0x1000_0000u)]
        public void Call_OfAnUnknownDescriptor_IsAFormatError(uint control)
        {
            _bus.WriteMemory32(Descriptor, control);
            _cpu.ExecuteOne();
            Assert.That(_cpu.State.PC, Is.EqualTo(FormatErrorHandler));
            Assert.That(_cpu.State.A4, Is.EqualTo(0xAAAA_BBBB), "no register has changed");
        }

        /// <summary>
        /// RTM looks at the same fields in the frame.
        /// </summary>
        [Test]
        public void Return_WithAnUnknownFrame_IsAFormatError()
        {
            _bus.WriteMemory16(Program, 0x06CC);
            _bus.WriteMemory32(Stack, 0x2000_0000);
            _cpu.ExecuteOne();
            Assert.That(_cpu.State.PC, Is.EqualTo(FormatErrorHandler));
            Assert.That(_cpu.State.A4, Is.EqualTo(0xAAAA_BBBB));
        }
    }
}
