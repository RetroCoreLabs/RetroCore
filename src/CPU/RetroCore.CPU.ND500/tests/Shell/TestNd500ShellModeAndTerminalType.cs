//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Machines.ND500.Shell;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Shell
{
	/// <summary>
	/// Phase 5 coverage: MODE scripts, and picking the terminal type from the system's own VTM.
	/// </summary>
	/// <remarks>
	/// The terminal type is not cosmetic - a full-screen program reads it and then emits the
	/// control sequences for THAT terminal, so the names must come from the real VTM file the
	/// system ships rather than a table we invented.
	/// </remarks>
	[TestFixture]
	[Category("ND500")]
	[Category("Shell")]
	public class TestNd500ShellModeAndTerminalType
	{
		private string _root;
		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;

		private sealed class ScriptedTerminal : INd500ShellTerminal
		{
			private readonly Queue<string> _input = new Queue<string>();
			private readonly StringBuilder _output = new StringBuilder();

			public ScriptedTerminal(params string[] lines)
			{
				for (int i = 0; i < lines.Length; i++) _input.Enqueue(lines[i]);
			}

			public string Output => _output.ToString();

			public void Write(string text) => _output.Append(text);

			public void WriteLine(string text) => _output.Append(text).Append('\n');

			public string ReadLine() => _input.Count > 0 ? _input.Dequeue() : null;
		}

		[SetUp]
		public void Setup()
		{
			_root = Path.Combine(Path.GetTempPath(), "nd500mode-" + TestContext.CurrentContext.Test.ID);
			Directory.CreateDirectory(Path.Combine(_root, "SYSTEM"));
			Directory.CreateDirectory(Path.Combine(_root, "RONNY"));

			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);
			_mem.SetEndian(Endian.BigEndian);
			_cpu = new CpuND500(new Registers(), _systemBus);
		}

		[TearDown]
		public void TearDown()
		{
			_cpu = null;
			_systemBus = null;
			_mem = null;
			try
			{
				if (Directory.Exists(_root)) Directory.Delete(_root, true);
			}
			catch (IOException)
			{
				// A leftover temp directory must never fail a test.
			}
		}

		/// <summary>
		/// Write a VTM whose type list is laid out the way the real DDBTABLES files are: two
		/// entries per row, each name padded out to a fixed column with runs of spaces.
		/// </summary>
		private void WriteVtm(string directory)
		{
			// Trailing double spaces matter - they are what terminates a name.
			string body =
				"   2: Teletype ASR 33                      3: Tandberg TDV 2115                 \r\n" +
				"   6: DEC VT100 (80 columns)              53: Tandberg TDV 2200/9 ND-NOTIS      \r\n" +
				" 131: DEC VT220 (Multinational mode)     135: ANSI Standard Terminal            \r\n";
			File.WriteAllText(Path.Combine(directory, "DDBTABLES-TEST.VTM"), body);
		}

		private Nd500MachineShell NewShell(ScriptedTerminal terminal)
		{
			return new Nd500MachineShell(terminal, _root, _cpu);
		}

		// ------------------------------------------------------------ terminal type ---

		[Test]
		[Description("Terminal type starts UNSET (0), matching nd500x - a program reading 0 asks the user")]
		public void GetTerminalType_BeforeAnySet_ReportsZero()
		{
			// Verified against nd500x: its shell prints "TERMINAL TYPE: 0" on a fresh session too.
			// 0 means NOT SET; it is correct SINTRAN behaviour, not a defect to paper over.
			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);

			shell.Dispatch("GET-TERMINAL-TYPE");

			Assert.That(term.Output, Does.Contain("TERMINAL TYPE: 0"));
		}

		[Test]
		[Description("SET-TERMINAL-TYPE stores the type where MON 16B/17B read it, and names it from the VTM")]
		public void SetTerminalType_StoresAndNamesFromVtm()
		{
			WriteVtm(Path.Combine(_root, "SYSTEM"));

			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);

			shell.Dispatch("SET-TERMINAL-TYPE 131");

			Assert.That(term.Output, Does.Contain("Terminal type set to 131"),
				"the shell must report what it stored");
			Assert.That(term.Output, Does.Contain("DEC VT220 (Multinational mode)"),
				"the NAME must come from the VTM file, not a table baked into the emulator");

			// The value must land in the per-terminal state - the same place MON 17B MSTTY writes
			// and MON 16B MGTTY reads - or a running DOM would not see it.
			Assert.That(_cpu.SintranEmulation.TerminalStateManager.GetTerminalType(Nd500MachineShell.ShellTerminalDevice),
				Is.EqualTo(131),
				"a shell-local copy would drift from what a running program sees");
		}

		[Test]
		[Description("The manual's ',,<type>' form works - the LAST token is the type")]
		public void SetTerminalType_CommaForm_TakesLastToken()
		{
			WriteVtm(Path.Combine(_root, "SYSTEM"));

			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);

			// ND-60.128 gives ",,53" - default terminal, type 53.
			shell.Dispatch("SET-TERMINAL-TYPE ,,53");

			Assert.That(_cpu.SintranEmulation.TerminalStateManager.GetTerminalType(Nd500MachineShell.ShellTerminalDevice),
				Is.EqualTo(53));
			Assert.That(term.Output, Does.Contain("Tandberg TDV 2200/9 ND-NOTIS"));
		}

		[Test]
		[Description("A type the VTM does not list is still stored, and said to be unlisted")]
		public void SetTerminalType_UnlistedType_StoredAndFlagged()
		{
			WriteVtm(Path.Combine(_root, "SYSTEM"));

			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);

			shell.Dispatch("SET-TERMINAL-TYPE 999");

			Assert.That(_cpu.SintranEmulation.TerminalStateManager.GetTerminalType(Nd500MachineShell.ShellTerminalDevice),
				Is.EqualTo(999), "an unlisted type must still be honoured - the VTM is a name table, not a whitelist");
			Assert.That(term.Output, Does.Contain("not in the VTM list"));
		}

		[Test]
		[Description("SET-TERMINAL-TYPE with no type lists the types read out of the VTM file")]
		public void SetTerminalType_NoArgument_ListsTypesFromVtm()
		{
			WriteVtm(Path.Combine(_root, "SYSTEM"));

			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);

			shell.Dispatch("SET-TERMINAL-TYPE");

			Assert.That(term.Output, Does.Contain("Terminal types are"));
			Assert.That(term.Output, Does.Contain("Teletype ASR 33"));
			Assert.That(term.Output, Does.Contain("ANSI Standard Terminal"));
			Assert.That(term.Output, Does.Contain("DDBTABLES-TEST.VTM"),
				"the listing must say which file it came from - different systems ship different tables");
		}

		[Test]
		[Description("With no VTM anywhere, the shell says so instead of inventing terminal names")]
		public void SetTerminalType_NoVtmPresent_ReportsMissingTable()
		{
			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);

			shell.Dispatch("SET-TERMINAL-TYPE");

			Assert.That(term.Output, Does.Contain("No terminal-type table found"));
		}

		// -------------------------------------------------------------------- MODE ---

		[Test]
		[Description("MODE runs the script's shell commands, echoing each with the SINTRAN @ herald")]
		public void Mode_RunsShellCommandsFromScript()
		{
			string script =
				"@CC this comment must not be executed\r\n" +
				"CREATE-FILE ALPHA:DATA\r\n" +
				"CREATE-FILE BETA:DATA\r\n";
			File.WriteAllText(Path.Combine(_root, "RONNY", "SETUP.MODE"), script);

			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);
			shell.Dispatch("LOGIN RONNY");

			shell.Dispatch("MODE SETUP");

			Assert.That(File.Exists(Path.Combine(_root, "RONNY", "ALPHA.DATA")), Is.True,
				"the script's first command must actually run");
			Assert.That(File.Exists(Path.Combine(_root, "RONNY", "BETA.DATA")), Is.True,
				"and so must the second - the script continues past the first line");

			Assert.That(term.Output, Does.Contain("@CREATE-FILE ALPHA:DATA"),
				"SINTRAN echoes each mode line with an @ herald");
			Assert.That(term.Output, Does.Not.Contain("this comment must not be executed"),
				"@CC lines are comments and must never be dispatched");
		}

		[Test]
		[Description("MODE finds the script as :MODE without the type being typed")]
		public void Mode_DefaultsToModeFileType()
		{
			File.WriteAllText(Path.Combine(_root, "RONNY", "MAKE.MODE"), "CREATE-FILE OUT:DATA\r\n");

			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);
			shell.Dispatch("LOGIN RONNY");

			shell.Dispatch("MODE MAKE");

			Assert.That(File.Exists(Path.Combine(_root, "RONNY", "OUT.DATA")), Is.True);
		}

		[Test]
		[Description("MODE falls back to :SYMB, the real SINTRAN default, when there is no :MODE")]
		public void Mode_FallsBackToSymbFileType()
		{
			File.WriteAllText(Path.Combine(_root, "RONNY", "MAKE2.SYMB"), "CREATE-FILE OUT2:DATA\r\n");

			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);
			shell.Dispatch("LOGIN RONNY");

			shell.Dispatch("MODE MAKE2");

			Assert.That(File.Exists(Path.Combine(_root, "RONNY", "OUT2.DATA")), Is.True);
		}

		[Test]
		[Description("A script under SYSTEM is reachable from any user, like every other shared file")]
		public void Mode_ResolvesFromSystemWhenNotInOwnDirectory()
		{
			File.WriteAllText(Path.Combine(_root, "SYSTEM", "SHARED.MODE"), "CREATE-FILE SHAREDOUT:DATA\r\n");

			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);
			shell.Dispatch("LOGIN RONNY");

			shell.Dispatch("MODE SHARED");

			Assert.That(File.Exists(Path.Combine(_root, "RONNY", "SHAREDOUT.DATA")), Is.True,
				"the script comes from SYSTEM but its commands still run as the logged-in user");
		}

		[Test]
		[Description("A missing script is reported, not silently ignored")]
		public void Mode_MissingScript_ReportsNoSuchFileName()
		{
			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);
			shell.Dispatch("LOGIN RONNY");

			shell.Dispatch("MODE NOTHERE");

			Assert.That(term.Output, Does.Contain(Nd500MachineShell.MsgNoSuchFileName));
		}

		[Test]
		[Description("MODE with no file name is reported")]
		public void Mode_NoArgument_ReportsFileNameMissing()
		{
			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);
			shell.Dispatch("LOGIN RONNY");

			shell.Dispatch("MODE");

			Assert.That(term.Output, Does.Contain(Nd500MachineShell.MsgFileNameMissing));
		}

		[Test]
		[Description("The console is handed back after the script ends, so the terminal is not left on a dead stream")]
		public void Mode_RestoresTheConsoleAfterwards()
		{
			File.WriteAllText(Path.Combine(_root, "RONNY", "TINY.MODE"), "CREATE-FILE T:DATA\r\n");

			ScriptedTerminal term = new ScriptedTerminal();
			Nd500MachineShell shell = NewShell(term);
			shell.Dispatch("LOGIN RONNY");

			// Install a console first, so this proves the ORIGINAL one comes back rather than
			// merely that the mode console was dropped.
			QueuedConsoleIO outer = new QueuedConsoleIO();
			_cpu.SintranEmulation.ConsoleIO = outer;

			IConsoleIO before = _cpu.SintranEmulation.ConsoleIO;
			shell.Dispatch("MODE TINY");

			Assert.That(_cpu.SintranEmulation.ConsoleIO, Is.SameAs(before),
				"leaving the mode console installed would point the terminal at an exhausted script");
			Assert.That(shell.ModeActive, Is.False, "the depth counter must unwind");
		}
	}
}
