//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Buffers.Binary;
using System.Text;
using RetroCore.Abstractions.Machines;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.CPU.Base;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND500.Helpers.Headers;
using RetroCore.CPU.ND500.Sintran;
using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Machines.Base;
using RetroCore.Machines.ND500;

namespace RetroCore.CPU.ND500.Tests.Commands
{
    /// <summary>The <c>nd500.*</c> commands, typed at the stand-alone ND-500 machine.</summary>
    [TestFixture]
    [NonParallelizable] // the monitor call log level and what an unknown call does are shared by all processors
    public sealed class ND500CommandTests
    {
        private const uint Page = 2048;

        private ND500Machine _machine = null!;
        private CommandDispatcher _dispatcher = null!;
        private CommandContext _ctx = null!;
        private string _folder = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND500Machine(MachineEnvironment.Test);
            Use(_machine);
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreNd500Commands-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            _machine.ReleaseHostResources();
            Directory.Delete(_folder, recursive: true);
        }

        private void Use(object host)
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new ND500CommandModule());
            _dispatcher = new CommandDispatcher(registry);
            _ctx = new CommandContext(host);
            registry.BindContext(_ctx);
        }

        private CpuND500 Cpu => _machine.FindNd500Processor(1)!;

        // Runs a line that must work, and returns what it wrote.
        private string Run(string line)
        {
            _ctx.Clear();
            bool ok = _dispatcher.InvokeText(line, _ctx).Success;
            Assert.That(_ctx.Errors, Is.Empty, line);
            Assert.That(ok, Is.True, line);
            return _ctx.Text;
        }

        // Runs a line that must be refused, and returns the reason.
        private string Refused(string line)
        {
            _ctx.Clear();
            _dispatcher.InvokeText(line, _ctx);
            Assert.That(_ctx.Errors, Is.Not.Empty, line);
            return _ctx.Errors;
        }

        // ── address translation ─────────────────────────────────────────────

        [Test]
        public void Demo_SetsUpThreeDomains_ThatTheProcessorTranslates()
        {
            Run("nd500.mmu.demo");

            Assert.That(Cpu.IsProgramMMUEnabled() && Cpu.IsDataMMUEnabled(), Is.True);
            Cpu.regs.CED = 2;
            Assert.That(Cpu.TryTranslateForInspection((30u << 27) + 5, isInstruction: false, out uint physical), Is.True);
            Assert.That(physical, Is.EqualTo((2 * 256 + 128 + 30) * Page + 5));
            Assert.That(Cpu.TryTranslateForInspection((30u << 27) + 5, isInstruction: true, out physical), Is.True);
            Assert.That(physical, Is.EqualTo((2 * 256 + 30) * Page + 5));
        }

        [Test]
        public void MmuShow_TellsTheStateAndCountsWhatIsSetUp()
        {
            string before = Run("nd500.mmu.show");
            Assert.That(before, Does.Contain("Domains with segments:       0 of 256"));

            Run("nd500.mmu.demo");
            Run("nd500.mmu.set off data");
            string after = Run("nd500.mmu.show");

            Assert.That(after, Does.Contain("Instructions: on"));
            Assert.That(after, Does.Contain("Data:         off"));
            Assert.That(after, Does.Contain("Domains with segments:       3 of 256"));
            // 32 program and 32 data segments in each; the entry of physical page 0 cannot be made.
            Assert.That(after, Does.Contain("Physical segments:           191 of 8192"));
            Assert.That(after, Does.Contain("5 bits segment, 7 bits first table, 9 bits page table, 11 bits byte"));
        }

        [Test]
        public void Translate_ShowsTheSteps_AndTheReasonWhenThereIsNoAddress()
        {
            Run("nd500.mmu.demo");

            string found = Run("nd500.mmu.translate 0x08000010 --domain 1");
            Assert.That(found, Does.Contain("domain 0x1, data, read"));
            Assert.That(found, Does.Contain("physical segment 0x181, WP-"));
            Assert.That(found, Does.Contain("Physical address 0x000C0810"));

            Assert.That(Run("nd500.mmu.translate 0x08000010 --domain 1 --program"), Does.Contain("Physical address 0x00080810"));
            Assert.That(Run("nd500.mmu.translate 0x08000800"), Does.Contain("No physical address: the segment is one page, and the address is beyond it"));
            Assert.That(Run("nd500.mmu.translate 0xF8000000 --program"), Does.Contain("No physical address: the capability is a gate"));
            Assert.That(Run("nd500.mmu.translate 0x0 --domain 9"), Does.Contain("No physical address: the segment is not in the domain"));
        }

        [Test]
        public void Translate_RefusesWhatIsNotANumberOrADomain()
        {
            Assert.That(Refused("nd500.mmu.translate here"), Does.Contain("The address is a number"));
            Assert.That(Refused("nd500.mmu.translate 0 --domain 256"), Does.Contain("The domain is a number from 0 to 0xFF"));
            Assert.That(Refused("nd500.mmu.translate 0 --program --write"), Does.Contain("do not go together"));
        }

        [Test]
        public void Pages_JoinsPagesThatLieSideBySide()
        {
            LoadProgram("PROG", programPages: 3, dataPages: 1);

            string pages = Run("nd500.mmu.pages 1 --program");

            // The loader gives the program and the data of a segment one page table: 4 pages.
            Assert.That(pages, Does.Contain("0x08000000 - 0x08001FFF"));
            Assert.That(pages, Does.Contain("4 pages in memory"));
            Assert.That(pages.Split("  physical 0x").Length - 1, Is.EqualTo(1), pages);
        }

        [Test]
        public void Table_ShowsTheEntriesThatAreInMemory()
        {
            LoadProgram("PROG", programPages: 3, dataPages: 1);
            uint psn = Cpu.InspectCapability((byte)Cpu.regs.CED, 1, true, out _) & 0x1FFFu;
            CpuND500.PhysicalSegmentTableEntry entry = Cpu.InspectSegmentEntry((int)psn, out _);
            Assert.That(entry.IndexMode, Is.EqualTo(CpuND500.PS_ASI));
            Cpu.InspectPageTableEntry(entry.PhysicalPFN * Page + 2u * (uint)Cpu.TableEntryBytes, out uint raw);

            string table = Run($"nd500.mmu.table 0x{psn:X} 2 2");

            Assert.That(raw, Is.Not.Zero);
            Assert.That(table, Does.Contain($"0x2  0x{raw:X8}  physical page 0x{raw & 0x3FFFFFFF:X}"));
            Assert.That(_ctx.Lines, Has.Count.EqualTo(3));
        }

        [Test]
        public void Table_RefusesASegmentWithoutOne()
        {
            Run("nd500.mmu.demo");

            Assert.That(Refused("nd500.mmu.table 5"), Does.Contain("has no page table: one page"));
            Assert.That(Refused("nd500.mmu.table 0x1000"), Does.Contain("There is no physical segment"));
            Assert.That(Refused("nd500.mmu.table 0x2000"), Does.Contain("The physical segment is a number"));
        }

        [Test]
        public void Segments_And_Segment_TellWhichDomainUsesThem()
        {
            Run("nd500.mmu.demo");

            string all = Run("nd500.mmu.segments");
            Assert.That(all, Does.Contain("0x181  physical page 0x181, one page, domain 0x1, data segment 0x1"));
            Assert.That(all, Does.Contain("191 of 8192 physical segments are set up"));

            string one = Run("nd500.mmu.segment 0x181");
            Assert.That(one, Does.Contain("The page is physical page 0x181, address 0x000C0800"));
            Assert.That(one, Does.Contain("domain 0x1, data segment 0x1, WP-"));
            Assert.That(Run("nd500.mmu.segment 0x1000"), Does.Contain("is not set up"));
        }

        [Test]
        public void Capabilities_OfOneDomainAndOfAll()
        {
            Run("nd500.mmu.demo");

            string one = Run("nd500.capability.show 2");
            Assert.That(one, Does.Contain("gate to domain 0, segment 0x1"));
            Assert.That(one, Does.Contain("32 program and 32 data segments"));
            Assert.That(Run("nd500.capability.show 0"), Does.Contain("on the other machine (ND-100)"));
            Assert.That(Run("nd500.capability.list"), Does.Contain("3 domains with 96 segments"));
        }

        [Test]
        public void MmuSet_SwitchesEachPart_AndRefusesOtherWords()
        {
            Run("nd500.mmu.set on");
            Assert.That(Cpu.IsProgramMMUEnabled() && Cpu.IsDataMMUEnabled(), Is.True);
            Run("nd500.mmu.set off program");
            Assert.That(Cpu.IsProgramMMUEnabled(), Is.False);
            Assert.That(Cpu.IsDataMMUEnabled(), Is.True);

            Refused("nd500.mmu.set maybe");
            Refused("nd500.mmu.set on stack");
            Assert.That(Cpu.IsDataMMUEnabled(), Is.True);
        }

        // ── domains and memory ──────────────────────────────────────────────

        [Test]
        public void DomainLoad_PutsTheProgramIn_AndTheMachineRunsIt()
        {
            _machine.Run(10);
            Assert.That(_machine.RunState, Is.EqualTo(MachineRunState.Halted), "there is no program yet");

            string loaded = LoadProgram("PROG", programPages: 1, dataPages: 2);

            Assert.That(loaded, Does.Contain("Loaded PROG into domain 0x1"));
            Assert.That(Cpu.regs.PC, Is.EqualTo(0x08000004));
            Assert.That(_machine.IsDomLoaded, Is.True);
            Assert.That(_machine.RunState, Is.EqualTo(MachineRunState.Stopped));
            _machine.Run(1);
            Assert.That(Cpu.regs.PC, Is.EqualTo(0x08000005u), "one instruction ran");

            string list = Run("nd500.domain.list");
            Assert.That(list, Does.Contain("PROG"));
            Assert.That(list, Does.Contain("executing"));
            string shown = Run("nd500.domain.show 1");
            Assert.That(shown, Does.Contain("Entry point:        0x08000004"));
            Assert.That(shown, Does.Contain("3 pages, program and data"));
        }

        [Test]
        public void DomainLoad_Again_TakesTheSameDomain_AndNoStartLeavesTheExecutingOne()
        {
            LoadProgram("PROG", 1, 1);
            Assert.That(LoadProgram("PROG", 1, 1), Does.Contain("is loaded in domain 0x1 already"));

            string second = LoadProgram("OTHER", 1, 1, " --no-start");
            Assert.That(second, Does.Contain("Loaded OTHER into domain 0x2"));
            Assert.That(Cpu.regs.CED, Is.EqualTo(1));

            Run("nd500.domain.switch 2");
            Assert.That(Cpu.regs.CED, Is.EqualTo(2));
            Run("nd500.domain.switch 1");
            Assert.That(Run("nd500.domain.unload 2"), Does.Contain("OTHER is out of domain 0x2"));
            Assert.That(Run("nd500.domain.list"), Does.Not.Contain("OTHER"));
        }

        [Test]
        public void DomainLoad_WithALinkedSegmentThatIsMissing_DoesNotStartIt()
        {
            string file = WriteDomainFile("LINKED", 1, 1, linkedName: "RUNTIME");

            string text = Run("nd500.domain.load " + file);

            Assert.That(text, Does.Contain("RUNTIME.seg"));
            Assert.That(text, Does.Contain("Not started"));
            Assert.That(_machine.IsDomLoaded, Is.False);
        }

        /// <summary>
        /// The debugger's load of a program refuses the same file with the reason, before it takes out the program
        /// that is there.
        /// </summary>
        [Test]
        public void ProgramLoad_WithALinkedSegmentThatIsMissing_IsRefused()
        {
            Assert.That(_machine.LoadProgramFile(WriteDomainFile("PROG", 1, 1, linkedName: null), false), Is.True);
            string file = WriteDomainFile("LINKED", 1, 1, linkedName: "RUNTIME");

            Assert.That(((IProgramLoadable)_machine).TryLoadProgramFile(file, false, out string problem), Is.False);

            Assert.That(problem, Does.Contain("segment 2 (octal)").And.Contain("RUNTIME.seg"));
            Assert.That(Cpu.GetLoadedDomains()[1].DomainName, Is.EqualTo("PROG"));
        }

        /// <summary>
        /// The debugger has the names of the domain that executes: they change with every switch.
        /// </summary>
        [Test]
        public void DomainSwitch_GivesTheDebuggerTheNamesOfThatDomain()
        {
            string first = WriteDomainFile("FIRST", 1, 1, linkedName: null);
            File.WriteAllText(Path.ChangeExtension(first, ".map"), "FUNC:START1 -> 0x08000004\n");
            string second = WriteDomainFile("SECOND", 1, 1, linkedName: null);
            File.WriteAllText(Path.ChangeExtension(second, ".map"), "FUNC:START2 -> 0x08000004\n");

            Run("nd500.domain.load " + first);
            Assert.That(Cpu.SymbolProvider!.TryResolveName("START1", out _), Is.True);
            Run("nd500.domain.load " + second);
            Assert.That(Cpu.SymbolProvider!.TryResolveName("START2", out _), Is.True);
            Run("nd500.domain.switch 1");
            Assert.That(Cpu.SymbolProvider!.TryResolveName("START1", out _), Is.True);
            Assert.That(Cpu.SymbolProvider!.TryResolveName("START2", out _), Is.False);
        }

        [Test]
        public void DomainCommands_RefuseWhatIsNotThere()
        {
            Assert.That(Refused("nd500.domain.load " + Path.Combine(_folder, "no.dom")), Does.Contain("File not found"));
            string notADomain = Path.Combine(_folder, "zero.dom");
            File.WriteAllBytes(notADomain, new byte[8192]);
            Assert.That(Refused("nd500.domain.load " + notADomain), Does.Contain("not an ND-500 DOMAIN file"));
            Assert.That(Refused("nd500.domain.switch 7"), Does.Contain("no program in domain 0x7"));
            Assert.That(Refused("nd500.domain.unload 7"), Does.Contain("no program in domain 0x7"));
            Assert.That(Refused("nd500.domain.show 7"), Does.Contain("no program in domain 0x7"));
        }

        [Test]
        public void DomainTable_ShowsTheTrapHandlersOfTheExecutingDomain()
        {
            Assert.That(Run("nd500.domain.table"), Does.Contain("No trap handlers: register THA is 0"));

            Cpu.regs.THA = 0x2000;
            Write32(0x2000 + 4 * 9, 0x08000100);
            Write32(0x2000 + 4 * 38, 0x08000200);

            string text = Run("nd500.domain.table");
            Assert.That(text, Does.Contain("0x08000100  integer overflow"));
            Assert.That(text, Does.Contain("0x08000200  page fault"));
            Assert.That(text.Split("  Trap ").Length - 1, Is.EqualTo(2), text);
            Assert.That(Run("nd500.domain.table 3"), Does.Not.Contain("Trap handlers"));
        }

        [Test]
        public void MemoryMap_OfADomainAndOfPhysicalMemory()
        {
            LoadProgram("PROG", 3, 2);

            string map = Run("nd500.memory.map");
            Assert.That(map, Does.Contain("Segment 0x1, program"));
            Assert.That(map, Does.Contain("Segment 0x1, data"));
            Assert.That(map, Does.Contain("5 pages in memory"), "program and data in one page table");
            Assert.That(map, Does.Contain("2 pages in memory"));

            string physical = Run("nd500.memory.map --physical");
            Assert.That(physical, Does.Contain("All:       8192"));
            Assert.That(physical, Does.Contain("PROG"));
            string pieces = Run("nd500.memory.map --physical --detail");
            Assert.That(pieces, Does.Contain("domain 0x1, segment 0x1"));
            Assert.That(pieces, Does.Contain("- 0x00FFFFFF"), "the last piece ends at the end of memory");

            Refused("nd500.memory.map --detail");
            Refused("nd500.memory.map 1 --physical");
        }

        [Test]
        public void SegmentsLoad_PutsAProgramAndADataFileIn()
        {
            string program = Path.Combine(_folder, "k.pseg");
            string data = Path.Combine(_folder, "k.dseg");
            File.WriteAllBytes(program, new byte[] { 0x11, 0x22, 0x33, 0x44 });
            File.WriteAllBytes(data, new byte[] { 0x55, 0x66, 0x77, 0x88 });

            Assert.That(Run($"nd500.segments.load {program} {data}"), Does.Contain("Loaded into domain 0,"));

            Assert.That(_machine.IsDomLoaded, Is.True);
            Assert.That(Cpu.TryInspectData32(0, out uint value), Is.True);
            Assert.That(value, Is.EqualTo(0x55667788));
            Assert.That(Refused($"nd500.segments.load {program} {data}x"), Does.Contain("File not found"));
        }

        [Test]
        public void AoutLoad_RefusesAFileThatIsNotOne()
        {
            string file = Path.Combine(_folder, "a.out");
            File.WriteAllBytes(file, new byte[64]);

            Assert.That(Refused("nd500.aout.load " + file), Does.Contain("is not an ND-500 a.out file"));
            Assert.That(Refused("nd500.aout.load " + file + " --show x"), Does.Contain("--show takes the letters"));
        }

        /// <summary>
        /// What the linker writes: a demand paged program (0413) has its text at 2048 and the high byte
        /// first; a file that is not paged has it right after the header; early linker builds wrote the
        /// low byte first.
        /// </summary>
        [TestCase(0x010Bu, 2048, false)]
        [TestCase(0x0109u, 32, false)]
        [TestCase(0x0109u, 32, true)]
        public void AoutLoad_ReadsWhatTheLinkerWrites(uint kind, int textAt, bool lowByteFirst)
        {
            string file = Path.Combine(_folder, "prog.out");
            File.WriteAllBytes(file, MakeAout(kind, textAt, lowByteFirst));

            string text = Run("nd500.aout.load " + file + " --show dr");

            Assert.That(text, Does.Contain("2 symbols"));
            Assert.That(_machine.Bus.ReadMemory(0), Is.EqualTo(0x0C), "first byte of the text");
            Assert.That(_machine.Bus.ReadMemory(7), Is.EqualTo(0x06), "last byte of the text");
            Assert.That(_machine.Bus.ReadMemory(8), Is.EqualTo(0x12), "first byte of the data");
            Assert.That(_machine.Bus.ReadMemory(11), Is.EqualTo(0x78), "last byte of the data");
            Assert.That(Cpu.GetSymbols(4, SymbolType.Text), Does.Contain("_start"));
            Assert.That(Cpu.GetSymbols(8, SymbolType.Data), Does.Contain("_val"), "a data symbol counts from the start of the data");
        }

        // 8 bytes of text, 4 of data, one relocation of the text, two symbols and their names.
        private static byte[] MakeAout(uint kind, int textAt, bool lowByteFirst)
        {
            using MemoryStream file = new MemoryStream();
            void Word(uint value)
            {
                Span<byte> bytes = stackalloc byte[4];
                if (lowByteFirst) BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
                else BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
                file.Write(bytes);
            }
            void Symbol(uint name, byte type, uint value)
            {
                Word(name);
                file.Write([type, 0, 0, 0]);
                Word(value);
            }

            Word(kind);
            Word(8);    // text
            Word(4);    // data
            Word(0);    // zeroed data
            Word(24);   // symbols
            Word(4);    // entry point
            Word(8);    // relocations of the text
            Word(0);    // relocations of the data
            while (file.Length < textAt) file.WriteByte(0);
            file.Write([0x0C, 0xC4, 0x00, 0x00, 0x00, 0x00, 0x1A, 0x06]);
            file.Write([0x12, 0x34, 0x56, 0x78]);
            Word(2);
            Word(lowByteFirst ? 0x04000006u : 0x00000640u);   // the data segment, 4 bytes
            Symbol(4, 0x05, 4);    // _start, text
            Symbol(11, 0x06, 0);   // _val, data
            Word(16);
            file.Write("_start\0_val\0"u8);
            return file.ToArray();
        }

        // ── stack and heap ──────────────────────────────────────────────────

        [Test]
        public void StackFrame_ShowsTheFrameAtRegisterB()
        {
            Assert.That(Run("nd500.stack.frame"), Does.Contain("No stack frame"));

            Cpu.regs.B = 0x3000;
            Write32(0x3000, 0x2F00);
            Write32(0x3004, 0x08000123);
            Write32(0x3008, 0x3040);
            Write32(0x300C, 0x42);
            Write32(0x3010, 2);
            Write32(0x3014, 0x5000);
            Write32(0x3018, 0x5004);

            string text = Run("nd500.stack.frame");
            Assert.That(text, Does.Contain("PREVB, frame before:    0x00002F00"));
            Assert.That(text, Does.Contain("RETA, return address:   0x08000123"));
            Assert.That(text, Does.Contain("SP, next free place:    0x00003040"));
            Assert.That(text, Does.Contain("N, number of arguments: 0x2"));
            Assert.That(text, Does.Contain("Argument 2  at:         0x00005004"));
        }

        [Test]
        public void StackFrame_InASegmentThatIsNotThere_SaysSo()
        {
            Run("nd500.mmu.demo");
            Cpu.regs.B = 0x08000800;   // beyond the one page of segment 1

            Assert.That(Refused("nd500.stack.frame"), Does.Contain("0x08000800 is not in memory"));
        }

        [Test]
        public void Heap_ShowsTheFreeBlocksOfEachSize()
        {
            Assert.That(Run("nd500.heap.show"), Does.Contain("No heap"));

            Cpu.regs.TOS = 0x4000;
            Write32(0x4000, 3);            // MAXL
            Write32(0x4004, 0x6000);       // STAH
            Write32(0x4008, 0x6100);       // ENDH
            Write32(0x400C + 4 * 2, 0x6010);
            Write32(0x6010, 0x6020);
            Write32(0x400C + 4 * 3, 0x6040);
            Write32(0x6040, 0x6040);       // a chain that bites its own tail

            string text = Run("nd500.heap.show");
            Assert.That(text, Does.Contain("MAXL, largest block: 2^3 words"));
            Assert.That(text, Does.Contain("0x00006100, 256 bytes"));
            Assert.That(text, Does.Contain("Free, 4 words: 2 blocks, first at 0x00006010"));
            Assert.That(text, Does.Contain("Free, 8 words: more than 100 blocks"));
        }

        // ── the emulated SINTRAN ────────────────────────────────────────────

        [Test]
        public void MonCommands_ShowAndSet()
        {
            MonLogLevel level = SintranEmulation.LogLevel;
            MonUnimplBehavior unknown = SintranEmulation.UnimplBehavior;
            MonUnimplBehavior unfinished = SintranEmulation.InProgressBehavior;
            try
            {
                Run("nd500.mon.log warn");
                Assert.That(SintranEmulation.LogLevel, Is.EqualTo(MonLogLevel.Warn));
                Refused("nd500.mon.log loud");
                Refused("nd500.mon.log 3");
                Assert.That(SintranEmulation.LogLevel, Is.EqualTo(MonLogLevel.Warn));

                Run("nd500.mon.break halt");
                Run("nd500.mon.break continue --in-progress");
                Assert.That(SintranEmulation.UnimplBehavior, Is.EqualTo(MonUnimplBehavior.Halt));
                Assert.That(SintranEmulation.InProgressBehavior, Is.EqualTo(MonUnimplBehavior.Continue));
                string status = Run("nd500.mon.status");
                Assert.That(status, Does.Contain("At a call that is not there: halt"));
                Assert.That(status, Does.Contain("At a call that is not finished: continue"));
                Refused("nd500.mon.break stop");
            }
            finally
            {
                SintranEmulation.LogLevel = level;
                SintranEmulation.UnimplBehavior = unknown;
                SintranEmulation.InProgressBehavior = unfinished;
            }
        }

        [Test]
        public void MonInfo_ByOctalNumberDecimalNumberAndName()
        {
            string octal = Run("nd500.mon.info 1B");
            Assert.That(octal, Does.Contain("INBT").IgnoreCase.Or.Contain("InByte"));
            Assert.That(Run("nd500.mon.info 1"), Is.EqualTo(octal));
            // 10 octal is 8 decimal: the B makes the difference.
            Assert.That(Run("nd500.mon.info 12B"), Is.EqualTo(Run("nd500.mon.info 10")));
            Assert.That(Refused("nd500.mon.info nosuchcall"), Does.Contain("There is no monitor call"));
            Assert.That(Run("nd500.mon.list validated"), Is.Not.Empty);
            Refused("nd500.mon.list some");
        }

        [Test]
        public void FileAndUserCommands()
        {
            // The emulated SINTRAN opens the terminal's scratch file, 100B, by itself.
            string files = Run("nd500.file.list");
            Assert.That(files, Does.Contain("100B  random read and write, at byte 0 of 0, scratch"));
            Assert.That(files, Does.Contain("1 file open"));
            Assert.That(Run("nd500.file.show 100B"), Does.Contain("SCRATCH64.DATA"));
            Assert.That(Run("nd500.file.show 64"), Is.EqualTo(Run("nd500.file.show 100B")));
            Assert.That(Refused("nd500.file.show 101B"), Does.Contain("File 101B is not open"));
            Assert.That(Refused("nd500.file.show 5"), Does.Contain("A file number is 100B to 177B"));

            string user = Cpu.SintranEmulation!.CurrentUser;
            try
            {
                Assert.That(Run("nd500.user.set ronny"), Does.Contain("User RONNY"));
                Assert.That(Cpu.SintranEmulation.CurrentUser, Is.EqualTo("RONNY"));
                Assert.That(Run("nd500.user.show"), Does.Contain("User RONNY"));
            }
            finally
            {
                Cpu.SintranEmulation.CurrentUser = user;
            }
        }

        // ── the SINTRAN command line ────────────────────────────────────────

        // Everything the machine's console wrote. The session writes from its own thread.
        private sealed class ConsoleText
        {
            private const int LongestWaitMs = 20_000;   // only to end a test that would hang

            private readonly StringBuilder _text = new StringBuilder();
            private int _read;

            public ConsoleText(ND500Machine machine) => machine.OperatorConsole.OnByteOutput += Add;

            private void Add(byte value)
            {
                lock (_text)
                {
                    _text.Append((char)value);
                    Monitor.PulseAll(_text);
                }
            }

            // Waits for a text after the one that was waited for before.
            public void WaitFor(string wanted)
            {
                long end = Environment.TickCount64 + LongestWaitMs;
                lock (_text)
                {
                    while (true)
                    {
                        int at = _text.ToString().IndexOf(wanted, _read, StringComparison.Ordinal);
                        if (at >= 0)
                        {
                            _read = at + wanted.Length;
                            return;
                        }

                        long left = end - Environment.TickCount64;
                        if (left <= 0 || !Monitor.Wait(_text, (int)left)) Assert.Fail("'" + wanted + "' did not come. The console has: " + _text);
                    }
                }
            }
        }

        private void Type(string text)
        {
            for (int i = 0; i < text.Length; i++) _machine.SerialDataOutput(text[i]);
        }

        [Test]
        public void Shell_OnTheConsole_AnswersAndRunsAProgramByName_AndExitGivesTheProcessorBack()
        {
            ConsoleText console = new ConsoleText(_machine);
            Directory.CreateDirectory(Path.Combine(_folder, "SYSTEM"));
            byte[] program = File.ReadAllBytes(WriteDomainFile("CRASH", 1, 1, linkedName: null));
            program[4096 + 4] = 0;                                  // no such instruction: the program ends there
            File.WriteAllBytes(Path.Combine(_folder, "SYSTEM", "CRASH.DOM"), program);

            Assert.That(Run("nd500.shell.serve --root " + _folder), Does.Contain("on the machine's console"));
            console.WaitFor("@");
            Assert.That(_machine.Run(1000), Is.Zero, "the session has the processor");
            Assert.That(Refused("nd500.shell.serve"), Does.Contain("is on already"));
            Assert.That(Refused("nd500.mmu.set on"), Does.Contain("Type EXIT there first"));

            Type("LOGIN SYSTEM\r");
            console.WaitFor("logged in");
            console.WaitFor("@");
            Type("NOSUX\bCH\r");
            console.WaitFor("NO SUCH COMMAND OR DOMAIN");
            console.WaitFor("@");
            Type("CRASH\r");
            console.WaitFor("PROGRAM STOPPED");
            console.WaitFor("@");
            // Again: the crash of the first run does not keep the next program from running.
            Type("CRASH\r");
            console.WaitFor("PROGRAM STOPPED - IIC - ");
            console.WaitFor("@");
            Type("EXIT\r");

            Assert.That(SpinWait.SpinUntil(() => !_machine.ShellSessionRunning, 20_000), Is.True);
            Run("nd500.mmu.set on");
        }

        [Test]
        public void Shell_IsEndedByAReset_AlsoWhileAProgramRuns()
        {
            ConsoleText console = new ConsoleText(_machine);
            Directory.CreateDirectory(Path.Combine(_folder, "SYSTEM"));
            byte[] program = File.ReadAllBytes(WriteDomainFile("LOOP", 1, 1, linkedName: null));
            program[4096 + 4] = 0xC0;                               // GO to itself
            program[4096 + 5] = 0;
            File.WriteAllBytes(Path.Combine(_folder, "SYSTEM", "LOOP.DOM"), program);
            Run("nd500.shell.serve --root " + _folder);
            console.WaitFor("@");
            Type("LOGIN SYSTEM\r");
            console.WaitFor("logged in");
            console.WaitFor("@");
            Type("LOOP\r");
            Assert.That(SpinWait.SpinUntil(() => Cpu.regs.PC == 0x08000004, 20_000), Is.True, "the program runs");

            _machine.Reset();

            Assert.That(_machine.ShellSessionRunning, Is.False);
            Assert.That(Cpu.StopMode & StopMode.HALT, Is.EqualTo(StopMode.HALT));
        }

        [Test]
        public void Shell_OnAPort_AnswersATelnetClient_AndThePortIsFreeWhenTheMachineIsLetGo()
        {
            System.Net.Sockets.TcpListener probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            probe.Start();
            int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            Assert.That(Run("nd500.shell.serve --port " + port), Does.Contain("telnet localhost " + port));
            using (System.Net.Sockets.TcpClient client = new System.Net.Sockets.TcpClient("127.0.0.1", port))
            {
                System.Net.Sockets.NetworkStream stream = client.GetStream();
                stream.ReadTimeout = 20_000;
                int value = stream.ReadByte();
                while (value != '@') value = stream.ReadByte();   // past the telnet negotiation; a timeout throws
            }

            _machine.ReleaseHostResources();

            Assert.That(_machine.ShellSessionRunning, Is.False);
            using System.Net.Sockets.TcpClient late = new System.Net.Sockets.TcpClient();
            Assert.Throws<System.Net.Sockets.SocketException>(() => late.Connect("127.0.0.1", port));
        }

        [Test]
        public void Shell_RefusesAWrongPortAndAFolderThatIsNotThere()
        {
            Refused("nd500.shell.serve --port 70000");
            Assert.That(Refused("nd500.shell.serve --root " + Path.Combine(_folder, "none")), Does.Contain("Folder not found"));
            Assert.That(_machine.ShellSessionRunning, Is.False);
        }

        // ── which processor, and whose ──────────────────────────────────────

        [Test]
        public void CpuOption_ChoosesTheProcessor()
        {
            CpuND500 second = new CpuND500(new Registers(), TestMemory.Create(1024 * 1024));
            CpuND500 fourth = new CpuND500(new Registers(), TestMemory.Create(1024 * 1024));
            second.regs.CED = 2;
            fourth.regs.CED = 4;
            Use(new GuestHost(second, fourth));

            Assert.That(Run("nd500.mmu.show"), Does.Contain("executing domain:       0x2"), "the first there is");
            Assert.That(Run("nd500.mmu.show --cpu 4"), Does.Contain("executing domain:       0x4"));
            Assert.That(Refused("nd500.mmu.show --cpu 1"), Does.Contain("There is no ND-500 or ND-5000 processor 1"));
            Assert.That(Refused("nd500.mmu.show --cpu 5"), Does.Contain("1 to 4"));

            Use(new GuestHost(null, null));
            Assert.That(Refused("nd500.mmu.show"), Does.Contain("There is no ND-500 or ND-5000 processor"));
        }

        [TestCase("nd500.mmu.set on")]
        [TestCase("nd500.mmu.demo")]
        [TestCase("nd500.domain.switch 1")]
        [TestCase("nd500.domain.unload 1")]
        [TestCase("nd500.domain.load x.dom")]
        [TestCase("nd500.segments.load a b")]
        [TestCase("nd500.aout.load a")]
        [TestCase("nd500.mon.status")]
        [TestCase("nd500.file.list")]
        [TestCase("nd500.user.set SYSTEM")]
        [TestCase("nd500.shell.serve")]
        public void ACommandThatChangesWhatRuns_IsRefusedWhenSintranDecides(string line)
        {
            CpuND500 cpu = new CpuND500(new Registers(), TestMemory.Create(1024 * 1024));
            Use(new GuestHost(cpu, null));

            Assert.That(Refused(line), Does.Contain("SINTRAN on the ND-100"));
            Assert.That(cpu.IsDataMMUEnabled(), Is.False);
        }

        // ── helpers ─────────────────────────────────────────────────────────

        private void Write32(uint address, uint value)
        {
            for (uint i = 0; i < 4; i++) _machine.Bus.WriteMemory(address + i, (byte)(value >> (24 - 8 * (int)i)));
        }

        private string LoadProgram(string name, int programPages, int dataPages, string options = "")
        {
            string file = WriteDomainFile(name, programPages, dataPages, linkedName: null);
            return Run("nd500.domain.load " + file + options);
        }

        // A domain file with one segment, number 1, of program and data. The offsets are those of
        // DOMHeader, CommonPart and SegmentDescriptor, which name the manual's octal ones.
        private string WriteDomainFile(string name, int programPages, int dataPages, string? linkedName)
        {
            int programBytes = programPages * (int)Page;
            int dataBytes = dataPages * (int)Page;
            byte[] file = new byte[4096 + programBytes + dataBytes];
            Array.Fill(file, (byte)3, 4096, programBytes);       // NOOP, one byte
            file[6] = 0x10;                                       // a domain file
            Put32(file, 0xD8, 0x08000004);                        // STADDR
            int descriptor = 0x254 + 56;                          // segment 1
            Put32(file, descriptor, 4096);
            Put32(file, descriptor + 4, (uint)programBytes);
            Put32(file, descriptor + 8, (uint)SegmentAttribute.SegmentUsed);
            Put32(file, descriptor + 28, (uint)(4096 + programBytes));
            Put32(file, descriptor + 32, (uint)dataBytes);
            Put32(file, descriptor + 36, (uint)SegmentAttribute.SegmentUsed);
            if (linkedName != null)
            {
                // The name lies in the name pool; the descriptor has its first index and the one after its last.
                const int NameAt = 12;
                Encoding.ASCII.GetBytes(linkedName).CopyTo(file, (int)HelperBase.NAME_POOL_START_DOM + NameAt);
                int linked = 0x254 + 2 * 56;                      // segment 2, its program in another file
                Put32(file, linked + 8, (uint)SegmentAttribute.LinkedSegment);
                Put32(file, linked + 24, ((uint)NameAt << 16) | (uint)(NameAt + linkedName.Length));
            }

            string path = Path.Combine(_folder, name + ".dom");
            File.WriteAllBytes(path, file);
            return path;
        }

        private static void Put32(byte[] file, int at, uint value)
        {
            file[at] = (byte)(value >> 24);
            file[at + 1] = (byte)(value >> 16);
            file[at + 2] = (byte)(value >> 8);
            file[at + 3] = (byte)value;
        }

        // Processors 2 and 4 behind an ND-100.
        private sealed class GuestHost : INd500ProcessorHost
        {
            private readonly CpuND500? _second;
            private readonly CpuND500? _fourth;

            public GuestHost(CpuND500? second, CpuND500? fourth)
            {
                _second = second;
                _fourth = fourth;
            }

            public bool ProcessorsBelongToGuestSystem => true;

            public CpuND500? FindNd500Processor(int number) => number == 2 ? _second : number == 4 ? _fourth : null;
        }

        private sealed class CommandContext : ICommandContext, ICommandOutputSink
        {
            private readonly StringBuilder _errors = new StringBuilder();

            public CommandContext(object host) => Host = host;

            public event ContextChanged? HostChanged;

            public object? Host { get; }

            public ICommandOutputSink Output => this;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NoServices();

            public bool IsOnMachineThread => true;

            public List<string> Lines { get; } = new List<string>();

            public string Text => string.Join("\n", Lines);

            public string Errors => _errors.ToString();

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                action();
                _ = HostChanged;
            }

            public void Clear()
            {
                Lines.Clear();
                _errors.Clear();
            }

            public void WriteText(string text) => Lines.Add(text);

            public void WriteLine(string line) => Lines.Add(line);

            public void WriteError(string message) => _errors.AppendLine(message);

            // None of these commands writes a table, a tree or a progress bar.
            public void WriteTable(ITableModel table) => throw new NotSupportedException();

            public void WriteTree(ITreeModel tree) => throw new NotSupportedException();

            public void WriteProgress(IProgressModel progress) => throw new NotSupportedException();

            private sealed class NoServices : IServiceProvider
            {
                public object? GetService(Type serviceType) => null;
            }
        }
    }
}
