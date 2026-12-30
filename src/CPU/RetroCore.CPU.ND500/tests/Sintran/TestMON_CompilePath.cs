//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND500.Shell;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// The whole ND-500 build chain: HELLO:C -> HELLO:NRF -> HELLO:DOM -> a program that runs.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is a PORT with a byte-exact oracle, not an experiment. The C emulator (nd500x) already
	/// does all three steps, and was re-measured on 2026-08-04 by deleting the outputs first and
	/// regenerating them:
	/// </para>
	/// <list type="bullet">
	/// <item><description>
	/// <c>MODE COMPILE-HELLO</c> -> NC-A06 reports preprocessing / syntax / semantic / code
	/// generation all ok, and writes HELLO:NRF with md5 80455983fe51dce56307e13cc23d33cf
	/// (1,237,441 instructions).
	/// </description></item>
	/// <item><description>
	/// <c>MODE LINK-HELLO</c> -> LINKER-B01 writes HELLO:DOM with md5
	/// 9ebe3f6ee899b4fa8bbb545020cdad50 (5,810,117 instructions).
	/// </description></item>
	/// <item><description>
	/// <c>HELLO</c> -> prints "program HELLO terminated" (15,383 instructions).
	/// </description></item>
	/// </list>
	/// <para>
	/// Those md5s are the oracle. A divergence here is a real bug in this emulator with a
	/// known-good implementation to compare against, which is a far better position than guessing.
	/// See DOCS\ND500_MON_PRIORITY_PLAN_2026-08-04.md phase 1.
	/// </para>
	/// <para>
	/// The interesting mechanism under test is the SHARED CONSOLE: a MODE script's lines are read
	/// partly by the shell (CREATE-FILE, NC-A06) and partly by the program the shell just started
	/// (CHECK, GENERATE-CODE, EXIT go to NC's own prompt). Both must draw from ONE stream or the
	/// program's input is stranded in the script reader.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("Integration")]
	public class TestMON_CompilePath
	{
		/// <summary>md5 of HELLO:NRF as produced by the C emulator.</summary>
		private const string CompilerOracleNrfMd5 = "80455983fe51dce56307e13cc23d33cf";

		/// <summary>md5 of HELLO:DOM as produced by the C emulator.</summary>
		private const string LinkerOracleDomMd5 = "9ebe3f6ee899b4fa8bbb545020cdad50";

		private static readonly string UsersRoot = GetUsersRoot();

		private string _scratchRoot;
		private CpuND500 _cpu;
		private RetroCore.SystemBus.SystemBus _systemBus;
		private RetroCore.SystemBus.SystemBus _mem;
		private StringBuilder _consoleOutput;
		private MonUnimplBehavior _savedBehavior;

		private static string GetUsersRoot()
		{
			string windowsPath = RetroCore.Testing.TestDataFiles.Folder("Nd500Users");
			if (Directory.Exists(windowsPath)) return windowsPath;

			string home = Environment.GetEnvironmentVariable("HOME");
			if (!string.IsNullOrEmpty(home))
			{
				string linuxPath = Path.Combine(home, "ND500USERS");
				if (Directory.Exists(linuxPath)) return linuxPath;
			}

			return windowsPath;
		}

		/// <summary>
		/// Captures the byte-level console a RUNNING program writes to.
		/// </summary>
		/// <remarks>
		/// The shell REPL and a running domain are two different surfaces: the REPL talks to
		/// <see cref="INd500ShellTerminal"/>, while a program's MON 1B/2B/503B go to
		/// <c>SintranEmulation.ConsoleIO</c>. The HOST wires the second one - see
		/// Nd500TelnetShellHost, which sets both to the same terminal. A test that installs only
		/// the first captures the shell's echo and silently drops every word the compiler prints,
		/// which is exactly what happened on the first run of this fixture.
		/// </remarks>
		private sealed class CapturingConsoleIO : IConsoleIO
		{
			private readonly StringBuilder _output;

			public CapturingConsoleIO(StringBuilder output)
			{
				_output = output;
			}

			public void WriteChar(int ch) => _output.Append((char)ch);

			/// <summary>
			/// No input from here: the MODE script is the input stream and it wraps this console.
			/// </summary>
			public int ReadChar() => -1;

			public bool IsInputAvailable() => false;

			/// <summary>True, so a read returning -1 is EOF rather than "try again later".</summary>
			public bool IsShutdown => true;

			/// <summary>Not a terminal: nothing here can answer a prompt.</summary>
			public bool IsInteractive => false;
		}

		/// <summary>A terminal that replays a fixed script and captures everything written back.</summary>
		private sealed class ScriptedTerminal : INd500ShellTerminal
		{
			private readonly Queue<string> _input = new Queue<string>();
			private readonly StringBuilder _output;

			public ScriptedTerminal(StringBuilder output, params string[] lines)
			{
				_output = output;
				for (int i = 0; i < lines.Length; i++) _input.Enqueue(lines[i]);
			}

			public void Write(string text) => _output.Append(text);

			public void WriteLine(string text) => _output.Append(text).Append('\n');

			public string ReadLine() => _input.Count > 0 ? _input.Dequeue() : null;
		}

		[SetUp]
		public void Setup()
		{
			_mem = TestMemory.Create(64 * 1024 * 1024);
			_systemBus = _mem;
			_mem.SetEndian(Endian.BigEndian);
			_cpu = new CpuND500(new Registers(), _systemBus);

			_consoleOutput = new StringBuilder();

			// Halt on an unimplemented call. The question here is "does the real chain complete?",
			// and the honest answer to a gap is to stop at it - not to let NC limp on with an error
			// it may never check and then blame the output.
			_savedBehavior = SintranEmulation.UnimplBehavior;
			SintranEmulation.UnimplBehavior = MonUnimplBehavior.Halt;
			SintranEmulation.ResetUnimplementedMonReport();

			// OPT-IN MON-call log, the C# twin of nd500x's ND500X_MONLOG=1. Set ND500_MON_LOG=1 and
			// every MON handler's Logger.Log line (OPEN name resolution, DVINST reads with content,
			// IBRISZ counts, ...) lands in %LocalAppData%\trace\file-trace.txt (append - delete it
			// before the run). Diff that against the C's monlog to find the first MON whose RESULT
			// differs when the frame/instruction logs show identical PCs (host-side writes are
			// invisible to the instruction trace - this is the instrument that sees them).
			if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ND500_MON_LOG")))
			{
				// Device level, not Debug: Device (2) is BELOW Debug (5) in the enum, and the MON
				// handlers split their logs across both - MGTTY/IBRISZ/GDEVT/MSTTY log at Device,
				// DVINST/OPEN/MAGTP at Debug. Starting at Device captures the whole MON surface.
				Logger.EnableLogger(Logger.LogLevel.Device, Logger.LogDestination.File);
			}

			// SintranPath.CurrentUser is STATIC and shell tests that log in as SYSTEM leave it
			// changed; this whole fixture is written around GUEST (scratch layout, MODE scripts,
			// oracle md5s), so pin it. Without this the fixture is order-dependent in the full
			// suite: PopulateScratchTree copies the SYSTEM dir as "the user tree" and the first
			// assert fails with "COMPILE-HELLO:MODE must be in the scratch tree". [2026-08-09]
			// (Since 29 December 2026 the user belongs to one processor; the fixture still says which.)
			_cpu.SintranEmulation.CurrentUser = SintranPath.DefaultUser;

			// Pin the SINTRAN clock to the agreed cross-emulator instant (nd500x mon_clock.h
			// MON_CLOCK_PINNED_EPOCH_DEFAULT = 1990-01-01 12:00:00 UTC, "shared with the RetroCore
			// emulator so both produce an identical MON time stream"). The C link oracle runs in
			// deterministic mode (its MON 11B returns BasicTime=0); with the real host clock here
			// the LINKER's date/time digit formatting (routine 0xB0040623, fed from 113B CLOCK)
			// produces different digit counts and the instruction streams diverge. [2026-08-09]
			SintranEmulation.DeterministicClock = new DateTime(1990, 1, 1, 12, 0, 0, DateTimeKind.Utc);

			// The chain WRITES: HELLO:CAT, HELLO:LIST, HELLO:NRF, HELLO:DOM. None of that may touch
			// the user's real SINTRAN area, so everything happens in a private scratch tree.
			_scratchRoot = Path.Combine(Path.GetTempPath(), "RetroCoreCompilePath_" + TestContext.CurrentContext.Test.ID);
			Directory.CreateDirectory(Path.Combine(_scratchRoot, SintranPath.DefaultUser));
			Directory.CreateDirectory(Path.Combine(_scratchRoot, "SYSTEM"));

			PopulateScratchTree();

			if (_cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.FileBaseDirectory = _scratchRoot;

				// Wire the program-facing console too, the way a real host does. Without this a
				// running compiler writes into nothing and the test sees only the shell's echo.
				_cpu.SintranEmulation.ConsoleIO = new CapturingConsoleIO(_consoleOutput);
			}
		}

		[TearDown]
		public void TearDown()
		{
			SintranEmulation.UnimplBehavior = _savedBehavior;
			SintranEmulation.ResetUnimplementedMonReport();
			SintranEmulation.DeterministicClock = null;   // static - do not leak into other fixtures

			_cpu = null;
			_systemBus = null;
			_mem = null;

			// Set ND500_KEEP_SCRATCH to keep the tree for inspection. When the chain produces the
			// wrong BYTES rather than the wrong behaviour, the output file is the only evidence
			// there is, and deleting it means re-running a 23-second compile to look at it again.
			if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ND500_KEEP_SCRATCH")))
			{
				TestContext.WriteLine("scratch tree kept at: " + _scratchRoot);
				return;
			}

			try
			{
				if (_scratchRoot != null && Directory.Exists(_scratchRoot)) Directory.Delete(_scratchRoot, true);
			}
			catch (IOException)
			{
				// A locked file must never fail a test that already made its point.
			}
		}

		/// <summary>
		/// Copy what the chain reads into the scratch tree.
		/// </summary>
		/// <remarks>
		/// Everything except the .DOM programs is copied wholesale (3.6 MB of libraries, terminal
		/// definitions and error texts). Of the 54 MB of .DOM tools only the two this chain runs are
		/// taken. GUEST gets its small source and script files but not its 36 MB of prebuilt
		/// domains - the whole point is to BUILD HELLO.DOM, so shipping a copy in would be cheating.
		/// </remarks>
		private void PopulateScratchTree()
		{
			CopyTree("SYSTEM", copyDomains: false);
			CopyTree(SintranPath.DefaultUser, copyDomains: false);

			CopyOneDomain("NC-A06.DOM");
			CopyOneDomain("LINKER-B01.DOM");

			// nc-a06.dom is a multi-pass FRONT END, not the whole compiler. It parses to
			// SCRATCH-00001:* plus an object image in scratch-64, then re-invokes the LATER passes
			// as SINTRAN commands through MON 317B UECOM: "NC-A'" and "CAT-CAT5-B'". Leave
			// CAT-CAT5 out of the tree and the pass that turns scratch-64 into the NRF can never be
			// started, so the compile "succeeds" and writes a 0-byte object.
			CopyOneDomain("CAT-CAT5-B06.DOM");

			RemovePrebuiltOutputs();
		}

		/// <summary>
		/// Delete everything the chain is supposed to BUILD.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The user's real GUEST area already holds a HELLO:NRF and HELLO:DOM built by the C
		/// emulator. Copying those in and then hashing them proves nothing whatsoever - the test
		/// would report the oracle md5 back to itself and pass without compiling a line. The first
		/// run of this fixture did exactly that: it printed a matching NRF md5 while NC-A06 had
		/// produced no output at all, and the CREATE-FILE lines all answered FILE ALREADY EXISTS.
		/// </para>
		/// <para>
		/// So the products are removed and must be regenerated here. HELLO:C and the MODE scripts
		/// stay - those are the INPUTS.
		/// </para>
		/// </remarks>
		private void RemovePrebuiltOutputs()
		{
			string[] products = { "HELLO.NRF", "HELLO.NRF.bak", "HELLO.LIST", "HELLO.CAT", "HELLO.DOM" };

			for (int i = 0; i < products.Length; i++)
			{
				string path = GuestFile(products[i]);
				if (File.Exists(path)) File.Delete(path);
			}
		}

		private void CopyTree(string dirName, bool copyDomains)
		{
			string sourceDir = Path.Combine(UsersRoot, dirName);
			if (!Directory.Exists(sourceDir)) return;

			string targetDir = Path.Combine(_scratchRoot, dirName);
			Directory.CreateDirectory(targetDir);

			string[] files = Directory.GetFiles(sourceDir);
			for (int i = 0; i < files.Length; i++)
			{
				if (!copyDomains && files[i].EndsWith(".DOM", StringComparison.OrdinalIgnoreCase)) continue;
				File.Copy(files[i], Path.Combine(targetDir, Path.GetFileName(files[i])), true);
			}
		}

		private void CopyOneDomain(string name)
		{
			string source = Path.Combine(UsersRoot, "SYSTEM", name);
			if (!File.Exists(source)) return;
			File.Copy(source, Path.Combine(_scratchRoot, "SYSTEM", name), true);
		}

		private static string Md5(string path)
		{
			using (MD5 md5 = MD5.Create())
			using (FileStream fs = File.OpenRead(path))
			{
				byte[] hash = md5.ComputeHash(fs);
				StringBuilder sb = new StringBuilder(hash.Length * 2);
				for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
				return sb.ToString();
			}
		}

		/// <summary>
		/// Instruction ceiling for one program run in these tests.
		/// </summary>
		/// <remarks>
		/// The shell's own default is 2,000,000,000 - right for a person at a terminal, useless
		/// here. A spinning program takes about half an hour to reach it, which in a test run is
		/// indistinguishable from a hang (and was one: the first attempt at this fixture sat for
		/// 40 minutes before being stopped).
		/// <para>
		/// 50 million is roughly 40x what the C needs for the compile and 8x for the link, so a
		/// program doing real work is never cut off, and a spinning one fails in seconds.
		/// </para>
		/// </remarks>
		private const long TestMaxStepsPerRun = 50_000_000L;

		/// <summary>Run a MODE script through a real shell and return everything it printed.</summary>
		private string RunMode(string modeName)
		{
			ScriptedTerminal term = new ScriptedTerminal(
				_consoleOutput,
				"LOGIN " + SintranPath.DefaultUser,
				"MODE " + modeName,
				"EXIT");

			Nd500MachineShell shell = new Nd500MachineShell(term, _scratchRoot, _cpu);
			shell.MaxStepsPerRun = TestMaxStepsPerRun;
			shell.Run();
			return _consoleOutput.ToString();
		}

		/// <summary>One end of the trace window, from the environment or a default.</summary>
		/// <param name="variable">Environment variable holding a hex address, with or without "0x".</param>
		/// <param name="fallback">Value to use when the variable is unset or unreadable.</param>
		/// <returns>The address to gate the trace on.</returns>
		private static uint TraceBound(string variable, uint fallback)
		{
			string text = Environment.GetEnvironmentVariable(variable);
			if (string.IsNullOrEmpty(text)) return fallback;

			if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text.Substring(2);

			uint value;
			if (!uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out value)) return fallback;

			return value;
		}

		private string GuestFile(string name)
		{
			return Path.Combine(_scratchRoot, SintranPath.DefaultUser, name);
		}

		/// <summary>
		/// COMPILE-HELLO:MODE drives NC-A06 through a real compile and writes HELLO:NRF.
		/// </summary>
		/// <remarks>
		/// The script is seven lines, and which reader consumes each one is the point:
		/// CREATE-FILE x3 and NC-A06 go to the SHELL; CHECK, GENERATE-CODE and EXIT go to NC's own
		/// prompt after the shell has started it.
		/// </remarks>
		[Test]
		public void CompileHelloMode_ProducesTheSameNrfAsTheCEmulator()
		{
			Assert.That(File.Exists(GuestFile("COMPILE-HELLO.MODE")), Is.True,
				"COMPILE-HELLO:MODE must be in the scratch tree or there is nothing to run");
			Assert.That(File.Exists(GuestFile("HELLO.C")), Is.True,
				"HELLO:C is the input and must be present");
			Assert.That(File.Exists(GuestFile("HELLO.NRF")), Is.False,
				"HELLO:NRF must NOT exist before the compile, or this test proves nothing");

			// An ORDERED instruction trace, the same shape the C emulator's --trace-file gives,
			// so the two runs diff line by line. This is what answers "which node does the walk
			// visit next" - a ring or a set of samples gives a population, never an order.
			//
			// OPT-IN, and it must stay that way. The PC range gate does NOT make this small: the
			// spin lives inside 0x0801E000-0x0801F000, so every one of the 50 million steps
			// qualifies and the file reached 8.37 GB. Writing that to the user's temp directory
			// on every integration run would be a landmine, so it happens only when asked for.
			//
			//   set ND500_TRACE_FILE=C:\some\path\trace.txt
			//
			// The caller owns the file, including deleting it.
			// The window is settable (ND500_TRACE_LO / ND500_TRACE_HI, hex) because the address
			// worth watching moves with the question. Chasing the spin means the 0x0801Exxx
			// handler; finding what THREW into that handler means the routine that trapped.
			// A fixed window means editing this file every time the question changes.
			string tracePath = Environment.GetEnvironmentVariable("ND500_TRACE_FILE");
			bool tracing = !string.IsNullOrEmpty(tracePath);
			if (tracing)
			{
				_cpu.SetTraceFileRange(TraceBound("ND500_TRACE_LO", 0x0801E000), TraceBound("ND500_TRACE_HI", 0x0801F000));
				_cpu.EnableTraceFile(tracePath);
				_cpu.EnableTraceRingBuffer(400); _cpu.Tracer = _cpu.CreateDisassemblyTracer(); _cpu.TracingEnabled = true;
				TestContext.WriteLine("ordered trace -> " + tracePath + " (expect GIGABYTES)");
			}

			string output;
			try
			{
				output = RunMode("COMPILE-HELLO");
			}
			finally
			{
				// Close the writer before anything reads the file.
				if (tracing) _cpu.DisableTraceFile();
			}

			TestContext.WriteLine("=== shell + program output ===");
			TestContext.WriteLine(output);

			if (output.Contains("step limit reached"))
			{
				TestContext.WriteLine("=== last 400 retired instructions (the spin) ===");
				TestContext.WriteLine(_cpu.DumpInstructionTrace());
			}

			if (tracing)
			{
				TestContext.WriteLine("=== ordered trace kept at: " + tracePath + " ===");
			}
			TestContext.WriteLine("=== unimplemented MON report ===");
			TestContext.WriteLine(SintranEmulation.GetUnimplementedMonReport());

			string nrf = GuestFile("HELLO.NRF");
			TestContext.WriteLine("HELLO.NRF exists: " + File.Exists(nrf));
			if (File.Exists(nrf))
			{
				TestContext.WriteLine("HELLO.NRF bytes: " + new FileInfo(nrf).Length);
				TestContext.WriteLine("HELLO.NRF md5  : " + Md5(nrf));
				TestContext.WriteLine("C oracle md5   : " + CompilerOracleNrfMd5);
			}

			Assert.That(SintranEmulation.GetUnimplementedMonReport(), Does.Contain("No unimplemented"),
				"The compile needs a monitor call we have not implemented - the report above names it");

			Assert.That(output, Does.Contain("Norsk Data C"),
				"NC-A06 must at least announce itself, or the shell never started the compiler");

			Assert.That(output, Does.Contain("code generation"),
				"NC must reach code generation - the C emulator reports preprocessing, syntax, semantic and code generation all ok");

			Assert.That(File.Exists(nrf), Is.True,
				"The compile must write HELLO:NRF");

			Assert.That(Md5(nrf), Is.EqualTo(CompilerOracleNrfMd5),
				"HELLO:NRF must be byte-identical to what the C emulator produces from the same source");
		}

		/// <summary>
		/// LINK-HELLO:MODE drives LINKER-B01 over the compiled NRF and writes a runnable HELLO:DOM.
		/// </summary>
		/// <remarks>
		/// Runs the compile first rather than reusing a prebuilt NRF, so this is the real chain end
		/// to end. The linker also pulls in USLIB3, NC-LIB and CAT-LIB and runs its own
		/// LINKER-AUTO-FORT:JOB / LINKER-AUTO:JOB auto-files.
		/// </remarks>
		[Test]
		public void LinkHelloMode_ProducesTheSameDomAsTheCEmulator()
		{
			RunMode("COMPILE-HELLO");
			Assert.That(File.Exists(GuestFile("HELLO.NRF")), Is.True,
				"Cannot link what did not compile - the compile test explains this one");

			// Same OPT-IN ordered-trace instrument as the compile test above (see the long comment
			// there for the size warning and why the PC window is settable). Armed AFTER the
			// compile so the trace only covers the link run. Defaults target the LINKER-B01
			// post-banner conditional at 0xB0039154..0xB0039199 (frame-diff 2026-08-09: the C#
			// takes an extra call to 0xB00476B8 there that the C never takes).
			string tracePath = Environment.GetEnvironmentVariable("ND500_TRACE_FILE");
			bool tracing = !string.IsNullOrEmpty(tracePath);
			if (tracing)
			{
				_cpu.SetTraceFileRange(TraceBound("ND500_TRACE_LO", 0xB0039100), TraceBound("ND500_TRACE_HI", 0xB00391B0));
				_cpu.EnableTraceFile(tracePath);
				_cpu.EnableTraceRingBuffer(400); _cpu.Tracer = _cpu.CreateDisassemblyTracer(); _cpu.TracingEnabled = true;
				TestContext.WriteLine("ordered trace -> " + tracePath);
			}

			_consoleOutput.Clear();
			string output;
			try
			{
				output = RunMode("LINK-HELLO");
			}
			finally
			{
				if (tracing) _cpu.DisableTraceFile();
			}

			TestContext.WriteLine("=== shell + program output ===");
			TestContext.WriteLine(output);
			TestContext.WriteLine("=== unimplemented MON report ===");
			TestContext.WriteLine(SintranEmulation.GetUnimplementedMonReport());
			// The last MMU protection violation, if any - a linker that aborted through its own
			// trap handler leaves no CRASHED stop, and this is the only record of WHAT faulted.
			TestContext.WriteLine("=== last protection violation ===");
			TestContext.WriteLine(_cpu.LastProtectionViolation ?? "(none)");

			string dom = GuestFile("HELLO.DOM");
			TestContext.WriteLine("HELLO.DOM exists: " + File.Exists(dom));
			if (File.Exists(dom))
			{
				TestContext.WriteLine("HELLO.DOM bytes: " + new FileInfo(dom).Length);
				TestContext.WriteLine("HELLO.DOM md5  : " + Md5(dom));
				TestContext.WriteLine("C oracle md5   : " + LinkerOracleDomMd5);
			}

			Assert.That(output, Does.Contain("ND LINKER"),
				"LINKER-B01 must announce itself, or the shell never started it");

			Assert.That(File.Exists(dom), Is.True,
				"The link must write HELLO:DOM");

			Assert.That(Md5(dom), Is.EqualTo(LinkerOracleDomMd5),
				"HELLO:DOM must be byte-identical to what the C emulator produces");
		}
	}
}
