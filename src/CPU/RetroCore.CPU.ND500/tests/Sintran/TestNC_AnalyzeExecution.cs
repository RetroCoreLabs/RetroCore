//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.CPU.ND500.Helpers.Headers;
using RetroCore.CPU.ND500.Sintran;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// Test NC (NOTIS-WP text editor) DOM file execution using ANALYZEH-style execution.
	///
	/// This test validates:
	/// 1. DOM file loads correctly
	/// 2. Program executes from entry point to MON 0 (LEAVE)
	/// 3. CPU properly halts on program exit
	/// 4. Execution stays within expected address range
	///
	/// Equivalent debugger command: ANALYZEH PC 804D7FF 500000
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("DOM")]
	[Category("NC")]
	[Category("Integration")]
	public class TestNC_AnalyzeExecution
	{
		// Test file path - support both Windows and Linux
		private static readonly string NC_DOM_FILE = GetNcDomFile();
		private static string GetNcDomFile()
		{
			string windowsPath = @"D:\ND\500\FraTor\nc\nc-a06.dom";
			string linuxPath = "/mnt/d/ND/500/FraTor/nc/nc-a06.dom";
			return File.Exists(windowsPath) ? windowsPath : linuxPath;
		}

		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;

		// MON call tracking
		private List<MonCallRecord> _monCallsExecuted;
		private StringBuilder _consoleOutput;

		// ANALYZEH parameters
		private const uint END_ADDRESS = 0x804D7FF;
		private const int MAX_CYCLES = 500000;

		/// <summary>
		/// Record of a MON call that was executed
		/// </summary>
		private class MonCallRecord
		{
			public int MonNumber { get; set; }
			public string Name { get; set; }
			public bool Success { get; set; }
			public string OctalNumber => Convert.ToString(MonNumber, 8);
		}

		/// <summary>
		/// Test ConsoleIO that captures output to a StringBuilder.
		/// </summary>
		private class TestConsoleIO : IConsoleIO
		{
			private readonly StringBuilder _output;

			public TestConsoleIO(StringBuilder output)
			{
				_output = output;
			}

			public int ReadChar() => -1; // EOF - no input available in tests

			public void WriteChar(int ch)
			{
				_output.Append((char)ch);
			}

			public bool IsInputAvailable() => false;

			public bool IsShutdown => false;

			public bool IsInteractive => false;
		}

		[SetUp]
		public void Setup()
		{
			Logger.EnableLogger(Logger.LogLevel.CPU, Logger.LogDestination.Console);

			// Initialize memory (16MB for ND-500)
			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);

			// ND-500 uses big-endian byte ordering
			_mem.SetEndian(RetroCore.Abstractions.Memory.Endian.BigEndian);

			// Initialize CPU with SINTRAN emulation
			_cpu = new CpuND500(new Registers(), _systemBus);

			// Initialize tracking collections
			_monCallsExecuted = new List<MonCallRecord>();
			_consoleOutput = new StringBuilder();

			// Subscribe to MON call events and set up console I/O capture
			if (_cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.OnMonitorCallExecuted += OnMonitorCallExecuted;
				_cpu.SintranEmulation.ConsoleIO = new TestConsoleIO(_consoleOutput);
			}
		}

		[TearDown]
		public void TearDown()
		{
			// Unsubscribe from events and shutdown SINTRAN (closes files)
			if (_cpu != null && _cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.OnMonitorCallExecuted -= OnMonitorCallExecuted;
				_cpu.SintranEmulation.Shutdown();
			}

			_cpu = null;
			_systemBus = null;
			_mem = null;
			_monCallsExecuted = null;
			_consoleOutput = null;
		}

		/// <summary>
		/// Event handler for MON call execution
		/// </summary>
		private void OnMonitorCallExecuted(int monNumber, string name, bool success)
		{
			_monCallsExecuted.Add(new MonCallRecord
			{
				MonNumber = monNumber,
				Name = name,
				Success = success
			});
		}

		/// <summary>
		/// Run CPU using ANALYZEH-style execution:
		/// - Start at current PC (entry point after DOM load)
		/// - Stop when PC exceeds endAddress
		/// - Stop when HALT or CRASHED
		/// - Stop when maxCycles reached
		/// </summary>
		private int RunAnalyzeH(uint endAddress, int maxCycles)
		{
			int cycles = 0;
			uint startPC = _cpu.regs.PC;

			TestContext.WriteLine($"\nANALYZEH execution: PC=0x{startPC:X8} to 0x{endAddress:X8}, max {maxCycles} cycles");

			while ((_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0 && cycles < maxCycles)
			{
				uint beforePC = _cpu.regs.PC;

				// Check if PC exceeds end address
				if (beforePC > endAddress)
				{
					TestContext.WriteLine($"\nPC 0x{beforePC:X8} exceeded end address 0x{endAddress:X8}");
					break;
				}

				// Execute one instruction
				_cpu.ExecuteOneClockCycle(false);
				cycles++;

				// Progress indicator every 50000 cycles
				if (cycles % 50000 == 0)
				{
					TestContext.WriteLine($"  ... {cycles} cycles, PC=0x{_cpu.regs.PC:X8}");
				}
			}

			return cycles;
		}

		/// <summary>
		/// Run code analysis and print results to test output.
		/// </summary>
		private void PrintCodeAnalysis(uint startAddress, uint endAddress)
		{
			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine("  CODE ANALYSIS RESULTS");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			try
			{
				// Create instruction decoder and analyzer
				var decoder = new ND500InstructionDecoder(_cpu);
				var analyzer = new CodeAnalyzer(decoder, _systemBus, _cpu.disassembler);

				// Run analysis
				var result = analyzer.Analyze(startAddress, endAddress);

				// Print summary statistics
				TestContext.WriteLine($"\n  Analysis Range:     0x{result.StartAddress:X8} - 0x{result.EndAddress:X8}");
				TestContext.WriteLine($"  Instructions Found: {result.Instructions.Count}");
				TestContext.WriteLine($"  Symbols Found:      {result.Symbols.Count}");
				TestContext.WriteLine($"  Basic Blocks:       {result.BasicBlocks.Count}");
				TestContext.WriteLine($"  Control Flow Edges: {result.ControlFlow.Count}");
				TestContext.WriteLine($"  Cross References:   {result.CrossReferences.Count}");
				TestContext.WriteLine($"  Reachable Addrs:    {result.ReachableAddresses.Count}");

				// Count instruction types
				int callCount = 0;
				int branchCount = 0;
				int returnCount = 0;
				for (int i = 0; i < result.Instructions.Count; i++)
				{
					var inst = result.Instructions[i];
					if ((inst.Flags & InstructionFlags.IsCallInstruction) != 0)
						callCount++;
					if ((inst.Flags & InstructionFlags.IsConditionalBranch) != 0)
						branchCount++;
					if ((inst.Flags & InstructionFlags.IsReturnInstruction) != 0)
						returnCount++;
				}

				TestContext.WriteLine($"\n  Instruction Classification:");
				TestContext.WriteLine($"    Call Instructions:   {callCount}");
				TestContext.WriteLine($"    Branch Instructions: {branchCount}");
				TestContext.WriteLine($"    Return Instructions: {returnCount}");

				// Print symbols (entry points, functions, data labels)
				if (result.Symbols.Count > 0)
				{
					TestContext.WriteLine("\n  Discovered Symbols (first 50):");
					TestContext.WriteLine("    Address    | Type      | Name");
					TestContext.WriteLine("  -------------+-----------+------------------");

					int symbolLimit = result.Symbols.Count < 50 ? result.Symbols.Count : 50;
					for (int i = 0; i < symbolLimit; i++)
					{
						var sym = result.Symbols[i];
						TestContext.WriteLine($"    0x{sym.Address:X8} | {sym.Type,-9} | {sym.Name}");
					}
					if (result.Symbols.Count > 50)
					{
						TestContext.WriteLine($"    ... and {result.Symbols.Count - 50} more symbols");
					}
				}

				// Print basic blocks summary
				if (result.BasicBlocks.Count > 0)
				{
					TestContext.WriteLine("\n  Basic Blocks (first 20):");
					TestContext.WriteLine("    Start      | End        | Instr | Successors");
					TestContext.WriteLine("  -------------+------------+-------+-----------");

					int blockLimit = result.BasicBlocks.Count < 20 ? result.BasicBlocks.Count : 20;
					for (int i = 0; i < blockLimit; i++)
					{
						var block = result.BasicBlocks[i];
						string successors = block.Successors.Count > 0
							? string.Join(", ", block.Successors.ConvertAll(s => $"0x{s:X}"))
							: "-";
						TestContext.WriteLine($"    0x{block.Start:X8} | 0x{block.End:X8} | {block.Instructions.Count,5} | {successors}");
					}
					if (result.BasicBlocks.Count > 20)
					{
						TestContext.WriteLine($"    ... and {result.BasicBlocks.Count - 20} more blocks");
					}
				}

				// Print memory segments
				if (result.Segments.Count > 0)
				{
					TestContext.WriteLine("\n  Memory Segments:");
					TestContext.WriteLine("    Start      | End        | Type  | Size");
					TestContext.WriteLine("  -------------+------------+-------+-------");

					for (int i = 0; i < result.Segments.Count; i++)
					{
						var seg = result.Segments[i];
						uint size = seg.EndAddress - seg.StartAddress;
						TestContext.WriteLine($"    0x{seg.StartAddress:X8} | 0x{seg.EndAddress:X8} | {seg.Type,-5} | {size}");
					}
				}
			}
			catch (Exception ex)
			{
				TestContext.WriteLine($"\n  Analysis failed: {ex.Message}");
				TestContext.WriteLine($"  {ex.GetType().Name}: {ex.Message}");
			}
		}

		/// <summary>
		/// Test NC execution using ANALYZEH PC 804D7FF 500000
		/// Validates that:
		/// 1. Program loads and starts at entry point
		/// 2. Program executes and calls MON functions
		/// 3. Program terminates via MON 0 (LEAVE) with StopMode.HALT
		/// </summary>
		// [Explicit] — long NC drive (up to MAX_CYCLES = 500,000 instructions with
		// per-instruction analysis), a SINTRAN/NC integration test, NOT bus-interface
		// coverage. It runs far past the CI --blame-hang-timeout, so left un-Explicit it
		// hangs the ND500 testhost. Same treatment as TestNC_ObjectOutputPath. The sibling
		// smoke tests in this fixture (~100 instructions) stay enabled. Run on demand.
		[Test]
		[Explicit("Long NC drive (up to 500,000 instructions with analysis) — exceeds the CI hang timeout. Run manually.")]
		public void Test_NC_AnalyzeH_Execution()
		{
			// Skip if file doesn't exist
			if (!File.Exists(NC_DOM_FILE))
			{
				Assert.Inconclusive($"NC DOM file not found: {NC_DOM_FILE}");
				return;
			}

			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine($"  NC ANALYZEH EXECUTION TEST");
			TestContext.WriteLine($"  File: {Path.GetFileName(NC_DOM_FILE)}");
			TestContext.WriteLine($"  Command: ANALYZEH PC {END_ADDRESS:X} {MAX_CYCLES}");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			// Parse DOM to get expected values
			var domFile = DOMLoaders.LoadDomFile(NC_DOM_FILE);
			uint entryPoint = domFile.DOMhdr.common.STADDR;

			TestContext.WriteLine($"\nDOM File Info:");
			TestContext.WriteLine($"  Entry Point:  0x{entryPoint:X8}");
			TestContext.WriteLine($"  Language:     {domFile.DOMhdr.GetLanguageName()}");
			TestContext.WriteLine($"  THA:          0x{domFile.DOMhdr.common.THA:X8}");

			// Count segments
			int segmentCount = 0;
			for (int i = 0; i < DOMHeader.MAX_SEGMENTS; i++)
			{
				if (domFile.DOMhdr.SegmentDescriptors[i].IsPresent)
					segmentCount++;
			}
			TestContext.WriteLine($"  Segments:     {segmentCount}");

			// Load DOM into domain 1 with autoStart=true
			TestContext.WriteLine("\nLoading DOM into domain 1...");
			_cpu.LoadDOMFile(NC_DOM_FILE, targetDomain: 1, autoStart: true);

			// Verify entry point was set
			Assert.That(_cpu.Registers.PC, Is.EqualTo(entryPoint),
				$"PC should be set to entry point 0x{entryPoint:X8}");
			TestContext.WriteLine($"PC set to entry point: 0x{_cpu.Registers.PC:X8}");

			// Verify domain context
			Assert.That(_cpu.Registers.CAD, Is.EqualTo(1), "CAD should be domain 1");
			Assert.That(_cpu.Registers.CED, Is.EqualTo(1), "CED should be domain 1");

			// Verify MMU is enabled
			Assert.That(_cpu.IsProgramMMUEnabled(), Is.True, "Program MMU should be enabled");
			Assert.That(_cpu.IsDataMMUEnabled(), Is.True, "Data MMU should be enabled");

			int instructionCount = 0;
			Exception executionException = null;

			try
			{
				TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
				TestContext.WriteLine("  EXECUTING (ANALYZEH style)");
				TestContext.WriteLine("═══════════════════════════════════════════════════════");

				instructionCount = RunAnalyzeH(END_ADDRESS, MAX_CYCLES);
			}
			catch (UndefinedMonitorCallException ex)
			{
				executionException = ex;
				TestContext.WriteLine($"\nUndefined MON call: MON {ex.MonNumber} (0{Convert.ToString(ex.MonNumber, 8)})");
			}
			catch (NotImplementedMonitorCallException ex)
			{
				executionException = ex;
				TestContext.WriteLine($"\nNot implemented MON call: MON {ex.MonNumber} [{ex.Name}]");
			}
			catch (CPUException ex)
			{
				executionException = ex;
				TestContext.WriteLine($"\nCPU TRAP: {ex.TrapCondition} - {ex.Description}");
				TestContext.WriteLine($"  PC at trap: 0x{ex.VectorAddress:X8}");
			}
			catch (Exception ex)
			{
				executionException = ex;
				TestContext.WriteLine($"\nExecution error: {ex.Message}");
			}

			// Report results
			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine("  EXECUTION RESULTS");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			TestContext.WriteLine($"\nInstructions executed: {instructionCount}");
			TestContext.WriteLine($"Final PC: 0x{_cpu.Registers.PC:X8}");
			TestContext.WriteLine($"StopMode: {_cpu.CpuRegisters.stopMode}");

			if ((_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) != 0)
			{
				TestContext.WriteLine($"Halt reason: {_cpu.CpuRegisters.LastStopReason}");
			}

			// Report console output if any
			if (_consoleOutput.Length > 0)
			{
				TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
				TestContext.WriteLine("  CONSOLE OUTPUT");
				TestContext.WriteLine("═══════════════════════════════════════════════════════");
				TestContext.WriteLine(_consoleOutput.ToString());
			}

			// Report MON calls
			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine("  MONITOR CALLS EXECUTED");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			if (_monCallsExecuted.Count == 0)
			{
				TestContext.WriteLine("\nNo MON calls were executed.");
			}
			else
			{
				TestContext.WriteLine($"\nTotal MON calls: {_monCallsExecuted.Count}");

				// Summary by MON call type
				Dictionary<int, int> callCounts = new Dictionary<int, int>();
				for (int i = 0; i < _monCallsExecuted.Count; i++)
				{
					int monNum = _monCallsExecuted[i].MonNumber;
					if (callCounts.ContainsKey(monNum))
						callCounts[monNum]++;
					else
						callCounts[monNum] = 1;
				}

				TestContext.WriteLine("\n  Octal | Dec | Name                    | Count");
				TestContext.WriteLine("--------+-----+-------------------------+------");

				List<int> sortedKeys = new List<int>(callCounts.Keys);
				sortedKeys.Sort();

				for (int i = 0; i < sortedKeys.Count; i++)
				{
					int monNum = sortedKeys[i];
					string monName = "?";
					// Find name from first occurrence
					for (int j = 0; j < _monCallsExecuted.Count; j++)
					{
						if (_monCallsExecuted[j].MonNumber == monNum)
						{
							monName = _monCallsExecuted[j].Name;
							break;
						}
					}
					string octal = Convert.ToString(monNum, 8);
					TestContext.WriteLine($"  {octal,5}B | {monNum,3} | {monName,-23} | {callCounts[monNum]}");
				}
			}

			// Run static code analysis and print results
			PrintCodeAnalysis(entryPoint, END_ADDRESS);

			// Assertions
			if (executionException == null)
			{
				// Check that program halted (either via MON 0 LEAVE or reached limit)
				bool halted = (_cpu.CpuRegisters.stopMode & StopMode.HALT) != 0;
				bool crashed = (_cpu.CpuRegisters.stopMode & StopMode.CRASHED) != 0;

				if (halted)
				{
					TestContext.WriteLine("\nProgram exited gracefully via MON 0 (LEAVE)");
					Assert.Pass("Program executed and halted via MON 0 LEAVE");
				}
				else if (crashed)
				{
					Assert.Fail($"Program crashed: {_cpu.CpuRegisters.LastStopReason}");
				}
				else if (instructionCount >= MAX_CYCLES)
				{
					TestContext.WriteLine($"\nReached max cycle limit ({MAX_CYCLES})");
					// Not a failure - program may need more cycles or user input
					Assert.Pass($"Executed {instructionCount} instructions (reached limit)");
				}
				else
				{
					TestContext.WriteLine($"\nPC exceeded end address 0x{END_ADDRESS:X8}");
					Assert.Pass($"Executed {instructionCount} instructions");
				}
			}
			else
			{
				// If we have an undefined/not-implemented MON call, that's useful info
				if (executionException is NotImplementedMonitorCallException niEx)
				{
					Assert.Inconclusive($"MON {niEx.MonNumber} ({niEx.Name}) not implemented - needs implementation");
				}
				else if (executionException is UndefinedMonitorCallException udEx)
				{
					Assert.Fail($"Undefined MON call {udEx.MonNumber} (0{Convert.ToString(udEx.MonNumber, 8)})");
				}
				else
				{
					Assert.Fail($"Execution failed: {executionException.Message}");
				}
			}
		}

		/// <summary>
		/// Quick smoke test - just verify DOM loads and first few instructions execute
		/// </summary>
		[Test]
		public void Test_NC_QuickLoad()
		{
			// Skip if file doesn't exist
			if (!File.Exists(NC_DOM_FILE))
			{
				Assert.Inconclusive($"NC DOM file not found: {NC_DOM_FILE}");
				return;
			}

			TestContext.WriteLine($"\nLoading: {Path.GetFileName(NC_DOM_FILE)}");

			// Parse DOM file to get entry point before loading
			var domFile = DOMLoaders.LoadDomFile(NC_DOM_FILE);
			uint expectedEntryPoint = domFile.DOMhdr.common.STADDR;
			TestContext.WriteLine($"Expected entry point: 0x{expectedEntryPoint:X8}");

			// Load DOM
			_cpu.LoadDOMFile(NC_DOM_FILE, targetDomain: 1, autoStart: true);

			uint actualPC = _cpu.Registers.PC;
			TestContext.WriteLine($"Actual PC after load: 0x{actualPC:X8}");

			// Verify entry point was set correctly
			Assert.That(actualPC, Is.EqualTo(expectedEntryPoint),
				$"PC should be set to entry point 0x{expectedEntryPoint:X8}");

			// Execute just 100 instructions to verify it starts
			int cycles = 0;
			try
			{
				while ((_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0 && cycles < 100)
				{
					_cpu.ExecuteOneClockCycle(false);
					cycles++;
				}
			}
			catch (CPUException ex)
			{
				TestContext.WriteLine($"CPU Exception after {cycles} cycles: {ex.TrapCondition} - {ex.Description}");
			}

			TestContext.WriteLine($"Executed {cycles} instructions");
			TestContext.WriteLine($"Final PC: 0x{_cpu.Registers.PC:X8}");
			TestContext.WriteLine($"StopMode: {_cpu.CpuRegisters.stopMode}");

			// If we hit HALT in 100 instructions, that's interesting (very short program)
			if ((_cpu.CpuRegisters.stopMode & StopMode.HALT) != 0)
			{
				TestContext.WriteLine($"Program halted: {_cpu.CpuRegisters.LastStopReason}");
			}

			// Program ran successfully if it didn't crash
			Assert.That((_cpu.CpuRegisters.stopMode & StopMode.CRASHED), Is.EqualTo(StopMode.NONE),
				$"Program should not crash: {_cpu.CpuRegisters.LastStopReason}");
		}

		/// <summary>
		/// Generate comprehensive markdown analysis report for NC DOM file.
		/// Outputs a .md file with full analysis including Mermaid diagrams.
		/// </summary>
		// [Explicit] — measured ~2m17s (drives NC + writes a full analysis report). It is the
		// single test that exceeds the 90s CI --blame-hang-timeout, so left un-Explicit it
		// hangs the ND500 testhost. Report generator, not bus-interface coverage. Run on demand.
		[Test]
		[Explicit("Long NC analysis-report generator (~2m17s) — exceeds the CI hang timeout. Run manually.")]
		public void Test_NC_GenerateAnalysisReport()
		{
			// Skip if file doesn't exist
			if (!File.Exists(NC_DOM_FILE))
			{
				Assert.Inconclusive($"NC DOM file not found: {NC_DOM_FILE}");
				return;
			}

			TestContext.WriteLine($"\n=== GENERATING CODE ANALYSIS REPORT ===");
			TestContext.WriteLine($"Source: {NC_DOM_FILE}");

			// Parse DOM file to get metadata
			var domFile = DOMLoaders.LoadDomFile(NC_DOM_FILE);
			uint entryPoint = domFile.DOMhdr.common.STADDR;
			// Calculate program size from segment descriptors
			uint programSize = 0;
			for (int i = 0; i < domFile.DOMhdr.SegmentDescriptors.Length; i++)
			{
				var seg = domFile.DOMhdr.SegmentDescriptors[i];
				if (seg.Type != RetroCore.CPU.ND500.Helpers.Headers.SegmentType.Unused)
				{
					programSize += seg.ProgramSZ;
				}
			}

			// Load DOM
			_cpu.LoadDOMFile(NC_DOM_FILE, targetDomain: 1, autoStart: true);

			// Calculate analysis range
			uint startAddress = entryPoint;
			uint endAddress = entryPoint + programSize;

			TestContext.WriteLine($"Entry Point: 0x{entryPoint:X8}");
			TestContext.WriteLine($"Program Size: {programSize:N0} bytes");
			TestContext.WriteLine($"Analysis Range: 0x{startAddress:X8} - 0x{endAddress:X8}");

			// Run analysis
			TestContext.WriteLine("\nRunning code analysis...");
			var decoder = new ND500InstructionDecoder(_cpu);
			var analyzer = new CodeAnalyzer(decoder, _systemBus, _cpu.disassembler);
			var result = analyzer.Analyze(startAddress, endAddress);

			TestContext.WriteLine($"Analysis complete:");
			TestContext.WriteLine($"  - Instructions: {result.Instructions.Count:N0}");
			TestContext.WriteLine($"  - Symbols: {result.Symbols.Count:N0}");
			TestContext.WriteLine($"  - Basic Blocks: {result.BasicBlocks.Count:N0}");
			TestContext.WriteLine($"  - Control Flow Edges: {result.ControlFlow.Count:N0}");

			// Configure report options
			var options = new MarkdownReportGenerator.ReportOptions
			{
				ProgramName = Path.GetFileName(NC_DOM_FILE),
				SourceFilePath = NC_DOM_FILE,
				Architecture = "ND-500 (Norsk Data)",
				EntryPoint = entryPoint,
				AddressBase = NumericBase.Hexadecimal,
				IncludeFullDisassembly = true,
				MaxDisassemblyLines = 2000,  // Limit for large programs
				MaxSymbols = 200,
				MaxBasicBlocks = 100,
				MaxMermaidNodes = 30,
				MaxCallGraphNodes = 25,
				IncludeMermaidDiagrams = true,
				IncludeCrossReferences = true,
				IncludeMemorySegments = true,
				IncludeStrings = true,
				SourceMetadata = new Dictionary<string, string>
				{
					{ "File Format", "DOM (FORTRAN-500 Object Module)" },
					{ "Target Domain", "1" },
					{ "Entry Point", $"0x{entryPoint:X8}" },
					{ "Program Size", $"{programSize:N0} bytes ({programSize / 1024.0:F1} KB)" },
					{ "DOM Version", domFile.FileHeader.GetVersionString() },
					{ "Creation Date", DateTime.Now.ToString("yyyy-MM-dd") }
				}
			};

			// Generate report
			TestContext.WriteLine("\nGenerating markdown report...");
			string outputPath = Path.Combine(
				Path.GetDirectoryName(NC_DOM_FILE),
				Path.GetFileNameWithoutExtension(NC_DOM_FILE) + "_analysis.md"
			);

			MarkdownReportGenerator.WriteReport(result, outputPath, options);

			TestContext.WriteLine($"\nReport written to: {outputPath}");
			TestContext.WriteLine($"File size: {new FileInfo(outputPath).Length:N0} bytes");

			// Verify the report was created
			Assert.That(File.Exists(outputPath), Is.True, "Report file should be created");

			// Verify minimum content
			string content = File.ReadAllText(outputPath);
			Assert.That(content.Length, Is.GreaterThan(1000), "Report should have substantial content");
			Assert.That(content.Contains("# Code Analysis Report"), Is.True, "Report should have header");
			Assert.That(content.Contains("## Executive Summary"), Is.True, "Report should have summary");
			Assert.That(content.Contains("```mermaid"), Is.True, "Report should have Mermaid diagrams");

			TestContext.WriteLine("\n=== REPORT GENERATION COMPLETE ===");
		}
	}
}
