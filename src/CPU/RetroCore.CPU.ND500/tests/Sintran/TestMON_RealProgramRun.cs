//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.CPU.ND500.Helpers.Headers;
using RetroCore.CPU.ND500.Sintran;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// Runs a REAL compiled ND-500 program end to end against the monitor calls the audit changed.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Everything else added for the MON audit drives one call at a time through a hand-built CALLG.
	/// That proves each handler in isolation and proves nothing about them in combination. This
	/// fixture loads HELLO.DOM - built by the real ND-500 C compiler and linker - and runs it to
	/// completion, so the calls are exercised in the order and with the arguments a real program
	/// actually uses.
	/// </para>
	/// <para>
	/// The DOM and the user area live outside the repo, the same way
	/// <c>TestDOMExecution_MonitorCalls</c> sources nc-a06.dom. When they are absent the test FAILS
	/// rather than skipping: a silent skip here would let the one check that exercises the real
	/// thing disappear without anyone noticing.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("MonitorCalls")]
	[Category("Integration")]
	public class TestMON_RealProgramRun
	{
		/// <summary>Root of the SINTRAN user areas - the same tree the shell serves.</summary>
		private static readonly string UsersRoot = GetUsersRoot();

		/// <summary>A real program: HELLO.C compiled and linked by the ND-500 toolchain.</summary>
		private static readonly string HelloDom = Path.Combine(UsersRoot, "GUEST", "HELLO.DOM");

		private static string GetUsersRoot()
		{
			// Same Windows/Linux pair TestDOMExecution_MonitorCalls uses for its DOM.
			string windowsPath = @"D:\ND\500\ND500USERS";
			string linuxPath = "/mnt/d/ND/500/ND500USERS";
			return Directory.Exists(windowsPath) ? windowsPath : linuxPath;
		}

		private CpuND500 _cpu;
		private RetroCore.SystemBus.SystemBus _systemBus;
		private RetroCore.SystemBus.SystemBus _mem;
		private StringBuilder _consoleOutput;
		private List<string> _monCalls;
		private string _scratchRoot;
	private MonUnimplBehavior _savedBehavior;

		/// <summary>Captures everything the program writes, so the run can be asserted on.</summary>
		private class CapturingConsoleIO : IConsoleIO
		{
			private readonly StringBuilder _output;

			public CapturingConsoleIO(StringBuilder output)
			{
				_output = output;
			}

			public void WriteChar(int ch)
			{
				_output.Append((char)ch);
			}

			public int ReadChar()
			{
				// Nothing to type: HELLO takes no input. -1 with IsShutdown true is real EOF, which
				// is what a program reading from a closed input should see - not a hang.
				return -1;
			}

			public bool IsInputAvailable()
			{
				return false;
			}

			/// <summary>True, so a read returning -1 means EOF rather than "try again later".</summary>
			public bool IsShutdown
			{
				get { return true; }
			}

			/// <summary>Not a terminal: nothing here can answer a prompt.</summary>
			public bool IsInteractive
			{
				get { return false; }
			}
		}

		/// <summary>
		/// Console IO that FEEDS a fixed input string (device-0 command line) char by char, then
		/// reports EOF. CONVERT-DOM-A03 reads its whole command line via MON 1B INBT from device 0
		/// BEFORE printing any banner (read-before-speak one-shot), so it needs the "dest source"
		/// line waiting on the read. Output is captured as usual.
		/// </summary>
		private class FeedingConsoleIO : IConsoleIO
		{
			private readonly StringBuilder _output;
			private readonly string _input;
			private int _pos;
			public FeedingConsoleIO(StringBuilder output, string input)
			{
				_output = output;
				_input = input;
			}
			public void WriteChar(int ch) { _output.Append((char)ch); }
			public int ReadChar() { return _pos < _input.Length ? _input[_pos++] : -1; }
			public bool IsInputAvailable() { return _pos < _input.Length; }
			public bool IsShutdown { get { return _pos >= _input.Length; } }
			public bool IsInteractive { get { return false; } }
		}

		[SetUp]
		public void Setup()
		{
			_mem = TestMemory.Create(64 * 1024 * 1024);
			_systemBus = _mem;
			_mem.SetEndian(Endian.BigEndian);

			_cpu = new CpuND500(new Registers(), _systemBus);

			_consoleOutput = new StringBuilder();
			_monCalls = new List<string>();

			// Halt on an unimplemented call. This fixture is asking "does a real program get all the
			// way through?", and the honest answer to a gap is to stop at it rather than let the
			// program limp on with an error it may not check.
			_savedBehavior = SintranEmulation.UnimplBehavior;
			SintranEmulation.UnimplBehavior = MonUnimplBehavior.Halt;
			// The current user is one for the whole program, and the shell tests log in as SYSTEM.
			// (Since 29 December 2026 it belongs to one processor; the fixture still says which.)
			_cpu.SintranEmulation.CurrentUser = SintranPath.DefaultUser;
			SintranEmulation.ResetUnimplementedMonReport();

			// Programs WRITE. HELLO-P2 creates RESULT:DATA, and a test must never do that to the
			// user's real SINTRAN area - so the file base is a private scratch tree. The DOM itself
			// is still loaded by absolute path from the real area, because LoadDOMFile does not go
			// through the file base.
			_scratchRoot = Path.Combine(Path.GetTempPath(), "RetroCoreRealRun_" + TestContext.CurrentContext.Test.ID);
			Directory.CreateDirectory(Path.Combine(_scratchRoot, SintranPath.DefaultUser));

			CopySystemDataFiles();

			if (_cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.ConsoleIO = new CapturingConsoleIO(_consoleOutput);
				_cpu.SintranEmulation.FileBaseDirectory = _scratchRoot;
				_cpu.SintranEmulation.OnMonitorCallExecuted += RecordMonCall;
			}
		}

		[TearDown]
		public void TearDown()
		{
			if (_cpu != null && _cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.OnMonitorCallExecuted -= RecordMonCall;
			}

			SintranEmulation.UnimplBehavior = _savedBehavior;
			SintranEmulation.ResetUnimplementedMonReport();

			_cpu = null;
			_systemBus = null;
			_mem = null;

			// Best effort - a locked file must not fail a test that already made its point.
			try
			{
				if (_scratchRoot != null && Directory.Exists(_scratchRoot)) Directory.Delete(_scratchRoot, true);
			}
			catch (IOException)
			{
			}
		}

		/// <summary>
		/// Copy the SYSTEM data files into the scratch tree so tools can find what they read.
		/// </summary>
		/// <remarks>
		/// <para>
		/// A real tool reads data out of (SYSTEM): the LINKER looks for DDBTABLES-&lt;letter&gt;:VTM
		/// terminal definitions before it will do anything at all. Pointing the file base at an
		/// empty tree makes every one of those opens fail, which is a property of the harness and
		/// not of the emulator - so the files have to be there.
		/// </para>
		/// <para>
		/// Only the DATA files are copied, not the .DOM programs: 3.7 MB rather than 54 MB, and the
		/// DOMs are loaded by absolute path anyway. They are COPIES because a tool may write, and
		/// nothing here may touch the real user area.
		/// </para>
		/// </remarks>
		private void CopySystemDataFiles()
		{
			string sourceDir = Path.Combine(UsersRoot, "SYSTEM");
			if (!Directory.Exists(sourceDir)) return;

			string targetDir = Path.Combine(_scratchRoot, "SYSTEM");
			Directory.CreateDirectory(targetDir);

			string[] files = Directory.GetFiles(sourceDir);
			for (int i = 0; i < files.Length; i++)
			{
				if (files[i].EndsWith(".DOM", StringComparison.OrdinalIgnoreCase)) continue;
				File.Copy(files[i], Path.Combine(targetDir, Path.GetFileName(files[i])), true);
			}
		}

		private void RecordMonCall(int monNumber, string name, bool success)
		{
			// On failure record the SINTRAN error code as well. "OPEN ERR" on its own says a call
			// failed but not why, and the why is the whole point of watching a real program.
			string outcome = success ? "ok" : $"ERR({_cpu.regs.I1})";
			_monCalls.Add($"{Convert.ToString(monNumber, 8)}B {name} {outcome}");
		}

		/// <summary>Render CR, LF and NUL visibly so captured output stays on one line.</summary>
		private static string Escape(string s)
		{
			StringBuilder sb = new StringBuilder(s.Length + 16);
			for (int i = 0; i < s.Length; i++)
			{
				char c = s[i];
				if (c == '\r') sb.Append("\\r");
				else if (c == '\n') sb.Append("\\n");
				else if (c == '\0') sb.Append("\\0");
				else if (c < 0x20 || c > 0x7E) sb.Append('.');
				else sb.Append(c);
			}
			return sb.ToString();
		}

		/// <summary>Run until the program halts, crashes, or the cycle budget runs out.</summary>
		// CONVERT-DOM on the SintranEmulation lane (2026-09-12, teammate's lane call + Ronny's
		// "did the file expand?"). LANE LABEL: this is CpuND500 + our C SintranEmulation (NO real
		// SINTRAN). A :DOM here is "hack-free grow on the EMULATION lane", NOT the real-SINTRAN-
		// forwarded goal (that grow is un-sourced: the swapper never routes a fresh uninitialized
		// page to fn4). It exercises our SintranEmulation grow path end to end via the real convert.
		[Test]
		public void ConvertDom_GrowsAndPersistsOutput_OnEmulationLane()
		{
			// Stage the source domain + DESCRIPTION-FILE the convert reads, extracted from
			// D:\BIGDISK0-L-CONVDOM.IMG into D:\ND\500\ND500USERS-CONVSTAGE (ndtool -x -d).
			string stage = @"D:\ND\500\ND500USERS-CONVSTAGE";
			Assert.That(Directory.Exists(stage), Is.True, $"staged source domain not found at {stage}");
			CopyStagedDir(Path.Combine(stage, "DOMAIN-USER"), Path.Combine(_scratchRoot, "DOMAIN-USER"));
			CopyStagedDir(Path.Combine(stage, "SYSTEM"), Path.Combine(_scratchRoot, "SYSTEM"));

			// Feed the one-shot device-0 command line: <dest> <source>. The convert reads it before
			// printing anything, so it must be waiting on the read.
			// INTERACTIVE CONV: shell needs the VERB (teammate 2026-09-12): the convert enters its
			// CONV: shell on this lane, so the command must be "CONVERT-DOMAIN <dest> <source> <linked>
			// <progress>" (all args inline so it doesn't stop at sub-prompts), then EXIT to reach MON 0B.
			// (The bare "<dest> <source>" one-shot form misparsed as an unknown CONV: command -> OPEN ERR46 + PGF.)
			_cpu.SintranEmulation.ConsoleIO = new FeedingConsoleIO(_consoleOutput,
				"CONVERT-DOMAIN WPD-CONV (DOMAIN-USER)WP-DUMMY-ENCRYPT N Y\rEXIT\r");

			string dom = Path.Combine(UsersRoot, "SYSTEM", "CONVERT-DOM-A03.DOM");
			Assert.That(File.Exists(dom), Is.True, $"CONVERT-DOM-A03.DOM not found at {dom}");

			// DUMP the convert's segment descriptors (DataMINP/MAXP) so we know whether the
			// crash address (0x080F01B0 = ~page 0x1E0=480 into the segment) is within DataMINP
			// (loader fix covers it) or beyond it toward DataMAXP (needs demand-grow).
			try
			{
				byte[] allb = File.ReadAllBytes(dom);
				byte[] hdrb = new byte[4096];
				Array.Copy(allb, hdrb, 4096);
				var hdr = new RetroCore.CPU.ND500.Helpers.Headers.DOMHeader(hdrb);
				for (int s = 0; s < RetroCore.CPU.ND500.Helpers.Headers.DOMHeader.MAX_SEGMENTS; s++)
				{
					var sd = hdr.SegmentDescriptors[s];
					if (sd == null || !sd.IsPresent) continue;
					TestContext.WriteLine($"[emulation-lane] SEGDESC seg{s}: progSZ={sd.ProgramSZ} progMINP={sd.ProgramMINP} progMAXP={sd.ProgramMAXP} "
						+ $"dataSZ={sd.DataSZ} dataMINP={sd.DataMINP} dataMAXP={sd.DataMAXP} hasProg={sd.HasProgram} hasData={sd.HasData}");
				}
			}
			catch (Exception hx) { TestContext.WriteLine($"[emulation-lane] SEGDESC dump failed: {hx.Message}"); }

			_cpu.LoadDOMFile(dom, targetDomain: 1, autoStart: true);
			int cycles = 0;
			string crash = null;
			try { cycles = RunUntilHalt(maxCycles: 40_000_000); }
			catch (Exception ex) { crash = ex.GetType().Name + ": " + ex.Message; }
			if (crash != null) TestContext.WriteLine($"[emulation-lane] RUN THREW: {crash}");

			DumpMonCalls();
			TestContext.WriteLine($"[emulation-lane] cycles={cycles} stopMode={_cpu.StopMode}");
			TestContext.WriteLine($"[emulation-lane] Output: \"{Escape(_consoleOutput.ToString())}\"");
			TestContext.WriteLine(SintranEmulation.GetUnimplementedMonReport());

			bool sawFinished = _consoleOutput.ToString().Contains("Finished");
			bool sawMon0B = _monCalls.Exists(c => c.StartsWith("0B "));
			string outGuest = SintranPath.TranslateToHost("WPD-CONV", "DOM", _scratchRoot, SintranPath.DefaultUser);
			string outSystem = SintranPath.TranslateToHost("(SYSTEM)WPD-CONV", "DOM", _scratchRoot, SintranPath.DefaultUser);
			string outPath = File.Exists(outGuest) ? outGuest : outSystem;
			TestContext.WriteLine($"[emulation-lane] output GUEST={outGuest} exists={File.Exists(outGuest)}; SYSTEM={outSystem} exists={File.Exists(outSystem)}");
			long outLen = File.Exists(outPath) ? new FileInfo(outPath).Length : -1;
			TestContext.WriteLine($"[emulation-lane] MON0B={sawMon0B} Finished={sawFinished} outputBytes={outLen}");
			if (outLen > 0)
			{
				byte[] domBytes = File.ReadAllBytes(outPath);
				string ascii = Encoding.ASCII.GetString(domBytes);
				string flag = domBytes.Length > 0x11 ? $"{domBytes[0x10]:X2}{domBytes[0x11]:X2}" : "??";
				TestContext.WriteLine($"[emulation-lane] :DOM {domBytes.Length}B flag@0x10=0x{flag} "
					+ $"CR_EXISTS={ascii.Contains("CR_EXISTS")} CR_SCRAMBL={ascii.Contains("CR_SCRAMBL")}");
			}
			Assert.That(outLen, Is.GreaterThan(0),
				"emulation-lane: WPD-CONV:DOM must persist with real data via our SINTRAN grow-on-write. "
				+ "If 0/absent, the report above names the unimplemented MON / grow gap (teammate's SintranEmulation fix).");
		}

		private static void CopyStagedDir(string srcDir, string dstDir)
		{
			if (!Directory.Exists(srcDir)) return;
			Directory.CreateDirectory(dstDir);
			foreach (string f in Directory.GetFiles(srcDir))
				File.Copy(f, Path.Combine(dstDir, Path.GetFileName(f)), true);
		}

		// ALIGN WITH nd500x (Ronny 2026-09-15 "Please align with nd500x in wsl"). Our emulated
		// lane must convert LED-B03 exactly the way nd500x does and produce a BYTE-IDENTICAL
		// LED-NEW:DOM. Source (LED-B03.PSEG/DSEG), DESCRIPTION-FILE and nd500x's GOLDEN output
		// LED-NEW.DOM were copied out of WSL ~/ND500USERS/SYSTEM into the stage below.
		// nd500x's invocation: CONVERT-DOM-A03 LED-NEW LED-B03 NO YES  (dest, src, linked=NO,
		// progress=YES). Golden = 625949 bytes, md5 b62bdcb3fee3487331ac19170861f50b.
		// LANE LABEL: CpuND500 + C# SintranEmulation (NO real SINTRAN) - the lane that mirrors
		// nd500x's emulated-MON grow-on-fault, which our ConvertDom_GrowsAndPersistsOutput test
		// already proves works. This raises the bar from "persists something" to "matches nd500x".
		[Test]
		public void ConvertDom_LedB03_MatchesNd500xGolden_OnEmulationLane()
		{
			string stage = @"D:\ND\500\CONVERT-DOMAIN\nd500x-align";
			string stageSystem = Path.Combine(stage, "SYSTEM");
			Assert.That(Directory.Exists(stageSystem), Is.True,
				$"staged LED-B03 source not found at {stageSystem} (needs LED-B03.PSEG/DSEG + DESCRIPTION-FILE.DESC + golden LED-NEW.DOM)");

			string golden = Path.Combine(stageSystem, "LED-NEW.DOM");
			Assert.That(File.Exists(golden), Is.True, $"nd500x golden LED-NEW.DOM not found at {golden}");
			long goldenLen = new FileInfo(golden).Length;

			// STAGE ONLY THE SOURCE, NEVER THE GOLDEN. The output writes to LED-NEW:DOM in this
			// scratch tree, so copying the golden here would let a convert that did NOTHING pass by
			// comparing the pre-staged golden to itself.
			//
			// LAYOUT MIRRORS nd500x's RESOLUTION (measured from its MON log): running as GUEST, the
			// convert reads (GUEST)DESCRIPTION-FILE:DESC, whose LED-B03 entry points its segments at
			// (211160B03-XX-01D:FLOPPY-USER)LED-B03:PSEG/DSEG -> host dir FLOPPY-USER. So the GUEST
			// DESCRIPTION-FILE and the FLOPPY-USER segments are what make the source resolvable. (The
			// SYSTEM copy has a DIFFERENT DESCRIPTION-FILE that does not resolve the source.)
			Directory.CreateDirectory(Path.Combine(_scratchRoot, "GUEST"));
			string guestDesc = Path.Combine(stage, "GUEST", "DESCRIPTION-FILE.DESC");
			Assert.That(File.Exists(guestDesc), Is.True, $"staged GUEST DESCRIPTION-FILE missing: {guestDesc}");
			File.Copy(guestDesc, Path.Combine(_scratchRoot, "GUEST", "DESCRIPTION-FILE.DESC"), true);
			Directory.CreateDirectory(Path.Combine(_scratchRoot, "FLOPPY-USER"));
			foreach (string src in new[] { "LED-B03.PSEG", "LED-B03.DSEG" })
			{
				string s = Path.Combine(stage, "FLOPPY-USER", src);
				Assert.That(File.Exists(s), Is.True, $"staged FLOPPY-USER source missing: {s}");
				File.Copy(s, Path.Combine(_scratchRoot, "FLOPPY-USER", src), true);
			}

			// The output must NOT exist before the convert runs, so a pass proves the convert
			// created it (not that it was staged).
			string outGuest = SintranPath.TranslateToHost("LED-NEW", "DOM", _scratchRoot, SintranPath.DefaultUser);
			string outSystem = SintranPath.TranslateToHost("(SYSTEM)LED-NEW", "DOM", _scratchRoot, SintranPath.DefaultUser);
			foreach (string p in new[] { outGuest, outSystem })
				if (File.Exists(p)) File.Delete(p);
			Assert.That(File.Exists(outGuest) || File.Exists(outSystem), Is.False,
				"pre-condition: LED-NEW:DOM must not exist before the convert");

			// NON-INTERACTIVE INVOCATION (align with nd500x, 2026-09-15). nd500x runs the convert
			// with its args in the COMMAND BUFFER (device 0): it reads them via ~24x INBT and runs
			// ONE-SHOT (OPEN/FSCNT/CRALF/SMAX/CLOSE, 44 MON calls, ">> Finished <<"). Feeding the
			// "CONVERT-DOMAIN ..." verb into the TERMINAL (device 1) instead makes our convert enter
			// its INTERACTIVE CONV: full-screen shell (EESCF/DESCF/DVIO cursor I/O, 62 MON calls),
			// whose screen-dispatch code crashes on LED-B03's larger data. Matching nd500x's
			// invocation is the alignment: put "<dest> <source> <linked> <progress>" in the command
			// buffer (bare source name resolves own-dir-then-SYSTEM, same as nd500x's "LED-B03").
			_cpu.SintranEmulation.SetCommandBuffer("LED-NEW LED-B03 NO YES");
			_cpu.SintranEmulation.ConsoleIO = new FeedingConsoleIO(_consoleOutput, "");

			string dom = Path.Combine(UsersRoot, "SYSTEM", "CONVERT-DOM-A03.DOM");
			Assert.That(File.Exists(dom), Is.True, $"CONVERT-DOM-A03.DOM not found at {dom}");

			_cpu.LoadDOMFile(dom, targetDomain: 1, autoStart: true);
			int cycles = 0;
			string crash = null;
			string crashDetail = null;
			try { cycles = RunUntilHalt(maxCycles: 200_000_000); }
			catch (Exception ex)
			{
				crash = ex.GetType().Name + ": " + ex.Message;
				crashDetail = $"P=0x{_cpu.regs.P:X8} B=0x{_cpu.regs.B:X8} L=0x{_cpu.regs.L:X8} R=0x{_cpu.regs.R:X8}"
					+ $"\r\nEX: {ex}";
			}

			DumpMonCalls();
			string console = _consoleOutput.ToString();
			bool sawFinished = console.Contains("Finished");
			bool sawMon0B = _monCalls.Exists(c => c.StartsWith("0B "));

			string outPath = File.Exists(outGuest) ? outGuest : outSystem;
			long outLen = File.Exists(outPath) ? new FileInfo(outPath).Length : -1;

			// Byte compare (only meaningful if the convert produced a file).
			int firstDiff = -2;
			int lenGot = -1;
			if (outLen > 0)
			{
				byte[] got = File.ReadAllBytes(outPath);
				byte[] want = File.ReadAllBytes(golden);
				lenGot = got.Length;
				int n = Math.Min(got.Length, want.Length);
				firstDiff = -1;
				for (int i = 0; i < n; i++) { if (got[i] != want[i]) { firstDiff = i; break; } }
				if (firstDiff < 0 && got.Length != want.Length) firstDiff = n;
			}

			// Persist a transcript I can read regardless of the harness swallowing TestContext.
			string resultFile = Path.Combine(Path.GetTempPath(), "led-align-result.txt");
			try
			{
				System.Text.StringBuilder mc = new System.Text.StringBuilder();
				for (int i = 0; i < _monCalls.Count; i++) mc.Append($"  {i}: {_monCalls[i]}\r\n");
				File.WriteAllText(resultFile,
					$"crash={crash}\r\ncrashDetail={crashDetail}\r\ncycles={cycles}\r\nstopMode={_cpu.StopMode}\r\n"
					+ $"sawFinished={sawFinished} sawMon0B={sawMon0B}\r\n"
					+ $"outPath={outPath}\r\noutBytes={outLen} goldenBytes={goldenLen} lenGot={lenGot} firstDiff={firstDiff}\r\n"
					+ $"monCalls={_monCalls.Count} (last 20):\r\n{mc}"
					+ $"console=\r\n{Escape(console)}\r\n");
			}
			catch { /* best effort */ }

			TestContext.WriteLine($"[led-align] crash={crash} cycles={cycles} stopMode={_cpu.StopMode} Finished={sawFinished} MON0B={sawMon0B}");
			TestContext.WriteLine($"[led-align] outPath={outPath} outBytes={outLen} goldenBytes={goldenLen} firstDiff={firstDiff}");
			TestContext.WriteLine($"[led-align] result written to {resultFile}");
			TestContext.WriteLine($"[led-align] Output: \"{Escape(console)}\"");
			TestContext.WriteLine(SintranEmulation.GetUnimplementedMonReport());

			Assert.That(outLen, Is.GreaterThan(0),
				$"emulation-lane: convert did not produce LED-NEW:DOM (Finished={sawFinished} MON0B={sawMon0B} crash={crash}). See {resultFile} and the MON report above.");
			Assert.That(lenGot, Is.EqualTo(goldenLen),
				$"LED-NEW:DOM size {lenGot} must match nd500x golden {goldenLen}; firstDiff={firstDiff}. See {resultFile}");
			Assert.That(firstDiff, Is.EqualTo(-1),
				$"LED-NEW:DOM must be byte-identical to nd500x golden; first diff at {(firstDiff < 0 ? "n/a" : "0x" + firstDiff.ToString("X"))}. See {resultFile}");
		}

		private int RunUntilHalt(int maxCycles)
		{
			int cycles = 0;
			while ((_cpu.StopMode & (StopMode.CRASHED | StopMode.HALT)) == 0
				&& cycles < maxCycles)
			{
				_cpu.ExecuteOne();
				cycles++;
			}
			return cycles;
		}

		/// <summary>Print the MON calls the program made, so a failure names what it was doing.</summary>
		private void DumpMonCalls()
		{
			TestContext.WriteLine($"MON calls made: {_monCalls.Count}");

			// Print EVERY call for a short run. An abridged dump cost a wrong conclusion here once
			// already: with first-20-and-last-40 on an 89-call run, the 50B OPEN sat in the hidden
			// middle and the trace read as "this program never opens a file".
			const int printEverythingUpTo = 200;
			if (_monCalls.Count <= printEverythingUpTo)
			{
				for (int i = 0; i < _monCalls.Count; i++)
				{
					TestContext.WriteLine($"  {i}: {_monCalls[i]}");
				}
				return;
			}

			// Long runs are one call repeating; what matters is how it started and where it stopped.
			for (int i = 0; i < 20; i++)
			{
				TestContext.WriteLine($"  {i}: {_monCalls[i]}");
			}
			TestContext.WriteLine($"  ... {_monCalls.Count - 60} more (see the distinct-call summary below) ...");
			for (int i = _monCalls.Count - 40; i < _monCalls.Count; i++)
			{
				TestContext.WriteLine($"  {i}: {_monCalls[i]}");
			}

			// A summary of DISTINCT calls, so nothing can hide in the elided middle again.
			Dictionary<string, int> distinct = new Dictionary<string, int>();
			for (int i = 0; i < _monCalls.Count; i++)
			{
				int n;
				distinct[_monCalls[i]] = distinct.TryGetValue(_monCalls[i], out n) ? n + 1 : 1;
			}
			TestContext.WriteLine($"Distinct calls ({distinct.Count}):");
			Dictionary<string, int>.Enumerator e = distinct.GetEnumerator();
			while (e.MoveNext())
			{
				TestContext.WriteLine($"  {e.Current.Key} x{e.Current.Value}");
			}
			// Escaped, on ONE line. The program's output is full of CR/LF, and printing it raw made
			// a multi-line block that looked EMPTY when read through a filter - which cost a wrong
			// diagnosis before this was fixed.
			TestContext.WriteLine($"Console output ({_consoleOutput.Length} chars): \"{Escape(_consoleOutput.ToString())}\"");
			TestContext.WriteLine(SintranEmulation.GetUnimplementedMonReport());
		}

		/// <summary>
		/// Run one DOM from the GUEST area and return what came out, for the survey below.
		/// </summary>
		private string RunGuestDom(string domName, out StopMode stop, out int monCallCount)
		{
			string path = Path.Combine(UsersRoot, "GUEST", domName);
			Assert.That(File.Exists(path), Is.True, $"{domName} not found at {path}");

			_cpu.LoadDOMFile(path, targetDomain: 1, autoStart: true);
			RunUntilHalt(maxCycles: 2000000);

			stop = _cpu.StopMode;
			monCallCount = _monCalls.Count;
			return _consoleOutput.ToString();
		}

		/// <summary>
		/// Every compiled program in the GUEST area runs without crashing and produces output.
		/// </summary>
		/// <remarks>
		/// <para>
		/// HELLO is one program exercising one path. These are the rest of the real, linked
		/// binaries sitting in the user area - C and Pascal, from the same toolchain. Running them
		/// all is the cheapest broad check available that the monitor calls behave for programs
		/// nobody wrote a test around.
		/// </para>
		/// <para>
		/// The bar is deliberately low and honest: do not CRASH, and print something. Asserting
		/// exact text for each would mean encoding output nobody has verified against real
		/// hardware, which would be a guess dressed as a test.
		/// </para>
		/// </remarks>
		// HELLO2.DOM is deliberately NOT here: its first 4096 bytes are all zeros, so it is not a
		// domain file at all despite the name. See NotADomainFile_IsRejectedWithAClearMessage.
		[TestCase("HELLO.DOM", TestName = "GuestProgram_HELLO")]
		[TestCase("HELLO-P.DOM", TestName = "GuestProgram_HELLO_P_Pascal")]
		[TestCase("HELLO-P2.DOM", TestName = "GuestProgram_HELLO_P2_Pascal")]
		[TestCase("BOUT.DOM", TestName = "GuestProgram_BOUT")]
		[TestCase("BPROG.DOM", TestName = "GuestProgram_BPROG")]
		public void GuestProgram_RunsWithoutCrashing(string domName)
		{
			StopMode stop;
			int monCallCount;
			string output = RunGuestDom(domName, out stop, out monCallCount);

			TestContext.WriteLine($"{domName}: {monCallCount} MON calls, stopMode={stop}");
			TestContext.WriteLine($"Output ({output.Length} chars): \"{Escape(output)}\"");
			TestContext.WriteLine(SintranEmulation.GetUnimplementedMonReport());

			Assert.That((stop & StopMode.CRASHED), Is.EqualTo((StopMode)0),
				$"{domName} crashed - a real linked program must not fall over in the monitor calls");
			Assert.That(output.Length, Is.GreaterThan(0),
				$"{domName} printed nothing - a program that halts cleanly having written nothing is the silent-success shape");
		}

		/// <summary>
		/// HELLO-P2 opens RESULT:DATA, writes its result and closes it - the file-system round trip
		/// no console-only program touches.
		/// </summary>
		/// <remarks>
		/// <para>
		/// PLANC opens the file with its name IN QUOTES - <c>'"RESULT"'</c> - which is SINTRAN's own
		/// way of saying "create this if it does not exist" (ND-60.128.5 SINTRAN III Reference
		/// Manual: "If the file does not exist, it is created by giving the name in quotes. It will
		/// be an indexed file."). Nothing stripped those quotes, so the open looked for a file whose
		/// name really did begin and end with a double quote - characters that are not even legal in
		/// a Windows path - and failed with 46. This test is what found that.
		/// </para>
		/// <para>
		/// Two wrong turns on the way, both worth recording. The failed open made the program look
		/// like the silent-success defect the audit was chasing: it prints "SUM WRITTEN TO
		/// RESULT:DATA" whether the open worked or not. And the abridged MON dump hid the OPEN
		/// entirely, so the trace read as "this program never opens a file" - which is why the dump
		/// now prints every call for a short run.
		/// </para>
		/// <para>
		/// The program reads two numbers first and gets EOF, so the sum it formats is a row of
		/// asterisks - a PLANC field overflow, correct for no input, and not what this is about.
		/// </para>
		/// </remarks>
		[Test]
		public void HelloP2_OpensWritesAndClosesItsResultFile()
		{
			// Nothing is pre-created. PLANC opens the name IN QUOTES ('"RESULT"'), which is SINTRAN's
			// own instruction to create the file if it does not exist (ND-60.128.5).
			string resultPath = SintranPath.TranslateToHost("RESULT", "DATA", _scratchRoot, SintranPath.DefaultUser);
			Assert.That(File.Exists(resultPath), Is.False, "Setup check: the file must NOT exist before the run");

			StopMode stop;
			int monCallCount;
			string output = RunGuestDom("HELLO-P2.DOM", out stop, out monCallCount);

			DumpMonCalls();
			TestContext.WriteLine($"Output: \"{Escape(output)}\"");

			bool openSucceeded = false;
			bool closeSucceeded = false;
			for (int i = 0; i < _monCalls.Count; i++)
			{
				if (_monCalls[i] == "50B OPEN ok") openSucceeded = true;
				if (_monCalls[i] == "43B CLOSE ok") closeSucceeded = true;
			}

			Assert.That(openSucceeded, Is.True,
				"MON 50B OPEN must succeed on the pre-created RESULT:DATA - the error code is in the call dump above");
			Assert.That(closeSucceeded, Is.True,
				"MON 43B CLOSE must succeed - a failed close is where buffered output gets lost");

			Assert.That(output, Does.Contain("SUM WRITTEN TO RESULT"),
				"The program must report that it wrote the file");

			byte[] contents = File.ReadAllBytes(resultPath);
			TestContext.WriteLine($"RESULT:DATA is {contents.Length} bytes: \"{Escape(Encoding.ASCII.GetString(contents))}\"");

			Assert.That(contents.Length, Is.GreaterThan(0),
				"The file must actually have content - a successful open and close around a write that went nowhere is the silent-success bug with every call reporting ok");
		}

		/// <summary>
		/// The real ND-500 tools start up, print their banner and exit on EOF without hitting a
		/// monitor call we have not implemented.
		/// </summary>
		/// <remarks>
		/// <para>
		/// These are the shipped Norsk Data tools out of the SYSTEM area - the linker, the PLANC
		/// compiler, CAT-500, LED, the C compiler. They are command-driven, so with no input they
		/// get EOF, print their banner and leave. That short path is still worth far more than the
		/// toy programs: a real tool's startup touches terminal setup, the file system and the
		/// segment machinery before it ever reads a command.
		/// </para>
		/// <para>
		/// The unimplemented-MON behaviour is HALT for this fixture, so a gap stops the run and the
		/// assertion below names the call. That is the point: this is the cheapest way to find out
		/// which monitor calls the real toolchain actually needs.
		/// </para>
		/// </remarks>
		/// <remarks>
		/// <para>
		/// The LINKER is here because it now runs and talks. It used to make 160,622 monitor calls
		/// over five million cycles, print nothing and never halt. Two fixes changed that: the
		/// own-directory-then-(SYSTEM) lookup fallback, so it can find DDBTABLES:VTM at all, and
		/// MON 162B OUTST's 2-argument form, which was writing zero bytes and reporting success.
		/// It now exits in 14 calls and 8,834 cycles with a real diagnostic.
		/// </para>
		/// <para>
		/// Two others still do NOT start, and are recorded in
		/// DOCS\ND500_SHELL_TELNET_HANDOFF_2026-08-02.md rather than left here as permanently red
		/// tests: CONVERT-DOM-A03 and AUTOMAKE-500-C00 both take a CPU trap during startup. PLANC
		/// has its own test below because it reaches its prompt but does not exit.
		/// </para>
		/// </remarks>

		[TestCase("CPU-STAT.DOM", TestName = "SystemTool_CPU_STAT")]
		[TestCase("CAT-CAT5-B06.DOM", TestName = "SystemTool_CAT_500")]
		[TestCase("NC-A06.DOM", TestName = "SystemTool_NC_CCompiler")]
		public void SystemTool_StartsUpWithoutHittingAnUnimplementedCall(string domName)
		{
			string path = Path.Combine(UsersRoot, "SYSTEM", domName);
			Assert.That(File.Exists(path), Is.True, $"{domName} not found at {path}");

			_cpu.LoadDOMFile(path, targetDomain: 1, autoStart: true);
			int cycles = RunUntilHalt(maxCycles: 5000000);

			string output = _consoleOutput.ToString();
			StopMode stop = _cpu.StopMode;

			TestContext.WriteLine($"{domName}: {_monCalls.Count} MON calls, {cycles} cycles, stopMode={stop}");
			TestContext.WriteLine($"Output ({output.Length} chars): \"{Escape(output)}\"");
			DumpMonCalls();

			string unimplemented = SintranEmulation.GetUnimplementedMonReport();
			TestContext.WriteLine(unimplemented);

			Assert.That(unimplemented, Does.Contain("No unimplemented"),
				$"{domName} needs a monitor call we have not implemented - the report above names it, and that is a real gap in the emulation");
			Assert.That((stop & StopMode.CRASHED), Is.EqualTo((StopMode)0),
				$"{domName} crashed during startup");
			Assert.That(output.Length, Is.GreaterThan(0),
				$"{domName} printed nothing at all - a real ND tool announces itself before it reads a command");
		}

		/// <summary>
		/// CPU-STAT decodes our machine identity and prints values that make sense.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This is a REAL Norsk Data tool reading MON 262B CPUST and interpreting every byte. It is
		/// the independent check that the identity bytes are right, and it settles the last parked
		/// port disagreement (DOCS\ND500_MON_PORT_DISAGREEMENTS.md #5) with evidence rather than
		/// argument: the C reported 0/0/0/500 for these fields, which would have made this tool
		/// print an unknown CPU type, a meaningless instruction set and the wrong model.
		/// </para>
		/// <para>
		/// Every value asserted below is one this tool DECODED - the text in brackets is the tool's
		/// own lookup, not ours.
		/// </para>
		/// </remarks>
		[Test]
		public void CpuStat_DecodesOurMachineIdentityCorrectly()
		{
			string path = Path.Combine(UsersRoot, "SYSTEM", "CPU-STAT.DOM");
			Assert.That(File.Exists(path), Is.True, $"CPU-STAT.DOM not found at {path}");

			_cpu.LoadDOMFile(path, targetDomain: 1, autoStart: true);
			RunUntilHalt(maxCycles: 5000000);

			string output = _consoleOutput.ToString();
			TestContext.WriteLine($"CPU-STAT says:\n{output}");

			Assert.That(output, Does.Contain("ND-110 48-bit floating"),
				"Byte 2 must decode as the ND-110/CX front end - the C's 0 is not a valid ND-100-family CPU type at all");
			Assert.That(output, Does.Contain("with 16 pits"),
				"Byte 3 must decode as the 16-PIT micro-segment administration");
			Assert.That(output, Does.Contain("11930"),
				"Bytes 4:5 must be the MICRO-5800-B30 control-store version");
			Assert.That(output, Does.Contain("5800"),
				"Bytes 6:7 carry the MODEL number, and this machine is an ND-5800 - the C reported 500");
			Assert.That(output, Does.Contain("Sintran III VSX-500"),
				"Byte 8 must decode as the VSX-500 operating system");
		}

		/// <summary>
		/// The LINKER finds its terminal-definition file FIRST TIME and gets through terminal setup.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Three separate fixes were needed before this worked, and each one only became visible
		/// after the one before it:
		/// </para>
		/// <list type="number">
		/// <item><description>
		/// The own-directory-then-(SYSTEM) lookup fallback, without which all 73 opens failed with
		/// 46 and the linker spun forever - 160,622 monitor calls, no output.
		/// </description></item>
		/// <item><description>
		/// MON 162B OUTST's 2-argument form, which wrote nothing and reported success. Fixing it
		/// revealed the linker's real complaint: "Format of found DDBTABLES is not supported".
		/// </description></item>
		/// <item><description>
		/// ABBREVIATED name resolution. That complaint was the linker rejecting the WRONG file: it
		/// asks for DDBTABLES-G and the disk holds DDBTABLES-G06, so without COMPS matching it fell
		/// through to DDBTABLES-E and refused its format.
		/// </description></item>
		/// </list>
		/// <para>
		/// It now opens the right file on the FIRST attempt, reads it, closes it, and configures the
		/// terminal (17B MSTTY, 76B SETBS, 4B BRKM, 313B IBRISZ) before settling into its input
		/// loop. Like PLANC it does not exit on EOF, so this checks the startup path and says so
		/// rather than pretending the linker "works".
		/// </para>
		/// </remarks>
		[Test]
		public void Linker_FindsItsTerminalDefinitionFileFirstTime()
		{
			string path = Path.Combine(UsersRoot, "SYSTEM", "LINKER-B01.DOM");
			Assert.That(File.Exists(path), Is.True, $"LINKER-B01.DOM not found at {path}");

			_cpu.LoadDOMFile(path, targetDomain: 1, autoStart: true);
			RunUntilHalt(maxCycles: 3000000);

			DumpMonCalls();
			TestContext.WriteLine(SintranEmulation.GetUnimplementedMonReport());

			int opensAttempted = 0;
			int opensFailed = 0;
			bool setTerminalType = false;
			for (int i = 0; i < _monCalls.Count; i++)
			{
				if (_monCalls[i].StartsWith("50B OPEN")) opensAttempted++;
				if (_monCalls[i].StartsWith("50B OPEN ERR")) opensFailed++;
				if (_monCalls[i].StartsWith("17B MSTTY")) setTerminalType = true;
			}

			Assert.That(SintranEmulation.GetUnimplementedMonReport(), Does.Contain("No unimplemented"),
				"The linker must not need a monitor call we have not implemented");
			Assert.That((_cpu.StopMode & StopMode.CRASHED), Is.EqualTo((StopMode)0),
				"The linker must not crash during startup");
			Assert.That(opensFailed, Is.EqualTo(0),
				"Every open must succeed - 73 failures here is the abbreviation and SYSTEM lookup being wrong again");
			// Was == 1 while the linker stalled right after the VTM read. The 2026-08-09 INBT/DVINST
			// suspend fixes let startup continue past that point, so it now legitimately opens more
			// files (UE-ERMSG--C:ERR, Linker:INIT, Linker:HELP, LINKER:INIT - all seen in the C
			// emulator's monlog too). Alphabet-walking is caught by opensFailed == 0 above: the
			// COMPS abbreviation bug produced 73 FAILED opens, not extra successful ones.
			Assert.That(opensAttempted, Is.GreaterThanOrEqualTo(1),
				"It must open DDBTABLES - zero opens means startup never reached the terminal setup");
			Assert.That(setTerminalType, Is.True,
				"It must get far enough to configure the terminal - that only happens after the VTM is read successfully");
		}

		/// <summary>
		/// The DOM loader must place the linker's initialized DATA byte-exactly.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Probe for the LINKER-B01 Sloca crash (PV at 0xB0002872 on garbage descriptor
		/// 0x542D4F51): the linker's DATA segment carries initialized descriptor tables and text
		/// (e.g. at file offset 0xA0D30: pointer 0xB0049430, "SINTRAN-III", the text "0"), and the
		/// C emulator's run reads '0' (0x30) at D:0x49550 while the C# run reads blank - with
		/// every guest instruction PC and every MON output verified identical up to that read. The
		/// only writer left is the loader.
		/// </para>
		/// <para>
		/// The file-to-virtual delta 0x57810 comes from the DOM's own self-referential descriptors:
		/// the entry at file 0xA1560 holds pointer 0xB0049D5C followed by its text " SINTRAN-III
		/// VSE" at file 0xA156C, and 0xA156C - 0x49D5C = 0x57810 (the next entry confirms it).
		/// So virtual D:0x49520..0x49580 must equal file bytes 0xA0D30..0xA0D90.
		/// </para>
		/// </remarks>
		[Test]
		public void Linker_DataSegmentLoadsByteExactly()
		{
			string path = Path.Combine(UsersRoot, "SYSTEM", "LINKER-B01.DOM");
			Assert.That(File.Exists(path), Is.True, $"LINKER-B01.DOM not found at {path}");

			_cpu.LoadDOMFile(path, targetDomain: 1, autoStart: true);

			byte[] file = File.ReadAllBytes(path);
			const uint virtStart = 0xB0049520;
			// Delta = DataLB of segment 22 (descriptor at file 0x724+28: LB=0x57800, FLA=0), so
			// virtual V maps to file V+0x57800. (An earlier 0x57810 guess from descriptor
			// self-references was wrong - the text does not directly follow its descriptor.)
			const int fileStart = 0x57800 + 0x49520;
			const int length = 0x60;

			var memDump = new StringBuilder("guest D-space window:");
			for (int i = 0; i < length; i++)
			{
				if ((i & 15) == 0) memDump.Append($"\n  0x{(virtStart + (uint)i):X8}:");
				memDump.Append($" {(byte)_cpu.ReadVirtualMemory(virtStart + (uint)i):X2}");
			}
			TestContext.WriteLine(memDump.ToString());

			var sb = new StringBuilder();
			int mismatches = 0;
			for (int i = 0; i < length; i++)
			{
				byte fromMem = (byte)_cpu.ReadVirtualMemory(virtStart + (uint)i);
				byte fromFile = file[fileStart + i];
				if (fromMem != fromFile)
				{
					mismatches++;
					if (mismatches <= 16)
					{
						sb.AppendLine($"  D:0x{(virtStart + (uint)i):X8} mem=0x{fromMem:X2} file[0x{(fileStart + i):X}]=0x{fromFile:X2}");
					}
				}
			}
			TestContext.WriteLine(mismatches == 0
				? "DATA window matches the file byte-exactly"
				: $"{mismatches}/{length} bytes differ:\n" + sb);

			Assert.That(mismatches, Is.EqualTo(0),
				"The loader must place the linker's initialized DATA byte-exactly - a shifted or " +
				"dropped region here is the root of the Sloca descriptor crash");
		}

		/// <summary>
		/// The PLANC compiler starts up and reaches its command prompt.
		/// </summary>
		/// <remarks>
		/// It does not then exit: with no input it sits at the "*" prompt rather than treating EOF
		/// as a reason to leave, so this checks the startup path only and does not require a halt.
		/// Saying that plainly is better than a test that quietly runs five million cycles and
		/// claims the compiler "works".
		/// </remarks>
		[Test]
		public void PlancCompiler_StartsUpAndReachesItsPrompt()
		{
			string path = Path.Combine(UsersRoot, "SYSTEM", "PLANC-500-G00.DOM");
			Assert.That(File.Exists(path), Is.True, $"PLANC-500-G00.DOM not found at {path}");

			_cpu.LoadDOMFile(path, targetDomain: 1, autoStart: true);
			RunUntilHalt(maxCycles: 3000000);

			string output = _consoleOutput.ToString();
			TestContext.WriteLine($"Output: \"{Escape(output)}\"");
			TestContext.WriteLine(SintranEmulation.GetUnimplementedMonReport());

			Assert.That(SintranEmulation.GetUnimplementedMonReport(), Does.Contain("No unimplemented"),
				"PLANC must not need a monitor call we have not implemented");
			Assert.That((_cpu.StopMode & StopMode.CRASHED), Is.EqualTo((StopMode)0),
				"PLANC must not crash during startup");
			Assert.That(output, Does.Contain("PLANC COMPILER"),
				"PLANC must print its banner");
			Assert.That(output, Does.Contain("*"),
				"PLANC must reach its command prompt");
		}

		/// <summary>
		/// A file that is not a domain file is rejected by name and reason, not with a bare
		/// NullReferenceException from inside the loader.
		/// </summary>
		/// <remarks>
		/// HELLO2.DOM sits in the GUEST area with a .DOM name and 6 MB of length, but its 4096-byte
		/// header is all zeros - so the IsDomainFile flag is clear and DOMhdr comes back null. The
		/// loader used to walk straight into it and throw NullReferenceException from
		/// CpuND500.Loader.cs, naming neither the file nor the problem.
		/// </remarks>
		[Test]
		public void NotADomainFile_IsRejectedWithAClearMessage()
		{
			string notADom = Path.Combine(UsersRoot, "GUEST", "HELLO2.DOM");
			Assert.That(File.Exists(notADom), Is.True, $"HELLO2.DOM not found at {notADom}");

			ArgumentException ex = Assert.Throws<ArgumentException>(
				() => _cpu.LoadDOMFile(notADom, targetDomain: 1, autoStart: true));

			Assert.That(ex.Message, Does.Contain("HELLO2.DOM"),
				"The message must name the file - that is the first thing anyone needs");
			Assert.That(ex.Message, Does.Contain("DOMAIN file"),
				"The message must say what was wrong with it, not just that something was null");
		}

		/// <summary>
		/// The data this fixture needs must be present - a missing tree FAILS rather than skips.
		/// </summary>
		/// <remarks>
		/// Stated as its own test so the reason is unmistakable when it goes red on a machine that
		/// does not have the ND-500 user areas, instead of the run test failing with something
		/// confusing about entry points.
		/// </remarks>
		[Test]
		public void TheRealProgramAndUserAreaArePresent()
		{
			Assert.That(Directory.Exists(UsersRoot), Is.True,
				$"SINTRAN user areas not found at {UsersRoot} - this fixture runs a real program and cannot do it without them");
			Assert.That(File.Exists(HelloDom), Is.True,
				$"HELLO.DOM not found at {HelloDom}");
		}

		/// <summary>
		/// HELLO.DOM runs to completion and prints its greeting.
		/// </summary>
		/// <remarks>
		/// This is the check the MON audit could not make from reading code: a real compiled program
		/// making real monitor calls, in order, with the arguments its compiler chose. If any of the
		/// audit's changes broke output, string handling or the exit path, this is where it shows.
		/// </remarks>
		[Test]
		public void HelloDom_RunsToCompletionAndPrintsItsOutput()
		{
			Assert.That(File.Exists(HelloDom), Is.True, $"HELLO.DOM not found at {HelloDom}");

			var domFile = DOMLoaders.LoadDomFile(HelloDom);
			uint expectedEntryPoint = domFile.DOMhdr.common.STADDR;

			TestContext.WriteLine($"Entry point: 0x{expectedEntryPoint:X8}, language {domFile.DOMhdr.GetLanguageName()}");

			_cpu.LoadDOMFile(HelloDom, targetDomain: 1, autoStart: true);

			Assert.That(_cpu.Registers.PC, Is.EqualTo(expectedEntryPoint),
				"PC must be the DOM's entry point before the program starts");

			int cycles = RunUntilHalt(maxCycles: 2000000);

			DumpMonCalls();

			TestContext.WriteLine($"Stopped after {cycles} cycles, stopMode={_cpu.StopMode}");

			Assert.That((_cpu.StopMode & StopMode.CRASHED), Is.EqualTo((StopMode)0),
				"The program must not crash - a crash here means a MON call or the CPU mishandled something a real program does");

			// What the program actually prints. HELLO.DOM is FORTRAN-500, and the FORTRAN runtime
			// writes a termination banner - "program HELLO terminated", then execution and elapsed
			// times - through MON 32B MSG. It is NOT the C "Hello, world" the file name suggests,
			// which is what an earlier version of this test wrongly asserted.
			string output = _consoleOutput.ToString();

			Assert.That(output.Length, Is.GreaterThan(0),
				"The program must produce output - halting cleanly having printed nothing is the silent-success bug at program scale");
			Assert.That(output, Does.Contain("program"),
				"The FORTRAN runtime's termination banner must reach the terminal through MON 32B MSG");
			Assert.That(output, Does.Contain("HELLO"),
				"The banner must name the program - that string comes through a FORTRAN string DESCRIPTOR, so it also proves descriptor reading works end to end");
			Assert.That(output, Does.Contain("terminated"),
				"The program must report a normal termination, not stop part-way through its banner");

			// The separating space matters. The runtime passes "\r\nprogram " with an EXACT length
			// of 10, and the shared descriptor reader used to TrimEnd unconditionally - which ate
			// it and printed "programHELLO terminated". Nothing but running a real program would
			// have shown this: every hand-built test passes strings with no trailing blanks.
			Assert.That(output, Does.Contain("program HELLO terminated"),
				"The banner's separating space must survive - trailing blanks are part of a message whose length is exact");
		}

		/// <summary>
		/// MEASUREMENT, not a behaviour gate: what does a WORKING engine do at
		/// 0x08000012 - the CALL the microword engine (CpuND500UC) dies inside?
		/// </summary>
		/// <remarks>
		/// <para>
		/// On the microword lane cpu-stat stops with an ILLEGAL INSTRUCTION at
		/// 0x08000017 - the argument-count byte of the CALL at 0x08000012. Five
		/// separate hypotheses about why have now been refuted by measurement
		/// (stale AM#36 via the AM#37 restart arm; the re-parse anchor retiring
		/// early; the CALL return address; a path restoring P onto the anchor;
		/// and the PCONT consumption count - that last one turned out to be a
		/// defect in the TEST, which drove one PCONT where the CALL entry takes
		/// two, 000317B then 002341B).
		/// </para>
		/// <para>
		/// The bytes are not in doubt. Read straight out of CPU-STAT.DOM at file
		/// offset 0x002012 on 2026-08-22:
		/// <c>C3 08 00 09 31 00</c> then <c>C3 08 00 09 B0 00</c> - two 6-byte
		/// CALLs with a 0x00 count byte, adjacent. So the disassembly the whole
		/// anchor argument rests on is correct, and a mis-read instruction
		/// length is NOT the explanation.
		/// </para>
		/// <para>
		/// This test freezes the instruction trace the moment the functional CPU
		/// reaches 0x08000012 and prints the run-up. It asserts only that the
		/// address is REACHED - the point is the printed stream, which says what
		/// the machine state looks like arriving at the CALL on an engine that
		/// then completes the program. If the address is never reached, that is
		/// itself the finding: the two lanes take different paths to get there
		/// and the comparison has to start further back.
		/// </para>
		/// <para>
		/// NOTE ON WHAT THIS LANE IS. This fixture runs the FUNCTIONAL CpuND500
		/// with C# SintranEmulation monitor calls - not the mailbox bridge and
		/// not a real SINTRAN boot. It is a reference for cpu-stat's INSTRUCTION
		/// STREAM, nothing more.
		/// </para>
		/// </remarks>
		[Test]
		public void CpuStat_WhatAWorkingEngineDoesAtTheCallTheMicrowordEngineDiesIn()
		{
			const uint theCall = 0x08000012;

			string path = Path.Combine(UsersRoot, "SYSTEM", "CPU-STAT.DOM");
			Assert.That(File.Exists(path), Is.True, $"CPU-STAT.DOM not found at {path}");

			_cpu.InstructionTraceDepth = 200;
			_cpu.TraceFreezeAtAddress = theCall;

			_cpu.LoadDOMFile(path, targetDomain: 1, autoStart: true);
			int cycles = RunUntilHalt(maxCycles: 5000000);

			TestContext.WriteLine($"cycles run: {cycles}");
			TestContext.WriteLine($"reached 0x{theCall:X8}: {_cpu.TraceFrozen}");
			TestContext.WriteLine(_cpu.DumpInstructionTrace());
			TestContext.WriteLine("console output was:\n" + _consoleOutput.ToString());

			Assert.That(_cpu.TraceFrozen, Is.True,
				$"the functional engine never executed 0x{theCall:X8}. That is a FINDING, not a "
				+ "test bug: the microword engine dies inside an instruction this engine never "
				+ "reaches, so the two lanes diverge earlier and the comparison must start there");
		}
	}
}
