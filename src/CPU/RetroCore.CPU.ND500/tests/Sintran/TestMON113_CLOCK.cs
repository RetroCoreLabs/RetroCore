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
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// Test MON 113B (CLOCK) - Get current system time and date.
	///
	/// This test executes CALLG instructions that call segment 31 (SINTRAN MON calls).
	///
	/// MON 113B returns a buffer of 7 words (28 bytes):
	///   [0] Basic time units since midnight (50 per second)
	///   [1] Seconds (0-59)
	///   [2] Minutes (0-59)
	///   [3] Hours (0-23)
	///   [4] Day (1-31)
	///   [5] Month (1-12)
	///   [6] Year, full year e.g. 2026 (inferred - see MON_113_CLOCK.cs)
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("MonitorCalls")]
	public class TestMON113_CLOCK
	{
		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;

		// Memory layout for test
		private const uint CODE_START = 0x1000;          // Where program code starts
		private const uint DATA_START = 0x2000;          // Where data starts
		private const uint TIME_BUFFER = 0x2100;         // Buffer for CLOCK output (28 bytes)
		private const uint PCB_BASE = 0x100000;          // PCB table base address
		private const uint PST_BASE = 0x110000;          // PST base address
		private const uint DITBASE = 0x100000;           // Domain Index Table base

		// ND-500 segment 31 indirect address for MON calls
		private const uint SEGMENT_31_BASE = 0xF8000000; // Segment 31 base (31 << 27)
		private const uint MON_CLOCK = SEGMENT_31_BASE + 75;  // MON 113B = 75 decimal
		private const uint MON_LEAVE = SEGMENT_31_BASE + 0;   // MON 0 = LEAVE (ExitFromProgram)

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

			// Set up MMU for segment 31 as indirect (SINTRAN MON calls)
			SetupMMUForSintran();
		}

		[TearDown]
		public void TearDown()
		{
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
		/// Test MON 113B CLOCK - Get current time
		/// </summary>
		[Test]
		public void CLOCK_ReturnsValidTimeValues()
		{
			// Arrange - Build program
			List<byte> program = new List<byte>();

			// CALLG to MON 113B (CLOCK): 1 arg = buffer address
			program.AddRange(AssembleCallg(MON_CLOCK, TIME_BUFFER));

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
			Assert.That((_cpu.CpuRegisters.stopMode & StopMode.HALT) != 0, Is.True, "CPU should have halted via MON 0 LEAVE");

			// Read time values from buffer (each word is 4 bytes, big-endian)
			uint basicUnits = _mem.ReadMemoryL(TIME_BUFFER + 0);
			uint seconds = _mem.ReadMemoryL(TIME_BUFFER + 4);
			uint minutes = _mem.ReadMemoryL(TIME_BUFFER + 8);
			uint hours = _mem.ReadMemoryL(TIME_BUFFER + 12);
			uint day = _mem.ReadMemoryL(TIME_BUFFER + 16);
			uint month = _mem.ReadMemoryL(TIME_BUFFER + 20);
			uint year = _mem.ReadMemoryL(TIME_BUFFER + 24);

			TestContext.WriteLine($"Time from MON 113B CLOCK:");
			TestContext.WriteLine($"  Basic units: {basicUnits}");
			TestContext.WriteLine($"  Time: {hours:D2}:{minutes:D2}:{seconds:D2}");
			TestContext.WriteLine($"  Date: {day:D2}/{month:D2}/{year:D2}");
			TestContext.WriteLine($"  Expected basic: {(hours * 3600 + minutes * 60 + seconds) * 50}");

			// Validate ranges
			Assert.That(seconds, Is.LessThanOrEqualTo(59), "Seconds should be 0-59");
			Assert.That(minutes, Is.LessThanOrEqualTo(59), "Minutes should be 0-59");
			Assert.That(hours, Is.LessThanOrEqualTo(23), "Hours should be 0-23");
			Assert.That(day, Is.InRange(1, 31), "Day should be 1-31");
			Assert.That(month, Is.InRange(1, 12), "Month should be 1-12");
			// FULL year since 2026-08-09, matching the C's 2026-08-08 change (the evidence - SINTRAN
			// RP-P2-ACCRT.NPL "YEAR-3554/\77" - is inferred; full note in MON_113_CLOCK.cs). The
			// old "% 100" made the ND LINKER's date-to-daycount conversion go negative and spin.
			Assert.That(year, Is.InRange(1900, 2200), "Year should be the full year (e.g. 2026)");

			// Validate basic units calculation (50 units per second)
			uint expectedBasic = (hours * 3600 + minutes * 60 + seconds) * 50;
			Assert.That(basicUnits, Is.EqualTo(expectedBasic),
				$"Basic units should equal (hours*3600+minutes*60+seconds)*50 = {expectedBasic}");
		}

		/// <summary>
		/// Test MON 113B CLOCK - Compare with current system time
		/// </summary>
		[Test]
		public void CLOCK_MatchesCurrentSystemTime()
		{
			// Arrange - Build program
			List<byte> program = new List<byte>();
			program.AddRange(AssembleCallg(MON_CLOCK, TIME_BUFFER));
			program.AddRange(AssembleCallg(MON_LEAVE));
			WriteBytes(CODE_START, program.ToArray());
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;

			// Capture current time before running
			DateTime before = DateTime.Now;

			// Act
			RunUntilHalt();

			// Capture current time after running
			DateTime after = DateTime.Now;

			// Read results
			uint hours = _mem.ReadMemoryL(TIME_BUFFER + 12);
			uint minutes = _mem.ReadMemoryL(TIME_BUFFER + 8);
			uint seconds = _mem.ReadMemoryL(TIME_BUFFER + 4);
			uint day = _mem.ReadMemoryL(TIME_BUFFER + 16);
			uint month = _mem.ReadMemoryL(TIME_BUFFER + 20);
			uint year = _mem.ReadMemoryL(TIME_BUFFER + 24);

			TestContext.WriteLine($"System time before: {before:HH:mm:ss} on {before:dd/MM/yy}");
			TestContext.WriteLine($"MON 113B returned: {hours:D2}:{minutes:D2}:{seconds:D2} on {day:D2}/{month:D2}/{year:D2}");
			TestContext.WriteLine($"System time after: {after:HH:mm:ss} on {after:dd/MM/yy}");

			// The returned time should be between before and after
			// Convert to comparable values
			int monTimeOfDay = (int)(hours * 3600 + minutes * 60 + seconds);
			int beforeTimeOfDay = before.Hour * 3600 + before.Minute * 60 + before.Second;
			int afterTimeOfDay = after.Hour * 3600 + after.Minute * 60 + after.Second;

			// Allow for day boundary crossing
			if (afterTimeOfDay < beforeTimeOfDay)
			{
				// Day wrapped - skip time comparison
				TestContext.WriteLine("Day boundary crossed during test - skipping time comparison");
			}
			else
			{
				// Time should be within the window (with 1 second tolerance)
				Assert.That(monTimeOfDay, Is.GreaterThanOrEqualTo(beforeTimeOfDay - 1),
					"Returned time should be >= before time");
				Assert.That(monTimeOfDay, Is.LessThanOrEqualTo(afterTimeOfDay + 1),
					"Returned time should be <= after time");
			}

			// Date should match
			Assert.That(day, Is.EqualTo((uint)before.Day).Or.EqualTo((uint)after.Day),
				"Day should match current day");
			Assert.That(month, Is.EqualTo((uint)before.Month).Or.EqualTo((uint)after.Month),
				"Month should match current month");
			// FULL year, matching the C (see the range test above for the evidence pointer).
			Assert.That(year, Is.EqualTo((uint)before.Year).Or.EqualTo((uint)after.Year),
				"Year should match current year");
		}
	}
}
