//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The tables of The SPARC Architecture Manual, Version 8, Appendix H, row by row: entry types at each level, access
    /// rights, probe, flush, the fault registers, contexts and the R and M bits.
    /// </summary>
    /// <remarks>
    /// The expected values are typed in from the pages named at each test. The address used has another index at each
    /// level, so that no entry stands at the start of its table.
    /// </remarks>
    [TestFixture]
    public class SrmmuManualTests
    {
        private const uint ContextTable = 0x0010_0000;
        private const uint Level1 = 0x0010_1000;
        private const uint Level2 = 0x0010_2000;
        private const uint Level3 = 0x0010_3000;
        private const uint OtherLevel1 = 0x0010_4000;

        // Index 1 = 0x12, index 2 = 0x0D, index 3 = 0x05, offset 0x678 (Figure H-4, page 243).
        private const uint Va = 0x1234_5678;
        private const uint Context = 3;

        private const int UserInstruction = 0x08;
        private const int SupervisorInstruction = 0x09;
        private const int UserData = 0x0A;
        private const int SupervisorData = 0x0B;

        private const uint R = 1u << 5;
        private const uint M = 1u << 6;
        private const uint C = 1u << 7;
        private const uint Ow = 1;
        private const uint Fav = 2;

        private static readonly uint[] s_entryAddresses = { ContextTable + 0xC, Level1 + 0x48, Level2 + 0x34, Level3 + 0x14 };

        // A page number that fits the region each level maps (Table H-1, page 249), with PA[35:32] = 0xA.
        private static readonly uint[] s_pageNumbers = { 0xA000_0000, 0xA560_0000, 0xA567_8000, 0xA567_8900 };

        // The physical address of Va through an entry of each level, page 249.
        private static readonly ulong[] s_physical = { 0xA_1234_5678, 0xA_5634_5678, 0xA_5678_5678, 0xA_5678_9678 };

        private Dictionary<uint, uint> _memory = null!;
        private int _reads;
        private Srmmu _mmu = null!;

        [SetUp]
        public void SetUp()
        {
            _memory = new Dictionary<uint, uint>();
            _reads = 0;
            _mmu = new Srmmu
            {
                PhysicalReadUInt32 = address => { _reads++; return Word(address); },
                PhysicalWriteUInt32 = (address, value) => _memory[address] = value,
                ControlRegister = 1,
                ContextTablePointer = ContextTable >> 4,
                ContextNumber = Context,
            };
        }

        // ── Tables and entries, pages 243 to 249 ────────────────────────

        /// <summary>
        /// Table H-1 and page 249: an entry of a level maps its region linearly, and the C bit goes with it.
        /// </summary>
        /// <param name="level">
        /// The level of the page table entry.
        /// </param>
        /// <param name="held">
        /// Whether the MMU may hold translations.
        /// </param>
        [Test]
        public void APte_AtEachLevel_MapsItsRegion([Range(0, 3)] int level, [Values] bool held)
        {
            _mmu.TlbEnabled = held;
            PutEntry(level, PpnOf(level) | C | Pte(3));

            for (int i = 0; i < 2; i++)
            {
                Assert.That(_mmu.TranslateCacheable(Va, AccessKind.Read, SupervisorData, out uint pa, out int space, out bool cacheable, out TranslationFault fault), Is.True);
                Assert.That(((ulong)(uint)space << 32) | pa, Is.EqualTo(s_physical[level]));
                Assert.That(cacheable, Is.True);
                Assert.That(fault, Is.EqualTo(TranslationFault.None));
            }
            Assert.That(_reads, Is.EqualTo((level + 1) * (held ? 1 : 2)), "one word for each level");
        }

        /// <summary>
        /// Two addresses at the ends of a region come from the same entry; the one behind it does not.
        /// </summary>
        /// <param name="level">
        /// The level of the page table entry.
        /// </param>
        /// <param name="first">
        /// The first address of the region.
        /// </param>
        /// <param name="last">
        /// The last one.
        /// </param>
        [TestCase(1, 0x1200_0000u, 0x12FF_FFFFu)]
        [TestCase(2, 0x1234_0000u, 0x1237_FFFFu)]
        [TestCase(3, 0x1234_5000u, 0x1234_5FFFu)]
        public void ARegion_EndsWhereTableH1Says(int level, uint first, uint last)
        {
            PutEntry(level, PpnOf(level) | Pte(3));

            Assert.That(Load(first, out ulong start), Is.True);
            Assert.That(Load(last, out ulong end), Is.True);
            Assert.That(start, Is.EqualTo((ulong)s_pageNumbers[level] << 4));
            Assert.That(end - start, Is.EqualTo(last - first));
            Assert.That(Load(last + 1, out _), Is.False);
            Assert.That(Load(first - 1, out _), Is.False);
        }

        /// <summary>
        /// Page 247 and the FT rules of page 257: ET 0 is an invalid address at each level, ET 3 a translation error, and so
        /// is a pointer in a level-3 table.
        /// </summary>
        /// <param name="level">
        /// The level of the entry.
        /// </param>
        /// <param name="entry">
        /// The entry.
        /// </param>
        /// <param name="faultType">
        /// FT.
        /// </param>
        [TestCase(0, 0xFFFF_FFFCu, 1)]
        [TestCase(1, 0xFFFF_FFFCu, 1)]
        [TestCase(2, 0xFFFF_FFFCu, 1)]
        [TestCase(3, 0xFFFF_FFFCu, 1)]
        [TestCase(0, 0xFFFF_FFFFu, 4)]
        [TestCase(1, 0xFFFF_FFFFu, 4)]
        [TestCase(2, 0xFFFF_FFFFu, 4)]
        [TestCase(3, 0xFFFF_FFFFu, 4)]
        [TestCase(3, 0x0001_0401u, 4)]
        public void AnEntryThatIsNoPte_Faults(int level, uint entry, int faultType)
        {
            PutEntry(level, entry);

            Assert.That(_mmu.Translate(Va, AccessKind.Write, UserData, out _, out _, out TranslationFault fault), Is.False);

            Assert.That(fault, Is.EqualTo(TranslationFault.PageFault));
            Assert.That(_mmu.FaultStatus, Is.EqualTo(Status(level, 4, faultType)));
            Assert.That(_mmu.FaultAddress, Is.EqualTo(Va));
            Assert.That(Word(s_entryAddresses[level]), Is.EqualTo(entry), "nothing is written");
        }

        /// <summary>
        /// A pointer above the last level leads on (Figure H-3, page 243).
        /// </summary>
        /// <param name="level">
        /// The level of the last pointer.
        /// </param>
        [Test]
        public void APtd_AboveLevel3_LeadsToTheNextTable([Range(0, 2)] int level)
        {
            PutEntry(level, Ptd(level + 1));
            Load(Va, out _);
            Assert.That(_mmu.FaultStatus, Is.EqualTo(Status(level + 1, 1, 1)), "the empty word of the next table");
        }

        /// <summary>
        /// Figure H-7 (page 247): PTD bits 31:2 are PA[35:6]. The reader has 32 address bits, so a table above them stops
        /// the run, and the debugger is told no.
        /// </summary>
        [Test]
        public void ATableAbove4GB_StopsTheRun_AndNotTheDebugger()
        {
            PutEntry(0, 0x1000_0001);

            Assert.Throws(Is.InstanceOf<NotSupportedException>(), () => Load(Va, out _));
            Assert.Throws(Is.InstanceOf<NotSupportedException>(), () => _mmu.Probe(Va & ~0xFFFu));
            Assert.That(_mmu.TestAddress(Va, AccessKind.Read, SupervisorData, out _, out _, out TranslationFault fault), Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.BusError));
            Assert.That(_mmu.TryTranslateForDebug(Va, out _), Is.False);
            Assert.That(_mmu.GetMmuMappings(), Is.Empty);
        }

        /// <summary>
        /// Page 254: with E = 0 an address passes through, PA[35:32] are 0 and nothing is cacheable.
        /// </summary>
        [Test]
        public void MmuOff_TheAddressPassesThrough_NotCacheable()
        {
            _mmu.ControlRegister = 0;
            Assert.That(_mmu.TranslateCacheable(Va, AccessKind.Write, UserInstruction, out uint pa, out int space, out bool cacheable, out _), Is.True);
            Assert.That(pa, Is.EqualTo(Va));
            Assert.That(space, Is.Zero);
            Assert.That(cacheable, Is.False);
            Assert.That(_reads, Is.Zero);
        }

        // ── Access rights, pages 248 and 257 ────────────────────────────

        /// <summary>
        /// The FT table of page 257, one row for each access type, "-" where the access is allowed. Each access is made
        /// from the tables and then on a page a supervisor has used before.
        /// </summary>
        /// <param name="access">
        /// AT.
        /// </param>
        /// <param name="row">
        /// FT for ACC 0 to 7.
        /// </param>
        [TestCase(0, "----2-33")]
        [TestCase(1, "----2---")]
        [TestCase(2, "22---233")]
        [TestCase(3, "22---2--")]
        [TestCase(4, "2-2-2233")]
        [TestCase(5, "2-2-2-2-")]
        [TestCase(6, "222-2233")]
        [TestCase(7, "222-222-")]
        public void EveryRowOfTheAccessTable(int access, string row)
        {
            for (int acc = 0; acc < 8; acc++)
            {
                for (int before = 0; before < 2; before++)
                {
                    SetUp();
                    PutEntry(3, PpnOf(3) | M | Pte(acc));
                    string where = $"AT {access}, ACC {acc}, page used before {before}";
                    if (before == 1)
                    {
                        // ACC 4 is execute only, all others let a supervisor load.
                        Assert.That(Access(acc == 4 ? 3 : 1, out _), Is.True, where);
                    }
                    bool allowed = Access(access, out TranslationFault fault);

                    int faultType = row[acc] == '-' ? 0 : row[acc] - '0';
                    Assert.That(allowed, Is.EqualTo(faultType == 0), where);
                    Assert.That(_mmu.FaultStatus, Is.EqualTo(faultType == 0 ? 0u : Status(3, access, faultType)), where);
                    Assert.That(fault, Is.EqualTo(faultType switch
                    {
                        0 => TranslationFault.None,
                        2 => TranslationFault.ProtectionError,
                        _ => TranslationFault.SupervisorViolation,
                    }), where);
                }
            }
        }

        /// <summary>
        /// Page 256: a load from ASI 8 or 9 has the access type of a fetch.
        /// </summary>
        [Test]
        public void ALoadFromInstructionSpace_IsCheckedAsAFetch()
        {
            PutEntry(3, PpnOf(3) | Pte(0));
            Assert.That(_mmu.Translate(Va, AccessKind.Read, SupervisorInstruction, out _, out _, out _), Is.False);
            Assert.That(_mmu.FaultStatus, Is.EqualTo(Status(3, 3, 2)));
        }

        /// <summary>
        /// The same table with the TLB of the SuperSPARC, first from the page tables and then from its TLB. A fetch leaves
        /// FAV clear (Sun 800-4510-02, page 104).
        /// </summary>
        /// <param name="access">
        /// AT.
        /// </param>
        /// <param name="row">
        /// FT for ACC 0 to 7.
        /// </param>
        /// <param name="inTlb">
        /// Whether the page is in the TLB before.
        /// </param>
        [TestCase(0, "----2-33", false)]
        [TestCase(1, "----2---", false)]
        [TestCase(2, "22---233", false)]
        [TestCase(3, "22---2--", false)]
        [TestCase(4, "2-2-2233", false)]
        [TestCase(5, "2-2-2-2-", false)]
        [TestCase(6, "222-2233", false)]
        [TestCase(7, "222-222-", false)]
        [TestCase(0, "----2-33", true)]
        [TestCase(1, "----2---", true)]
        [TestCase(2, "22---233", true)]
        [TestCase(3, "22---2--", true)]
        [TestCase(4, "2-2-2233", true)]
        [TestCase(5, "2-2-2-2-", true)]
        [TestCase(6, "222-2233", true)]
        [TestCase(7, "222-222-", true)]
        public void SuperSparc_EveryRowOfTheAccessTable(int access, string row, bool inTlb)
        {
            for (int acc = 0; acc < 8; acc++)
            {
                SetUp();
                SuperSparcMmu mmu = new SuperSparcMmu(_mmu, mbusMode: true);
                mmu.WriteRegister(0, 1);
                mmu.WriteRegister(0x100, ContextTable >> 4);
                mmu.WriteRegister(0x200, Context);
                PutEntry(3, PpnOf(3) | M | Pte(acc));
                string where = $"AT {access}, ACC {acc}";
                if (inTlb)
                {
                    Assert.That(Access(acc == 4 ? 3 : 1, out _), Is.True, where);
                    _reads = 0;
                }
                bool allowed = Access(access, out _);

                int faultType = row[acc] == '-' ? 0 : row[acc] - '0';
                uint status = faultType == 0 ? 0 : Status(3, access, faultType);
                Assert.That(allowed, Is.EqualTo(faultType == 0), where);
                Assert.That(_mmu.FaultStatus, Is.EqualTo((access & 6) == 2 ? status & ~Fav : status), where);
                Assert.That(_reads, Is.EqualTo(inTlb ? 0 : 4), where);
            }
        }

        // ── R and M, pages 248 and 259 ──────────────────────────────────

        /// <summary>
        /// Page 259: an access that succeeds sets R, a write M too, in the entry of whatever level; no other bit changes.
        /// </summary>
        /// <param name="level">
        /// The level of the entry.
        /// </param>
        /// <param name="kind">
        /// The access.
        /// </param>
        /// <param name="set">
        /// The bits that are set after it.
        /// </param>
        [Test, Sequential]
        public void AnAccess_SetsRAndM(
            [Values(0, 1, 2, 3, 0, 1, 2, 3, 3)] int level,
            [Values(AccessKind.Read, AccessKind.Read, AccessKind.Read, AccessKind.Read, AccessKind.Write, AccessKind.Write,
                AccessKind.Write, AccessKind.Write, AccessKind.InstructionFetch)] AccessKind kind,
            [Values(R, R, R, R, R | M, R | M, R | M, R | M, R)] uint set)
        {
            uint entry = PpnOf(level) | Pte(3);
            PutEntry(level, entry);
            Assert.That(_mmu.Translate(Va, kind, SupervisorData, out _, out _, out _), Is.True);
            Assert.That(Word(s_entryAddresses[level]), Is.EqualTo(entry | set));
        }

        /// <summary>
        /// Page 259: the bits are written only when they are 0.
        /// </summary>
        [Test]
        public void BitsThatAreSet_AreNotWrittenAgain()
        {
            _mmu.TlbEnabled = false;
            PutEntry(3, PpnOf(3) | R | M | Pte(3));
            _mmu.PhysicalWriteUInt32 = (_, _) => Assert.Fail("a write");
            Assert.That(Access(5, out _), Is.True);
            Assert.That(Access(1, out _), Is.True);
        }

        /// <summary>
        /// A page that was read needs M at its first store, and nothing at the second one.
        /// </summary>
        [Test]
        public void TheFirstStore_ToAPageThatWasRead_SetsM()
        {
            PutEntry(3, PpnOf(3) | Pte(3));
            Load(Va, out _);
            Assert.That(Word(s_entryAddresses[3]) & (R | M), Is.EqualTo(R));
            Assert.That(Access(5, out _), Is.True);
            Assert.That(Word(s_entryAddresses[3]) & (R | M), Is.EqualTo(R | M));
            _reads = 0;
            Assert.That(Access(5, out _), Is.True);
            Assert.That(_reads, Is.Zero);
        }

        // ── Probe, Table H-4, page 252 ──────────────────────────────────

        /// <summary>
        /// Table H-4: for each probe type, what an entry of each type at each level gives. In a row stand, for the levels 0
        /// to 3, the entry types PTE, reserved, invalid and PTD: "*" the entry, "0" zero, "&gt;" the next level, "-" not
        /// reached.
        /// </summary>
        /// <param name="type">
        /// The probe type.
        /// </param>
        /// <param name="row">
        /// The row of the table.
        /// </param>
        [TestCase(0, "000> 000> 000> *0*0")]
        [TestCase(1, "000> 000> *0** ----")]
        [TestCase(2, "000> *0** ---- ----")]
        [TestCase(3, "*0** ---- ---- ----")]
        [TestCase(4, "*00> *00> *00> *000")]
        public void EveryCellOfTheProbeTable(int type, string row)
        {
            uint[] entryTypes = { 2, 3, 0, 1 };
            for (int level = 0; level < 4; level++)
            {
                for (int i = 0; i < 4; i++)
                {
                    char cell = row[(level * 5) + i];
                    if (cell == '-')
                    {
                        continue;
                    }
                    SetUp();
                    uint entry = entryTypes[i] == 1 ? Ptd(Math.Min(level + 1, 3)) : 0x0123_4560u | entryTypes[i];
                    PutEntry(level, entry);
                    // Behind a pointer that is followed: a page table entry at the next level, and a pointer above it is passed.
                    uint expected = cell == '*' ? entry : 0;
                    if (cell == '>')
                    {
                        PutEntry(3, 0x0765_4302u);
                        // Types 1 and 2 stop at a pointer on their own level.
                        expected = type == 1 ? Ptd(3) : type == 2 ? Ptd(2) : 0x0765_4302u;
                    }

                    uint got = _mmu.Probe((Va & 0xFFFF_F000u) | ((uint)type << 8));

                    Assert.That(got, Is.EqualTo(expected), $"level {level}, ET {entryTypes[i]}");
                    Assert.That(_mmu.FaultStatus, Is.Zero, "no fault");
                    Assert.That(Word(s_entryAddresses[level]), Is.EqualTo(entry), "R is not set");
                }
            }
        }

        /// <summary>
        /// Table H-4: types 5 to 0xF are undefined. This MMU gives 0 and reads nothing.
        /// </summary>
        /// <param name="type">
        /// The probe type.
        /// </param>
        [Test]
        public void AReservedProbe_GivesZero([Range(5, 15)] int type)
        {
            PutEntry(3, PpnOf(3) | Pte(3));
            Assert.That(_mmu.Probe((Va & 0xFFFF_F000u) | ((uint)type << 8)), Is.Zero);
            Assert.That(_reads, Is.Zero);
        }

        // ── Flush, pages 250 and 251 ────────────────────────────────────

        /// <summary>
        /// Table H-2 (page 251): what each flush type has to remove. Four pages are in use: the one named, one in its
        /// segment, one in its region and one elsewhere; each has a new entry in memory afterwards. A flush that removes a page
        /// makes the next load find the new entry.
        /// </summary>
        /// <param name="type">
        /// 0 page, 1 segment, 2 region, 3 context, 4 entire.
        /// </param>
        /// <param name="removed">
        /// "x" for each page that must be gone, "." for one a flush of this MMU leaves.
        /// </param>
        [TestCase(0, "x...")]
        [TestCase(1, "xx..")]
        [TestCase(2, "xxx.")]
        [TestCase(3, "xxxx")]
        [TestCase(4, "xxxx")]
        public void EachFlushType_RemovesItsPages(int type, string removed)
        {
            uint[] pages = { 0x1234_5000, 0x1234_6000, 0x1238_7000, 0x1334_8000 };
            uint[] entries = MapFourPages(3);
            for (int i = 0; i < pages.Length; i++) Load(pages[i], out _);
            for (int i = 0; i < pages.Length; i++) _memory[entries[i]] = ((0x700u + (uint)i) << 8) | Pte(3);

            switch (type)
            {
                case 0: _mmu.Flush(FlushScope.ByVirtualAddress, 0, Va & 0xFFFF_F000u); break;
                case 1: _mmu.Flush(FlushScope.ByVirtualAddress, 0, Va & 0xFFFC_0000u); break;
                case 2: _mmu.Flush(FlushScope.ByVirtualAddress, 0, Va & 0xFF00_0000u); break;
                case 3: _mmu.Flush(FlushScope.ByContext, (int)Context, 0); break;
                default: _mmu.Flush(FlushScope.All, 0, 0); break;
            }

            for (int i = 0; i < pages.Length; i++)
            {
                Load(pages[i], out ulong physical);
                ulong expected = (removed[i] == 'x' ? 0x70_0000ul : 0x60_0000ul) + ((ulong)i << 12);
                Assert.That(physical, Is.EqualTo(expected), "page " + i);
            }
            Assert.That(_mmu.TlbFlushes, Is.EqualTo(1));
        }

        /// <summary>
        /// Pages 250 and 251: a page flush removes a supervisor page (ACC 6 and 7) too.
        /// </summary>
        /// <param name="acc">
        /// ACC.
        /// </param>
        [Test]
        public void APageFlush_RemovesAPageOfAnyAccess([Range(0, 7)] int acc)
        {
            int access = acc == 4 ? 3 : 1;
            PutEntry(3, PpnOf(3) | Pte(acc));
            Assert.That(Access(access, out _), Is.True);
            _memory[s_entryAddresses[3]] = 0;
            Assert.That(Access(access, out _), Is.True, "still held");
            _mmu.Flush(FlushScope.ByVirtualAddress, 0, Va & 0xFFFF_F000u);
            Assert.That(Access(access, out _), Is.False);
        }

        /// <summary>
        /// Page 251: a context flush takes the pages of its context.
        /// </summary>
        [Test]
        public void AContextFlush_LeavesAnotherContext()
        {
            PutEntry(3, PpnOf(3) | Pte(3));
            Load(Va, out _);
            _memory[s_entryAddresses[3]] = 0;
            _mmu.Flush(FlushScope.ByContext, (int)Context + 1, 0);
            Assert.That(Load(Va, out _), Is.True);
            _mmu.Flush(FlushScope.ByContext, (int)Context, 0);
            Assert.That(Load(Va, out _), Is.False);
        }

        /// <summary>
        /// A store to a page the tables lie in ends what is held, as the machine's bus tells it; other accesses do not.
        /// </summary>
        /// <param name="address">
        /// The address of the access.
        /// </param>
        /// <param name="space">
        /// PA[35:32].
        /// </param>
        /// <param name="isWrite">
        /// Whether it writes.
        /// </param>
        /// <param name="ends">
        /// Whether the translation is looked up again.
        /// </param>
        [TestCase(ContextTable + 0xCu, 0, true, true)]
        [TestCase(Level1 + 0x48u, 0, true, true)]
        [TestCase(Level2 + 0x34u, 0, true, true)]
        [TestCase(Level3 + 0x17u, 0, true, true)]
        [TestCase(Level3 + 0x14u, 0, false, false)]
        [TestCase(Level3 + 0x14u, 1, true, false)]
        [TestCase(OtherLevel1, 0, true, false)]
        public void AWriteToTheTables_EndsWhatIsHeld(uint address, int space, bool isWrite, bool ends)
        {
            PutEntry(3, PpnOf(3) | Pte(3));
            Load(Va, out _);
            _reads = 0;
            _mmu.OnBusWrite(address, space, 0, isWrite, "RAM", default);
            Load(Va, out _);
            Assert.That(_reads, Is.EqualTo(ends ? 4 : 0));
            Assert.That(_mmu.TlbSnoopFlushes, Is.EqualTo(ends ? 1 : 0));
        }

        /// <summary>
        /// The MMU's own write of R and M is no reason to look up again.
        /// </summary>
        [Test]
        public void TheMmusOwnWrite_EndsNothing()
        {
            PutEntry(3, PpnOf(3) | Pte(3));
            _mmu.PhysicalWriteUInt32 = (address, value) =>
            {
                _memory[address] = value;
                _mmu.OnBusWrite(address, 0, 0, true, "RAM", default);
            };
            Assert.That(Access(5, out _), Is.True);
            _reads = 0;
            Assert.That(Access(5, out _), Is.True);
            Assert.That(_reads, Is.Zero);
            Assert.That(_mmu.TlbSnoopFlushes, Is.Zero);
        }

        // ── Contexts, pages 246, 254 and 255 ────────────────────────────

        /// <summary>
        /// Page 246: the context number is the index into the context table, and each address space has its own pages.
        /// </summary>
        [Test]
        public void AnotherContext_HasItsOwnTables()
        {
            PutEntry(3, PpnOf(3) | Pte(3));
            _memory[ContextTable + 0x10] = (0xB00_0000u << 4) | Pte(3);      // context 4: PA[35:32] = 0xB, 4 GB in one entry

            Load(Va, out ulong first);
            _mmu.WriteControlRegister(0x200, 4);
            Load(Va, out ulong second);
            _mmu.WriteControlRegister(0x200, Context);
            Load(Va, out ulong third);

            Assert.That(first, Is.EqualTo(0xA_5678_9678));
            Assert.That(second, Is.EqualTo(0xB_1234_5678));
            Assert.That(third, Is.EqualTo(first));
            Assert.That(_mmu.TranslateAtContext(Va, AccessKind.Read, SupervisorData, 4, out _, out int space, out _), Is.True);
            Assert.That(space, Is.EqualTo(0xB), "the debugger names a context");
            Assert.That(_mmu.TranslateAtContext(Va, AccessKind.Read, SupervisorData, -1, out _, out space, out _), Is.True);
            Assert.That(space, Is.EqualTo(0xA), "the current one");
        }

        /// <summary>
        /// Figure H-11 (page 254): another context table means other translations.
        /// </summary>
        [Test]
        public void AnotherContextTable_IsUsedAtOnce()
        {
            PutEntry(3, PpnOf(3) | Pte(3));
            Load(Va, out _);
            _mmu.WriteControlRegister(0x100, 0x0020_0000 >> 4);
            Assert.That(Load(Va, out _), Is.False);
            Assert.That(_mmu.FaultStatus, Is.EqualTo(Status(0, 1, 1)));
        }

        /// <summary>
        /// The SuperSPARC's Figure 4-7 (Sun 800-4510-02, page 98): bits 15:10 of the context are or-ed with bits 13:8 of the
        /// pointer.
        /// </summary>
        [Test]
        public void AHighContextNumber_IsOredIntoTheTableAddress()
        {
            _mmu.ContextTablePointer = 0x0001_0100;                          // PA 0x0010_1000
            _mmu.ContextNumber = 0x0401;                                     // PA[12] and PA[2]
            _memory[0x0010_1004] = (0xC00_0000u << 4) | Pte(3);
            Assert.That(Load(Va, out ulong physical), Is.True);
            Assert.That(physical, Is.EqualTo(0xC_1234_5678));
        }

        // ── Registers, pages 253 to 259 ─────────────────────────────────

        /// <summary>
        /// Table H-5 (page 253): bits 7:0 of the address are not used, and the other addresses hold no register.
        /// </summary>
        [Test]
        public void TheRegisters_AreWhereTableH5PutsThem()
        {
            _mmu.WriteControlRegister(0x0FF, 0x80);
            _mmu.WriteControlRegister(0x1FF, 0x1234_5600);
            _mmu.WriteControlRegister(0x2FF, 0x55);
            for (uint address = 0x500; address <= 0x1400; address += 0x100)
            {
                _mmu.WriteControlRegister(address, 0xFFFF_FFFF);
                Assert.That(_mmu.ReadControlRegister(address), Is.Zero, address.ToString("X"));
            }
            _mmu.FaultAddress = 0x77;
            Assert.That(_mmu.ReadControlRegister(0x000), Is.EqualTo(0x80));
            Assert.That(_mmu.ReadControlRegister(0x10F), Is.EqualTo(0x1234_5600));
            Assert.That(_mmu.ReadControlRegister(0x2F0), Is.EqualTo(0x55));
            Assert.That(_mmu.ReadControlRegister(0x4FF), Is.EqualTo(0x77));
        }

        /// <summary>
        /// The overwrite rules of pages 256 and 258. A fault of each class comes upon a fault of each class. Table H-8 puts a
        /// translation error before the others.
        /// </summary>
        /// <param name="first">
        /// The class of the first fault: I instruction access, D data access, T translation.
        /// </param>
        /// <param name="second">
        /// That of the second one.
        /// </param>
        /// <param name="replaced">
        /// Whether the registers show the second fault.
        /// </param>
        /// <param name="overwrite">
        /// The OW bit.
        /// </param>
        [TestCase('I', 'I', true, true)]
        [TestCase('I', 'D', true, false)]
        [TestCase('I', 'T', true, false)]
        [TestCase('D', 'I', false, false)]
        [TestCase('D', 'D', true, true)]
        [TestCase('D', 'T', true, false)]
        [TestCase('T', 'I', false, false)]
        [TestCase('T', 'D', false, false)]
        [TestCase('T', 'T', true, true)]
        public void AFaultUponAFault(char first, char second, bool replaced, bool overwrite)
        {
            _memory[ContextTable + 0xC] = Ptd(1);
            _memory[Level1 + 0x80] = 3;                          // region 20: a translation error

            uint firstStatus = MakeFault(first, 0x111);
            uint secondStatus = MakeFault(second, 0x222);

            uint expected = (replaced ? secondStatus : firstStatus) | (overwrite ? Ow : 0);
            Assert.That(_mmu.FaultStatus, Is.EqualTo(expected));
            Assert.That(_mmu.FaultAddress & 0xFFF, Is.EqualTo(replaced ? 0x222 : 0x111));
            Assert.That(_mmu.ReadControlRegister(0x300), Is.EqualTo(expected));
            secondStatus = MakeFault(second, 0x333);
            Assert.That(_mmu.FaultStatus, Is.EqualTo(secondStatus), "after a read nothing is overwritten");
        }

        /// <summary>
        /// OW goes when a fault of a higher class comes, also when it was set.
        /// </summary>
        [Test]
        public void OverwriteIsCleared_ByAHigherClass()
        {
            _memory[ContextTable + 0xC] = Ptd(1);
            _memory[Level1 + 0x80] = 3;
            MakeFault('D', 0);
            MakeFault('D', 0);
            Assert.That(_mmu.FaultStatus & Ow, Is.EqualTo(Ow));
            uint translation = MakeFault('T', 0);
            Assert.That(_mmu.FaultStatus, Is.EqualTo(translation));
        }

        /// <summary>
        /// Page 256: a load from ASI 9 is a data access with the access type of a fetch. A fetch does not replace its fault.
        /// </summary>
        [Test]
        public void AFaultOfALoadFromInstructionSpace_IsADataAccessFault()
        {
            _mmu.Translate(0x111, AccessKind.Read, SupervisorInstruction, out _, out _, out _);
            uint status = _mmu.FaultStatus;
            _mmu.Translate(0x222, AccessKind.InstructionFetch, SupervisorInstruction, out _, out _, out _);
            Assert.That(_mmu.FaultAddress, Is.EqualTo(0x111));
            Assert.That(_mmu.FaultStatus, Is.EqualTo(status));
        }

        /// <summary>
        /// Page 253: with NF set the registers are updated all the same.
        /// </summary>
        [Test]
        public void NoFault_TheFaultIsRecordedAndCounted()
        {
            _mmu.WriteControlRegister(0, 3);
            Assert.That(Load(Va, out _), Is.False);
            Assert.That(_mmu.FaultStatus, Is.EqualTo(Status(0, 1, 1)));
            Assert.That(_mmu.NoFaultWrites, Is.EqualTo(1));
            Assert.That(_mmu.FaultsWhileNoFault, Is.EqualTo(1));
        }

        /// <summary>
        /// Page 259: after a reset the MMU is off. A translation from before is not used when it is switched on again.
        /// </summary>
        [Test]
        public void Reset_SwitchesOff_AndForgets()
        {
            PutEntry(3, PpnOf(3) | Pte(3));
            Load(Va, out _);
            _mmu.Reset();
            Assert.That(_mmu.IsEnabled, Is.False);
            Assert.That(_mmu.TlbHits + _mmu.TlbMisses, Is.Zero);
            _mmu.ControlRegister = 1;
            _mmu.ContextTablePointer = ContextTable >> 4;
            _mmu.ContextNumber = Context;
            _reads = 0;
            Assert.That(Load(Va, out _), Is.True);
            Assert.That(_reads, Is.EqualTo(4));
        }

        // ── With the TLB of the SuperSPARC ──────────────────────────────

        /// <summary>
        /// Sun 800-4510-02, pages 104 and 105: the address of a fetch never goes to the fault address register, and FAV is
        /// then clear.
        /// </summary>
        [Test]
        public void SuperSparc_AFaultingFetch_LeavesTheFaultAddressAlone()
        {
            SuperSparcMmu mmu = new SuperSparcMmu(_mmu, mbusMode: true);
            mmu.WriteRegister(0, 1);
            mmu.WriteRegister(0x100, ContextTable >> 4);
            mmu.WriteRegister(0x1400, 0x99);

            Assert.That(mmu.Translate(Va, AccessKind.InstructionFetch, SupervisorInstruction, out _, out _, out _), Is.False);

            Assert.That(mmu.ReadRegister(0x300), Is.EqualTo(Status(0, 3, 1) & ~Fav));
            Assert.That(mmu.ReadRegister(0x400), Is.EqualTo(0x99));
        }

        /// <summary>
        /// Sun 800-4510-02, page 89: with every entry locked a PTE is not stored, and each access walks the tables.
        /// </summary>
        [Test]
        public void SuperSparc_WithEveryEntryLocked_EachAccessWalks()
        {
            SuperSparcMmu mmu = new SuperSparcMmu(_mmu, mbusMode: true);
            mmu.WriteRegister(0, 1);
            mmu.WriteRegister(0x100, ContextTable >> 4);
            mmu.WriteRegister(0x200, Context);
            PutEntry(3, PpnOf(3) | Pte(3));
            for (uint entry = 0; entry < 64; entry++)
            {
                mmu.TryWriteTlb((entry << 12) | 0x200, 0x20 | 3);            // valid, a page
                mmu.TryWriteTlb((entry << 12) | 0x300, 1);                   // locked
            }
            for (int i = 1; i <= 3; i++)
            {
                Assert.That(mmu.Translate(Va, AccessKind.Read, SupervisorData, out uint pa, out _, out _), Is.True);
                Assert.That(pa, Is.EqualTo(0x5678_9678));
                Assert.That(_reads, Is.EqualTo(4 * i));
            }
        }

        // ── Helpers ─────────────────────────────────────────────────────

        private static uint Pte(int acc) => ((uint)acc << 2) | 2;

        private static uint PpnOf(int level) => s_pageNumbers[level];

        // A pointer to the table of a level (Figure H-7, page 247).
        private static uint Ptd(int level) => ((level == 1 ? Level1 : level == 2 ? Level2 : Level3) >> 4) | 1;

        // L, AT and FT with FAV (Figure H-13, page 256).
        private static uint Status(int level, int access, int faultType) => ((uint)level << 8) | ((uint)access << 5) | ((uint)faultType << 2) | Fav;

        private uint Word(uint address) => _memory.TryGetValue(address, out uint value) ? value : 0;

        // An entry for Va at a level, with the pointers above it.
        private void PutEntry(int level, uint entry)
        {
            for (int above = 0; above < level; above++) _memory[s_entryAddresses[above]] = Ptd(above + 1);
            _memory[s_entryAddresses[level]] = entry;
        }

        private bool Load(uint address, out ulong physical)
        {
            bool ok = _mmu.Translate(address, AccessKind.Read, SupervisorData, out uint pa, out int space, out _);
            physical = ((ulong)(uint)space << 32) | pa;
            return ok;
        }

        // An access to Va of an access type (page 257). Types 2 and 3 are fetches.
        private bool Access(int access, out TranslationFault fault)
        {
            AccessKind kind = (access & 4) != 0 ? AccessKind.Write : (access & 2) != 0 ? AccessKind.InstructionFetch : AccessKind.Read;
            int asi = ((access & 2) != 0 ? UserInstruction : UserData) | (access & 1);
            return _mmu.Translate(Va, kind, asi, out _, out _, out fault);
        }

        // Pages 1234_5000, 1234_6000 (same segment), 1238_7000 (same region) and 1334_8000, on frames 600 to 603.
        private uint[] MapFourPages(int acc)
        {
            uint[] entries = { Level3 + 0x14, Level3 + 0x18, Level3 + 0x11C, Level3 + 0x220 };
            _memory[ContextTable + 0xC] = Ptd(1);
            _memory[Level1 + 0x48] = Ptd(2);
            _memory[Level1 + 0x4C] = ((Level2 + 0x100) >> 4) | 1;
            _memory[Level2 + 0x34] = Ptd(3);
            _memory[Level2 + 0x38] = ((Level3 + 0x100) >> 4) | 1;
            _memory[Level2 + 0x134] = ((Level3 + 0x200) >> 4) | 1;
            for (uint i = 0; i < 4; i++) _memory[entries[i]] = ((0x600u + i) << 8) | Pte(acc);
            return entries;
        }

        // A fault of a class, and the status it gives by itself. The region of address 0 has an invalid entry, region 20 a
        // reserved one.
        private uint MakeFault(char faultClass, uint offset)
        {
            switch (faultClass)
            {
                case 'I':
                    _mmu.Translate(offset, AccessKind.InstructionFetch, SupervisorInstruction, out _, out _, out _);
                    return Status(1, 3, 1);
                case 'D':
                    _mmu.Translate(offset, AccessKind.Write, UserData, out _, out _, out _);
                    return Status(1, 4, 1);
                default:
                    _mmu.Translate(0x2000_0000 | offset, AccessKind.Read, SupervisorData, out _, out _, out _);
                    return Status(1, 1, 4);
            }
        }
    }
}
