//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System.Buffers.Binary;
using System.Text;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;
using RetroCore.Machines.ND500;
using RetroCore.Machines.ND500.ProgramFiles;
using RetroCore.Testing;

namespace RetroCore.CPU.ND500.Tests.Commands
{
    /// <summary>
    /// ND-500 domain files for the debugger: their names, their source lines, and a launch of one.
    /// </summary>
    /// <remarks>
    /// <c>Nd500Programs/SUM.DOM</c> was made from <c>SUM.PLNC</c> with <c>planc -g</c>, <c>nd500-as</c> and
    /// <c>ndlink --compress -m SUM.map</c>: the program adds 0, 1 and 2 into the variable TOTAL. The addresses expected here
    /// are those of the linker's map.
    /// </remarks>
    [TestFixture]
    public sealed class ND500ProgramFileTests
    {
        private const uint Add = 0x08000004;
        private const uint AddReturns = 0x08000010; // line 8
        private const uint Total = 0x08000198;

        private string _folder = null!;
        private ND500Machine _machine = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND500Machine(MachineEnvironment.Test);
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreNd500Program-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            _machine.ReleaseHostResources();
            Directory.Delete(_folder, recursive: true);
        }

        private static string Sample(string name) => TestDataFiles.Require("Nd500Programs", name);

        private CpuND500 Cpu => _machine.FindNd500Processor(1)!;

        /// <summary>
        /// The domain file alone gives the name that the program exports, and no source lines.
        /// </summary>
        [Test]
        public void Names_AreInTheDomainFile()
        {
            string alone = Path.Combine(_folder, "ALONE.DOM");
            File.Copy(Sample("SUM.DOM"), alone);
            ISymbolProvider symbols = Nd500DomainSymbols.Read(alone)!;
            Assert.That(symbols.TryResolveName("ADD", out SymbolEntry add), Is.True);
            Assert.That(add.Address, Is.EqualTo(Add));
            Assert.That(symbols.EnumerateSourceFiles(), Is.Empty);
        }

        /// <summary>
        /// The map beside it adds the lines and the names that are not exported. Variables stay out: TOTAL has an
        /// address in the data space.
        /// </summary>
        [Test]
        public void Lines_AreInTheMapBesideIt()
        {
            ISymbolProvider symbols = Nd500DomainSymbols.Read(Sample("SUM.DOM"))!;
            Assert.That(symbols.TryResolveName("MAIN", out SymbolEntry main), Is.True);
            Assert.That(main.Address, Is.EqualTo(0x08000011u));
            Assert.That(symbols.TryResolveName("TOTAL", out _), Is.False);
            Assert.That(symbols.TryGetSourceLine(0x08000012, out ReadOnlySpan<char> file, out int line), Is.True);
            Assert.That(line, Is.EqualTo(12));
            Assert.That(file.ToString(), Is.EqualTo(Sample("SUM.PLNC")));
        }

