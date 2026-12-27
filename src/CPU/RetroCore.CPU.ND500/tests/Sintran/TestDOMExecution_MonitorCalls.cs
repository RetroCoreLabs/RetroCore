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
	/// Test DOM file loading and execution with MON call tracking.
	///
	/// This test validates:
	/// 1. DOM file loading works correctly (segments, PST entries, PCB config)
	/// 2. Program execution starts at the correct entry point
	/// 3. MON calls are correctly intercepted via segment 31
	/// 4. Captures which MON calls the program makes during execution
	///
	/// Test file: D:\ND\500\FraTor\test-real\test-real.dom
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("DOM")]
	[Category("Integration")]
	public class TestDOMExecution_MonitorCalls
	{
        // Test file path - support both Windows and Linux
        private static readonly string TEST_DOM_FILE = GetTestDomFile();
        private static string GetTestDomFile()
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

		/// <summary>
		/// Number of instructions to keep in the trace buffer for debugging
		/// </summary>
		private const int INSTRUCTION_TRACE_SIZE = 100;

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
		/// Used to capture OUTBT/MSG output during test execution.
		/// </summary>
		private class TestConsoleIO : RetroCore.CPU.ND500.Sintran.FileSystem.IConsoleIO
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
				_cpu.SintranEmulation.Shutdown();  // Close all open files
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
		/// Instruction trace buffer - circular buffer of last N executed instructions
		/// </summary>
		private string[] _instructionTraceBuffer;
		private int _traceIndex;

		/// <summary>
		/// Run CPU until StopMode.HALT is set or max cycles reached
		/// </summary>
		private int RunUntilHalt(int maxCycles = 1000000)
		{
			int cycles = 0;
			int instructionCount = 0;

			// Initialize trace buffer
			_instructionTraceBuffer = new string[INSTRUCTION_TRACE_SIZE];
			_traceIndex = 0;

			uint lastTracedPC = 0xFFFFFFFF; // Track to avoid duplicate entries for multi-cycle instructions

			while ((_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0 && cycles < maxCycles)
			{
				uint beforePC = _cpu.regs.PC;

				// Capture instruction and registers before execution (only if PC changed - new instruction)
				string disasmLine = null;
				uint beforeI1 = 0, beforeI2 = 0, beforeI3 = 0, beforeI4 = 0;
				bool shouldTrace = (beforePC != lastTracedPC);

				if (shouldTrace)
				{
					// Capture registers before execution
					var regs = _cpu.Registers;
					beforeI1 = regs.I1;
					beforeI2 = regs.I2;
					beforeI3 = regs.I3;
					beforeI4 = regs.I4;

					try
					{
						var disasm = _cpu.Disassemble(beforePC, beforePC + 16);
						if (disasm.ContainsKey(beforePC))
						{
							disasmLine = disasm[beforePC];
						}
						else
						{
							disasmLine = "???";
						}
					}
					catch
					{
						disasmLine = "???";
					}
				}

				try
				{
					_cpu.ExecuteOneClockCycle(false);
				}
				catch (Exception ex)
				{
					TestContext.WriteLine($"\nException at PC=0x{beforePC:X8}: {ex.Message}");
					DumpInstructionTrace();
					throw;
				}

				cycles++;

				// After execution, build trace line with registers (before) and changes (after)
				if (shouldTrace)
				{
					var regs = _cpu.Registers;

					// Build changes string (only show registers that changed)
					var changes = new System.Text.StringBuilder();
					if (regs.I1 != beforeI1) changes.Append($"I1->{regs.I1:X8} ");
					if (regs.I2 != beforeI2) changes.Append($"I2->{regs.I2:X8} ");
					if (regs.I3 != beforeI3) changes.Append($"I3->{regs.I3:X8} ");
					if (regs.I4 != beforeI4) changes.Append($"I4->{regs.I4:X8} ");

					// Format: disasm (full, padded to 120) | I1 I2 I3 I4 (before) | changes (after)
					string disasmPadded = disasmLine.PadRight(120);
					string regsBefore = $"{beforeI1:X8} {beforeI2:X8} {beforeI3:X8} {beforeI4:X8}";
					string changesStr = changes.Length > 0 ? $"=> {changes}" : "";

					_instructionTraceBuffer[_traceIndex] = $"{disasmPadded} | {regsBefore} | {changesStr}";
					_traceIndex = (_traceIndex + 1) % INSTRUCTION_TRACE_SIZE;
					lastTracedPC = beforePC;
					instructionCount++;
				}
			}

			// Dump trace at end of execution
			DumpInstructionTrace();

			return instructionCount;
		}

		/// <summary>
		/// Dump the instruction trace buffer to test output
		/// </summary>
		private void DumpInstructionTrace()
		{
			if (_instructionTraceBuffer == null) return;

			TestContext.WriteLine($"\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine($"  INSTRUCTION TRACE (last {INSTRUCTION_TRACE_SIZE} instructions)");
			TestContext.WriteLine($"═══════════════════════════════════════════════════════");

			// Output in order (oldest to newest)
			for (int j = 0; j < INSTRUCTION_TRACE_SIZE; j++)
			{
				int idx = (_traceIndex + j) % INSTRUCTION_TRACE_SIZE;
				if (_instructionTraceBuffer[idx] != null)
				{
					TestContext.WriteLine(_instructionTraceBuffer[idx]);
				}
			}
		}

		[Test]
		public void Test_DOMFile_Exists()
		{
			// Verify test file exists before attempting load
			Assert.That(File.Exists(TEST_DOM_FILE), Is.True, $"Test DOM file not found: {TEST_DOM_FILE}");

			FileInfo fi = new FileInfo(TEST_DOM_FILE);
			TestContext.WriteLine($"Test file exists: {fi.Name}");
			TestContext.WriteLine($"  Size: {fi.Length:N0} bytes ({fi.Length / 1024}KB)");
			TestContext.WriteLine($"  Modified: {fi.LastWriteTime}");
		}

		[Test]
		public void Test_Parse_DOM_Structure()
		{
			// Skip if file doesn't exist
			if (!File.Exists(TEST_DOM_FILE))
			{
				Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
				return;
			}

			// Parse DOM file structure
			var domFile = DOMLoaders.LoadDomFile(TEST_DOM_FILE);

			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine($"  DOM FILE STRUCTURE: {Path.GetFileName(TEST_DOM_FILE)}");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			TestContext.WriteLine($"\nFile: {Path.GetFileName(TEST_DOM_FILE)}");
			TestContext.WriteLine($"LinkLock:      0x{domFile.FileHeader.LinkLock:X8}");
			TestContext.WriteLine($"Version:       {domFile.FileHeader.GetVersionString()}");
			TestContext.WriteLine($"Target CPU:    {domFile.FileHeader.GetMachineName()}");
			TestContext.WriteLine($"Target OS:     {domFile.FileHeader.GetOSTypeName()}");
			TestContext.WriteLine($"Language:      {domFile.DOMhdr.GetLanguageName()}");
			TestContext.WriteLine($"Entry Point:   0x{domFile.DOMhdr.common.STADDR:X8}");
			TestContext.WriteLine($"THA:           0x{domFile.DOMhdr.common.THA:X8}");

			// Count and list segments
			int segmentCount = 0;
			TestContext.WriteLine("\nSegments:");
			for (int i = 0; i < DOMHeader.MAX_SEGMENTS; i++)
			{
				var seg = domFile.DOMhdr.SegmentDescriptors[i];
				if (seg.IsPresent)
				{
					segmentCount++;
					TestContext.WriteLine($"  Seg {i,2}: {seg.Type,-18} P={seg.ProgramSZ,5} pages  D={seg.DataSZ,5} pages");
				}
			}
			TestContext.WriteLine($"\nTotal segments: {segmentCount}");

			// Count indirect segments
			int indirectCount = 0;
			for (int i = 0; i < DOMHeader.MAX_INDIRECT_SEGMENTS; i++)
			{
				if (domFile.DOMhdr.IndirectSegments[i].IsUsed)
					indirectCount++;
			}
			TestContext.WriteLine($"Indirect segments: {indirectCount}");

			// Assertions
			Assert.That(segmentCount, Is.GreaterThan(0), "Should have at least one segment");
			Assert.That(domFile.DOMhdr.common.STADDR, Is.GreaterThan((uint)0), "Should have entry point");
		}

		[Test]
		public void Test_LoadDOM_And_TrackMonitorCalls()
		{
			// Skip if file doesn't exist
			if (!File.Exists(TEST_DOM_FILE))
			{
				Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
				return;
			}

			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine($"  LOADING AND EXECUTING: {Path.GetFileName(TEST_DOM_FILE)}");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			// Parse DOM to get expected values
			var domFile = DOMLoaders.LoadDomFile(TEST_DOM_FILE);
			uint expectedEntryPoint = domFile.DOMhdr.common.STADDR;

			TestContext.WriteLine($"\nExpected entry point: 0x{expectedEntryPoint:X8}");
			TestContext.WriteLine($"Language: {domFile.DOMhdr.GetLanguageName()}");

			// Load DOM into domain 1 with autoStart=true
			TestContext.WriteLine("\nLoading DOM into domain 1...");
			_cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 1, autoStart: true);

			// Verify entry point was set
			Assert.That(_cpu.Registers.PC, Is.EqualTo(expectedEntryPoint),
				$"PC should be set to entry point 0x{expectedEntryPoint:X8}");
			TestContext.WriteLine($"PC set to entry point: 0x{_cpu.Registers.PC:X8}");

			// Verify domain context
			Assert.That(_cpu.Registers.CAD, Is.EqualTo(1), "CAD should be domain 1");
			Assert.That(_cpu.Registers.CED, Is.EqualTo(1), "CED should be domain 1");
			TestContext.WriteLine($"Domain context: CAD={_cpu.Registers.CAD}, CED={_cpu.Registers.CED}");

			// Verify MMU is enabled
			Assert.That(_cpu.IsProgramMMUEnabled(), Is.True, "Program MMU should be enabled");
			Assert.That(_cpu.IsDataMMUEnabled(), Is.True, "Data MMU should be enabled");
			TestContext.WriteLine($"MMU enabled: Program={_cpu.IsProgramMMUEnabled()}, Data={_cpu.IsDataMMUEnabled()}");

			// Console output is captured via TestConsoleIO.WriteChar() - no Console.SetOut needed
			int instructionCount = 0;
			Exception executionException = null;

			try
			{
				// Execute the loaded program
				TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
				TestContext.WriteLine("  EXECUTING PROGRAM");
				TestContext.WriteLine("═══════════════════════════════════════════════════════");

				instructionCount = RunUntilHalt(maxCycles: 300000);

				// Check if we hit the instruction limit without halting
				if ((_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0)
				{
					TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
					TestContext.WriteLine("  INSTRUCTION LIMIT REACHED (300,000)");
					TestContext.WriteLine("═══════════════════════════════════════════════════════");
					TestContext.WriteLine($"  Current PC: 0x{_cpu.Registers.PC:X8}");
					TestContext.WriteLine($"  I1=0x{_cpu.Registers.I1:X8} I2=0x{_cpu.Registers.I2:X8}");
					TestContext.WriteLine($"  I3=0x{_cpu.Registers.I3:X8} I4=0x{_cpu.Registers.I4:X8}");
					TestContext.WriteLine($"  B=0x{_cpu.Registers.B:X8} L=0x{_cpu.Registers.L:X8}");
					TestContext.WriteLine("═══════════════════════════════════════════════════════");
				}
			}
			catch (UndefinedMonitorCallException ex)
			{
				executionException = ex;
				TestContext.WriteLine($"\nUndefined MON call encountered: MON {ex.MonNumber} (0{Convert.ToString(ex.MonNumber, 8)})");
			}
			catch (NotImplementedMonitorCallException ex)
			{
				executionException = ex;
				TestContext.WriteLine($"\nNot implemented MON call: MON {ex.MonNumber} [{ex.Name}]");
			}
			catch (CPUException ex)
			{
				executionException = ex;
				TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
				TestContext.WriteLine($"  CPU TRAP: {ex.TrapCondition} ({ex.TrapCategory})");
				TestContext.WriteLine("═══════════════════════════════════════════════════════");
				TestContext.WriteLine($"  Description: {ex.Description}");
				TestContext.WriteLine($"  PC at trap: 0x{ex.VectorAddress:X8}");
				if (ex.MemoryAddress != 0)
				{
					// For PGF on segment access, MemoryAddress contains (segmentNumber << 27)
					uint segmentNumber = ex.MemoryAddress >> 27;
					TestContext.WriteLine($"  Memory address: 0x{ex.MemoryAddress:X8} (segment {segmentNumber}, octal {Convert.ToString((int)segmentNumber, 8)})");
				}
				TestContext.WriteLine("═══════════════════════════════════════════════════════");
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

			// Report MON calls that were executed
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
				TestContext.WriteLine("\n  # | Octal | Dec | Name                    | Status");
				TestContext.WriteLine("----+-------+-----+-------------------------+--------");

				for (int i = 0; i < _monCallsExecuted.Count; i++)
				{
					var call = _monCallsExecuted[i];
					string status = call.Success ? "OK" : "FAIL";
					TestContext.WriteLine($" {i + 1,2} | {call.OctalNumber,5}B | {call.MonNumber,3} | {call.Name,-23} | {status}");
				}

				// Summary by MON call type
				TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
				TestContext.WriteLine("  MON CALL SUMMARY");
				TestContext.WriteLine("═══════════════════════════════════════════════════════");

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

				// Convert to list and sort
				List<int> sortedKeys = new List<int>(callCounts.Keys);
				sortedKeys.Sort();

				for (int i = 0; i < sortedKeys.Count; i++)
				{
					int monNum = sortedKeys[i];
					int count = callCounts[monNum];
					// Find name from first occurrence
					string name = "";
					for (int j = 0; j < _monCallsExecuted.Count; j++)
					{
						if (_monCallsExecuted[j].MonNumber == monNum)
						{
							name = _monCallsExecuted[j].Name;
							break;
						}
					}
					string octal = Convert.ToString(monNum, 8);
					TestContext.WriteLine($"  {octal,5}B | {monNum,3} | {name,-23} | {count}");
				}
			}

			// Report console output
			string consoleOutput = _consoleOutput.ToString();
			if (!string.IsNullOrEmpty(consoleOutput))
			{
				TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
				TestContext.WriteLine("  CONSOLE OUTPUT");
				TestContext.WriteLine("═══════════════════════════════════════════════════════");
				TestContext.WriteLine($"\n\"{EscapeString(consoleOutput)}\"");
			}

			// Report exception if any
			if (executionException != null)
			{
				TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
				TestContext.WriteLine("  EXECUTION STOPPED");
				TestContext.WriteLine("═══════════════════════════════════════════════════════");
				TestContext.WriteLine($"\nException: {executionException.GetType().Name}");
				TestContext.WriteLine($"Message: {executionException.Message}");

				// If it's an undefined or not implemented MON call, this is expected during development
				if (executionException is UndefinedMonitorCallException || executionException is NotImplementedMonitorCallException)
				{
					TestContext.WriteLine("\nNOTE: This is expected during development - the MON call needs to be implemented.");
				}
			}

			// === FINAL VALIDATION - TEST MUST FAIL IF THERE ARE ERRORS ===
			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine("  TEST VALIDATION");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			// Collect all failure reasons
			List<string> failures = new List<string>();

			// Check: Execution must not have thrown unexpected exceptions
			if (executionException != null)
			{
				if (executionException is UndefinedMonitorCallException uex)
				{
					failures.Add($"Undefined MON call: MON {uex.MonNumber} (0{Convert.ToString(uex.MonNumber, 8)})");
				}
				else if (executionException is NotImplementedMonitorCallException niex)
				{
					failures.Add($"Not implemented MON call: MON {niex.MonNumber} [{niex.Name}]");
				}
				else
				{
					failures.Add($"Execution exception: {executionException.GetType().Name} - {executionException.Message}");
				}
			}

			// Check 3: PC must have advanced (program actually ran)
			Assert.That(_cpu.Registers.PC, Is.GreaterThan((uint)0), "Program should have started executing");

			// Check 4: StopMode must not indicate an unimplemented MON call
			bool isHalted = (_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) != 0;
			string haltReason = _cpu.CpuRegisters.LastStopReason ?? "";
			if (isHalted && !string.IsNullOrEmpty(haltReason))
			{
				// Check if halt reason indicates unimplemented or undefined MON call
				if (haltReason.Contains("not implemented") ||
				    haltReason.Contains("undefined") ||
				    haltReason.Contains("Undefined"))
				{
					failures.Add($"Halt: {haltReason}");
				}
			}

			// Check 5: Either SINTRAN halted normally OR we got MON calls (some progress was made)
			if (!isHalted && _monCallsExecuted.Count == 0 && executionException == null)
			{
				// Program ran to max cycles without halting and without making any MON calls
				// This likely means infinite loop or never reached any SINTRAN code
				failures.Add($"Execution ran {instructionCount} instructions without MON calls or normal halt - likely stuck in loop");
			}

			// Report final status
			if (failures.Count > 0)
			{
				TestContext.WriteLine("\n  TEST FAILED - Errors detected:");
				for (int i = 0; i < failures.Count; i++)
				{
					TestContext.WriteLine($"    {i + 1}. {failures[i]}");
				}
				TestContext.WriteLine("═══════════════════════════════════════════════════════");

				// Build a combined failure message
				StringBuilder failureMessage = new StringBuilder();
				failureMessage.AppendLine("Test failed with the following errors:");
				for (int i = 0; i < failures.Count; i++)
				{
					failureMessage.AppendLine($"  {i + 1}. {failures[i]}");
				}
				Assert.Fail(failureMessage.ToString());
			}
			else
			{
				TestContext.WriteLine($"\n  SUCCESS: DOM loaded and executed correctly");
				TestContext.WriteLine($"    - {instructionCount} unique instruction transitions");
				TestContext.WriteLine($"    - {_monCallsExecuted.Count} MON calls executed");
				if (isHalted)
				{
					TestContext.WriteLine($"    - Normal halt: {haltReason}");
				}
				TestContext.WriteLine("═══════════════════════════════════════════════════════");
			}
		}

		[Test]
		public void Test_LoadDOM_ValidatePCBCapabilities()
		{
			// Skip if file doesn't exist
			if (!File.Exists(TEST_DOM_FILE))
			{
				Assert.Inconclusive($"Test file not found: {TEST_DOM_FILE}");
				return;
			}

			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine("  VALIDATING PCB CAPABILITIES");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			// Parse DOM to get segment info
			var domFile = DOMLoaders.LoadDomFile(TEST_DOM_FILE);

			// Count segments in DOM
			int segmentCount = 0;
			for (int i = 0; i < DOMHeader.MAX_SEGMENTS; i++)
			{
				if (domFile.DOMhdr.SegmentDescriptors[i].IsPresent)
					segmentCount++;
			}

			// Load DOM into domain 1
			_cpu.LoadDOMFile(TEST_DOM_FILE, targetDomain: 1, autoStart: false);
			TestContext.WriteLine($"Domain 1 loaded: {segmentCount} segments");

			// Check segment 31 status (informational - SINTRAN setup handles this separately)
			ushort pc31 = _cpu.GetProgramCapability(1, 31);
			bool isIndirect = (pc31 & 0x8000) != 0;

			TestContext.WriteLine($"\nSegment 31 (SINTRAN) configuration:");
			TestContext.WriteLine($"  PC[31] value: 0x{pc31:X4}");
			TestContext.WriteLine($"  Is indirect: {isIndirect}");

			if (!isIndirect)
			{
				TestContext.WriteLine("  NOTE: Segment 31 not configured as indirect.");
				TestContext.WriteLine("        SINTRAN MON calls require separate segment 31 setup.");
			}

			// List which segments are present and configured
			TestContext.WriteLine("\nSegments from DOM:");
			int presentCount = 0;
			for (int i = 0; i < DOMHeader.MAX_SEGMENTS; i++)
			{
				if (domFile.DOMhdr.SegmentDescriptors[i].IsPresent)
				{
					presentCount++;
					ushort pc = _cpu.GetProgramCapability(1, (uint)i);
					ushort dc = _cpu.GetDataCapability(1, (uint)i);
					TestContext.WriteLine($"  Seg {i,2}: PC=0x{pc:X4}, DC=0x{dc:X4}");
				}
			}

			// Also show DC[0] for FORTRAN compatibility check
			ushort dc0 = _cpu.GetDataCapability(1, 0);
			TestContext.WriteLine($"\nFORTRAN compatibility: DC[0]=0x{dc0:X4}");

			TestContext.WriteLine($"\nTotal segments configured: {presentCount}");

			// Assert that DOM segments were loaded (at least one)
			Assert.That(presentCount, Is.GreaterThan(0), "At least one segment should be configured from DOM");
		}

		/// <summary>
		/// Test CALL instruction behavior with nc-a06.dom
		/// Investigates why CALL instructions appear to do nothing (PC doesn't change)
		/// </summary>
		[Test]
		public void Test_NCA06_CALL_Investigation()
		{
			// Support both Windows and Linux paths
			string NC_A06_DOM = @"D:\ND\500\FraTor\nc\nc-a06.dom";
			if (!File.Exists(NC_A06_DOM))
				NC_A06_DOM = "/mnt/d/ND/500/FraTor/nc/nc-a06.dom";

			// Skip if file doesn't exist
			if (!File.Exists(NC_A06_DOM))
			{
				Assert.Inconclusive($"Test file not found: {NC_A06_DOM}");
				return;
			}

			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine("  CALL INSTRUCTION INVESTIGATION: nc-a06.dom");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			// Parse DOM to get segment and entry info
			var domFile = DOMLoaders.LoadDomFile(NC_A06_DOM);
			uint entryPoint = domFile.DOMhdr.common.STADDR;

			TestContext.WriteLine($"\nDOM file: {Path.GetFileName(NC_A06_DOM)}");
			TestContext.WriteLine($"Entry point: 0x{entryPoint:X8}");
			TestContext.WriteLine($"Language: {domFile.DOMhdr.GetLanguageName()}");

			// List all segments
			TestContext.WriteLine("\nSegments in DOM:");
			for (int i = 0; i < DOMHeader.MAX_SEGMENTS; i++)
			{
				var seg = domFile.DOMhdr.SegmentDescriptors[i];
				if (seg.IsPresent)
				{
					TestContext.WriteLine($"  Seg {i,2}: {seg.Type,-18} ProgramSZ={seg.ProgramSZ,8} DataSZ={seg.DataSZ,8}");
					if (seg.HasProgram)
					{
						TestContext.WriteLine($"           Program: FLA=0x{seg.ProgramFLA:X8} FUA=0x{seg.ProgramFUA:X8} MINP={seg.ProgramMINP} MAXP={seg.ProgramMAXP}");
					}
					if (seg.HasData)
					{
						TestContext.WriteLine($"           Data:    FLA=0x{seg.DataFLA:X8} FUA=0x{seg.DataFUA:X8} MINP={seg.DataMINP} MAXP={seg.DataMAXP}");
					}
				}
			}

			// Load DOM
			TestContext.WriteLine("\nLoading DOM into domain 1...");

			// Clear tracking lists (Setup already subscribes to events)
			_monCallsExecuted.Clear();
			_consoleOutput.Clear();

			_cpu.LoadDOMFile(NC_A06_DOM, targetDomain: 1, autoStart: true);

			TestContext.WriteLine($"PC after load: 0x{_cpu.Registers.PC:X8}");
			TestContext.WriteLine($"CAD={_cpu.Registers.CAD}, CED={_cpu.Registers.CED}");
			TestContext.WriteLine($"DITBASE=0x{_cpu.Registers.DITBASE:X8}");

			// Dump PCB capabilities for all present segments
			TestContext.WriteLine("\nPCB Capabilities (Program Capabilities):");
			for (int i = 0; i < 32; i++)
			{
				ushort pc = _cpu.GetProgramCapability(1, (uint)i);
				if (pc != 0)
				{
					bool isIndirect = (pc & 0x8000) != 0;
					TestContext.WriteLine($"  PC[{i,2}] = 0x{pc:X4} {(isIndirect ? "(INDIRECT)" : "")}");
				}
			}

			// Disassemble the first ~10 instructions from entry point
			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine("  DISASSEMBLY FROM ENTRY POINT");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			uint currentPC = _cpu.Registers.PC;
			try
			{
				var disasm = _cpu.Disassemble(currentPC, currentPC + 0x100);
				int count = 0;
				foreach (var kvp in disasm)
				{
					TestContext.WriteLine($"  0x{kvp.Key:X8}: {kvp.Value}");
					count++;
					if (count >= 20) break;
				}
			}
			catch (Exception ex)
			{
				TestContext.WriteLine($"Disassembly failed: {ex.Message}");
			}

			// Run until program exits, crashes, or reaches 1 million ticks
			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine("  EXECUTION (up to 1,000,000 ticks)");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			int tickCount = 0;
			int maxTicks = 1000000;
			uint lastPC = _cpu.Registers.PC;
			int stuckCount = 0;
			Exception executionException = null;

			// Trace buffer for last N instructions
			string[] traceBuffer = new string[INSTRUCTION_TRACE_SIZE];
			int traceIndex = 0;

			// Enable file tracing (overwrite mode for fresh trace each run)
			_cpu.EnableTraceFile(@"d:\nd-trace-rc-dom.txt");

			while (tickCount < maxTicks && (_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0)
			{
				uint beforePC = _cpu.Registers.PC;
				uint beforeL = _cpu.Registers.L;
				uint beforeB = _cpu.Registers.B;

				// Record instruction in trace buffer using proper disassembly
				string disasmLine = "???";
				try
				{
					var disasm = _cpu.Disassemble(beforePC, beforePC + 16);
					if (disasm.ContainsKey(beforePC))
					{
						disasmLine = disasm[beforePC];
					}
				}
				catch { }

				// Execute one instruction
				try
				{
					_cpu.ExecuteOneClockCycle(false);
				}
				catch (CPUException ex)
				{
					TestContext.WriteLine($"\n  TRAP at PC=0x{beforePC:X8}: {ex.TrapCondition} - {ex.Description}");
					TestContext.WriteLine($"  REGISTERS AT TRAP:");
					TestContext.WriteLine($"    B=0x{beforeB:X8}, R=0x{_cpu.Registers.R:X8}");
					TestContext.WriteLine($"    I1=0x{_cpu.Registers.I1:X8}, I2=0x{_cpu.Registers.I2:X8}, I3=0x{_cpu.Registers.I3:X8}, I4=0x{_cpu.Registers.I4:X8}");
					TestContext.WriteLine($"    L=0x{beforeL:X8}");
					// Dump trace buffer
					TestContext.WriteLine($"\n  --- TRACE BUFFER (last {INSTRUCTION_TRACE_SIZE} instructions) ---");
					for (int j = 0; j < INSTRUCTION_TRACE_SIZE; j++)
					{
						int idx = (traceIndex + j) % INSTRUCTION_TRACE_SIZE;
						if (traceBuffer[idx] != null)
							TestContext.WriteLine($"  {traceBuffer[idx]}");
					}
					executionException = ex;
					break;
				}
				catch (Exception ex)
				{
					TestContext.WriteLine($"\n  EXCEPTION at PC=0x{beforePC:X8}: {ex.GetType().Name} - {ex.Message}");
					executionException = ex;
					break;
				}

				uint afterPC = _cpu.Registers.PC;
				uint afterL = _cpu.Registers.L;
				uint afterB = _cpu.Registers.B;

				// Add to trace buffer with L and B register info for CALL/RET tracking
				string lInfo = (afterL != beforeL) ? $" L:0x{beforeL:X8}->0x{afterL:X8}" : "";
				string bInfo = (afterB != beforeB) ? $" B:0x{beforeB:X8}->0x{afterB:X8}" : "";
				traceBuffer[traceIndex] = $"[{tickCount,6}] {disasmLine}{lInfo}{bInfo}";
				traceIndex = (traceIndex + 1) % INSTRUCTION_TRACE_SIZE;

				// Check if stuck at same PC
				if (afterPC == beforePC)
				{
					stuckCount++;
					if (stuckCount >= 10)
					{
						TestContext.WriteLine($"\n  STUCK at 0x{beforePC:X8} for {stuckCount} cycles");
						TestContext.WriteLine($"  Instruction: {disasmLine}");
						break;
					}
				}
				else
				{
					stuckCount = 0;
				}

				// Detect jump to segment 0 (likely error)
				uint afterSeg = (afterPC >> 27) & 0x1F;
				uint beforeSeg = (beforePC >> 27) & 0x1F;
				if (afterSeg == 0 && beforeSeg != 0)
				{
					TestContext.WriteLine($"\n  JUMPED TO SEGMENT 0! from 0x{beforePC:X8} to 0x{afterPC:X8}");
					TestContext.WriteLine($"  Instruction: {disasmLine}");
					TestContext.WriteLine($"  L=0x{afterL:X8}, B=0x{beforeB:X8}");
					// Dump trace buffer
					TestContext.WriteLine($"\n  --- TRACE BUFFER (last {INSTRUCTION_TRACE_SIZE} instructions) ---");
					for (int j = 0; j < INSTRUCTION_TRACE_SIZE; j++)
					{
						int idx = (traceIndex + j) % INSTRUCTION_TRACE_SIZE;
						if (traceBuffer[idx] != null)
							TestContext.WriteLine($"  {traceBuffer[idx]}");
					}
					break;
				}

				tickCount++;
				lastPC = afterPC;

				// Progress indicator every 100,000 ticks
				if (tickCount % 100000 == 0)
				{
					TestContext.WriteLine($"  ... {tickCount:N0} ticks, PC=0x{afterPC:X8}");
				}
			}

			// Disable file tracing
			_cpu.DisableTraceFile();

			TestContext.WriteLine($"\nExecution summary: {tickCount:N0} ticks, final PC=0x{_cpu.Registers.PC:X8}");
			if ((_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) != 0)
			{
				TestContext.WriteLine($"StopMode: {_cpu.CpuRegisters.stopMode} - {_cpu.CpuRegisters.LastStopReason}");
			}
			if (tickCount >= maxTicks)
			{
				TestContext.WriteLine("Reached maximum tick count (1,000,000)");
			}
			if (executionException != null)
			{
				TestContext.WriteLine($"Stopped due to: {executionException.GetType().Name}");
			}

			// Report MON calls that were executed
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
				TestContext.WriteLine("\n  # | Octal | Dec | Name                    | Status");
				TestContext.WriteLine("----+-------+-----+-------------------------+--------");

				for (int i = 0; i < _monCallsExecuted.Count; i++)
				{
					var call = _monCallsExecuted[i];
					string status = call.Success ? "OK" : "FAIL";
					TestContext.WriteLine($" {i + 1,2} | {call.OctalNumber,5}B | {call.MonNumber,3} | {call.Name,-23} | {status}");
				}

				// Summary by MON call type
				TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
				TestContext.WriteLine("  MON CALL SUMMARY");
				TestContext.WriteLine("═══════════════════════════════════════════════════════");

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

				// Convert to list and sort
				List<int> sortedKeys = new List<int>(callCounts.Keys);
				sortedKeys.Sort();

				for (int i = 0; i < sortedKeys.Count; i++)
				{
					int monNum = sortedKeys[i];
					int count = callCounts[monNum];
					// Find name from first occurrence
					string name = "";
					for (int j = 0; j < _monCallsExecuted.Count; j++)
					{
						if (_monCallsExecuted[j].MonNumber == monNum)
						{
							name = _monCallsExecuted[j].Name;
							break;
						}
					}
					string octal = Convert.ToString(monNum, 8);
					TestContext.WriteLine($"  {octal,5}B | {monNum,3} | {name,-23} | {count}");
				}
			}

			// Report console output (from OUTBT calls)
			string consoleOutput = _consoleOutput.ToString();
			if (!string.IsNullOrEmpty(consoleOutput))
			{
				TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
				TestContext.WriteLine("  CONSOLE OUTPUT (from OUTBT/MSG)");
				TestContext.WriteLine("═══════════════════════════════════════════════════════");
				TestContext.WriteLine($"\n\"{EscapeString(consoleOutput)}\"");
			}
			else
			{
				TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
				TestContext.WriteLine("  CONSOLE OUTPUT (from OUTBT/MSG)");
				TestContext.WriteLine("═══════════════════════════════════════════════════════");
				TestContext.WriteLine("\nNo console output captured.");
			}

			// === FINAL VALIDATION - TEST MUST FAIL IF THERE ARE ERRORS ===
			TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
			TestContext.WriteLine("  TEST VALIDATION");
			TestContext.WriteLine("═══════════════════════════════════════════════════════");

			// Collect all failure reasons
			List<string> failures = new List<string>();

			// Check 1: Execution must not have thrown unexpected exceptions
			if (executionException != null)
			{
				if (executionException is CPUException cpuEx)
				{
					failures.Add($"CPU trap: {cpuEx.TrapCondition} - {cpuEx.Description}");
				}
				else
				{
					failures.Add($"Execution exception: {executionException.GetType().Name} - {executionException.Message}");
				}
			}

			// Check 2: StopMode must not indicate an unimplemented MON call
			bool isHalted = (_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) != 0;
			string stopReason = _cpu.CpuRegisters.LastStopReason ?? "";
			if (isHalted && !string.IsNullOrEmpty(stopReason))
			{
				// Check if halt reason indicates unimplemented or undefined MON call
				if (stopReason.Contains("not implemented") ||
				    stopReason.Contains("undefined") ||
				    stopReason.Contains("Undefined"))
				{
					failures.Add($"Halt: {stopReason}");
				}
			}

			// Report final status
			if (failures.Count > 0)
			{
				TestContext.WriteLine("\n  TEST FAILED - Errors detected:");
				for (int i = 0; i < failures.Count; i++)
				{
					TestContext.WriteLine($"    {i + 1}. {failures[i]}");
				}
				TestContext.WriteLine("═══════════════════════════════════════════════════════");

				// Build a combined failure message
				StringBuilder failureMessage = new StringBuilder();
				failureMessage.AppendLine("Test failed with the following errors:");
				for (int i = 0; i < failures.Count; i++)
				{
					failureMessage.AppendLine($"  {i + 1}. {failures[i]}");
				}
				Assert.Fail(failureMessage.ToString());
			}
			else
			{
				TestContext.WriteLine($"\n  SUCCESS: NC-A06 executed correctly");
				TestContext.WriteLine($"    - {tickCount:N0} ticks executed");
				TestContext.WriteLine($"    - {_monCallsExecuted.Count} MON calls executed");
				if (isHalted)
				{
					TestContext.WriteLine($"    - Normal halt: {stopReason}");
				}
				TestContext.WriteLine("═══════════════════════════════════════════════════════");
			}
		}

		/// <summary>
		/// Test NC compiler with queued "help" command input.
		/// Queues "help\r\r" to trigger the full help output display.
		/// </summary>
		[Test]
		public void Test_NCA06_Help_Command()
		{
			// Support both Windows and Linux paths
			string NC_A06_DOM = @"D:\ND\500\FraTor\nc\nc-a06.dom";
			if (!File.Exists(NC_A06_DOM))
				NC_A06_DOM = "/mnt/d/ND/500/FraTor/nc/nc-a06.dom";

			// Skip if file doesn't exist
			if (!File.Exists(NC_A06_DOM))
			{
				Assert.Inconclusive($"Test file not found: {NC_A06_DOM}");
				return;
			}

			TestContext.WriteLine("\n===================================================================");
			TestContext.WriteLine("  NC COMPILER HELP COMMAND TEST");
			TestContext.WriteLine("===================================================================");

			// Create QueuedConsoleIO for input/output
			var queuedConsole = new QueuedConsoleIO();

			// Queue "help\r\r" - two CRs as requested to see complete list
			queuedConsole.QueueInput("help\r\r");
			TestContext.WriteLine("Queued input: \"help\\r\\r\"");

			// Replace console I/O with queued version
			if (_cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.ConsoleIO = queuedConsole;
			}

			// Clear tracking lists
			_monCallsExecuted.Clear();
			_consoleOutput.Clear();

			// Load DOM
			TestContext.WriteLine($"\nLoading DOM: {Path.GetFileName(NC_A06_DOM)}");
			_cpu.LoadDOMFile(NC_A06_DOM, targetDomain: 1, autoStart: true);

			TestContext.WriteLine($"PC after load: 0x{_cpu.Registers.PC:X8}");

			// Run execution
			TestContext.WriteLine("\n===================================================================");
			TestContext.WriteLine("  EXECUTING (up to 500,000 ticks)");
			TestContext.WriteLine("===================================================================");

			int tickCount = 0;
			int maxTicks = 500000;
			Exception executionException = null;

			while (tickCount < maxTicks && (_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0)
			{
				try
				{
					_cpu.ExecuteOneClockCycle(false);
				}
				catch (CPUException ex)
				{
					TestContext.WriteLine($"\nCPU trap at tick {tickCount}: {ex.TrapCondition} - {ex.Description}");
					executionException = ex;
					break;
				}
				catch (Exception ex)
				{
					TestContext.WriteLine($"\nException at tick {tickCount}: {ex.GetType().Name} - {ex.Message}");
					executionException = ex;
					break;
				}

				tickCount++;

				// Progress indicator
				if (tickCount % 100000 == 0)
				{
					TestContext.WriteLine($"  ... {tickCount:N0} ticks, PC=0x{_cpu.Registers.PC:X8}");
				}
			}

			TestContext.WriteLine($"\nExecution completed: {tickCount:N0} ticks");

			// Report MON calls summary
			TestContext.WriteLine("\n===================================================================");
			TestContext.WriteLine("  MON CALL SUMMARY");
			TestContext.WriteLine("===================================================================");

			Dictionary<int, int> callCounts = new Dictionary<int, int>();
			for (int i = 0; i < _monCallsExecuted.Count; i++)
			{
				int monNum = _monCallsExecuted[i].MonNumber;
				if (callCounts.ContainsKey(monNum))
					callCounts[monNum]++;
				else
					callCounts[monNum] = 1;
			}

			TestContext.WriteLine($"\nTotal MON calls: {_monCallsExecuted.Count}");
			TestContext.WriteLine("\n  Octal | Dec | Name                    | Count");
			TestContext.WriteLine("--------+-----+-------------------------+------");

			List<int> sortedKeys = new List<int>(callCounts.Keys);
			sortedKeys.Sort();

			for (int i = 0; i < sortedKeys.Count; i++)
			{
				int monNum = sortedKeys[i];
				int count = callCounts[monNum];
				string name = "";
				for (int j = 0; j < _monCallsExecuted.Count; j++)
				{
					if (_monCallsExecuted[j].MonNumber == monNum)
					{
						name = _monCallsExecuted[j].Name;
						break;
					}
				}
				string octal = Convert.ToString(monNum, 8);
				TestContext.WriteLine($"  {octal,5}B | {monNum,3} | {name,-23} | {count}");
			}

			// Report console output - the main result we want to see
			string consoleOutput = queuedConsole.GetOutput();
			TestContext.WriteLine("\n===================================================================");
			TestContext.WriteLine("  CONSOLE OUTPUT (NC Compiler Help)");
			TestContext.WriteLine("===================================================================");

			if (!string.IsNullOrEmpty(consoleOutput))
			{
				// Display raw escaped version
				TestContext.WriteLine($"\nEscaped: \"{EscapeString(consoleOutput)}\"");

				// Display formatted version (replace \r with newlines for readability)
				TestContext.WriteLine("\n--- Formatted Output ---");
				string formatted = consoleOutput.Replace("\r", "\n").Replace("\n\n", "\n");
				TestContext.WriteLine(formatted);
				TestContext.WriteLine("--- End Output ---");
			}
			else
			{
				TestContext.WriteLine("\nNo console output captured.");
			}

			// Check remaining input queue (should be empty if all input was consumed)
			TestContext.WriteLine($"\nRemaining input queue: {queuedConsole.InputQueueLength} chars");

			// Report any exceptions
			if (executionException != null)
			{
				TestContext.WriteLine("\n===================================================================");
				TestContext.WriteLine("  EXECUTION STOPPED");
				TestContext.WriteLine("===================================================================");
				TestContext.WriteLine($"Exception: {executionException.GetType().Name}");
				TestContext.WriteLine($"Message: {executionException.Message}");
			}

			// Basic validation - we should have some output
			Assert.That(string.IsNullOrEmpty(consoleOutput), Is.False,
				"NC compiler should have produced some console output");
			Assert.That(consoleOutput.Length, Is.GreaterThan(10),
				"Console output should contain help text");
		}

		/// <summary>
		/// Test NC compiler with "exit" command to see what output is produced
		/// before MON 0 LEAVE is called.
		/// </summary>
		[Test]
		public void Test_NCA06_Exit_Command()
		{
			// Support both Windows and Linux paths
			string NC_A06_DOM = @"D:\ND\500\FraTor\nc\nc-a06.dom";
			if (!File.Exists(NC_A06_DOM))
				NC_A06_DOM = "/mnt/d/ND/500/FraTor/nc/nc-a06.dom";

			// Skip if file doesn't exist
			if (!File.Exists(NC_A06_DOM))
			{
				Assert.Inconclusive($"Test file not found: {NC_A06_DOM}");
				return;
			}

			TestContext.WriteLine("\n===================================================================");
			TestContext.WriteLine("  NC COMPILER EXIT COMMAND TEST");
			TestContext.WriteLine("===================================================================");

			// Create QueuedConsoleIO for input/output
			var queuedConsole = new QueuedConsoleIO();

			// Queue "exit\r" - this should trigger NC to exit
			queuedConsole.QueueInput("exit\r");
			TestContext.WriteLine("Queued input: \"exit\\r\"");

			// Replace console I/O with queued version
			if (_cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.ConsoleIO = queuedConsole;
			}

			// Clear tracking lists
			_monCallsExecuted.Clear();
			_consoleOutput.Clear();

			// Load DOM
			TestContext.WriteLine($"\nLoading DOM: {Path.GetFileName(NC_A06_DOM)}");
			_cpu.LoadDOMFile(NC_A06_DOM, targetDomain: 1, autoStart: true);

			TestContext.WriteLine($"PC after load: 0x{_cpu.Registers.PC:X8}");

			// Run execution
			TestContext.WriteLine("\n===================================================================");
			TestContext.WriteLine("  EXECUTING (up to 500,000 ticks)");
			TestContext.WriteLine("===================================================================");

			int tickCount = 0;
			int maxTicks = 500000;
			Exception executionException = null;

			while (tickCount < maxTicks && (_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0)
			{
				try
				{
					_cpu.ExecuteOneClockCycle(false);
				}
				catch (CPUException ex)
				{
					TestContext.WriteLine($"\nCPU trap at tick {tickCount}: {ex.TrapCondition} - {ex.Description}");
					executionException = ex;
					break;
				}
				catch (Exception ex)
				{
					TestContext.WriteLine($"\nException at tick {tickCount}: {ex.GetType().Name} - {ex.Message}");
					executionException = ex;
					break;
				}

				tickCount++;

				// Progress indicator
				if (tickCount % 100000 == 0)
				{
					TestContext.WriteLine($"  ... {tickCount:N0} ticks, PC=0x{_cpu.Registers.PC:X8}");
				}
			}

			TestContext.WriteLine($"\nExecution completed: {tickCount:N0} ticks");
			TestContext.WriteLine($"StopMode: {_cpu.CpuRegisters.stopMode}");
			TestContext.WriteLine($"Halt reason: {_cpu.CpuRegisters.LastStopReason}");

			// Report MON calls that involve output
			TestContext.WriteLine("\n===================================================================");
			TestContext.WriteLine("  OUTPUT-RELATED MON CALLS");
			TestContext.WriteLine("===================================================================");

			int outputCallCount = 0;
			for (int i = 0; i < _monCallsExecuted.Count; i++)
			{
				var call = _monCallsExecuted[i];
				// MON 2 OUTBT, MON 3 MSG, MON 504 DVOUTS are output calls
				if (call.MonNumber == 2 || call.MonNumber == 3 || call.MonNumber == 324)
				{
					outputCallCount++;
					TestContext.WriteLine($" {outputCallCount,3}. MON {call.OctalNumber}B [{call.Name}]");
				}
			}
			TestContext.WriteLine($"\nTotal output-related MON calls: {outputCallCount}");

			// Report console output - the main result we want to see
			string consoleOutput = queuedConsole.GetOutput();
			TestContext.WriteLine("\n===================================================================");
			TestContext.WriteLine("  CONSOLE OUTPUT (what NC prints when exiting)");
			TestContext.WriteLine("===================================================================");

			if (!string.IsNullOrEmpty(consoleOutput))
			{
				// Display raw escaped version
				TestContext.WriteLine($"\nEscaped: \"{EscapeString(consoleOutput)}\"");

				// Display formatted version
				TestContext.WriteLine("\n--- Formatted Output ---");
				string formatted = consoleOutput.Replace("\r", "\n").Replace("\n\n", "\n");
				TestContext.WriteLine(formatted);
				TestContext.WriteLine("--- End Output ---");
			}
			else
			{
				TestContext.WriteLine("\nNo console output captured.");
			}

			// Check if MON 0 LEAVE was called
			bool mon0Called = false;
			for (int i = 0; i < _monCallsExecuted.Count; i++)
			{
				if (_monCallsExecuted[i].MonNumber == 0)
				{
					mon0Called = true;
					break;
				}
			}
			TestContext.WriteLine($"\nMON 0 LEAVE called: {mon0Called}");

			// Report any exceptions
			if (executionException != null)
			{
				TestContext.WriteLine("\n===================================================================");
				TestContext.WriteLine("  EXECUTION STOPPED");
				TestContext.WriteLine("===================================================================");
				TestContext.WriteLine($"Exception: {executionException.GetType().Name}");
				TestContext.WriteLine($"Message: {executionException.Message}");
			}

			// Basic validation - we should halt via MON 0
			Assert.That(mon0Called || (_cpu.CpuRegisters.stopMode & StopMode.HALT) != 0,
				"NC should have exited via MON 0 LEAVE or halt");
		}

		/// <summary>
		/// Escape control characters for display
		/// </summary>
		private static string EscapeString(string s)
		{
			StringBuilder sb = new StringBuilder();
			for (int i = 0; i < s.Length; i++)
			{
				char c = s[i];
				if (c == '\r')
					sb.Append("\\r");
				else if (c == '\n')
					sb.Append("\\n");
				else if (c == '\t')
					sb.Append("\\t");
				else if (c < 32)
					sb.Append($"\\x{(int)c:X2}");
				else
					sb.Append(c);
			}
			return sb.ToString();
		}

		/// <summary>
		/// Get simple opcode name for tracing
		/// </summary>
		private static string GetOpcodeNameSimple(byte opcode)
		{
			switch (opcode)
			{
				case 0x00: return "NOP";
				case 0xC3: return "CALL";
				case 0xC4: return "CALLG";
				case 0xDF: return "ENTM";
				case 0x9C: return "ENTD";
				case 0xB8: return "ENTS";
				case 0xBA: return "ENTSN";
				case 0xDD: return "ENTF";
				case 0xDE: return "ENTFN";
				case 0xBC: return "ENTT";
				case 0xBD: return "ENTB";
				case 0xCF: return "RETM";
				case 0xCE: return "RET";
				case 0xBB: return "RETS";
				case 0xBE: return "RETT";
				case 0xBF: return "RETB";
				case 0x80: return "RET";    // 0x0080 = RET (full opcode)
				case 0x81: return "RETK";   // 0x0081 = RETK (full opcode)
				case 0x60: return "SJUMP";
				case 0x61: return "LJUMP";
				case 0x62: return "DJUMP";
				case 0x63: return "RJUMP";
				case 0xC0: return "JUMP";
				case 0x64: return "SBR";
				case 0x65: return "LBR";
				case 0x66: return "DBR";
				case 0x67: return "RBR";
				case 0x08: return "LD.H";
				case 0x09: return "LD.HA";
				case 0x0A: return "LD.B";
				case 0x0C: return "LD.W";
				case 0x0D: return "LD.D";
				case 0x20: return "ST.W";
				case 0x21: return "ST.D";
				case 0x22: return "ST.H";
				case 0x24: return "ST.B";
				default: return $"0x{opcode:X2}";
			}
		}
	}
}
