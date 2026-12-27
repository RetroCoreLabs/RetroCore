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
using RetroCore.CPU.ND500.Assembler;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// Test MON 2 (OUTBT) - Write one byte to a device.
	///
	/// This test executes ACTUAL CALLG instructions that call segment 31 (SINTRAN MON calls).
	///
	/// From Assembly-example.txt, OUTBT is called via CALLG:
	///   OUTBYTE : EQU 37B9 + 2B        ; Monitor call number 2B (octal)
	///   CALLG OUTBYTE,2,TERMINAL,CR    ; 2 parameters: device number address, byte value address
	///
	/// ND-500 Address calculation:
	///   37B9 + 2B = 37000000002 (octal) = Segment 31, offset 2
	///
	/// Parameters:
	///   argAddresses[0] = address of device number (e.g., 54 for terminal)
	///   argAddresses[1] = address containing the byte value to output
	/// </summary>
	/// <summary>
	/// Test console I/O implementation that captures output to a StringBuilder.
	/// </summary>
	internal class TestConsoleIO : IConsoleIO
	{
		private readonly StringBuilder _output;

		public TestConsoleIO(StringBuilder output)
		{
			_output = output;
		}

		public int ReadChar() => -1;

		public void WriteChar(int ch)
		{
			_output.Append((char)ch);
		}

		public bool IsInputAvailable() => false;

		public bool IsShutdown => false;

		public bool IsInteractive => false;
	}

	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("MonitorCalls")]
	public class TestMON2_OUTBT_HelloWorld
	{
		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;
		private StringBuilder _consoleOutput;

		// Memory layout for test
		private const uint CODE_START = 0x1000;          // Where program code starts
		private const uint DATA_START = 0x2000;          // Where data starts
		private const uint TERMINAL_ADDR = 0x2000;       // Address holding terminal device number (54)
		private const uint CHAR_BUFFER_START = 0x2100;   // Start of character data buffer
		private const uint PCB_BASE = 0x100000;          // PCB table base address
		private const uint PST_BASE = 0x110000;          // PST base address
		private const uint DITBASE = 0x100000;           // Domain Index Table base (same as PCB base)
		private const uint TERMINAL_DEVICE = 1;         // Terminal device number

		// ND-500 segment 31 indirect address for MON calls
		// From Assembly-example.txt: 37B9 + N = segment 31, offset N
		// Segment 31 in binary: segment bits 31-27 = 11111 = 0xF8000000
		private const uint SEGMENT_31_BASE = 0xF8000000; // Segment 31 base (31 << 27)
		private const uint MON_OUTBT = SEGMENT_31_BASE + 2;   // MON 2 = OUTBT
		private const uint MON_LEAVE = SEGMENT_31_BASE + 0;   // MON 0 = LEAVE (ExitFromProgram)

		[SetUp]
		public void Setup()
		{
			// Initialize console output capture
			_consoleOutput = new StringBuilder();

			// Initialize memory (16MB)
			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);

			// ND-500 uses big-endian byte ordering
			_mem.SetEndian(RetroCore.Abstractions.Memory.Endian.BigEndian);

			// Initialize CPU with SINTRAN emulation
			_cpu = new CpuND500(new Registers(), _systemBus);

			// Set up console I/O to capture output (prevents mixing with Logger output)
			_cpu.SintranEmulation.ConsoleIO = new TestConsoleIO(_consoleOutput);

			// Set up MMU for segment 31 as indirect (SINTRAN MON calls)
			SetupMMUForSintran();

			// Set up terminal device number in data area
			_mem.WriteMemoryL(TERMINAL_ADDR, TERMINAL_DEVICE);
		}

		[TearDown]
		public void TearDown()
		{
			_cpu = null;
			_systemBus = null;
			_mem = null;
			_consoleOutput = null;
		}

		/// <summary>
		/// Set up MMU so segment 31 is an indirect segment for SINTRAN MON calls
		/// </summary>
		private void SetupMMUForSintran()
		{
			// Set registers for MMU
			_cpu.regs.DITBASE = DITBASE;
			_cpu.regs.PSTP = PST_BASE;  // Physical Segment Table Pointer
			_cpu.regs.CAD = 0;  // Current Active Domain = 0
			_cpu.regs.CED = 0;  // Current Execution Domain = 0

			// Set up Program Capability for segment 31 (PC[31]) as INDIRECT
			// PC_IND (0x8000) + domain 0 + segment 31
			// For SINTRAN: PC_IND | (domain << 5) | segment
			ushort pc31_indirect = 0x8000 | (0 << 5) | 31;  // Indirect, domain 0, segment 31
			_cpu.SetProgramCapability(0, 31, pc31_indirect);

			// Set up Program Capabilities for segment 0 (code segment) as DIRECT
			// Map to PST entry 1 for code
			ushort pc0_direct = 1;  // Direct, PST entry 1
			_cpu.SetProgramCapability(0, 0, pc0_direct);

			// Set up Data Capability for segment 0 (data segment) as DIRECT with write permission
			// DC_WRP (0x8000) + PST entry 2
			ushort dc0_direct = 0x8000 | 2;  // Write permitted, PST entry 2
			_cpu.SetDataCapability(0, 0, dc0_direct);

			// Set up PST entries
			// PST entry 1: Direct addressed for code (PS_AZI = 0)
			// Maps to physical page 0x1000 / 2048 = page 2
			uint pstEntry1Addr = PST_BASE + 1 * 4;
			uint pstEntry1 = (0 << 30) | (CODE_START >> 11);  // PS_AZI, physical page
			_mem.WriteMemoryL(pstEntry1Addr, pstEntry1);

			// PST entry 2: Direct addressed for data
			uint pstEntry2Addr = PST_BASE + 2 * 4;
			uint pstEntry2 = (0 << 30) | (DATA_START >> 11);
			_mem.WriteMemoryL(pstEntry2Addr, pstEntry2);
		}

		/// <summary>
		/// Write bytes to memory starting at address
		/// </summary>
		private void WriteBytes(uint address, byte[] bytes)
		{
			for (int i = 0; i < bytes.Length; i++)
			{
				_mem.WriteMemory(address + (uint)i, bytes[i]);
			}
		}

		/// <summary>
		/// Assemble a single instruction and return the bytes
		/// </summary>
		private byte[] Assemble(string instruction)
		{
			var result = ND500Assembler.AssembleSingleStatement(instruction);
			if (!result.Success)
			{
				throw new Exception($"Assembly failed for '{instruction}': {string.Join("; ", result.Errors)}");
			}
			return result.Bytes;
		}

		/// <summary>
		/// Assemble a CALLG instruction with variable arguments.
		///
		/// CALLG format from ND-500 Reference Manual:
		///   Opcode: 0xB5 (single byte)
		///   Operand 0: Target address (32-bit using 0xCF CONSTANT encoding)
		///   Operand 1: Argument count (using CONSTANT_SHORT 0x00-0x3F for values 0-63)
		///   Operands 2..N: Argument addresses (32-bit using 0xCF CONSTANT encoding)
		///
		/// Note: The ND500 assembler has incorrect metadata for CALLG, so we encode manually.
		/// </summary>
		/// <param name="targetAddress">Target address (MON call address)</param>
		/// <param name="argAddresses">Array of argument addresses</param>
		/// <returns>Complete CALLG instruction bytes</returns>
		private byte[] AssembleCallg(uint targetAddress, params uint[] argAddresses)
		{
			List<byte> bytes = new List<byte>();

			// Opcode: CALLG = 0xB5 (single byte opcode since < 0xFC)
			bytes.Add(0xB5);

			// Operand 0: Target address as 32-bit CONSTANT
			// Encoding: 0xCF (CONSTANT with WORD data part) + 4 big-endian bytes
			bytes.Add(0xCF);
			bytes.Add((byte)((targetAddress >> 24) & 0xFF));
			bytes.Add((byte)((targetAddress >> 16) & 0xFF));
			bytes.Add((byte)((targetAddress >> 8) & 0xFF));
			bytes.Add((byte)(targetAddress & 0xFF));

			// Operand 1: Argument count as CONSTANT_SHORT (value 0-63 embedded in address code)
			// Encoding: value itself if 0-63 (CONSTANT_SHORT mode)
			bytes.Add((byte)argAddresses.Length);

			// Operands 2..N: Argument addresses as 32-bit ABSOLUTE memory operands (0xC4).
			//
			// These MUST NOT be encoded as CONSTANT (0xCF). ND-05.009.4 EN ND-500 Reference
			// Manual, section 13.7 (page 227, line 7690): "<argn> operands of type register
			// or constant will cause an illegal operand specifier trap condition, as neither
			// registers nor constants have an address in data memory."
			//
			// This helper previously emitted 0xCF here, which only "worked" because the CPU
			// had a bug that treated a constant argument's VALUE as its ADDRESS. That bug is
			// fixed (Callg.cs now raises IOS, status bit 34). Real Norsk Data code agrees:
			// all 42 CALLG sites in nc-a06.dom use memory (LOCAL) operands for arguments.
			// ABSOLUTE is the direct-address equivalent: its effective address IS the literal.
			for (int i = 0; i < argAddresses.Length; i++)
			{
				uint addr = argAddresses[i];
				bytes.Add(0xC4);  // ABSOLUTE with WORD data part
				bytes.Add((byte)((addr >> 24) & 0xFF));
				bytes.Add((byte)((addr >> 16) & 0xFF));
				bytes.Add((byte)((addr >> 8) & 0xFF));
				bytes.Add((byte)(addr & 0xFF));
			}

			return bytes.ToArray();
		}

		/// <summary>
		/// Run CPU until StopMode.HALT is set or max cycles reached
		/// </summary>
		private void RunUntilHalt(int maxCycles = 100000)
		{
			int cycles = 0;
			int instructionCount = 0;
			uint lastPC = _cpu.regs.PC;

			while ((_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0 && cycles < maxCycles)
			{
				uint beforePC = _cpu.regs.PC;

				// Check what opcode is at current PC
				byte opcode = _mem.ReadMemory(beforePC);

				_cpu.ExecuteOneClockCycle(false);
				cycles++;

				// Track instruction count when PC changes
				if (_cpu.regs.PC != beforePC && _cpu.regs.PC != lastPC)
				{
					instructionCount++;
					lastPC = _cpu.regs.PC;

					// Debug first 30 instructions with opcode
					if (instructionCount <= 30)
					{
						string opcodeStr = (opcode >= 0xFC) ?
							$"0x{opcode:X2}{_mem.ReadMemory(beforePC + 1):X2}" :
							$"0x{opcode:X2}";
						TestContext.WriteLine($"Instr {instructionCount}: PC 0x{beforePC:X8} op={opcodeStr} -> 0x{_cpu.regs.PC:X8}");
					}
				}
			}

			if (cycles >= maxCycles)
			{
				TestContext.WriteLine($"StopMode={_cpu.CpuRegisters.stopMode}, Reason={_cpu.CpuRegisters.LastStopReason}");
				Assert.Fail($"CPU did not halt after {maxCycles} cycles. PC=0x{_cpu.regs.PC:X8}, Instructions={instructionCount}");
			}
		}

		/// <summary>
		/// Test MON 2 OUTBT - Output "Hello World" using ND500 assembler-generated code.
		///
		/// This test uses the ND500Assembler to generate CALLG instructions that call
		/// SINTRAN segment 31 MON calls.
		///
		/// Assembly:
		///   CALLG 0xF8000002, 2, &lt;terminal_addr&gt;, &lt;char_addr&gt;   ; MON 2 OUTBT
		///   CALLG 0xF8000000, 0                                   ; MON 0 LEAVE
		/// </summary>
		[Test]
		public void OUTBT_OutputsHelloWorld_ViaDirectMonitorCall()
		{
			// Arrange
			string message = "Hello World";

			// Set up character data in memory
			for (int i = 0; i < message.Length; i++)
			{
				uint charAddr = CHAR_BUFFER_START + (uint)(i * 4);
				_mem.WriteMemoryL(charAddr, (uint)message[i]);
			}

			// Build program using the ND500 assembler
			List<byte> program = new List<byte>();
			List<string> assemblyStatements = new List<string>();

			TestContext.WriteLine("=== ASSEMBLING PROGRAM ===");

			// For each character, assemble a CALLG to MON 2 (OUTBT)
			for (int i = 0; i < message.Length; i++)
			{
				uint charAddr = CHAR_BUFFER_START + (uint)(i * 4);

				// CALLG to MON 2 (OUTBT): 2 args = terminal addr, char addr
				string asmStatement = $"CALLG 0x{MON_OUTBT:X8}, 2, 0x{TERMINAL_ADDR:X8}, 0x{charAddr:X8}";
				assemblyStatements.Add(asmStatement);

				// Use AssembleCallg which handles variable operands properly
				var result = AssembleCallg(MON_OUTBT, TERMINAL_ADDR, charAddr);
				for (int j = 0; j < result.Length; j++)
				{
					program.Add(result[j]);
				}

				TestContext.WriteLine($"  {asmStatement}");
				TestContext.WriteLine($"    -> {result.Length} bytes: {FormatBytes(result)}");
			}

			// Assemble final CALLG to MON 0 (LEAVE) - no arguments
			string leaveStatement = $"CALLG 0x{MON_LEAVE:X8}, 0";
			assemblyStatements.Add(leaveStatement);

			// MON 0 LEAVE has no arguments
			var leaveResult = AssembleCallg(MON_LEAVE);
			for (int j = 0; j < leaveResult.Length; j++)
			{
				program.Add(leaveResult[j]);
			}

			TestContext.WriteLine($"  {leaveStatement}");
			TestContext.WriteLine($"    -> {leaveResult.Length} bytes: {FormatBytes(leaveResult)}");

			TestContext.WriteLine($"\nTotal program size: {program.Count} bytes");
			TestContext.WriteLine($"Total instructions: {assemblyStatements.Count}");

			// Write program to memory
			WriteBytes(CODE_START, program.ToArray());

			// Set PC to start of program
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;

			// Act - Run the CPU until it halts (MON 0 LEAVE)
			TestContext.WriteLine("\n=== EXECUTING PROGRAM ===");
			RunUntilHalt();

			// Assert
			Assert.That((_cpu.CpuRegisters.stopMode & StopMode.HALT) != 0, Is.True, "CPU should have halted via MON 0 LEAVE");

			string actualOutput = _consoleOutput.ToString();

			// Show the actual output prominently
			TestContext.WriteLine("\n=== ACTUAL OUTPUT ===");
			TestContext.WriteLine($"\"{actualOutput}\"");
			TestContext.WriteLine($"===================");

			// Detailed validation - show each character and its byte value
			TestContext.WriteLine($"\nOutput validation - expected {message.Length} chars, got {actualOutput.Length} chars:");
			for (int i = 0; i < Math.Max(message.Length, actualOutput.Length); i++)
			{
				char expected = i < message.Length ? message[i] : '\0';
				char actual = i < actualOutput.Length ? actualOutput[i] : '\0';
				string status = expected == actual ? "OK" : "MISMATCH";
				TestContext.WriteLine($"  [{i}] expected='{expected}' (0x{(int)expected:X2}), actual='{actual}' (0x{(int)actual:X2}) - {status}");
			}

			Assert.That(actualOutput, Is.EqualTo(message),
				$"Expected console output '{message}' but got '{actualOutput}'");

			TestContext.WriteLine($"\nCPU halted with reason: {_cpu.CpuRegisters.LastStopReason}");
		}

		/// <summary>
		/// Format bytes as hex string for display
		/// </summary>
		private static string FormatBytes(byte[] bytes)
		{
			StringBuilder sb = new StringBuilder();
			for (int i = 0; i < bytes.Length; i++)
			{
				if (i > 0) sb.Append(' ');
				sb.Append($"{bytes[i]:X2}");
			}
			return sb.ToString();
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
	}
}
