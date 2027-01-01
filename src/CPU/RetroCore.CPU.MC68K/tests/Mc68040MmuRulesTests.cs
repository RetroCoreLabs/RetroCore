// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The rules of the MMU of the 68040 and the 68060, and of the frames they push for an access that failed.
    /// </summary>
    /// <remarks>
    /// <para>M68040 User's Manual, sections 3 and 8.4.6: https://www.nxp.com/docs/en/reference-manual/MC68040UM.pdf</para>
    /// <para>M68060 User's Manual, sections 4 and 8.4.4: https://www.nxp.com/docs/en/data-sheet/MC68060UM.pdf</para>
    /// The root table is at $8000, the pointer table at $9000 and the page table at $A000, for the first 256 KB. The
    /// supervisor has tables of its own at $B000 to $D000, so that a fault can be written to its stack whatever a test does.
    /// </remarks>
    [TestFixture]
    [Timeout(10000)]
    public class Mc68040MmuRulesTests
    {
        private const uint UserRoot = 0x8000;
        private const uint UserPointers = 0x9000;
        private const uint UserPages = 0xA000;
        private const uint SystemRoot = 0xB000;
        private const uint SystemPointers = 0xC000;
        private const uint SystemPages = 0xD000;
        private const uint Table = 2;
        private const uint Page = 1;
        private const uint Indirect = 2;
        private const uint WriteProtected = 4;
        private const uint Used = 8;
        private const uint Modified = 0x10;
        private const uint SupervisorOnly = 0x80;
        private const uint Global = 0x400;
        private const uint MmuOn = 0x8000;
        private const uint LargePages = 0x4000;
        private const uint Handler = 0x4000;
        private const uint OtherHandler = 0x4100;
        private const uint Program = 0x1000;
        private const uint Logical = 0x0002_0000;
        private const uint Physical = 0x0004_0000;
        private const uint PageEntry = UserPages + ((Logical >> 12) * 4);
        private const uint NextEntry = PageEntry + 4;
        private const uint StackTop = 0x0003_0000;
        private const uint UnmappedRoot = 0x0200_0000;

        private const ushort ReadLong = 0x2010;    // MOVE.L (A0),D0
        private const ushort ReadWord = 0x3010;
        private const ushort ReadByte = 0x1010;
        private const ushort WriteLong = 0x2080;   // MOVE.L D0,(A0)
        private const ushort WriteWord = 0x3080;
        private const ushort WriteByte = 0x1080;
        private const ushort PtestRead = 0xF568;
        private const ushort PtestWrite = 0xF548;

        private FaultyBus _bus = null!;
        private MC68KCpu _cpu = null!;

        // A bus with one address where nothing answers.
        private sealed class FaultyBus : MockSystemBus
        {
            public uint Silent = 0xFFFF_FFFF;

            public override uint ReadMemory32(uint address)
            {
                if (address == Silent) throw new BusErrorException(address, isRead: true);
                return base.ReadMemory32(address);
            }

            public override void WriteMemory32(uint address, uint value)
            {
                if (address == Silent) throw new BusErrorException(address, isRead: false);
                base.WriteMemory32(address, value);
            }
        }

        private void Start(CpuLevel level)
        {
            _bus = new FaultyBus();
            _bus.WriteLong(0x0, StackTop);
            _bus.WriteLong(0x4, Program);
            for (uint vector = 2; vector < 64; vector++) _bus.WriteLong(vector * 4, OtherHandler);
            _bus.WriteLong(0x8, Handler);
            _cpu = new MC68KCpu(_bus, level);
            _cpu.Reset();
            MakeTables(UserRoot, UserPointers, UserPages);
            MakeTables(SystemRoot, SystemPointers, SystemPages);
            _bus.WriteLong(PageEntry, Physical | Page);
            _bus.WriteLong(Physical, 0x1122_3344);
            _bus.WriteLong(Logical, 0xDEAD_DEAD);

            _cpu.State.URP = UserRoot;
            _cpu.State.SRP = SystemRoot;
            _cpu.State.A0 = Logical;
            _cpu.State.D0 = 0x5566_7788;
            WriteControl(MmuOn);
            _cpu.State.USP = 0x0003_8000;
            _cpu.State.SSP = StackTop;
            _cpu.State.SupervisorFlag = 0;
        }

        private void MakeTables(uint root, uint pointers, uint pages)
        {
            _bus.WriteLong(root, pointers | Table);
            _bus.WriteLong(pointers, pages | Table);
            for (uint page = 0; page < 64; page++) _bus.WriteLong(pages + (page * 4), (page << 12) | Page);
        }

        // MOVEC D1,<register>, run with the supervisor's rights.
        private void WriteRegister(ushort register, uint value)
        {
            int supervisor = _cpu.State.SupervisorFlag;
            _cpu.State.SupervisorFlag = 1;
            _cpu.State.D1 = value;
            Run(0x4E7B, (ushort)(0x1000 | register));
            _cpu.State.SupervisorFlag = supervisor;
        }

        private void WriteControl(uint value) => WriteRegister(0x003, value);

        private void Run(params ushort[] words)
        {
            _cpu.State.PC = Program;
            for (int i = 0; i < words.Length; i++) _bus.WriteWord(Program + (uint)(i * 2), words[i]);
            _cpu.ExecuteOneSafe();
        }

        private void RunAsSupervisor(params ushort[] words)
        {
            _cpu.State.SupervisorFlag = 1;
            Run(words);
            _cpu.State.SupervisorFlag = 0;
        }

        private bool IsInHandler => _cpu.State.PC == Handler;

        private uint Frame32(uint offset) => _bus.ReadMemory32(_cpu.State.SSP + offset);

        private ushort Frame16(uint offset) => _bus.ReadMemory16(_cpu.State.SSP + offset);

        /// <summary>
        /// A user program reads and writes through the three tables (section 3.2.1).
        /// </summary>
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void ThreeTables_LeadToThePage(CpuLevel level)
        {
            Start(level);
            Run(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u));
            _cpu.State.D0 = 0xCAFE_BABE;
            Run(WriteLong);
            Assert.That(_bus.ReadMemory32(Physical), Is.EqualTo(0xCAFE_BABEu));
            Assert.That(_bus.ReadMemory32(Logical), Is.EqualTo(0xDEAD_DEADu), "the same address without the MMU");
        }

        /// <summary>
        /// The indexes are 7, 7 and 6 bits (figure 3-8).
        /// </summary>
        [Test]
        public void TheIndexes_AreSevenSevenAndSixBits()
        {
            Start(CpuLevel.M68040);
            _bus.WriteLong(UserRoot + (0x55 * 4), 0xE000 | Table);
            _bus.WriteLong(0xE000 + (0x2A * 4), 0xF100 | Table);
            _bus.WriteLong(0xF100 + (0x15 * 4), Physical | Page);
            _cpu.State.A0 = (0x55u << 25) | (0x2Au << 18) | (0x15u << 12);
            Run(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u));
        }

        /// <summary>
        /// With the P bit a page is 8 KB: 5 bits of index, a table of 128 bytes (figure 3-8).
        /// </summary>
        [Test]
        public void LargePages_Are8Kilobytes()
        {
            Start(CpuLevel.M68040);
            const uint LargePageTable = 0xF080;
            WriteControl(0);
            _bus.WriteLong(UserPointers, LargePageTable | Table);
            _bus.WriteLong(SystemPointers, LargePageTable | Table);
            for (uint page = 0; page < 32; page++) _bus.WriteLong(LargePageTable + (page * 4), (page << 13) | Page);
            _bus.WriteLong(LargePageTable + ((Logical >> 13) * 4), Physical | Page);
            _bus.WriteLong(Physical + 0x1ABC, 0x0BAD_F00D);
            WriteControl(MmuOn | LargePages);
            _cpu.State.A0 = Logical + 0x1ABC;
            Run(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x0BAD_F00Du));
        }

        /// <summary>
        /// The supervisor has its own root pointer.
        /// </summary>
        [Test]
        public void TheSupervisor_HasItsOwnTables()
        {
            Start(CpuLevel.M68040);
            RunAsSupervisor(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(0xDEAD_DEADu));
        }

        /// <summary>
        /// Table 3-1: a read sets U, a write sets U and M, in each descriptor on the way only U.
        /// </summary>
        [Test]
        public void TheMarks_AreSetByReadAndWrite()
        {
            Start(CpuLevel.M68040);
            Run(ReadLong);
            Assert.That(_bus.ReadMemory32(PageEntry), Is.EqualTo(Physical | Page | Used), "read");
            Assert.That(_bus.ReadMemory32(UserRoot), Is.EqualTo(UserPointers | Table | Used), "root");
            Assert.That(_bus.ReadMemory32(UserPointers), Is.EqualTo(UserPages | Table | Used), "pointer");
            Run(WriteLong);
            Assert.That(_bus.ReadMemory32(PageEntry), Is.EqualTo(Physical | Page | Used | Modified), "write");
        }

        /// <summary>
        /// A write to a protected page sets U on a 68040 (table 3-1) and nothing on a 68060 (table 4-1).
        /// </summary>
        [TestCase(CpuLevel.M68040, Used)]
        [TestCase(CpuLevel.M68060, 0u)]
        public void AWriteToAProtectedPage_MarksAsTheTableSays(CpuLevel level, uint mark)
        {
            Start(level);
            _bus.WriteLong(PageEntry, Physical | Page | WriteProtected);
            Run(WriteLong);
            Assert.That(IsInHandler, Is.True);
            Assert.That(_bus.ReadMemory32(PageEntry), Is.EqualTo(Physical | Page | WriteProtected | mark));
            Assert.That(_bus.ReadMemory32(Physical), Is.EqualTo(0x1122_3344u));
        }

        /// <summary>
        /// Each table can protect all below it, and the page's own descriptor does not get the bit.
        /// </summary>
        [TestCase(UserRoot, UserPointers)]
        [TestCase(UserPointers, UserPages)]
        public void WriteProtection_CountsFromEveryTable(uint at, uint next)
        {
            Start(CpuLevel.M68040);
            _bus.WriteLong(at, next | Table | WriteProtected);
            Run(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u));
            Assert.That(_bus.ReadMemory32(PageEntry), Is.EqualTo(Physical | Page | Used));
            Run(WriteLong);
            Assert.That(IsInHandler, Is.True);
        }

        /// <summary>
        /// A page with the S bit is for the supervisor only (section 3.2.6.2).
        /// </summary>
        [Test]
        public void ASupervisorPage_IsClosedToTheUser()
        {
            Start(CpuLevel.M68040);
            _bus.WriteLong(PageEntry, Physical | Page | SupervisorOnly);
            Run(ReadLong);
            Assert.That(IsInHandler, Is.True);
            _cpu.State.SRP = UserRoot;
            RunAsSupervisor(0xF518);
            RunAsSupervisor(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u), "the supervisor");
        }

        /// <summary>
        /// An indirect descriptor points to the page descriptor, which gets the marks.
        /// </summary>
        [Test]
        public void AnIndirectDescriptor_IsFollowedOnce()
        {
            Start(CpuLevel.M68040);
            const uint Elsewhere = 0xF004;
            _bus.WriteLong(PageEntry, Elsewhere | Indirect);
            _bus.WriteLong(Elsewhere, Physical | Page);
            Run(WriteLong);
            Assert.That(_bus.ReadMemory32(Physical), Is.EqualTo(0x5566_7788u));
            Assert.That(_bus.ReadMemory32(Elsewhere), Is.EqualTo(Physical | Page | Used | Modified));
            Assert.That(_bus.ReadMemory32(PageEntry), Is.EqualTo(Elsewhere | Indirect));
        }

        /// <summary>
        /// A translation stays until PFLUSH; PFLUSHN and PFLUSHAN leave a global page alone.
        /// </summary>
        [TestCase((ushort)0xF518, Global, true, TestName = "PFLUSHA forgets a global page")]
        [TestCase((ushort)0xF510, Global, false, TestName = "PFLUSHAN keeps a global page")]
        [TestCase((ushort)0xF510, 0u, true, TestName = "PFLUSHAN forgets the others")]
        [TestCase((ushort)0xF508, Global, true, TestName = "PFLUSH (A0) forgets a global page")]
        [TestCase((ushort)0xF500, Global, false, TestName = "PFLUSHN (A0) keeps a global page")]
        [TestCase((ushort)0xF500, 0u, true, TestName = "PFLUSHN (A0) forgets the others")]
        public void Pflush(ushort opcode, uint mark, bool isForgotten)
        {
            Start(CpuLevel.M68040);
            _bus.WriteLong(PageEntry, Physical | Page | mark);
            Run(ReadLong);
            _bus.WriteLong(PageEntry, 0x0005_0000 | Page);
            _bus.WriteLong(0x0005_0000, 0x0000_0005);
            Run(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u), "before the flush");
            _cpu.State.DFC = 1;
            RunAsSupervisor(opcode);
            Run(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(isForgotten ? 5u : 0x1122_3344u));
        }

        /// <summary>
        /// PFLUSH (A0) is for the user or the supervisor, as DFC says.
        /// </summary>
        [Test]
        public void Pflush_OfTheSupervisor_LeavesTheUser()
        {
            Start(CpuLevel.M68040);
            Run(ReadLong);
            _bus.WriteLong(PageEntry, 0x0005_0000 | Page);
            _cpu.State.DFC = 5;
            RunAsSupervisor(0xF508);
            Run(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u));
        }

        /// <summary>
        /// The S field of a transparent block: 00 user, 01 supervisor, 1x both (section 3.1.3).
        /// </summary>
        [TestCase(0x0000u, true, false)]
        [TestCase(0x2000u, false, true)]
        [TestCase(0x4000u, true, true)]
        [TestCase(0x6000u, true, true)]
        public void ABlock_IsForWhomItsFieldSays(uint field, bool user, bool supervisor)
        {
            Start(CpuLevel.M68040);
            _bus.WriteLong(SystemPages + ((Logical >> 12) * 4), Physical | Page);
            WriteRegister(0x006, MmuOn | field);
            Run(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(user ? 0xDEAD_DEADu : 0x1122_3344u), "user");
            RunAsSupervisor(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(supervisor ? 0xDEAD_DEADu : 0x1122_3344u), "supervisor");
        }

        /// <summary>
        /// A block for instructions does not count for data.
        /// </summary>
        [Test]
        public void ABlockForInstructions_LeavesDataAlone()
        {
            Start(CpuLevel.M68040);
            WriteRegister(0x004, MmuOn | 0x4000);
            Run(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u));
        }

        /// <summary>
        /// A block can be write protected, and that works without the tables too (section 3.1.3).
        /// </summary>
        [TestCase(MmuOn)]
        [TestCase(0u)]
        public void AProtectedBlock_RefusesAWrite(uint control)
        {
            Start(CpuLevel.M68040);
            WriteControl(control);
            WriteRegister(0x006, MmuOn | WriteProtected);
            Run(ReadLong);
            Assert.That(_cpu.State.D0, Is.EqualTo(0xDEAD_DEADu));
            Run(WriteLong);
            Assert.That(IsInHandler, Is.True);
        }

        /// <summary>
        /// PTEST gives the page with its bits, figure 3-6, and marks as the access would.
        /// </summary>
        [TestCase(PtestRead, 0x07E0u, 0x0004_07E1u)]
        [TestCase(PtestWrite, 0u, 0x0004_0011u)]
        [TestCase(PtestWrite, WriteProtected, 0x0004_0005u)]
        [TestCase(PtestRead, SupervisorOnly, 0x0004_0081u)]
        public void Ptest_TellsThePage(ushort opcode, uint bits, uint expected)
        {
            Start(CpuLevel.M68040);
            _bus.WriteLong(PageEntry, Physical | Page | bits);
            _cpu.State.DFC = 1;
            RunAsSupervisor(opcode);
            Assert.That(_cpu.State.MMUSR, Is.EqualTo(expected));
        }

        /// <summary>
        /// PTEST: R is clear without a page, B alone for a bus error in the tables, T and R alone in a block.
        /// </summary>
        [Test]
        public void Ptest_TellsWhyThereIsNoPage()
        {
            Start(CpuLevel.M68040);
            _cpu.State.DFC = 1;
            _bus.WriteLong(PageEntry, Physical);
            RunAsSupervisor(PtestRead);
            Assert.That(_cpu.State.MMUSR, Is.Zero, "invalid");
            _bus.Silent = PageEntry;
            RunAsSupervisor(PtestRead);
            Assert.That(_cpu.State.MMUSR, Is.EqualTo(0x800u), "bus error");
            WriteRegister(0x006, MmuOn | 0x4000);
            RunAsSupervisor(PtestRead);
            Assert.That(_cpu.State.MMUSR, Is.EqualTo(3u), "block");
        }

        /// <summary>
        /// A 68060 has no PTEST but PLPA, which puts the physical address in the register.
        /// </summary>
        /// <remarks>
        /// Section 8.2.4 of its manual names PTEST as the example of the line F exception, vector 11. Section 11.1.2.2.4
        /// says "illegal instruction" for the same case. The test follows 8.2.4, which gives the vector and the frame.
        /// </remarks>
        [Test]
        public void The68060_HasPlpaInsteadOfPtest()
        {
            Start(CpuLevel.M68060);
            _bus.WriteLong(11 * 4, 0x4200);
            RunAsSupervisor(PtestRead);
            Assert.That(_cpu.State.PC, Is.EqualTo(0x4200u));
            _cpu.State.DFC = 1;
            _cpu.State.A0 = Logical + 0x123;
            RunAsSupervisor(0xF5C8);
            Assert.That(_cpu.State.A0, Is.EqualTo(Physical + 0x123));
            _bus.WriteLong(PageEntry, 0);
            RunAsSupervisor(0xF518);
            _cpu.State.A0 = Logical;
            RunAsSupervisor(0xF588);
            Assert.That(IsInHandler, Is.True, "no page");
        }

        /// <summary>
        /// The frame of a 68040, format 7 (section 8.4.6): 30 words, the status word of figure 8-7, no write-back.
        /// </summary>
        [TestCase(ReadLong, 0x0501)]
        [TestCase(ReadWord, 0x0541)]
        [TestCase(ReadByte, 0x0521)]
        [TestCase(WriteLong, 0x0401)]
        [TestCase(WriteWord, 0x0441)]
        [TestCase(WriteByte, 0x0421)]
        public void The68040_PushesFormat7(ushort opcode, int special)
        {
            Start(CpuLevel.M68040);
            _bus.WriteLong(PageEntry, 0);
            _cpu.State.A0 = Logical + 0x124;
            Run(opcode);
            Assert.That(IsInHandler, Is.True);
            Assert.That(_cpu.State.SSP, Is.EqualTo(StackTop - 60));
            Assert.That(Frame32(2), Is.EqualTo(Program), "PC");
            Assert.That(Frame16(6), Is.EqualTo(0x7008), "format and vector");
            Assert.That(Frame16(0x0C), Is.EqualTo(special), "special status word");
            Assert.That(Frame16(0x0E) | Frame16(0x10) | Frame16(0x12), Is.Zero, "write-backs");
            Assert.That(Frame32(0x14), Is.EqualTo(Logical + 0x124), "fault address");
        }

        /// <summary>
        /// The frame of a 68060, format 4 (section 8.4.4): 8 words, with the reason in the fault status long word.
        /// </summary>
        [TestCase(ReadLong, 0u, 0x0141_0200u, TestName = "68060: no page, read of a long")]
        [TestCase(ReadByte, 0u, 0x0101_0200u, TestName = "68060: no page, read of a byte")]
        [TestCase(WriteWord, 0u, 0x00A1_0200u, TestName = "68060: no page, write of a word")]
        [TestCase(WriteLong, Physical | Page | WriteProtected, 0x00C1_0080u, TestName = "68060: protected page")]
        [TestCase(ReadLong, Physical | Page | SupervisorOnly, 0x0141_0100u, TestName = "68060: page of the supervisor")]
        [TestCase(ReadLong, UserPages | Indirect, 0x0141_0400u, TestName = "68060: indirect twice")]
        public void The68060_PushesFormat4(ushort opcode, uint descriptor, uint faultStatus)
        {
            Start(CpuLevel.M68060);
            _bus.WriteLong(UserPages, UserPages | Indirect);
            _bus.WriteLong(PageEntry, descriptor);
            Run(opcode);
            Assert.That(IsInHandler, Is.True);
            Assert.That(_cpu.State.SSP, Is.EqualTo(StackTop - 16));
            Assert.That(Frame32(2), Is.EqualTo(Program), "PC");
            Assert.That(Frame16(6), Is.EqualTo(0x4008), "format and vector");
            Assert.That(Frame32(8), Is.EqualTo(Logical), "fault address");
            Assert.That(Frame32(12), Is.EqualTo(faultStatus), "fault status");
        }

        /// <summary>
        /// The 68060 tells which table had no entry: PTA for the root, PTB for the pointer.
        /// </summary>
        [TestCase(UnmappedRoot, 0x0141_1000u)]
        [TestCase(0x0004_0000u, 0x0141_0800u)]
        public void The68060_TellsTheTable(uint address, uint faultStatus)
        {
            Start(CpuLevel.M68060);
            _cpu.State.A0 = address;
            Run(ReadLong);
            Assert.That(Frame32(12), Is.EqualTo(faultStatus));
        }

        /// <summary>
        /// An operand over the border of two pages: the address of its first byte and the MA bit.
        /// </summary>
        [TestCase(CpuLevel.M68040, 0x0C, 0x14)]
        [TestCase(CpuLevel.M68060, 0x0C, 0x08)]
        public void AnOperandInTwoPages_TellsItsFirstByte(CpuLevel level, int statusAt, int addressAt)
        {
            Start(level);
            _bus.WriteLong(NextEntry, 0);
            _cpu.State.A0 = Logical + 0xFFE;
            Run(ReadLong);
            Assert.That(IsInHandler, Is.True);
            Assert.That(Frame32((uint)addressAt), Is.EqualTo(Logical + 0xFFE));
            bool isMisaligned = level == CpuLevel.M68040 ? (Frame16((uint)statusAt) & 0x0800) != 0 : (Frame32((uint)statusAt) & 0x0800_0000) != 0;
            Assert.That(isMisaligned, Is.True);
        }

        /// <summary>
        /// An instruction that is not there: function code 2, and IO on a 68060.
        /// </summary>
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void AnInstructionInNoPage_IsToldAsAProgramAccess(CpuLevel level)
        {
            Start(level);
            _bus.WriteLong(PageEntry, 0);
            _cpu.State.PC = Logical;
            _cpu.ExecuteOneSafe();
            Assert.That(IsInHandler, Is.True);
            Assert.That(Frame32(2), Is.EqualTo(Logical));
            if (level == CpuLevel.M68040) Assert.That(Frame16(0x0C) & 0x0707, Is.EqualTo(0x0502));
            else Assert.That(Frame32(12) & 0x0907_8200, Is.EqualTo(0x0102_8200u));
        }

        /// <summary>
        /// A bus error of the access itself: the logical address, and no ATC bit (68040) or RE (68060).
        /// </summary>
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void ABusError_TellsTheLogicalAddress(CpuLevel level)
        {
            Start(level);
            _bus.Silent = Physical;
            Run(ReadLong);
            Assert.That(IsInHandler, Is.True);
            Assert.That(Frame32(level == CpuLevel.M68040 ? 0x14u : 8u), Is.EqualTo(Logical));
            if (level == CpuLevel.M68040) Assert.That(Frame16(0x0C), Is.EqualTo(0x0101));
            else Assert.That(Frame32(12), Is.EqualTo(0x0141_0020u));
        }

        /// <summary>
        /// The handler makes the page ready, RTE takes the whole frame away, and the instruction runs again.
        /// </summary>
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void AfterRte_TheInstructionRunsAgain(CpuLevel level)
        {
            Start(level);
            _bus.WriteLong(PageEntry, 0);
            _bus.WriteWord(Handler, 0x4E73);
            const ushort WriteAndStep = 0x20C0;   // MOVE.L D0,(A0)+
            Run(WriteAndStep);
            Assert.That(IsInHandler, Is.True);
            Assert.That(_cpu.State.A0, Is.EqualTo(Logical), "the address register is as before");
            _bus.WriteLong(PageEntry, Physical | Page);
            _cpu.ExecuteOneSafe();
            Assert.That(_cpu.State.PC, Is.EqualTo(Program));
            Assert.That(_cpu.State.SSP, Is.EqualTo(StackTop));
            Assert.That(_cpu.State.SupervisorFlag, Is.Zero);
            _cpu.ExecuteOneSafe();
            Assert.That(_bus.ReadMemory32(Physical), Is.EqualTo(0x5566_7788u));
            Assert.That(_cpu.State.A0, Is.EqualTo(Logical + 4));
        }

        /// <summary>
        /// RTE knows the frames of its own processor only; the others give a format error, vector 14.
        /// </summary>
        [TestCase(CpuLevel.M68040, 0xB, false)]
        [TestCase(CpuLevel.M68040, 4, false)]
        [TestCase(CpuLevel.M68040, 7, true)]
        [TestCase(CpuLevel.M68060, 7, false)]
        [TestCase(CpuLevel.M68060, 1, false)]
        [TestCase(CpuLevel.M68060, 4, true)]
        [TestCase(CpuLevel.M68060, 3, true)]
        public void Rte_KnowsItsOwnFrames(CpuLevel level, int format, bool isKnown)
        {
            Start(level);
            _bus.WriteLong(14 * 4, 0x4200);
            _cpu.State.SSP = 0x0002_F000;
            _bus.WriteWord(0x0002_F000, 0);
            _bus.WriteLong(0x0002_F002, 0x1234);
            _bus.WriteWord(0x0002_F006, (ushort)(format << 12));
            _cpu.State.SupervisorFlag = 1;
            Run(0x4E73);
            Assert.That(_cpu.State.PC, Is.EqualTo(isKnown ? 0x1234u : 0x4200u));
        }

        /// <summary>
        /// MOVES: program space is data space (table 3-2), and function code 3 goes past the tables.
        /// </summary>
        [TestCase(1u, 0x1122_3344u)]
        [TestCase(2u, 0x1122_3344u)]
        [TestCase(3u, 0xDEAD_DEADu)]
        [TestCase(5u, 0xDEAD_DEADu)]
        public void Moves_UsesTheSpaceOfSfc(uint functionCode, uint expected)
        {
            Start(CpuLevel.M68040);
            _cpu.State.SFC = functionCode;
            RunAsSupervisor(0x0E90, 0x0000);
            Assert.That(_cpu.State.D0, Is.EqualTo(expected));
        }

        /// <summary>
        /// A reset switches the MMU off. The 68040 keeps the page size, the 68060 clears all of TC.
        /// </summary>
        [TestCase(CpuLevel.M68040, LargePages)]
        [TestCase(CpuLevel.M68060, 0u)]
        public void AReset_SwitchesTheMmuOff(CpuLevel level, uint control)
        {
            Start(level);
            WriteRegister(0x006, 0xFF00_0000 | MmuOn);
            _cpu.State.TC = MmuOn | LargePages;
            _cpu.Reset();
            Assert.That(_cpu.State.TC, Is.EqualTo(control));
            Assert.That(_cpu.State.DTT0, Is.EqualTo(0xFF00_0000u));
            Assert.That(_cpu.State.MmuEnabled, Is.Zero);
        }

        /// <summary>
        /// The debugger sees what the program sees, and leaves no mark.
        /// </summary>
        [Test]
        public void TheDebugger_LeavesNoMark()
        {
            Start(CpuLevel.M68040);
            Assert.That(MmuTranslator.TryLook(ref _cpu.State, Logical + 8, isProgram: false, out uint physical), Is.True);
            Assert.That(physical, Is.EqualTo(Physical + 8));
            Assert.That(_bus.ReadMemory32(PageEntry), Is.EqualTo(Physical | Page));
        }

        /// <summary>
        /// The debugger tells programs apart by the table of the user program, which URP points to.
        /// </summary>
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void TheDebugger_TellsProgramsApartByTheUserRootPointer(CpuLevel level)
        {
            Start(level);
            Assert.That(_cpu.DebuggerProgramKinds, Has.Length.EqualTo(1));
            Assert.That(_cpu.TryGetDebuggerProgram(0, out ulong root), Is.True);
            Assert.That(root, Is.EqualTo(UserRoot));
        }

        /// <summary>
        /// A 68060 tells who it is: $0430 in the upper half of its configuration register.
        /// </summary>
        [Test]
        public void The68060_HasItsIdentity()
        {
            Start(CpuLevel.M68060);
            WriteRegister(0x808, 0xFFFF_FFFF);
            RunAsSupervisor(0x4E7A, 0x0808);
            Assert.That(_cpu.State.D0 >> 16, Is.EqualTo(0x0430u));
            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x83u));
        }

        /// <summary>
        /// A 68060 has no MMU status register: MOVEC with it is an illegal instruction (its manual, appendix D).
        /// </summary>
        [Test]
        public void The68060_HasNoStatusRegister()
        {
            Start(CpuLevel.M68060);
            RunAsSupervisor(0x4E7A, 0x0805);
            Assert.That(_cpu.State.PC, Is.EqualTo(OtherHandler));
        }

        /// <summary>
        /// FSAVE of a 68060 always writes three long words, with $00 or $60 in bits 15 to 8, and FRESTORE takes them.
        /// </summary>
        [Test]
        public void TheFloatingPointFrame_OfA68060_IsThreeLongWords()
        {
            Start(CpuLevel.M68060);
            const uint Top = 0x0002_F000;
            _cpu.State.A1 = Top;
            RunAsSupervisor(0xF321);
            Assert.That(_cpu.State.A1, Is.EqualTo(Top - 12));
            Assert.That(_bus.ReadMemory32(Top - 12), Is.Zero, "null");
            _cpu.State.Fpu.HasState = 1;
            _cpu.State.A1 = Top;
            RunAsSupervisor(0xF321);
            Assert.That(_bus.ReadMemory32(Top - 12), Is.EqualTo(0x6000u), "idle");
            RunAsSupervisor(0xF359);
            Assert.That(_cpu.State.A1, Is.EqualTo(Top));
            Assert.That(_cpu.State.Fpu.HasState, Is.EqualTo(1));
        }
    }
}