        /// <summary>
        /// The table of an older linker: entries filled up to a whole word, more bytes after its end, a name of
        /// data, a name nothing defines, and a name with other bytes in it.
        /// </summary>
        [Test]
        public void Names_OfAnOlderLinker()
        {
            byte[] table = new byte[200];
            int at = 0;
            at = Entry(table, at, "FILOPEN", 0x10, 0x08002E27);
            at = Entry(table, at, "ERRORS", 0x16, 0x08007970);
            at = Entry(table, at, "WAITS", 0x11, 0x08000100);
            at = Entry(table, at, "USER_IN\u0018\u0001", 0x10, 0x08000004);
            Array.Fill<byte>(table, 0x55, at + 4, 20);
            string path = Path.Combine(_folder, "OLD.DOM");
            byte[] file = new byte[4096 + at + 24];
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0xD0), 4096);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0xD4), (uint)(at + 24));
            table.AsSpan(0, at + 24).CopyTo(file.AsSpan(4096));
            File.WriteAllBytes(path, file);

            ISymbolProvider symbols = Nd500DomainSymbols.Read(path)!;
            Assert.That(symbols.TryResolveName("FILOPEN", out SymbolEntry open), Is.True);
            Assert.That(open.Address, Is.EqualTo(0x08002E27u));
            Assert.That(symbols.TryResolveName("USER_IN", out SymbolEntry damaged), Is.True);
            Assert.That(damaged.Address, Is.EqualTo(0x08000004u));
            Assert.That(symbols.TryResolveName("ERRORS", out _), Is.False, "data");
            Assert.That(symbols.TryResolveName("WAITS", out _), Is.False, "nothing defines it");
        }

        private static int Entry(byte[] table, int at, string name, byte flags, uint value)
        {
            int next = (at + 18 + name.Length + 3) & ~3;
            BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(at), 0x48000000u + 4096 + (uint)next);
            table[at + 4] = (byte)name.Length;
            table[at + 7] = flags;
            BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(at + 8), value);
            Encoding.Latin1.GetBytes(name).CopyTo(table, at + 18);
            return next;
        }

        /// <summary>
        /// The debugger launches the program, stops on a named line, shows that line for the frame, and the program
        /// goes on to its end with the right sum.
        /// </summary>
        [Test]
        public void Launch_StopsOnASourceLine_AndRunsToTheEnd()
        {
            using DapDebugSession session = new DapDebugSession();
            session.Attach(_machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();

            DapResponse answer = client.SendRequest(DapCommands.Launch, new LaunchRequest { Program = Sample("SUM.DOM"), StopOnEntry = true });
            Assert.That(answer.Success, Is.True, answer.Message);
            answer = client.SendRequest(DapCommands.SetBreakpoints, new SetBreakpointsRequest
            {
                Source = new Source { Path = Sample("SUM.PLNC") },
                Breakpoints = new List<SourceBreakpoint> { new SourceBreakpoint { Line = 8 } },
            });
            SetBreakpointsResponseBody set = DapClient.DeserializeBody<SetBreakpointsResponseBody>(answer);
            Assert.That(set.Breakpoints[0].Verified, Is.True, set.Breakpoints[0].Message);

            for (int round = 0; round < 3; round++)
            {
                client.Continue();
                _machine.Run(2000);
                Assert.That(Cpu.regs.PC, Is.EqualTo(AddReturns), "round " + round);
            }

            StackFrame frame = client.StackTrace(1).StackFrames[0];
            Assert.That(frame.Line, Is.EqualTo(8));
            Assert.That(frame.Source!.Path, Is.EqualTo(Sample("SUM.PLNC")));
            Assert.That(frame.Name, Does.Contain("ADD"));

            client.Continue();
            _machine.Run(2000);
            Assert.That(Cpu.regs.PC, Is.Not.EqualTo(AddReturns));
            Assert.That(ReadData(Total), Is.EqualTo(3u), "TOTAL");
        }

        private uint ReadData(uint address)
        {
            Assert.That(Cpu.TryTranslateDataForInspection(address, out uint physical), Is.True, "the address is in the program's data");
            uint value = 0;
            for (uint i = 0; i < 4; i++) value = (value << 8) | Cpu.Bus.ReadMemory(physical + i);
            return value;
        }

        /// <summary>
        /// A second launch takes the place of the first, also in memory, and brings its own names.
        /// </summary>
        [Test]
        public void ASecondLaunch_TakesThePlaceOfTheFirst()
        {
            string alone = Path.Combine(_folder, "ALONE.DOM");
            File.Copy(Sample("SUM.DOM"), alone);
            Assert.That(_machine.LoadProgramFile(Sample("SUM.DOM"), false), Is.True);
            Assert.That(Cpu.SymbolProvider!.TryResolveName("MAIN", out _), Is.True);
            uint pages = Cpu.GetLoadedDomains()[1].Segments[0].BasePFN;
            Assert.That(_machine.LoadProgramFile(alone, false), Is.True);
            Assert.That(Cpu.GetLoadedDomains()[1].Segments[0].BasePFN, Is.EqualTo(pages), "the memory of the first program was given back");
            Assert.That(Cpu.SymbolProvider!.TryResolveName("MAIN", out _), Is.False);
            Assert.That(Cpu.GetLoadedDomains()[1].DomainName, Is.EqualTo("ALONE"));
        }

        /// <summary>
        /// A file that is no domain is refused with the reason, and the program that is there stays.
        /// </summary>
        [Test]
        public void AFileThatIsNoDomain_IsRefused_AndTheLoadedProgramStays()
        {
            Assert.That(_machine.LoadProgramFile(Sample("SUM.DOM"), false), Is.True);
            string zero = Path.Combine(_folder, "ZERO.DOM");
            File.WriteAllBytes(zero, new byte[8192]);
            IProgramLoadable machine = _machine;
            Assert.That(machine.TryLoadProgramFile(zero, false, out string problem), Is.False);
            Assert.That(problem, Does.StartWith("Failed to load program: " + zero).And.Contain("not an ND-500 domain file"));
            File.WriteAllBytes(zero, new byte[10]);
            Assert.That(machine.TryLoadProgramFile(zero, false, out _), Is.False);
            string missing = Path.Combine(_folder, "NO.DOM");
            Assert.That(machine.TryLoadProgramFile(missing, false, out problem), Is.False);
            Assert.That(problem, Is.EqualTo("Failed to load program: " + missing));
            Assert.That(Cpu.GetLoadedDomains()[1].DomainName, Is.EqualTo("SUM"));
            Assert.That(Cpu.SymbolProvider!.TryResolveName("MAIN", out _), Is.True);
        }
    }
}
