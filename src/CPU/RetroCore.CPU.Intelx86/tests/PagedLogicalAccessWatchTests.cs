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
    /// With paging on, <see cref="Cpu8086.WatchLogicalAccesses"/> tells the linear address the program used, also
    /// when two linear pages are the same memory.
    /// </summary>
    /// <remarks>
    /// Page tables: Intel "80386 Programmer's Reference Manual" (1986), section 5.2. The directory is at 1000, the
    /// table for linear 00000000 at 3000 and the one for linear 00400000 at 2000. The code runs at linear 00008000,
    /// physical 8000. Linear 00401000 and 00402000 are both the page at 5000, and linear 00403000 is the page of the
    /// code.
    /// </remarks>
    [TestFixture(CpuLevel.Intel80386)]
    [TestFixture(CpuLevel.Intel80486)]
    public sealed class PagedLogicalAccessWatchTests
    {
        private const uint Directory = 0x1000;
        private const uint HighTable = 0x2000;
        private const uint LowTable = 0x3000;
        private const uint DataPage = 0x5000;
        private const uint CodePage = 0x8000;
        private const uint PresentWritable = 3;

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
        public PagedLogicalAccessWatchTests(CpuLevel level)
        {
            _level = level;
        }

        private void Start(string code)
        {
            _bus = new RetroCore.SystemBus.SystemBus();
            _bus.InstallFastMemory(0, 0xFFFFF, new byte[0x100000], false, "RAM");
            WriteDword(Directory, LowTable | PresentWritable);
            WriteDword(Directory + 4, HighTable | PresentWritable);
            WriteDword(LowTable + 4 * 8, CodePage | PresentWritable);
            WriteDword(HighTable + 4 * 1, DataPage | PresentWritable);
            WriteDword(HighTable + 4 * 2, DataPage | PresentWritable);
            WriteDword(HighTable + 4 * 3, CodePage | PresentWritable);
            byte[] bytes = Convert.FromHexString(code);
            for (int i = 0; i < bytes.Length; i++) _bus.WriteMemory(CodePage + (uint)i, bytes[i]);
            _bus.WriteMemory(DataPage, 0xB0);
            _bus.WriteMemory(DataPage + 4, 0xA5);
            _bus.WriteMemory(DataPage + 0xFFF, 0xC7);
            _cpu = new Cpu8086(_bus, _level);
            _cpu.AttachPagedMemoryWindow(_bus.OpenPagedMemoryWindow(0xFFFFF));
            _cpu.Reset();
            // Privilege level 0: the pages are the supervisor's.
            _cpu.Registers.CS = 0x0008;
            ref CpuState8086 s = ref _cpu.Registers.State;
            s.CsBase = 0;
            s.CsLimit = 0xFFFFFFFF;
            s.CsAccess = 0x9B;
            s.DsBase = 0;
            s.DsLimit = 0xFFFFFFFF;
            s.DsAccess = 0x93;
            s.EIP = CodePage;
            s.EAX = 0x1122;
            s.CR3 = Directory;
            s.CR0 = 0x8000_0001u;
            _cpu.OnCr0Changed();
            _notes = new LogicalAccessNotes();
            Assert.That(_cpu.WatchLogicalAccesses(_notes.Note), Is.True);
        }

        private void WriteDword(uint address, uint value)
        {
            for (int i = 0; i < 4; i++) _bus.WriteMemory(address + (uint)i, (byte)(value >> (8 * i)));
        }

        private string Next()
        {
            _cpu.ExecuteOne();
            Assert.That(_cpu.Registers.State.FaultRaisedThisInstruction, Is.False, "no fault");
            return _notes.Take();
        }

        /// <summary>
        /// The same byte read and written through two pages, first with the page tables walked and then from the TLB.
        /// The page table entries themselves are not told.
        /// </summary>
        [Test]
        public void TwoPagesOfTheSameMemory_AreToldApart()
        {
            Start("67A004104000" + "67A204204000" + "67A004104000" + "67A004204000" + "67A304104000");

            Assert.That(Next(), Is.EqualTo("R401004=A5"), "MOV AL,[401004h]");
            Assert.That(Next(), Is.EqualTo("W402004=A5"), "MOV [402004h],AL");
            Assert.That(Next(), Is.EqualTo("R401004=A5"), "MOV AL,[401004h]");
            Assert.That(Next(), Is.EqualTo("R402004=A5"), "MOV AL,[402004h]");
            Assert.That(Next(), Is.EqualTo("W401004=A5 W401005=11"), "MOV [401004h],AX");
        }

        /// <summary>
        /// Four bytes at once.
        /// </summary>
        [Test]
        public void ADoubleWord()
        {
            Start("6667A104104000");   // MOV EAX,[401004h]

            Assert.That(Next(), Is.EqualTo("R401004=A5 R401005=00 R401006=00 R401007=00"));
        }

        /// <summary>
        /// A word across the end of a page.
        /// </summary>
        [Test]
        public void AWordAcrossTwoPages()
        {
            Start("67A1FF1F4000");   // MOV AX,[401FFFh]

            Assert.That(Next(), Is.EqualTo("R401FFF=C7 R402000=B0"));
        }

        /// <summary>
        /// The page the code runs in, read through another linear address.
        /// </summary>
        [Test]
        public void TheCodePage_ReadAtAnotherAddress()
        {
            Start("67A001304000" + "67A000800000" + "67A001304000");

            Assert.That(Next(), Is.EqualTo("R403001=A0"), "MOV AL,[403001h]");
            Assert.That(Next(), Is.EqualTo("R8000=67"), "MOV AL,[8000h]");
            Assert.That(Next(), Is.EqualTo("R403001=A0"), "MOV AL,[403001h]");
        }
    }
}
