//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// The table inspection behind the <c>nd500.*</c> commands, against the processor's own
    /// address translation: both must find the same physical address, or both none.
    /// </summary>
    [TestFixture]
    public sealed class TestND500_TableInspection
    {
        private const uint Page = 2048;
        private const uint SegmentTable = 0x10000;

        // The pages the tables and the data lie in. Any free pages do; they are far apart so that
        // an entry read at the wrong place cannot give a right answer.
        private const uint OnePageAt = 0x100;
        private const uint PageTableAt = 0x110;
        private const uint FirstTableAt = 0x120;
        private const uint SecondTableAt = 0x130;
        private const uint ProcessSegmentAt = 0x140;

        private const int OnePage = 5;
        private const int OneTable = 6;
        private const int TwoTables = 7;
        private const int ProcessSegment = 9;

        private RetroCore.SystemBus.SystemBus _bus = null!;
        private CpuND500 _cpu = null!;

        private void MakeProcessor(Nd500Generation generation)
        {
            _bus = TestMemory.Create(16 * 1024 * 1024);
            _cpu = new CpuND500(new Registers(), _bus);
            _cpu.Generation = generation;
            _cpu.Nd500HalfwordTables = generation == Nd500Generation.ND500;
            _cpu.PSTP = SegmentTable;
            _cpu.DemandSegments = false;

            // The tables are SINTRAN's, so SINTRAN answers the monitor calls. Without this the
            // processor adds a missing data page by itself when a program touches it.
            _cpu.MonitorCallSink = new NoMonitorCalls();

            // Mode 0: one page. Mode 1: a page table. Mode 2: a first table and page tables.
            WriteSegmentEntry(OnePage, 0, OnePageAt);
            WriteSegmentEntry(OneTable, 1, PageTableAt);
            WriteSegmentEntry(TwoTables, 2, FirstTableAt);

            WriteTableEntry(PageTableAt, 0, 0x200, readOnly: false);
            WriteTableEntry(PageTableAt, 3, 0x203, readOnly: true);
            WriteTableEntry(FirstTableAt, 1, SecondTableAt, readOnly: false);
            WriteTableEntry(SecondTableAt, 0, 0x210, readOnly: false);
            WriteTableEntry(SecondTableAt, 7, 0x217, readOnly: false);

            _cpu.SetDataCapability(0, 1, 0x8000 | OnePage);
            _cpu.SetDataCapability(0, 2, 0x8000 | OneTable);
            _cpu.SetDataCapability(0, 3, 0x8000 | TwoTables);
            _cpu.SetDataCapability(0, 4, OneTable);            // read-only segment
            _cpu.SetDataCapability(0, 5, 0x8000 | 77);         // no such physical segment
            _cpu.SetProgramCapability(0, 1, OneTable);
            _cpu.EnableMMU();
        }

        private void Write16(uint address, uint value)
        {
            _bus.WriteMemory(address, (byte)(value >> 8));
            _bus.WriteMemory(address + 1, (byte)value);
        }

        private void WriteEntry(uint table, uint index, uint flags, uint page)
        {
            if (_cpu.Nd500HalfwordTables)
            {
                Write16(table + index * 2, (flags << 14) | page);
                return;
            }

            uint value = (flags << 30) | page;
            Write16(table + index * 4, value >> 16);
            Write16(table + index * 4 + 2, value & 0xFFFF);
        }

        private void WriteSegmentEntry(uint segment, uint mode, uint page) => WriteEntry(SegmentTable, segment, mode, page);

        private void WriteTableEntry(uint tablePage, uint index, uint page, bool readOnly) => WriteEntry(tablePage * Page, index, readOnly ? 2u : 0u, page);

        /// <summary>
        /// Addresses in every kind of segment, at the start and end of pages, in pages that are
        /// there and pages that are not, and beyond the end of the segment.
        /// </summary>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void InspectTranslation_FindsWhatTheProcessorFinds(Nd500Generation generation)
        {
            MakeProcessor(generation);
            uint second = (uint)_cpu.PageTableEntries * Page;   // first address of the second page table
            uint[] offsets =
            {
                0, 1, Page - 1, Page, 3 * Page, 3 * Page + 5, 4 * Page - 1, 4 * Page,
                second, second + 7 * Page + 9, second + 8 * Page, 2 * second, 0x07FFFFFF,
            };
            List<string> found = new List<string>();
            for (uint segment = 0; segment < 7; segment++)
            {
                for (int i = 0; i < offsets.Length; i++)
                {
                    uint address = (segment << 27) | offsets[i];
                    bool translates = _cpu.TryTranslateForInspection(address, isInstruction: false, out uint physical);
                    CpuND500.TranslationSteps steps = _cpu.InspectTranslation(0, address, isInstruction: false, isWrite: false);

                    Assert.That(steps.Refusal == null, Is.EqualTo(translates), $"{generation} data {address:X8}: {steps.Refusal}");
                    if (translates)
                    {
                        Assert.That(steps.Physical, Is.EqualTo(physical), $"{generation} data {address:X8}");
                        found.Add($"{address:X8}");
                    }

                    translates = _cpu.TryTranslateForInspection(address, isInstruction: true, out physical);
                    steps = _cpu.InspectTranslation(0, address, isInstruction: true, isWrite: false);
                    Assert.That(steps.Refusal == null, Is.EqualTo(translates), $"{generation} program {address:X8}: {steps.Refusal}");
                    if (translates)
                    {
                        Assert.That(steps.Physical, Is.EqualTo(physical), $"{generation} program {address:X8}");
                        found.Add($"{address:X8}");
                    }
                }
            }

            // One page: 3 addresses. One table: 6 (pages 0 and 3), as data, as read-only data and
            // as program. Two tables: 2.
            Assert.That(found, Has.Count.EqualTo(3 + 3 * 6 + 2), string.Join(" ", found));
        }

        [TestCase(Nd500Generation.ND500, 1024, 64, 2)]
        [TestCase(Nd500Generation.ND5000, 512, 128, 4)]
        public void TableSizes_AreThoseOfTheProcessor(Nd500Generation generation, int pageTable, int firstTable, int bytes)
        {
            MakeProcessor(generation);

            Assert.That(_cpu.PageTableEntries, Is.EqualTo(pageTable));
            Assert.That(_cpu.FirstTableEntries, Is.EqualTo(firstTable));
            Assert.That(_cpu.TableEntryBytes, Is.EqualTo(bytes));
        }

        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void InspectTranslation_AWrite_IsRefusedByAReadOnlySegmentAndAReadOnlyPage(Nd500Generation generation)
        {
            MakeProcessor(generation);

            Assert.That(_cpu.InspectTranslation(0, 0x10000000, false, isWrite: true).Refusal, Is.Null);
            Assert.That(_cpu.InspectTranslation(0, 0x10000000 + 3 * Page, false, isWrite: true).Refusal, Is.EqualTo("the page is read-only"));
            Assert.That(_cpu.InspectTranslation(0, 0x20000000, false, isWrite: true).Refusal, Is.EqualTo("the segment is read-only"));
        }

        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void Inspection_DoesNotMarkAPageAsUsed(Nd500Generation generation)
        {
            MakeProcessor(generation);
            _cpu.ClearAllPGUBits();

            _cpu.InspectTranslation(0, 0x10000000, false, isWrite: true);
            _cpu.TryInspectData32(0x10000000, out _);
            Assert.That(_cpu.GetPGUBit(0x200), Is.False);

            // The processor's own access does mark it, so the check above can fail.
            _cpu.TranslateVirtualAddress(0x10000000, false, false);
            Assert.That(_cpu.GetPGUBit(0x200), Is.True);
        }

        /// <summary>
        /// The capabilities on the process segment, behind a page table. Domain 9's lie on its
        /// second page (256 bytes to a domain), so the second table entry is needed.
        /// </summary>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void InspectCapability_FromTheProcessSegment_AlsoOnItsSecondPage(Nd500Generation generation)
        {
            MakeProcessor(generation);
            WriteSegmentEntry(ProcessSegment, 1, ProcessSegmentAt);
            WriteTableEntry(ProcessSegmentAt, 0, 0x300, readOnly: false);
            WriteTableEntry(ProcessSegmentAt, 1, 0x380, readOnly: false);
            _cpu.regs.PS = ProcessSegment;

            Write16(0x300 * Page + 2 * 256 + 1 * 2, 0x0123);
            Write16(0x300 * Page + 2 * 256 + 64 + 1 * 2, 0x8124);
            Write16(0x380 * Page + 1 * 256 + 3 * 2, 0x0125);
            Write16(0x380 * Page + 1 * 256 + 64 + 3 * 2, 0x8126);

            Assert.That(_cpu.InspectCapability(2, 1, true, out CpuND500.CapabilitySource source), Is.EqualTo(0x0123));
            Assert.That(source, Is.EqualTo(CpuND500.CapabilitySource.ProcessSegment));
            Assert.That(_cpu.InspectCapability(2, 1, false, out _), Is.EqualTo(0x8124));
            Assert.That(_cpu.InspectCapability(9, 3, true, out _), Is.EqualTo(0x0125));
            Assert.That(_cpu.InspectCapability(9, 3, false, out _), Is.EqualTo(0x8126));
        }

        /// <summary>
        /// The processor itself, in domain 9, through a capability on the second page of the
        /// process segment.
        /// </summary>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void Processor_ReadsACapabilityOnTheSecondPageOfTheProcessSegment(Nd500Generation generation)
        {
            MakeProcessor(generation);
            WriteSegmentEntry(ProcessSegment, 1, ProcessSegmentAt);
            WriteTableEntry(ProcessSegmentAt, 0, 0x300, readOnly: false);
            WriteTableEntry(ProcessSegmentAt, 1, 0x380, readOnly: false);
            _cpu.regs.PS = ProcessSegment;
            Write16(0x380 * Page + 1 * 256 + 64 + 3 * 2, 0x8000 | OneTable);
            _cpu.regs.CED = 9;

            Assert.That(_cpu.TryTranslateForInspection(3u << 27, isInstruction: false, out uint physical), Is.True);
            Assert.That(physical, Is.EqualTo(0x200 * Page));
        }

        [Test]
        public void InspectCapability_FromTheTableAtDitbase()
        {
            MakeProcessor(Nd500Generation.ND5000);
            _cpu.PSTP = 0;
            _cpu.regs.DITBASE = 0x40000;
            _cpu.UseFlatDitCapabilities = true;
            Write16(0x40000 + 3 * 256 + 64 + 2 * 2, 0x8111);

            Assert.That(_cpu.InspectCapability(3, 2, false, out CpuND500.CapabilitySource source), Is.EqualTo(0x8111));
            Assert.That(source, Is.EqualTo(CpuND500.CapabilitySource.DomainTable));
        }

        [Test]
        public void TryInspectData32_ReadsAcrossAPageBoundary_AndSaysWhenAByteIsNotThere()
        {
            MakeProcessor(Nd500Generation.ND5000);
            WriteTableEntry(PageTableAt, 1, 0x205, readOnly: false);
            Write16(0x201 * Page - 2, 0x1234);
            Write16(0x205 * Page, 0x5678);

            Assert.That(_cpu.TryInspectData32(0x10000000 + Page - 2, out uint value), Is.True);
            Assert.That(value, Is.EqualTo(0x12345678));
            Assert.That(_cpu.TryInspectData32(0x10000000 + 2 * Page - 2, out value), Is.False);
            Assert.That(value, Is.Zero);
        }

        // Without a SINTRAN the processor adds a missing data page when the program touches it. A look
        // from the debugger is not the program.
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void ALookFromTheDebugger_AddsNoPage_ButTheProgramGetsOne(Nd500Generation generation)
        {
            MakeProcessor(generation);
            _cpu.MonitorCallSink = null;
            const uint missing = 0x10000800;   // segment 2, page 1: the table has no page there

            Assert.That(_cpu.TryTranslateForInspection(missing, isInstruction: false, out _), Is.False);
            Assert.That(_cpu.TryTranslateForInspection(missing, isInstruction: false, out _), Is.False, "still not there");
            Assert.That(_cpu.GrowablePagesMapped, Is.Zero);

            Assert.That(_cpu.TranslateVirtualAddress(missing, false, false), Is.Not.Zero, "the program's own access");
            Assert.That(_cpu.GrowablePagesMapped, Is.EqualTo(1));
            Assert.That(_cpu.TryTranslateForInspection(missing, isInstruction: false, out _), Is.True);
        }

        private sealed class NoMonitorCalls : IMonitorCallSink
        {
            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress) => false;
        }
    }
}
