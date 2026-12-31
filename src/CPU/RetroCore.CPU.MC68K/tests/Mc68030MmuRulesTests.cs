// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The rules of the 68030's MMU, one test for each, from the MC68030 User's Manual, section 9:
    /// https://www.nxp.com/docs/en/reference-manual/MC68030UM.pdf
    /// </summary>
    /// <remarks>
    /// The tables: pages of 4 KB, table A and B of 128 entries, table C of 64 entries. Table A is at $8000, B at
    /// $9000 and C at $A000. Everything between $0 and $3FFFF is one table C. The stack has tables of its own, so that a
    /// fault can be written to it whatever a test does to the others.
    /// </remarks>
    [TestFixture]
    [Timeout(10000)]
    public class Mc68030MmuRulesTests
    {
        private const uint TranslationControl = 0x80C0_7760;
        private const uint FunctionCodeLookup = 0x0100_0000;
        private const uint TableA = 0x8000;
        private const uint TableB = 0x9000;
        private const uint TableC = 0xA000;
        private const uint ShortTable = 2;
        private const uint LongTable = 3;
        private const uint Page = 1;
        private const uint WriteProtected = 4;
        private const uint Used = 8;
        private const uint Modified = 0x10;
        private const uint SupervisorOnly = 0x100;
        private const uint NoLimit = 0x7FFF_0000;
        private const uint BusErrorHandler = 0x4000;
        private const uint ConfigurationHandler = 0x4100;
        private const uint Program = 0x1000;
        private const uint Logical = 0x0002_0000;
        private const uint Physical = 0x0004_0000;
        private const uint PageEntry = TableC + ((Logical >> 12) * 4);

        // The bits of the MMU status register, figure 9-38.
        private const uint StatusBusError = 0x8000;
        private const uint StatusLimit = 0x4000;
        private const uint StatusSupervisor = 0x2000;
        private const uint StatusProtected = 0x0800;
        private const uint StatusInvalid = 0x0400;
        private const uint StatusModified = 0x0200;
        private const uint StatusTransparent = 0x0040;

        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        /// <summary>
        /// A 68030 in supervisor mode with the MMU on. The first 256 KB map to themselves, but for one page.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _bus.WriteLong(0x0, 0x0201_0000);
            _bus.WriteLong(0x4, Program);
            _bus.WriteLong(0x8, BusErrorHandler);
            _bus.WriteLong(56 * 4, ConfigurationHandler);
            _cpu = new MC68KCpu(_bus, CpuLevel.M68030);
            _cpu.Reset();
            _bus.WriteLong(TableA, TableB | ShortTable);
            _bus.WriteLong(TableB, TableC | ShortTable);
            for (uint page = 0; page < 64; page++) _bus.WriteLong(TableC + (page * 4), (page << 12) | Page);
            _bus.WriteLong(TableA + 4, 0xD000 | ShortTable);
            _bus.WriteLong(0xD000, 0xE000 | ShortTable);
            for (uint page = 0; page < 64; page++) _bus.WriteLong(0xE000 + (page * 4), (page << 12) | Page);
            _bus.WriteLong(PageEntry, Physical | Page);
            _bus.WriteLong(Physical, 0x1122_3344);
            _bus.WriteLong(Logical, 0xDEAD_DEAD);

            _cpu.State.CRPLimit = NoLimit | ShortTable;
            _cpu.State.CRP = TableA;
            _cpu.State.TC = TranslationControl;
            _cpu.State.MmuEnabled = 1;
            _cpu.State.A0 = Logical;
        }

        private void Run(params ushort[] words)
        {
            _cpu.State.PC = Program;
            for (int i = 0; i < words.Length; i++) _bus.WriteWord(Program + (uint)(i * 2), words[i]);
            _cpu.ExecuteOneSafe();
        }

        // MOVE.L (A0),D0 and MOVE.L D1,(A0).
        private void Read() => Run(0x2010);

        private void Write() => Run(0x2081);

        private bool Faulted => _cpu.State.PC == BusErrorHandler;

        // PTESTR #functionCode,(A0),#level: the status register afterwards.
        private uint Test(int functionCode, int level, bool isRead = true)
        {
            Run(0xF010, (ushort)(0x8000 | (level << 10) | (isRead ? 0x200 : 0) | 0x10 | functionCode));
            Assert.That(_cpu.State.PC, Is.EqualTo(Program + 4), "PTEST takes two words");
            return _cpu.State.MMUSR;
        }

        /// <summary>
        /// Page 9-21: the processor sets U in every descriptor it reads, before the page is accessed.
        /// </summary>
        [Test]
        public void ARead_SetsTheUsedBit_InEveryDescriptor()
        {
            Read();

            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u));
            Assert.That(_bus.ReadMemory32(TableA) & Used, Is.Not.Zero, "table A");
            Assert.That(_bus.ReadMemory32(TableB) & Used, Is.Not.Zero, "table B");
            Assert.That(_bus.ReadMemory32(PageEntry), Is.EqualTo(Physical | Page | Used), "the page is not modified");
        }

        /// <summary>
        /// Page 9-19: the first write to a page sets M, also after a read that kept the translation.
        /// </summary>
        [Test]
        public void AWrite_SetsTheModifiedBit_AlsoAfterARead()
        {
            Read();
            _cpu.State.D1 = 0x5566_7788;
            Write();

            Assert.That(_bus.ReadMemory32(Physical), Is.EqualTo(0x5566_7788u));
            Assert.That(_bus.ReadMemory32(PageEntry), Is.EqualTo(Physical | Page | Used | Modified));
        }

        /// <summary>
        /// Pages 9-15 and 9-22: a write to a protected page is a bus error, a read is not, and M stays clear.
        /// </summary>
        /// <param name="descriptor">
        /// Where the WP bit is: in the page descriptor or in one of the tables above it.
        /// </param>
        [TestCase(PageEntry)]
        [TestCase(TableB)]
        [TestCase(TableA)]
        public void AWriteToAProtectedPage_IsABusError(uint descriptor)
        {
            _bus.WriteLong(descriptor, _bus.ReadMemory32(descriptor) | WriteProtected);

            Read();
            Assert.That(Faulted, Is.False, "read");
            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u));

            Write();
            Assert.That(Faulted, Is.True, "write");
            Assert.That(_bus.ReadMemory32(Physical), Is.EqualTo(0x1122_3344u), "nothing written");
            Assert.That(_bus.ReadMemory32(PageEntry) & Modified, Is.Zero, "M");
            Assert.That(_bus.ReadMemory32(_cpu.State.SSP + 0x10), Is.EqualTo(Logical), "fault address of the frame");
            Assert.That(_bus.ReadMemory16(_cpu.State.SSP + 0x0A), Is.EqualTo((ushort)0x0105), "status word: data, write, supervisor data");
        }

        /// <summary>
        /// Page 9-34: a table descriptor in the last table points to the page descriptor, and the marks go there.
        /// </summary>
        [Test]
        public void AnIndirectDescriptor_IsFollowed()
        {
            const uint Shared = 0xB000;
            _bus.WriteLong(PageEntry, Shared | ShortTable);
            _bus.WriteLong(Shared, Physical | Page);

            Write();

            Assert.That(Faulted, Is.False);
            Assert.That(_bus.ReadMemory32(Shared), Is.EqualTo(Physical | Page | Used | Modified));
        }

        /// <summary>
        /// Page 9-35: an indirect descriptor that does not point to a page descriptor is invalid.
        /// </summary>
        [Test]
        public void AnIndirectDescriptor_ToAnotherTable_IsABusError()
        {
            const uint Shared = 0xB000;
            _bus.WriteLong(PageEntry, Shared | ShortTable);
            _bus.WriteLong(Shared, Physical | ShortTable);

            Read();

            Assert.That(Faulted, Is.True);
        }

        // Long descriptors in table B: status and limit in the first long word, the address of table C in the second.
        private void UseLongTableB(uint status)
        {
            _bus.WriteLong(TableA, TableB | LongTable);
            _bus.WriteLong(TableB, status);
            _bus.WriteLong(TableB + 4, TableC);
        }

        /// <summary>
        /// Page 9-32: an index above the upper limit or below the lower limit of a long descriptor is a bus error.
        /// </summary>
        /// <param name="limit">
        /// The upper word of the descriptor. The page is number $20 of its table.
        /// </param>
        /// <param name="inside">
        /// True when page $20 is allowed.
        /// </param>
        [TestCase(0x0020u, true)]
        [TestCase(0x001Fu, false)]
        [TestCase(0x8020u, true)]
        [TestCase(0x8021u, false)]
        public void TheLimitOfALongDescriptor_IsChecked(uint limit, bool inside)
        {
            UseLongTableB((limit << 16) | ShortTable);
            // The program and its stack are outside a lower limit of $20: that block goes past the tables.
            _cpu.State.ITT0 = 0x0000_8162;
            uint status = Test(5, 7);

            Assert.That((status & StatusLimit) == 0, Is.EqualTo(inside));
            Assert.That((status & StatusInvalid) == 0, Is.EqualTo(inside));
        }

        /// <summary>
        /// Page 9-55: the limit of the root pointer counts for table A, but not when the function code is looked up.
        /// </summary>
        [Test]
        public void TheLimitOfTheRootPointer_IsChecked()
        {
            _cpu.State.CRPLimit = 0x8001_0000 | ShortTable;

            Read();

            Assert.That(_cpu.State.HaltedFlag != 0 || Faulted, Is.True, "index 0 is below the lower limit 1");
        }

        /// <summary>
        /// Page 9-48: the S bit of a long descriptor keeps a user program out and lets the supervisor in.
        /// </summary>
        [Test]
        public void ASupervisorOnlyTable_KeepsTheUserOut()
        {
            UseLongTableB(NoLimit | SupervisorOnly | ShortTable);

            Assert.That(Test(1, 7) & StatusSupervisor, Is.Not.Zero, "user data");
            Assert.That(Test(5, 7) & StatusSupervisor, Is.Zero, "supervisor data");
            Read();
            Assert.That(Faulted, Is.False, "the supervisor reads");

            // MOVES.L (A0),D0 from user data space is an access of the user, whoever asks.
            _cpu.State.SFC = 1;
            Run(0x0E90, 0x0000);
            Assert.That(Faulted, Is.True, "user data");
        }

        /// <summary>
        /// Page 9-45: with FCL set the function code is the index of the first table.
        /// </summary>
        [Test]
        public void TheFunctionCode_IsTheIndexOfTheFirstTable()
        {
            const uint ByFunctionCode = 0xC000;
            const uint UserTableA = 0xC100;
            _bus.WriteLong(ByFunctionCode + (1 * 4), UserTableA | ShortTable);
            _bus.WriteLong(ByFunctionCode + (5 * 4), TableA | ShortTable);
            _bus.WriteLong(ByFunctionCode + (6 * 4), TableA | ShortTable);
            _cpu.State.CRP = ByFunctionCode;
            _cpu.State.CRPLimit = 0x8001_0000 | ShortTable;
            _cpu.State.TC = TranslationControl | FunctionCodeLookup;

            Read();

            Assert.That(Faulted, Is.False, "supervisor data; the limit of the root pointer does not count");
            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u));
            Assert.That(Test(1, 7) & StatusInvalid, Is.Not.Zero, "the table of user data is empty");
            Assert.That(Test(5, 7) & 7, Is.EqualTo(4u), "one table more");
        }

        /// <summary>
        /// Page 9-53: a root pointer of type 1 adds its address to the logical address.
        /// </summary>
        [Test]
        public void ARootPointerOfTypePage_AddsItsAddress()
        {
            _cpu.State.SRPLimit = NoLimit | Page;
            _cpu.State.SRP = Physical - Logical;
            _cpu.State.TC = TranslationControl | 0x0200_0000;
            _bus.WriteWord(Program + Physical - Logical, 0x2010);
            _cpu.State.PC = Program;

            _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.D0, Is.EqualTo(0x1122_3344u));
        }

        /// <summary>
        /// Page 9-58: a transparent block is chosen by address, by function code and by read or write.
        /// </summary>
        /// <param name="register">
        /// The value of TT0.
        /// </param>
        /// <param name="functionCode">
        /// The function code of the access.
        /// </param>
        /// <param name="isRead">
        /// True for a read.
        /// </param>
        /// <param name="transparent">
        /// True when the block takes the access.
        /// </param>
        [TestCase(0x0000_8107u, 5, true, true)]
        [TestCase(0x0000_8107u, 1, false, true)]
        [TestCase(0x0000_0107u, 5, true, false)]
        [TestCase(0x0100_8107u, 5, true, false)]
        [TestCase(0x0101_8107u, 5, true, true)]
        [TestCase(0x0000_8150u, 5, true, true)]
        [TestCase(0x0000_8150u, 1, true, false)]
        [TestCase(0x0000_8154u, 1, true, true)]
        [TestCase(0x0000_8207u, 5, true, true)]
        [TestCase(0x0000_8207u, 5, false, false)]
        [TestCase(0x0000_8007u, 5, true, false)]
        [TestCase(0x0000_8007u, 5, false, true)]
        public void ATransparentBlock_IsChosenByAllItsFields(uint register, int functionCode, bool isRead, bool transparent)
        {
            _cpu.State.ITT0 = register;

            uint status = Test(functionCode, 0, isRead);

            Assert.That((status & StatusTransparent) != 0, Is.EqualTo(transparent));
        }

        /// <summary>
        /// Table 9-3: PTEST with a level searches the tables, counts them and changes nothing in them.
        /// </summary>
        [Test]
        public void PTest_ThroughTheTables_FillsTheStatusRegister()
        {
            Assert.That(Test(5, 7), Is.EqualTo(3u), "three tables, nothing else to tell");
            Assert.That(_bus.ReadMemory32(PageEntry), Is.EqualTo(Physical | Page), "no U and no M");

            _bus.WriteLong(PageEntry, Physical | Page | Modified | WriteProtected);
            Assert.That(Test(5, 7), Is.EqualTo(StatusProtected | StatusModified | 3u));

            _bus.WriteLong(PageEntry, 0);
            Assert.That(Test(5, 7), Is.EqualTo(StatusInvalid | 3u));

            Assert.That(Test(5, 2), Is.EqualTo(2u), "the search ends at the level that is asked for");
        }

        /// <summary>
        /// Page 9-64: PTEST gives the address of the last descriptor in an address register.
        /// </summary>
        [Test]
        public void PTest_GivesTheAddressOfTheDescriptor()
        {
            // PTESTR #5,(A0),#7,A3
            Run(0xF010, 0x9F75);
            Assert.That(_cpu.State.A3, Is.EqualTo(PageEntry));

            Run(0xF010, 0x8B75);
            Assert.That(_cpu.State.A3, Is.EqualTo(TableB), "level 2");
        }

        /// <summary>
        /// Table 9-3: PTEST with level 0 looks in the translation cache only.
        /// </summary>
        [Test]
        public void PTest_OfLevelZero_LooksInTheCache()
        {
            Assert.That(Test(5, 0) & StatusInvalid, Is.Not.Zero, "nothing kept yet");

            Read();
            Assert.That(Test(5, 0), Is.Zero, "kept, not modified");
            Assert.That(Test(1, 0) & StatusInvalid, Is.Not.Zero, "not for the user");

            Write();
            Assert.That(Test(5, 0), Is.EqualTo(StatusModified));

            // PFLUSHA
            Run(0xF000, 0x2400);
            Assert.That(Test(5, 0) & StatusInvalid, Is.Not.Zero, "flushed");

            _bus.WriteLong(PageEntry, 0);
            Read();
            Assert.That(Test(5, 0), Is.EqualTo(StatusBusError | StatusInvalid), "the cache holds the fault");
        }

        /// <summary>
        /// The function code of PTEST and PLOAD is a number, a data register, or SFC or DFC.
        /// </summary>
        /// <param name="field">
        /// The function code field of the extension word.
        /// </param>
        [TestCase(0x11)]
        [TestCase(0x0A)]
        [TestCase(0x00)]
        [TestCase(0x01)]
        public void TheFunctionCodeField_HasFourForms(int field)
        {
            UseLongTableB(NoLimit | SupervisorOnly | ShortTable);
            _cpu.State.D2 = 1;
            _cpu.State.SFC = field == 0 ? 1u : 5u;
            _cpu.State.DFC = field == 1 ? 1u : 5u;

            Run(0xF010, (ushort)(0x9E00 | field));

            Assert.That(_cpu.State.MMUSR & StatusSupervisor, Is.Not.Zero, "the user data space was tested");
        }

        /// <summary>
        /// Page 9-64: PLOADW sets the marks as a write does and keeps the translation.
        /// </summary>
        [Test]
        public void PLoad_SetsTheMarks_AndKeepsTheTranslation()
        {
            // PLOADW #5,(A0)
            Run(0xF010, 0x2015);

            Assert.That(_bus.ReadMemory32(PageEntry), Is.EqualTo(Physical | Page | Used | Modified));
            Assert.That(Test(5, 0), Is.EqualTo(StatusModified));
        }

        /// <summary>
        /// The form of PFLUSH with an address has the words of its address behind it.
        /// </summary>
        [Test]
        public void PFlushWithAnAddress_ReadsTheWordsOfTheAddress()
        {
            // PFLUSH #0,#0,($10,A0)
            Run(0xF028, 0x3810, 0x0010);

            Assert.That(_cpu.State.PC, Is.EqualTo(Program + 6));
        }

        /// <summary>
        /// Page 9-62: values that do not add up to 32, a page size below 256 bytes or a root pointer of type 0 are a
        /// configuration exception, vector 56, after the register is loaded. TC loses its E bit.
        /// </summary>
        /// <param name="extension">
        /// The extension word of PMOVE.
        /// </param>
        /// <param name="value">
        /// The first long word that is moved.
        /// </param>
        /// <param name="wrong">
        /// True when the exception comes.
        /// </param>
        [TestCase(0x4000, 0x80C0_7760u, false)]
        [TestCase(0x4000, 0x80C0_7750u, true)]
        [TestCase(0x4000, 0x8070_7774u, true)]
        [TestCase(0x4000, 0x00C0_7750u, false)]
        [TestCase(0x4C00, 0x7FFF_0002u, false)]
        [TestCase(0x4C00, 0x7FFF_0000u, true)]
        [TestCase(0x4800, 0x7FFF_0000u, true)]
        public void AWrongValue_IsAConfigurationException(int extension, uint value, bool wrong)
        {
            _cpu.State.TC = 0;
            _cpu.State.MmuEnabled = 0;
            _bus.WriteLong(Logical, value);
            _bus.WriteLong(Logical + 4, TableA);

            Run(0xF010, (ushort)extension);

            Assert.That(_cpu.State.PC, Is.EqualTo(wrong ? ConfigurationHandler : Program + 4));
            if (extension == 0x4C00) Assert.That(_cpu.State.CRPLimit, Is.EqualTo(value), "loaded all the same");
            if (extension == 0x4000) Assert.That(_cpu.State.TC, Is.EqualTo(wrong ? value & 0x7FFF_FFFF : value));
            if (!wrong) return;
            Assert.That(_bus.ReadMemory16(_cpu.State.SSP + 6), Is.EqualTo((ushort)0x20E0), "frame of six words, vector 56");
            Assert.That(_bus.ReadMemory32(_cpu.State.SSP + 2), Is.EqualTo(Program + 4), "next instruction");
            Assert.That(_bus.ReadMemory32(_cpu.State.SSP + 8), Is.EqualTo(Program), "this instruction");
        }

        /// <summary>
        /// An instruction that is run again after a bus error on its write starts with the X and Z flags it had.
        /// </summary>
        [Test]
        public void AFaultOnTheWrite_GivesTheFlagsBack()
        {
            _bus.WriteLong(PageEntry, _bus.ReadMemory32(PageEntry) | WriteProtected);
            _bus.WriteLong(Physical, 0);
            _cpu.State.XFlag = 0x100;
            _cpu.State.NotZFlag = 0;

            // NEGX.L (A0): 0 - 0 - X = $FFFFFFFF, X set, Z cleared.
            Run(0x4090);

            Assert.That(Faulted, Is.True);
            Assert.That(_bus.ReadMemory16(_cpu.State.SSP) & 0x14, Is.EqualTo(0x14), "X and Z in the saved status");
        }

        /// <summary>
        /// A look of the debugger follows the same rules and leaves no mark.
        /// </summary>
        [Test]
        public void ALook_FollowsTheSameRules()
        {
            const uint Shared = 0xB000;
            _bus.WriteLong(PageEntry, Shared | ShortTable);
            _bus.WriteLong(Shared, Physical | Page);

            Assert.That(_cpu.TryTranslateLogicalToPhysical(Logical + 4, true, out uint physical), Is.True);

            Assert.That(physical, Is.EqualTo(Physical + 4));
            Assert.That(_bus.ReadMemory32(Shared), Is.EqualTo(Physical | Page));
            Assert.That(_bus.ReadMemory32(TableA), Is.EqualTo(TableB | ShortTable));
        }
    }
}
