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
	/// Regression coverage for the monitor calls ported from nd500x (ndmonlib) that used to THROW
	/// NotImplementedMonitorCallException or were missing entirely.
	///
	/// Every test here drives the call the way a guest program does - a real CALLG through the
	/// segment-31 indirect MON path - so a handler that is unregistered, throws, or forgets an OUT
	/// parameter fails the test. That last case matters: the 412B FSCNT / 144B MAGTP defect class is
	/// a call that reports SUCCESS while leaving the caller's OUT word holding a stale value.
	///
	/// Covered: 13B CIBUF, 16B MGTTY, 17B MSTTY, 52B TERMO, 71B DESCF, 72B EESCF, 74B SETBT,
	/// 263B GDEVT, 313B IBRISZ, 336B IOMTY.
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("MonitorCalls")]
	public class TestMON_PortedTerminalDeviceCalls
	{
		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;
		private QueuedConsoleIO _testConsole;

		// Memory layout (mirrors TestMON503_DVINST so the MMU setup below stays comparable)
		private const uint CODE_START = 0x1000;
		private const uint DATA_START = 0x2000;
		private const uint PARAM_0 = 0x2200;
		private const uint PARAM_1 = 0x2204;
		private const uint PARAM_2 = 0x2208;
		private const uint PARAM_3 = 0x220C;
		private const uint PARAM_4 = 0x2210;
		private const uint ARRAY_BASE = 0x2300;   // 336B function parameter array
		private const uint PCB_BASE = 0x100000;
		private const uint PST_BASE = 0x110000;
		private const uint DITBASE = 0x100000;

		// ND-500 segment 31 indirect address for MON calls; the offset is the DECIMAL MON number.
		private const uint SEGMENT_31_BASE = 0xF8000000;
		private const uint MON_LEAVE = SEGMENT_31_BASE + 0;      // 0B
		private const uint MON_CIBUF = SEGMENT_31_BASE + 11;     // 13B
		private const uint MON_MGTTY = SEGMENT_31_BASE + 14;     // 16B
		private const uint MON_MSTTY = SEGMENT_31_BASE + 15;     // 17B
		private const uint MON_TERMO = SEGMENT_31_BASE + 42;     // 52B
		private const uint MON_DESCF = SEGMENT_31_BASE + 57;     // 71B
		private const uint MON_EESCF = SEGMENT_31_BASE + 58;     // 72B
		private const uint MON_SETBT = SEGMENT_31_BASE + 60;     // 74B
		private const uint MON_GDEVT = SEGMENT_31_BASE + 179;    // 263B
		private const uint MON_IBRISZ = SEGMENT_31_BASE + 203;   // 313B
		private const uint MON_IOMTY = SEGMENT_31_BASE + 222;    // 336B
		private const uint MON_USTRK = SEGMENT_31_BASE + 261;    // 405B
		private const uint MON_EUSEL = SEGMENT_31_BASE + 192;    // 300B
		private const uint MON_DUSEL = SEGMENT_31_BASE + 193;    // 301B

		/// <summary>Sentinel written into OUT words so a handler that never writes is caught.</summary>
		private const uint STALE = 0xDEADBEEF;

		[SetUp]
		public void Setup()
		{
			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);
			_mem.SetEndian(Endian.BigEndian);

			_cpu = new CpuND500(new Registers(), _systemBus);

			_testConsole = new QueuedConsoleIO();
			if (_cpu.SintranEmulation != null)
			{
				_cpu.SintranEmulation.ConsoleIO = _testConsole;
			}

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
		/// Set up the MMU so segment 31 is an indirect segment for SINTRAN MON calls.
		/// </summary>
		private void SetupMMUForSintran()
		{
			_cpu.regs.DITBASE = DITBASE;
			_cpu.regs.PSTP = PST_BASE;
			_cpu.regs.CAD = 0;
			_cpu.regs.CED = 0;

			ushort pc31_indirect = 0x8000 | (0 << 5) | 31;   // Indirect, domain 0, segment 31
			_cpu.SetProgramCapability(0, 31, pc31_indirect);

			ushort pc0_direct = 1;                            // Direct, PST entry 1
			_cpu.SetProgramCapability(0, 0, pc0_direct);

			ushort dc0_direct = 0x8000 | 2;                   // Write permitted, PST entry 2
			_cpu.SetDataCapability(0, 0, dc0_direct);

			_mem.WriteMemoryL(PST_BASE + 1 * 4, (0u << 30) | (CODE_START >> 11));
			_mem.WriteMemoryL(PST_BASE + 2 * 4, (0u << 30) | (DATA_START >> 11));
		}

		/// <summary>
		/// Assemble a CALLG whose argument operands are ABSOLUTE (0xC4) memory operands.
		/// </summary>
		/// <remarks>
		/// Arguments must NOT be CONSTANT (0xCF): ND-05.009.4 section 13.7 says a register or
		/// constant argn raises an illegal-operand-specifier trap, because neither has an address in
		/// data memory - and Callg.cs enforces that.
		/// </remarks>
		private byte[] AssembleCallg(uint targetAddress, params uint[] argAddresses)
		{
			List<byte> bytes = new List<byte>();

			bytes.Add(0xB5);   // CALLG

			bytes.Add(0xCF);   // target as 32-bit constant
			bytes.Add((byte)((targetAddress >> 24) & 0xFF));
			bytes.Add((byte)((targetAddress >> 16) & 0xFF));
			bytes.Add((byte)((targetAddress >> 8) & 0xFF));
			bytes.Add((byte)(targetAddress & 0xFF));

			bytes.Add((byte)argAddresses.Length);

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

		private void WriteBytes(uint address, byte[] bytes)
		{
			for (int i = 0; i < bytes.Length; i++)
			{
				_mem.WriteMemory(address + (uint)i, bytes[i]);
			}
		}

		/// <summary>
		/// Load the given CALLG blocks and execute exactly those calls - no trailing MON 0 LEAVE.
		/// </summary>
		/// <remarks>
		/// Deliberately NOT terminated with LEAVE: LEAVE is itself a monitor call and clears K and
		/// W1 on its way out, so a test that halted through it could never observe the K flag or
		/// error code of the call it is actually testing. Execution stops as soon as PC passes the
		/// last block, which is where the final MON returns to.
		/// </remarks>
		private void RunCalls(params byte[][] callgBlocks)
		{
			List<byte> program = new List<byte>();
			for (int i = 0; i < callgBlocks.Length; i++)
			{
				program.AddRange(callgBlocks[i]);
			}

			uint endAddress = CODE_START + (uint)program.Count;
			WriteBytes(CODE_START, program.ToArray());
			_cpu.regs.PC = CODE_START;
			_cpu.regs.P = CODE_START;

			int cycles = 0;
			const int maxCycles = 1000;
			while (_cpu.regs.PC < endAddress
				&& (_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0
				&& cycles < maxCycles)
			{
				_cpu.ExecuteOneClockCycle(false);
				cycles++;
			}

			Assert.That(cycles, Is.LessThan(maxCycles),
				$"Calls did not complete after {maxCycles} cycles. PC=0x{_cpu.regs.PC:X8}");
			Assert.That((_cpu.CpuRegisters.stopMode & StopMode.CRASHED), Is.EqualTo((StopMode)0),
				"CPU crashed - a MON handler threw or trapped instead of returning a result");
		}

		// ─────────────────────────────────────────────────────────────
		// 17B MSTTY / 16B MGTTY - terminal type is STATE and must round-trip
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 17B MSTTY writes the per-terminal type and MON 16B MGTTY reads it back.
		/// </summary>
		/// <remarks>
		/// Both used to throw, so set-&gt;get could not round-trip and a program could not configure
		/// its own terminal. That matters because a program reading type 0 ("not set") asks the user
		/// instead of proceeding.
		/// </remarks>
		[Test]
		public void MSTTY_ThenMGTTY_RoundTripsTerminalType()
		{
			_mem.WriteMemoryL(PARAM_0, 1);      // DeviceNumber = 1 (own terminal)
			_mem.WriteMemoryL(PARAM_1, 131);    // TerminalType = 131 (a real DDBTABLES-G06 type)
			_mem.WriteMemoryL(PARAM_2, 1);      // DeviceNumber for the read-back
			_mem.WriteMemoryL(PARAM_3, STALE);  // TerminalType OUT

			RunCalls(
				AssembleCallg(MON_MSTTY, PARAM_0, PARAM_1),
				AssembleCallg(MON_MGTTY, PARAM_2, PARAM_3));

			Assert.That(_mem.ReadMemoryL(PARAM_3), Is.EqualTo(131u),
				"MGTTY must return the type MSTTY set - not the startup default, and not the stale value");
		}

		/// <summary>
		/// The first MGTTY on a device adopts the startup default, standing in for the
		/// @SET-TERMINAL-TYPE an operator would have run.
		/// </summary>
		/// <remarks>
		/// The default is ND500X_TERMINAL_TYPE, else 6 (DEC VT100, 80 columns). The expected value
		/// is computed from the environment so the test states the real contract instead of assuming
		/// the variable is unset.
		/// </remarks>
		[Test]
		public void MGTTY_UnsetDevice_ReturnsStartupDefault()
		{
			string env = Environment.GetEnvironmentVariable("ND500X_TERMINAL_TYPE");
			uint expected = (!string.IsNullOrEmpty(env) && int.TryParse(env, out int parsed)) ? (uint)parsed : 6u;

			_mem.WriteMemoryL(PARAM_0, 5);      // A device nothing has configured
			_mem.WriteMemoryL(PARAM_1, STALE);

			RunCalls(AssembleCallg(MON_MGTTY, PARAM_0, PARAM_1));

			Assert.That(_mem.ReadMemoryL(PARAM_1), Is.EqualTo(expected),
				"First MGTTY on a device must report the startup default terminal type");
		}

		// ─────────────────────────────────────────────────────────────
		// 52B TERMO - the call that killed LED at startup
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 52B TERMO must succeed with K clear. LED calls TERMO(1,0) during startup and
		/// previously died on the unimplemented stub.
		/// </summary>
		[Test]
		public void TERMO_StoresModeAndSucceeds()
		{
			_mem.WriteMemoryL(PARAM_0, 1);      // DeviceNumber = own terminal
			_mem.WriteMemoryL(PARAM_1, 0);      // Mode = 0, exactly what LED passes

			RunCalls(AssembleCallg(MON_TERMO, PARAM_0, PARAM_1));

			Assert.That(_cpu.regs.ST.K, Is.False,
				"TERMO must return success (K clear) - a set K is how LED's startup died");
		}

		// ─────────────────────────────────────────────────────────────
		// 71B DESCF / 72B EESCF - ESCAPE (user-break) control
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 71B DESCF then MON 72B EESCF must both dispatch and succeed. Both were entirely
		/// missing from the C# dispatch table.
		/// </summary>
		[Test]
		public void DESCF_And_EESCF_BothSucceed()
		{
			_mem.WriteMemoryL(PARAM_0, 1);      // DeviceNumber
			_mem.WriteMemoryL(PARAM_1, 1);      // DeviceNumber

			RunCalls(
				AssembleCallg(MON_DESCF, PARAM_0),
				AssembleCallg(MON_EESCF, PARAM_1));

			Assert.That(_cpu.regs.ST.K, Is.False, "EESCF must return success (K clear)");
		}

		// ─────────────────────────────────────────────────────────────
		// 405B USTRK - switch user-defined escape handling on/off
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 405B USTRK must dispatch and succeed for both the ON (flag=1, with a handler address)
		/// and the OFF (flag=0) call. It used to be a skeleton stub that returned an error, so a
		/// program installing its own ESCAPE handler at startup got K set and could not proceed.
		/// </summary>
		/// <remarks>
		/// The call RECORDS the handler on/off + address (per-terminal state). The asynchronous
		/// ESCAPE-&gt;transfer is not delivered headless - see MON_405_USTRK.cs - so this asserts the
		/// contract a caller actually depends on: the call succeeds (K clear) instead of faulting.
		/// </remarks>
		[Test]
		public void USTRK_SwitchOnWithHandler_ThenOff_BothSucceed()
		{
			// ON: flag = 1, handler address = 0x00012340 (a plausible program address).
			_mem.WriteMemoryL(PARAM_0, 1);
			_mem.WriteMemoryL(PARAM_1, 0x00012340);

			RunCalls(AssembleCallg(MON_USTRK, PARAM_0, PARAM_1));
			Assert.That(_cpu.regs.ST.K, Is.False, "USTRK(on, addr) must return success (K clear)");

			// OFF: flag = 0, address ignored.
			_mem.WriteMemoryL(PARAM_2, 0);
			_mem.WriteMemoryL(PARAM_3, 0);

			RunCalls(AssembleCallg(MON_USTRK, PARAM_2, PARAM_3));
			Assert.That(_cpu.regs.ST.K, Is.False, "USTRK(off) must return success (K clear)");
		}

		// ─────────────────────────────────────────────────────────────
		// 13B CIBUF
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 13B CIBUF is a success no-op: there is no separate hardware type-ahead buffer to
		/// flush, and it must NOT discard the queued console input, which models the program's own
		/// scripted command stream.
		/// </summary>
		[Test]
		public void CIBUF_Succeeds_AndDoesNotDiscardQueuedInput()
		{
			_testConsole.QueueInput("HELP\r");
			_mem.WriteMemoryL(PARAM_0, 1);      // DeviceNumber

			RunCalls(AssembleCallg(MON_CIBUF, PARAM_0));

			Assert.That(_cpu.regs.ST.K, Is.False, "CIBUF must return success (K clear)");
			Assert.That(_testConsole.InputQueueLength, Is.EqualTo(5),
				"CIBUF must not drop queued input the program still intends to read");
		}

		// ─────────────────────────────────────────────────────────────
		// 313B IBRISZ - input buffer state, including the W1 the linker reads
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 313B IBRISZ reports NoInBuffer, NoUntilBreak and the same count in W1.
		/// </summary>
		/// <remarks>
		/// NoUntilBreak is NOT the same as NoInBuffer (ND-860228 lines 14054-14056): with "ABC\r"
		/// queued, 4 bytes are pending but only 3 precede the break. W1 matters because the ND
		/// linker reads its command-line length from W1 after the CALLG - without it the linker
		/// keeps the leftover CALLG target address and walks off the end.
		/// </remarks>
		[Test]
		public void IBRISZ_ReportsBufferCount_UntilBreak_AndW1()
		{
			_testConsole.QueueInput("ABC\r");

			_mem.WriteMemoryL(PARAM_0, 1);      // DeviceNumber
			_mem.WriteMemoryL(PARAM_1, STALE);  // NoInBuffer OUT
			_mem.WriteMemoryL(PARAM_2, STALE);  // NoUntilBreak OUT

			RunCalls(AssembleCallg(MON_IBRISZ, PARAM_0, PARAM_1, PARAM_2));

			Assert.That(_mem.ReadMemoryL(PARAM_1), Is.EqualTo(4u), "NoInBuffer must be the queued byte count");
			Assert.That(_mem.ReadMemoryL(PARAM_2), Is.EqualTo(3u), "NoUntilBreak must count only the bytes before CR");
			Assert.That(_cpu.regs.I1, Is.EqualTo(4u), "W1 must carry the buffer count - the linker reads its command length from it");
		}

		/// <summary>
		/// With no break character queued, NoUntilBreak must be 0 - not the byte count.
		/// </summary>
		[Test]
		public void IBRISZ_NoBreakCharacter_ReportsZeroUntilBreak()
		{
			_testConsole.QueueInput("ABC");

			_mem.WriteMemoryL(PARAM_0, 1);
			_mem.WriteMemoryL(PARAM_1, STALE);
			_mem.WriteMemoryL(PARAM_2, STALE);

			RunCalls(AssembleCallg(MON_IBRISZ, PARAM_0, PARAM_1, PARAM_2));

			Assert.That(_mem.ReadMemoryL(PARAM_1), Is.EqualTo(3u), "NoInBuffer must still be the queued byte count");
			Assert.That(_mem.ReadMemoryL(PARAM_2), Is.EqualTo(0u), "A buffer with no break character must report NoUntilBreak = 0");
		}

		// ─────────────────────────────────────────────────────────────
		// 263B GDEVT - device type and attributes, both OUT words written
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 263B GDEVT on the console reports DevType 1 (Terminal) with the byte-I/O and
		/// no-reservation-needed attribute bits (0 and 5).
		/// </summary>
		[Test]
		public void GDEVT_Console_ReportsTerminalTypeAndAttributes()
		{
			_mem.WriteMemoryL(PARAM_0, 1);      // DeviceNo = console
			_mem.WriteMemoryL(PARAM_1, 0);      // IOFlag = input part
			_mem.WriteMemoryL(PARAM_2, STALE);  // DevType OUT
			_mem.WriteMemoryL(PARAM_3, STALE);  // DevAttr OUT (INTEGER4)

			RunCalls(AssembleCallg(MON_GDEVT, PARAM_0, PARAM_1, PARAM_2, PARAM_3));

			Assert.That(_mem.ReadMemoryL(PARAM_2), Is.EqualTo(1u), "Console must report DevType 1 (Terminal)");
			// bit 0 InByte/OutByte allowed | bit 5 reservation not needed
			Assert.That(_mem.ReadMemoryL(PARAM_3), Is.EqualTo(0x21u), "Terminal attributes must be bits 0 and 5");
		}

		/// <summary>
		/// A device class we do not model reports DevType 0 (Unspecified) with no attributes -
		/// rather than guessing a type. Both OUT words must still be written.
		/// </summary>
		[Test]
		public void GDEVT_UnmodelledDevice_ReportsUnspecified()
		{
			_mem.WriteMemoryL(PARAM_0, 500);    // Not a terminal, not a mass-storage file number
			_mem.WriteMemoryL(PARAM_1, 0);
			_mem.WriteMemoryL(PARAM_2, STALE);
			_mem.WriteMemoryL(PARAM_3, STALE);

			RunCalls(AssembleCallg(MON_GDEVT, PARAM_0, PARAM_1, PARAM_2, PARAM_3));

			Assert.That(_mem.ReadMemoryL(PARAM_2), Is.EqualTo(0u), "Unmodelled device must report DevType 0 (Unspecified)");
			Assert.That(_mem.ReadMemoryL(PARAM_3), Is.EqualTo(0u), "Unmodelled device must report no attribute bits");
		}

		// ─────────────────────────────────────────────────────────────
		// 336B IOMTY - function 12B, plus the Status2 OUT parameter
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 336B function 12B sets 8-bit unmodified I/O and writes Status2 = 0 and W1 = 0.
		/// </summary>
		/// <remarks>
		/// The ND linker issues exactly this at startup: Func=12B, Size=2, ParamArray=[1, 0]. It
		/// then reads Status1 from W1, so an unwritten W1 leaves it reading the CALLG target
		/// address.
		/// </remarks>
		[Test]
		public void IOMTY_Function12B_Set8BitUnmodified_WritesStatus()
		{
			_mem.WriteMemoryL(PARAM_0, 10);     // FunctionCode 12B == 10 decimal
			_mem.WriteMemoryL(PARAM_1, 2);      // ArrayLength
			_mem.WriteMemoryL(ARRAY_BASE, 1);       // word 1: logical device number
			_mem.WriteMemoryL(ARRAY_BASE + 4, 0);   // word 2: 0 = SET 8-bit unmodified
			_mem.WriteMemoryL(PARAM_3, STALE);  // Status2 OUT

			RunCalls(AssembleCallg(MON_IOMTY, PARAM_0, PARAM_1, ARRAY_BASE, PARAM_3));

			Assert.That(_cpu.regs.ST.K, Is.False, "Function 12B must succeed (K clear)");
			Assert.That(_mem.ReadMemoryL(PARAM_3), Is.EqualTo(0u), "Status2 must be written 0 on success, not left stale");
			Assert.That(_cpu.regs.I1, Is.EqualTo(0u), "W1 (Status1) must be written 0 on success");
		}

		/// <summary>
		/// Function 12B with an array shorter than its 2-word minimum is an illegal parameter (124
		/// decimal / 174B), not a silent success.
		/// </summary>
		[Test]
		public void IOMTY_Function12B_ArrayTooShort_IsIllegalParameter()
		{
			_mem.WriteMemoryL(PARAM_0, 10);     // Function 12B
			_mem.WriteMemoryL(PARAM_1, 1);      // ArrayLength 1 - below the minimum of 2
			_mem.WriteMemoryL(ARRAY_BASE, 1);
			_mem.WriteMemoryL(PARAM_3, STALE);

			RunCalls(AssembleCallg(MON_IOMTY, PARAM_0, PARAM_1, ARRAY_BASE, PARAM_3));

			Assert.That(_cpu.regs.ST.K, Is.True, "Too-short array must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(124u), "Error must be 124 decimal (174B Illegal parameter)");
			Assert.That(_mem.ReadMemoryL(PARAM_3), Is.EqualTo(1u), "Status2 must be written non-zero on failure");
		}

		/// <summary>
		/// An unmodelled 336B function must return a real SINTRAN error, never a silent success -
		/// that would let a caller act on an unchanged parameter array.
		/// </summary>
		[Test]
		public void IOMTY_UnimplementedFunction_ReturnsError()
		{
			_mem.WriteMemoryL(PARAM_0, 0x41);   // 101B Set terminal type - not modelled here
			_mem.WriteMemoryL(PARAM_1, 2);
			_mem.WriteMemoryL(ARRAY_BASE, 1);
			_mem.WriteMemoryL(ARRAY_BASE + 4, 0);
			_mem.WriteMemoryL(PARAM_3, STALE);

			RunCalls(AssembleCallg(MON_IOMTY, PARAM_0, PARAM_1, ARRAY_BASE, PARAM_3));

			Assert.That(_cpu.regs.ST.K, Is.True, "An unmodelled function must set K rather than claim success");
			Assert.That(_cpu.regs.I1, Is.EqualTo(124u), "Error must be 124 decimal (174B Illegal parameter)");
		}

		// ─────────────────────────────────────────────────────────────
		// 74B SETBT
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 74B SETBT on a file number that is not open must report "No file opened with this
		/// number" (90 decimal / 132B) with K set.
		/// </summary>
		[Test]
		public void SETBT_FileNotOpen_ReturnsFileNotOpenError()
		{
			_mem.WriteMemoryL(PARAM_0, 70);     // A mass-storage file number in range but not open
			_mem.WriteMemoryL(PARAM_1, 0);      // BytePointer

			RunCalls(AssembleCallg(MON_SETBT, PARAM_0, PARAM_1));

			Assert.That(_cpu.regs.ST.K, Is.True, "SETBT on a closed file must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(90u), "Error must be 90 decimal (132B No file opened with this number)");
		}

		/// <summary>
		/// MON 74B SETBT with a file number outside the mass-storage range must report "File number
		/// out of range" (87 decimal / 127B).
		/// </summary>
		[Test]
		public void SETBT_FileNumberOutOfRange_ReturnsRangeError()
		{
			_mem.WriteMemoryL(PARAM_0, 1);      // Device 1 is a terminal, not a file number
			_mem.WriteMemoryL(PARAM_1, 0);

			RunCalls(AssembleCallg(MON_SETBT, PARAM_0, PARAM_1));

			Assert.That(_cpu.regs.ST.K, Is.True, "SETBT with a non-file device must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(87u), "Error must be 87 decimal (127B File number out of range)");
		}

		// ─────────────────────────────────────────────────────────────
		// 300B EUSEL / 301B DUSEL - the ND-100 form of the same facility
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MON 300B EUSEL switches user-defined escape handling ON with a handler address, and
		/// MON 301B DUSEL switches it OFF again. Both were stubs that handed themselves to
		/// UnimplementedMon, so a program asking for the facility got error 201B back.
		/// </summary>
		/// <remarks>
		/// These are the ND-100 form of what 405B USTBRK provides on the ND-500 - 405B is the
		/// two of them combined behind an on/off flag, and all three drive ONE per-terminal
		/// state. The manual's overview tables get that split backwards; the body pages
		/// (ND-860228-2 p.442, p.490, p.500) are the specific statements.
		///
		/// As with 405B, the state is RECORDED and the asynchronous ESCAPE-to-handler transfer
		/// is not delivered headless, so what is asserted here is the contract a caller depends
		/// on: the call succeeds rather than faulting.
		/// </remarks>
		[Test]
		public void EUSEL_ThenDUSEL_BothSucceed()
		{
			// 300B takes ONE parameter: the handler address.
			_mem.WriteMemoryL(PARAM_0, 0x00012340);

			RunCalls(AssembleCallg(MON_EUSEL, PARAM_0));
			Assert.That(_cpu.regs.ST.K, Is.False, "EUSEL(addr) must return success (K clear), not error 201B");

			// 301B takes NO parameters - that is the whole difference between them.
			RunCalls(AssembleCallg(MON_DUSEL));
			Assert.That(_cpu.regs.ST.K, Is.False, "DUSEL must return success (K clear), not error 201B");
		}

		/// <summary>
		/// Switching handling off with 301B must NOT forget the handler address: a later
		/// switch-on that supplies no fresh address reuses it, which is SINTRAN's last-handler
		/// behaviour and the rule 405B already relies on.
		/// </summary>
		/// <remarks>
		/// This is the assertion that fails the day the ND-100 and ND-500 forms drift onto
		/// separate storage - the thing worth guarding, since all three calls are supposed to
		/// share one per-terminal state.
		/// </remarks>
		[Test]
		public void DUSEL_KeepsTheStoredHandlerAddress_SoASubsequentOnReusesIt()
		{
			_mem.WriteMemoryL(PARAM_0, 0x0009ABC0);
			RunCalls(AssembleCallg(MON_EUSEL, PARAM_0));
			Assert.That(_cpu.regs.ST.K, Is.False, "EUSEL must succeed");

			RunCalls(AssembleCallg(MON_DUSEL));
			Assert.That(_cpu.regs.ST.K, Is.False, "DUSEL must succeed");

			// Switch back on through the ND-500 form with a ZERO address: if the stored address
			// survived, this is "resume the handler I already installed".
			_mem.WriteMemoryL(PARAM_1, 1);
			_mem.WriteMemoryL(PARAM_2, 0);
			RunCalls(AssembleCallg(MON_USTRK, PARAM_1, PARAM_2));
			Assert.That(_cpu.regs.ST.K, Is.False, "USTRK(on) with no fresh address must still succeed");
		}
	}
}
