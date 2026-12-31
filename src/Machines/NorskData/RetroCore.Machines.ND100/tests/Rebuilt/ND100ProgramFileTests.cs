//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Common.Format;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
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
using RetroCore.Debugger.Symbols.Readers.SourceMap;
using RetroCore.Machines.Base;
using RetroCore.Machines.ND100.ProgramFiles;
using RetroCore.Testing;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// Program files for the ND-100: the formats, their names and source lines, and a launch of one in the
    /// debugger.
    /// </summary>
    /// <remarks>
    /// The files in <c>Nd100Programs</c> were made with the ND-100 C compiler (<c>-g</c>), the assembler
    /// <c>nd100-as</c> and the linker <c>nd100-ld -m</c> from <c>lines.c</c>: main adds 0, 1 and 2 with the
    /// function add. The numbers expected here are read from the linker's own map.
    /// </remarks>
    [TestFixture]
    public sealed class ND100ProgramFileTests
    {
        private const string Area = "Nd100Programs";

        private string _folder = string.Empty;

        /// <summary>
        /// Makes a folder for the files a test writes.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "nd100-program-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>
        /// Deletes it.
        /// </summary>
        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        /// <summary>
        /// Both orders of the bytes give the same program: first word 170577 octal (SAA 177), 102 words of code,
        /// one cleared word.
        /// </summary>
        [TestCase("lines.out")]
        [TestCase("lines-high-byte-first.out")]
        public void Aout_BothByteOrders(string name)
        {
            byte[] file = File.ReadAllBytes(TestDataFiles.Require(Area, name));
            ProgramFileReader? reader = NdProgramFiles.FindReader(name, file);

            Assert.That(reader, Is.InstanceOf<NdAoutProgramReader>());
            ProgramImage image = reader!.Read(file);
            Assert.That(image.EntryPoint, Is.EqualTo(0ul));
            Assert.That(image.Parts, Has.Count.EqualTo(2));
            Assert.That(image.Parts[0].Bytes.Length, Is.EqualTo(102 * 2));
            Assert.That(BinaryPrimitives.ReadUInt16BigEndian(image.Parts[0].Bytes.Span), Is.EqualTo(Octal("170577")));
            Assert.That(image.Parts[1].Address, Is.EqualTo(102ul));
            Assert.That(image.Parts[1].MemorySize, Is.EqualTo(2ul));
            Assert.That(NdAoutFile.Parse(file).Symbols, Has.Count.EqualTo(10));
        }

        /// <summary>
        /// Code and data apart: both begin at address 0 of their own space, and the data goes 64K words up.
        /// </summary>
        [Test]
        public void Aout_CodeAndDataApart()
        {
            string path = TestDataFiles.Require(Area, "split.out");
            ProgramImage image = new NdAoutProgramReader().Read(File.ReadAllBytes(path));
            Assert.That(image.Parts[0].Space, Is.EqualTo(ProgramSpace.Code));
            Assert.That(image.Parts[1].Space, Is.EqualTo(ProgramSpace.Data));
            Assert.That(image.Parts[1].Address, Is.EqualTo(0ul));

            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            machine.Bus.WriteMemory16(0x20000, 0x5555);
            machine.Bus.WriteMemory16(0x20002, 0x5555);
            Assert.That(machine.LoadProgramFile(path, false), Is.True);
            Assert.That(machine.Bus.ReadMemory16(0), Is.EqualTo(Octal("170577")));
            Assert.That(machine.Bus.ReadMemory16(0x20000), Is.EqualTo(0), "the word to clear");
            Assert.That(machine.Bus.ReadMemory16(0x20002), Is.EqualTo(0x5555), "the word after it");
        }

        /// <summary>
        /// The kinds that need an operating system are refused by their number.
        /// </summary>
        [Test]
        public void Aout_OverlayKind_IsRefused()
        {
            byte[] file = new byte[16];
            BinaryPrimitives.WriteUInt16LittleEndian(file, (ushort)Octal("431"));
            InvalidDataException? ex = Assert.Throws<InvalidDataException>(() => NdAoutFile.Parse(file));
            Assert.That(ex!.Message, Does.Contain("431"));
        }

        /// <summary>
        /// A linked program: names from the program, lines and C names from the linker's map.
        /// </summary>
        [Test]
        public void Symbols_OfALinkedProgram()
        {
            string path = TestDataFiles.Require(Area, "lines.out");
            ProgramSymbols symbols = NdProgramSymbols.Read(
                NdAoutFile.Parse(File.ReadAllBytes(path)),
                File.ReadAllText(TestDataFiles.Require(Area, "lines.srcmap")),
                path)!;

            Assert.That(symbols.TryResolveName("_add", out SymbolEntry add), Is.True);
            Assert.That(add.Address, Is.EqualTo(Octal("54")));
            Assert.That(symbols.TryResolveName("add", out SymbolEntry cName), Is.True);
            Assert.That(cName.Address, Is.EqualTo(add.Address));
            Assert.That(symbols.TryResolveName("_total", out SymbolEntry total), Is.True);
            Assert.That(total.Kind, Is.EqualTo(SymbolKind.GlobalVariable));
            Assert.That(total.Address, Is.EqualTo(Octal("146")));

            Assert.That(symbols.FindAddress("lines.c", 7).Address, Is.EqualTo(Octal("67")));
            Assert.That(symbols.TryGetSourceLine((uint)Octal("120"), out ReadOnlySpan<char> file, out int line), Is.True);
            Assert.That(line, Is.EqualTo(15));
            Assert.That(file.ToString(), Is.EqualTo(TestDataFiles.Require(Area, "lines.c")), "the source beside the program, by its whole name");
            Assert.That(symbols.EnumerateSourceFiles(), Has.Count.EqualTo(1));
        }

        /// <summary>
        /// An object file has its lines inside. Line 304 does not fit in the eight bits of its entry.
        /// </summary>
        [Test]
        public void Symbols_OfAnObjectFile_LinesAbove255()
        {
            string path = TestDataFiles.Require(Area, "far.o");
            ProgramSymbols symbols = NdProgramSymbols.Read(NdAoutFile.Parse(File.ReadAllBytes(path)), null, path)!;
            Assert.That(symbols.FindAddress("far.c", 307).Address, Is.EqualTo(Octal("13")));
            Assert.That(symbols.FindAddress("far.c", 316).Address, Is.EqualTo(Octal("62")));
            Assert.That(symbols.GetExecutableLines("far.c", 1, 255), Is.Empty);
            Assert.That(symbols.TryResolveName("_total:G1", out _), Is.False, "a debugger entry is no linker name");
        }

        /// <summary>
        /// A BPUN file starts at the word its loader jumps to.
        /// </summary>
        [Test]
        public void Bpun_StartsWhereItsLoaderJumps()
        {
            byte[] file = File.ReadAllBytes(TestDataFiles.Require("NdBpun", "RTCLOCK-TEST.BPUN"));
            ProgramFileReader? reader = NdProgramFiles.FindReader(null, file);
            Assert.That(reader, Is.InstanceOf<BpunProgramReader>());
            ProgramImage image = reader!.Read(file);
            Assert.That(image.EntryPoint, Is.EqualTo(1ul));
            Assert.That(image.Parts[0].Bytes.Length, Is.EqualTo(645 * 2));

            int mark = Array.IndexOf(file, (byte)'!');
            file[mark + 10] ^= 1;
            Assert.That(Assert.Throws<InvalidDataException>(() => reader.Read(file))!.Message, Does.Contain("check sum"));
            Assert.Throws<InvalidDataException>(() => reader.Read(file.AsSpan(0, mark + 100).ToArray()));
        }

        /// <summary>
        /// A PROG file of one bank, known by its name; the same bytes under another name are raw memory.
        /// </summary>
        [Test]
        public void Prog_OneBank_IsKnownByItsName()
        {
            byte[] file = Prog(start: 0x101, first: 0x100, last: 0x102, first2: 0xFFFF, last2: 0, length: 512 + 6);
            file[512] = 0x12;
            file[513] = 0x34;
            file[517] = 0x56;

            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            Assert.That(machine.LoadProgramFile(Write("TEST.PROG", file), false), Is.True);
            Assert.That(machine.cpu.CpuRegisters.PC, Is.EqualTo(0x101u));
            Assert.That(machine.Bus.ReadMemory16(0x200), Is.EqualTo(0x1234));
            Assert.That(machine.Bus.ReadMemory16(0x204), Is.EqualTo(0x56));

            Assert.That(machine.LoadProgramFile(Write("TEST.raw", file), false), Is.True);
            Assert.That(machine.cpu.CpuRegisters.PC, Is.EqualTo(0u));
            Assert.That(machine.Bus.ReadMemory16(0), Is.EqualTo(0x101), "the header itself");
        }

        /// <summary>
        /// Bank 2 of a PROG file lies 64K words after bank 1, and only counts when the seventh word is 0.
        /// </summary>
        [Test]
        public void Prog_TwoBanks()
        {
            byte[] file = Prog(start: 0, first: 0, last: 1, first2: 0x10, last2: 0x11, length: 131584 + 4);
            file[131584] = 0x77;
            ProgramImage image = new ProgProgramReader().Read(file);
            Assert.That(image.Parts, Has.Count.EqualTo(2));
            Assert.That(image.Parts[1].Space, Is.EqualTo(ProgramSpace.Data));
            Assert.That(image.Parts[1].Address, Is.EqualTo(0x10ul));
            Assert.That(image.Parts[1].Bytes.Span[0], Is.EqualTo(0x77));

            file[13] = 1;
            Assert.That(new ProgProgramReader().Read(file).Parts, Has.Count.EqualTo(1));
        }

        /// <summary>
        /// A program that needs more memory than the machine has is refused with the reason, and memory and the
        /// program counter stay as they were.
        /// </summary>
        [Test]
        public void AProgramOutsideMemory_IsRefused_AndChangesNothing()
        {
            // Intel HEX: two bytes at 0, then two at 7F000000 hex.
            string path = Write("far.hex", Encoding.ASCII.GetBytes(":020000001234B8\n:020000047F007B\n:020000001234B8\n:00000001FF\n"));
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            machine.cpu.CpuRegisters.PC = 0x77;
            machine.Bus.WriteMemory16(0, 0x5555);

            Assert.That(((IProgramLoadable)machine).TryLoadProgramFile(path, false, out string problem), Is.False);
            Assert.That(problem, Does.Contain("Intel HEX").And.Contain("does not have"));
            Assert.That(machine.Bus.ReadMemory16(0), Is.EqualTo(0x5555));
            Assert.That(machine.cpu.CpuRegisters.PC, Is.EqualTo(0x77u));
        }

        /// <summary>
        /// The debugger launches the C program, stops on a named line, shows that line for the frame, runs on
        /// and ends with the right sum. Then a program without names takes the old names away.
        /// </summary>
        [Test]
        public void Launch_StopsOnASourceLine_AndRunsToTheEnd()
        {
            string program = TestDataFiles.Require(Area, "lines.out");
            string source = TestDataFiles.Require(Area, "lines.c");
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            CpuND100 cpu = (CpuND100)machine.cpu;
            ((Registers)cpu.CpuRegisters).runState = Registers.STATE.RUN;
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();

            DapResponse answer = client.SendRequest(DapCommands.Launch, new LaunchRequest { Program = program, StopOnEntry = true });
            Assert.That(answer.Success, Is.True, answer.Message);

            answer = client.SendRequest(DapCommands.SetBreakpoints, new SetBreakpointsRequest
            {
                Source = new Source { Path = source },
                Breakpoints = new List<SourceBreakpoint> { new SourceBreakpoint { Line = 7 } },
            });
            SetBreakpointsResponseBody set = DapClient.DeserializeBody<SetBreakpointsResponseBody>(answer);
            Assert.That(set.Breakpoints[0].Verified, Is.True, set.Breakpoints[0].Message);

            // add is called three times: sum is 0, 1 and 3 when it returns.
            for (int round = 0; round < 3; round++)
            {
                cpu.ClearStopMode();
                machine.Run(2000);
                Assert.That(cpu.CpuRegisters.PC, Is.EqualTo((uint)Octal("67")), "round " + round);
            }

            List<StackFrame> frames = client.StackTrace(1).StackFrames;
            Assert.That(frames[0].Line, Is.EqualTo(7));
            Assert.That(frames[0].Source!.Path, Is.EqualTo(source));
            Assert.That(frames[0].Name, Does.Contain("add"));

            cpu.ClearStopMode();
            machine.Run(2000);
            Assert.That(machine.Bus.ReadMemory16((uint)Octal("146") * 2), Is.EqualTo(3), "total");

            Assert.That(machine.LoadProgramFile(Write("plain.raw", new byte[] { 0xA8, 0x00 }), false), Is.True);
            Assert.That(cpu.SymbolProvider, Is.Null);
        }

        /// <summary>
        /// A launch of Norsk Data's test program for the clock runs it: it writes its title on the console and
        /// asks for the number of the clock.
        /// </summary>
        [Test]
        public void Launch_OfANorskDataProgram_RunsIt()
        {
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            StringBuilder console = new StringBuilder();
            machine.ConnectionManager.OnActiveConsoleOutput += (deviceId, c) => console.Append((char)(c & 0x7F));
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();

            DapResponse answer = client.SendRequest(DapCommands.Launch, new LaunchRequest { Program = TestDataFiles.Require("NdBpun", "RTCLOCK-TEST.BPUN") });
            Assert.That(answer.Success, Is.True, answer.Message);

            // The program waits until the client has sent its break points.
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(client.SendRequest(DapCommands.ConfigurationDone, new object()).Success, Is.True);
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));

            for (int i = 0; i < 200 && !console.ToString().Contains("ETC.): ", StringComparison.Ordinal); i++) machine.Run(10_000);
            Assert.That(console.ToString(), Does.Contain("TEST REAL TIME CLOCK\r\nCLOCK DEVICE NO. (010, 014, ETC.): "));
        }

        private static byte[] Prog(int start, int first, int last, int first2, int last2, int length)
        {
            byte[] file = new byte[length];
            ushort[] header = { (ushort)start, (ushort)start, (ushort)first, (ushort)last, (ushort)first2, (ushort)last2 };
            for (int i = 0; i < header.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(i * 2), header[i]);
            return file;
        }

        private static int Octal(string text) => Convert.ToInt32(text, 8);

        private string Write(string name, byte[] bytes)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }
    }
}
