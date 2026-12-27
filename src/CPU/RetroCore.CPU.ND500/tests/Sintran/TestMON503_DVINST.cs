//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// Test MON 503B (DVINST / InputString) - Read string from device.
	///
	/// This test uses QueuedConsoleIO to provide input without blocking.
	///
	/// MON 503B parameters:
	///   [I] DevNo (INTEGER): Logical device number
	///   [I] MaxNo (INTEGER): Maximum bytes to read (max 2048)
	///   [O] NoOfBytesRet (INTEGER): Number of bytes actually read
	///   [O] Buff (STRING): Buffer to store input string
	///   [I] BreakStrat (INTEGER): Break strategy for this call
	///   [I] EchoStrat (INTEGER): Echo strategy for this call
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("MonitorCalls")]
	public class TestMON503_DVINST
	{
		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;
		private QueuedConsoleIO _testConsole;

		// Memory layout for test
		private const uint CODE_START = 0x1000;          // Where program code starts
		private const uint DATA_START = 0x2000;          // Where data starts
		private const uint INPUT_BUFFER = 0x2100;        // Buffer for DVINST output
		private const uint PARAM_DEV_NO = 0x2200;        // Device number parameter
		private const uint PARAM_MAX_NO = 0x2204;        // Max bytes parameter
		private const uint PARAM_RET_COUNT = 0x2208;     // Return count output
		private const uint PARAM_BREAK_STRAT = 0x220C;   // Break strategy parameter
		private const uint PARAM_ECHO_STRAT = 0x2210;    // Echo strategy parameter
		private const uint PCB_BASE = 0x100000;          // PCB table base address
		private const uint PST_BASE = 0x110000;          // PST base address
		private const uint DITBASE = 0x100000;           // Domain Index Table base

		// ND-500 segment 31 indirect address for MON calls
		private const uint SEGMENT_31_BASE = 0xF8000000; // Segment 31 base (31 << 27)
		private const uint MON_DVINST = SEGMENT_31_BASE + 323;  // MON 503B = 323 decimal
		private const uint MON_LEAVE = SEGMENT_31_BASE + 0;     // MON 0 = LEAVE (ExitFromProgram)

		// Break strategies
		private const int BREAK_STRAT_NONE = -1;    // No break
		private const int BREAK_STRAT_ALL = 0;      // All characters break
		private const int BREAK_STRAT_CONTROL = 1;  // Control characters break
		private const int BREAK_STRAT_MAC = 2;      // MAC: CR, LF, ESC, EOF, 0x27
		private const int BREAK_STRAT_USER = 7;     // User-defined break table

		[SetUp]
		public void Setup()
		{
			// Initialize memory (16MB)
			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);

			// ND-500 uses big-endian byte ordering
			_mem.SetEndian(RetroCore.Abstractions.Memory.Endian.BigEndian);

			// Initialize CPU with SINTRAN emulation
			_cpu = new CpuND500(new Registers(), _systemBus);

			// Create and set up test console
			_testConsole = new QueuedConsoleIO();
			if (_cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.ConsoleIO = _testConsole;
			}

			// Set up MMU for segment 31 as indirect (SINTRAN MON calls)
			SetupMMUForSintran();
		}

		[TearDown]
		public void TearDown()
		{
			_testConsole = null;
			_cpu = null;
			_systemBus = null;
			_mem = null;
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
			ushort pc31_indirect = 0x8000 | (0 << 5) | 31;  // Indirect, domain 0, segment 31
			_cpu.SetProgramCapability(0, 31, pc31_indirect);

			// Set up Program Capabilities for segment 0 (code segment) as DIRECT
			ushort pc0_direct = 1;  // Direct, PST entry 1
			_cpu.SetProgramCapability(0, 0, pc0_direct);

			// Set up Data Capability for segment 0 (data segment) as DIRECT with write permission
			ushort dc0_direct = 0x8000 | 2;  // Write permitted, PST entry 2
			_cpu.SetDataCapability(0, 0, dc0_direct);

			// Set up PST entries
			uint pstEntry1Addr = PST_BASE + 1 * 4;
			uint pstEntry1 = (0 << 30) | (CODE_START >> 11);
			_mem.WriteMemoryL(pstEntry1Addr, pstEntry1);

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
		/// Read a string from memory until null terminator or max length
		/// </summary>
		private string ReadString(uint address, int maxLen)
		{
			var chars = new List<char>();
			for (int i = 0; i < maxLen; i++)
			{
				byte b = _mem.ReadMemory(address + (uint)i);
				if (b == 0 || b == 0x27)  // Null or SINTRAN terminator
					break;
				chars.Add((char)b);
			}
			return new string(chars.ToArray());
		}

		/// <summary>
		/// Assemble a CALLG instruction with variable arguments.
		/// </summary>
		private byte[] AssembleCallg(uint targetAddress, params uint[] argAddresses)
		{
			List<byte> bytes = new List<byte>();

			// Opcode: CALLG = 0xB5
			bytes.Add(0xB5);

			// Operand 0: Target address as 32-bit CONSTANT
			bytes.Add(0xCF);
			bytes.Add((byte)((targetAddress >> 24) & 0xFF));
			bytes.Add((byte)((targetAddress >> 16) & 0xFF));
			bytes.Add((byte)((targetAddress >> 8) & 0xFF));
			bytes.Add((byte)(targetAddress & 0xFF));

			// Operand 1: Argument count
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
				bytes.Add(0xC4);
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
			while ((_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0 && cycles < maxCycles)
			{
				_cpu.ExecuteOneClockCycle(false);
				cycles++;
			}

			if (cycles >= maxCycles)
			{
				Assert.Fail($"CPU did not halt after {maxCycles} cycles. PC=0x{_cpu.regs.PC:X8}");
			}
		}

		/// <summary>
		/// Test MON 503B DVINST with queued "HELP\r\n" input.
		///
		/// Uses break strategy 2 (MAC) which breaks on CR, LF, ESC, EOF, 0x27.
		/// Uses echo strategy 2 (MAC) which echoes printable chars + CR/LF.
		/// Should read "HELP" + CR (5 bytes), stopping at CR break character.
		/// Echo output should be "HELP\r" (5 chars).
		/// LF should remain in queue (not read, since CR breaks first).
		/// </summary>
		[Test]
		public void DVINST_ReadsQueuedHelpInput()
		{
			// Arrange - Queue input
			_testConsole.QueueInput("HELP\r\n");

			// Set up parameters in memory
			_mem.WriteMemoryL(PARAM_DEV_NO, 0);            // Device 0 (console)
			_mem.WriteMemoryL(PARAM_MAX_NO, 100);          // Max 100 bytes
			_mem.WriteMemoryL(PARAM_RET_COUNT, 0xDEADBEEF); // Pre-fill with garbage
			_mem.WriteMemoryL(PARAM_BREAK_STRAT, (uint)BREAK_STRAT_MAC);  // MAC breaks on CR
			_mem.WriteMemoryL(PARAM_ECHO_STRAT, (uint)BREAK_STRAT_MAC);   // MAC echoes printable + CR/LF

			// Clear input buffer
			for (int i = 0; i < 32; i++)
			{
				_mem.WriteMemory(INPUT_BUFFER + (uint)i, 0);
			}

			// Build program
			List<byte> program = new List<byte>();

			// CALLG to MON 503B (DVINST): 6 args (including echo strategy)
			program.AddRange(AssembleCallg(MON_DVINST,
				PARAM_DEV_NO,
				PARAM_MAX_NO,
				PARAM_RET_COUNT,
				INPUT_BUFFER,
				PARAM_BREAK_STRAT,
				PARAM_ECHO_STRAT));

			// CALLG to MON 0 (LEAVE) - no arguments
			program.AddRange(AssembleCallg(MON_LEAVE));

			// Write program to memory
			WriteBytes(CODE_START, program.ToArray());

			// Set PC to start of program
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;

			// Act - Run the CPU until it halts
			RunUntilHalt();

			// Assert
			Assert.That((_cpu.CpuRegisters.stopMode & StopMode.HALT) != 0, Is.True,
				"CPU should have halted via MON 0 LEAVE");

			// Read return count
			uint bytesRead = _mem.ReadMemoryL(PARAM_RET_COUNT);
			TestContext.WriteLine($"Bytes read: {bytesRead}");

			// Should have read 5 bytes: "HELP" + CR
			Assert.That(bytesRead, Is.EqualTo(5),
				"Should read 5 bytes (HELP + CR break character)");

			// Read buffer contents
			string content = ReadString(INPUT_BUFFER, 32);
			TestContext.WriteLine($"Buffer content: '{content}'");

			// Verify HELP is in buffer
			Assert.That(content.StartsWith("HELP"), Is.True,
				"Buffer should start with 'HELP'");

			// Verify CR is present
			byte byte5 = _mem.ReadMemory(INPUT_BUFFER + 4);
			Assert.That(byte5, Is.EqualTo(0x0D),
				"Fifth byte should be CR (0x0D)");

			// Verify echo output: "HELP\r" should be echoed (MAC echoes printable + CR)
			string echoOutput = _testConsole.GetOutput();
			TestContext.WriteLine($"Echo output: '{echoOutput}' ({echoOutput.Length} chars)");
			Assert.That(echoOutput, Is.EqualTo("HELP\r"),
				"Echo output should be 'HELP' + CR (5 chars)");

			// Verify LF remains in queue (CR broke before LF was read)
			Assert.That(_testConsole.InputQueueLength, Is.EqualTo(1),
				"LF should remain in input queue after CR break");
		}

		/// <summary>
		/// Break strategy 7 (user table) with an EMPTY table must still break on CR.
		/// </summary>
		/// <remarks>
		/// REGRESSION - this is what hung LED over telnet.
		///
		/// LED asks for a 60-byte line with break strategy 7 and supplies no inline break table, so
		/// the device's user table is empty. Testing that empty table directly, CR is not a break
		/// character, so DVINST kept waiting for 55 more bytes: the typed command was never handed
		/// to LED and the editor appeared frozen - it drew its screen and then ignored every key.
		///
		/// A valid terminal line-input break table ALWAYS breaks on CR, so a user-table strategy
		/// whose table does not is treated as invalid and falls back to MAC-style line breaks.
		/// Ported from nd500x mon_503B_InputString.c:214-221, which carries the same guard.
		/// </remarks>
		[Test]
		public void DVINST_UserBreakStrategyWithEmptyTable_StillBreaksOnCR()
		{
			// Arrange - same input as the MAC test, but strategy 7 with no table supplied.
			_testConsole.QueueInput("HELP\r\n");

			_mem.WriteMemoryL(PARAM_DEV_NO, 0);             // Device 0 (console)
			_mem.WriteMemoryL(PARAM_MAX_NO, 60);            // A whole line, as LED asks for
			_mem.WriteMemoryL(PARAM_RET_COUNT, 0xDEADBEEF); // Pre-fill with garbage
			_mem.WriteMemoryL(PARAM_BREAK_STRAT, (uint)BREAK_STRAT_USER);
			_mem.WriteMemoryL(PARAM_ECHO_STRAT, (uint)BREAK_STRAT_MAC);

			for (int i = 0; i < 32; i++)
			{
				_mem.WriteMemory(INPUT_BUFFER + (uint)i, 0);
			}

			// Only 6 args, so there is NO inline break table - exactly LED's shape.
			List<byte> program = new List<byte>();
			program.AddRange(AssembleCallg(MON_DVINST,
				PARAM_DEV_NO,
				PARAM_MAX_NO,
				PARAM_RET_COUNT,
				INPUT_BUFFER,
				PARAM_BREAK_STRAT,
				PARAM_ECHO_STRAT));
			program.AddRange(AssembleCallg(MON_LEAVE));

			WriteBytes(CODE_START, program.ToArray());
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;

			// Act
			RunUntilHalt();

			// Assert - the read must END AT THE CR, not run on to MaxNo.
			uint bytesRead = _mem.ReadMemoryL(PARAM_RET_COUNT);
			TestContext.WriteLine($"Bytes read: {bytesRead}");

			Assert.That(bytesRead, Is.EqualTo(5),
				"strategy 7 with an empty break table must fall back to MAC and stop at CR; " +
				"reading past it is what left LED waiting forever for a line that had already been typed");

			string content = ReadString(INPUT_BUFFER, 32);
			Assert.That(content.StartsWith("HELP"), Is.True, "Buffer should start with 'HELP'");

			byte byte5 = _mem.ReadMemory(INPUT_BUFFER + 4);
			Assert.That(byte5, Is.EqualTo(0x0D), "Fifth byte should be the terminating CR (0x0D)");

			// The LF must survive for the next read, same as the MAC case.
			Assert.That(_testConsole.InputQueueLength, Is.EqualTo(1),
				"LF should remain in input queue after the CR break");
		}

		/// <summary>
		/// Test MON 503B DVINST with no break - reads until max bytes or EOF.
		/// </summary>
		[Test]
		public void DVINST_NoBreakReadsUntilEOF()
		{
			// Arrange - Queue input without break character
			_testConsole.QueueInput("TESTDATA");

			// Set up parameters
			_mem.WriteMemoryL(PARAM_DEV_NO, 0);
			_mem.WriteMemoryL(PARAM_MAX_NO, 100);
			_mem.WriteMemoryL(PARAM_RET_COUNT, 0xDEADBEEF);
			_mem.WriteMemoryL(PARAM_BREAK_STRAT, unchecked((uint)BREAK_STRAT_NONE));  // No break

			// Build and run program
			List<byte> program = new List<byte>();
			program.AddRange(AssembleCallg(MON_DVINST,
				PARAM_DEV_NO, PARAM_MAX_NO, PARAM_RET_COUNT, INPUT_BUFFER, PARAM_BREAK_STRAT));
			program.AddRange(AssembleCallg(MON_LEAVE));
			WriteBytes(CODE_START, program.ToArray());
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;

			RunUntilHalt();

			// Assert - should read all 8 bytes
			uint bytesRead = _mem.ReadMemoryL(PARAM_RET_COUNT);
			TestContext.WriteLine($"Bytes read: {bytesRead}");
			Assert.That(bytesRead, Is.EqualTo(8), "Should read all 8 bytes");

			string content = ReadString(INPUT_BUFFER, 32);
			Assert.That(content, Is.EqualTo("TESTDATA"));
		}

		/// <summary>
		/// Test MON 503B DVINST with break strategy ALL - breaks on first character.
		/// </summary>
		[Test]
		public void DVINST_BreakAllReadsOneChar()
		{
			// Arrange
			_testConsole.QueueInput("XYZ");

			// Set up parameters
			_mem.WriteMemoryL(PARAM_DEV_NO, 0);
			_mem.WriteMemoryL(PARAM_MAX_NO, 100);
			_mem.WriteMemoryL(PARAM_RET_COUNT, 0xDEADBEEF);
			_mem.WriteMemoryL(PARAM_BREAK_STRAT, (uint)BREAK_STRAT_ALL);  // All break

			// Build and run program
			List<byte> program = new List<byte>();
			program.AddRange(AssembleCallg(MON_DVINST,
				PARAM_DEV_NO, PARAM_MAX_NO, PARAM_RET_COUNT, INPUT_BUFFER, PARAM_BREAK_STRAT));
			program.AddRange(AssembleCallg(MON_LEAVE));
			WriteBytes(CODE_START, program.ToArray());
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;

			RunUntilHalt();

			// Assert - should read only 1 byte
			uint bytesRead = _mem.ReadMemoryL(PARAM_RET_COUNT);
			TestContext.WriteLine($"Bytes read: {bytesRead}");
			Assert.That(bytesRead, Is.EqualTo(1), "Should read only 1 byte (break on all)");

			byte firstByte = _mem.ReadMemory(INPUT_BUFFER);
			Assert.That(firstByte, Is.EqualTo((byte)'X'), "First byte should be 'X'");
		}

		/// <summary>
		/// Test MON 503B DVINST with zero max bytes - returns immediately with 0.
		/// </summary>
		[Test]
		public void DVINST_ZeroBytesReturnsImmediately()
		{
			// Arrange
			_testConsole.QueueInput("HELLO");

			// Set up parameters
			_mem.WriteMemoryL(PARAM_DEV_NO, 0);
			_mem.WriteMemoryL(PARAM_MAX_NO, 0);  // Zero max bytes
			_mem.WriteMemoryL(PARAM_RET_COUNT, 0xDEADBEEF);

			// Build and run program (only 4 args needed for zero case)
			List<byte> program = new List<byte>();
			program.AddRange(AssembleCallg(MON_DVINST,
				PARAM_DEV_NO, PARAM_MAX_NO, PARAM_RET_COUNT, INPUT_BUFFER));
			program.AddRange(AssembleCallg(MON_LEAVE));
			WriteBytes(CODE_START, program.ToArray());
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;

			RunUntilHalt();

			// Assert - should return 0 bytes
			uint bytesRead = _mem.ReadMemoryL(PARAM_RET_COUNT);
			Assert.That(bytesRead, Is.EqualTo(0), "Should return 0 bytes for zero max");

			// Input queue should still have all characters
			Assert.That(_testConsole.InputQueueLength, Is.EqualTo(5),
				"Input queue should still have 5 characters");
		}

		/// <summary>
		/// Test MON 503B DVINST with no input available - returns 0 bytes.
		/// </summary>
		[Test]
		public void DVINST_NoInputAvailableReturnsZero()
		{
			// Arrange - Don't queue any input
			// _testConsole.QueueInput() - intentionally not called

			// Set up parameters
			_mem.WriteMemoryL(PARAM_DEV_NO, 0);
			_mem.WriteMemoryL(PARAM_MAX_NO, 100);
			_mem.WriteMemoryL(PARAM_RET_COUNT, 0xDEADBEEF);
			_mem.WriteMemoryL(PARAM_BREAK_STRAT, (uint)BREAK_STRAT_MAC);

			// Build and run program
			List<byte> program = new List<byte>();
			program.AddRange(AssembleCallg(MON_DVINST,
				PARAM_DEV_NO, PARAM_MAX_NO, PARAM_RET_COUNT, INPUT_BUFFER, PARAM_BREAK_STRAT));
			program.AddRange(AssembleCallg(MON_LEAVE));
			WriteBytes(CODE_START, program.ToArray());
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;

			RunUntilHalt();

			// Assert - should return 0 bytes (no input available)
			uint bytesRead = _mem.ReadMemoryL(PARAM_RET_COUNT);
			Assert.That(bytesRead, Is.EqualTo(0),
				"Should return 0 bytes when no input available");
		}
	}
}
