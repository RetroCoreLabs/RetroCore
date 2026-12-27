//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// Regression coverage for the behavioural fixes found by reading all 235 monitor calls against
	/// their nd500x originals (audit passes 1-8), plus the error codes settled afterwards.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Those fixes were argued from the C, not demonstrated. This file demonstrates them. Every case
	/// drives a real CALLG through the segment-31 indirect MON path, so it exercises dispatch and
	/// argument passing, not just a method in isolation.
	/// </para>
	/// <para>
	/// The class of bug this guards against is the one that cost the most to find: a handler that
	/// reports SUCCESS while doing nothing, or that reads its arguments from address 0 because
	/// nobody checked how many the caller actually passed. A wrong VALUE shows up eventually; a
	/// silent success never does.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("MonitorCalls")]
	public class TestMON_AuditFixes
	{
		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;

		// Memory layout mirrors TestMON_PortedTerminalDeviceCalls so the MMU setup stays comparable.
		private const uint CODE_START = 0x1000;
		private const uint DATA_START = 0x2000;
		private const uint PARAM_0 = 0x2200;
		private const uint PARAM_1 = 0x2204;
		private const uint PARAM_2 = 0x2208;
		private const uint PARAM_3 = 0x220C;
		private const uint TEXT_BASE = 0x2300;   // where a descriptor's string bytes live
		private const uint PST_BASE = 0x110000;
		private const uint DITBASE = 0x100000;

		// ND-500 segment 31 indirect address for MON calls; the offset is the DECIMAL MON number.
		private const uint SEGMENT_31_BASE = 0xF8000000;

		private const uint MON_OUTBT = SEGMENT_31_BASE + 2;     // 2B
		private const uint MON_SETCM = SEGMENT_31_BASE + 10;    // 12B
		private const uint MON_MSG = SEGMENT_31_BASE + 26;      // 32B
		private const uint MON_IOUT = SEGMENT_31_BASE + 29;     // 35B
		private const uint MON_OPEN = SEGMENT_31_BASE + 40;     // 50B
		private const uint MON_ERMSG = SEGMENT_31_BASE + 52;    // 64B
		private const uint MON_OSIZE = SEGMENT_31_BASE + 55;    // 67B
		private const uint MON_RSIO = SEGMENT_31_BASE + 99;     // 143B
		private const uint MON_OUTST = SEGMENT_31_BASE + 114;   // 162B
		private const uint MON_MOINF = SEGMENT_31_BASE + 202;   // 312B
		private const uint MON_UEADM = SEGMENT_31_BASE + 209;   // 321B

		/// <summary>Decimal 111 = 157B "Missing parameter".</summary>
		private const uint ERR_MISSING_PARAMETER = 111;

		/// <summary>Decimal 124 = 174B "Illegal parameter".</summary>
		private const uint ERR_ILLEGAL_PARAMETER = 124;

		/// <summary>Decimal 24 = 030B "No such device name".</summary>
		private const uint ERR_NO_SUCH_DEVICE = 24;

		/// <summary>Decimal 68 = 104B "No such access code".</summary>
		private const uint ERR_NO_SUCH_ACCESS_CODE = 68;

		/// <summary>Sentinel written into OUT words so a handler that never writes is caught.</summary>
		private const uint STALE = 0xDEADBEEF;

		/// <summary>Saved so a test's choice does not leak into the next fixture.</summary>
		private MonUnimplBehavior _savedBehavior;

		[SetUp]
		public void Setup()
		{
			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);
			_mem.SetEndian(Endian.BigEndian);

			_cpu = new CpuND500(new Registers(), _systemBus);

			// These calls are all implemented, so the unimplemented-MON behaviour should not matter -
			// but pin it anyway so a future change of default cannot quietly turn a failure into a
			// halt and make these tests fail for the wrong reason.
			_savedBehavior = SintranEmulation.UnimplBehavior;
			SintranEmulation.UnimplBehavior = MonUnimplBehavior.Continue;

			SetupMMUForSintran();
		}

		[TearDown]
		public void TearDown()
		{
			SintranEmulation.UnimplBehavior = _savedBehavior;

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
		/// constant argn raises an illegal-operand-specifier trap.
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
		/// error code of the call it is actually testing.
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
		// Missing argument-count checks (audit passes 2 and 4)
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// A call made with no arguments must report "missing parameter", not read address 0.
		/// </summary>
		/// <remarks>
		/// These four handlers had no argument-count guard at all. With no arguments the effective
		/// address array is empty, so every one of them was about to read whatever sits at the
		/// bottom of the data segment and act on it - silently, and differently each run.
		///
		/// 111 decimal = 157B "Missing parameter", the manual's own code for exactly this.
		/// </remarks>
		[TestCase(MON_MSG, "32B MSG", TestName = "ArgCountGuard_32B_MSG")]
		[TestCase(MON_IOUT, "35B IOUT", TestName = "ArgCountGuard_35B_IOUT")]
		[TestCase(MON_OSIZE, "67B OSIZE", TestName = "ArgCountGuard_67B_OSIZE")]
		[TestCase(MON_OUTST, "162B OUTST", TestName = "ArgCountGuard_162B_OUTST")]
		public void CallWithNoArguments_ReportsMissingParameter(uint monAddress, string name)
		{
			RunCalls(AssembleCallg(monAddress));

			Assert.That(_cpu.regs.ST.K, Is.True,
				$"MON {name} with no arguments must set K - carrying on would mean reading arguments that are not there");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_MISSING_PARAMETER),
				$"MON {name} must report 111 decimal (157B Missing parameter)");
		}

		// ─────────────────────────────────────────────────────────────
		// 143B RSIO - the stale-comment bug
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// RSIO must report logical device 1 - the terminal - as the command input device.
		/// </summary>
		/// <remarks>
		/// This was 0, with a comment claiming the C used 0 too. It does not: the C's
		/// DEFAULT_INPUT_DEV is 1, and the 0 came from reading a STALE inline comment further down
		/// the same file instead of the #define above it. A program asking where its commands come
		/// from was told 0.
		/// </remarks>
		[Test]
		public void RSIO_ReportsTerminalAsCommandInputDevice()
		{
			_mem.WriteMemoryL(PARAM_0, STALE);
			_mem.WriteMemoryL(PARAM_1, STALE);
			_mem.WriteMemoryL(PARAM_2, STALE);
			_mem.WriteMemoryL(PARAM_3, STALE);

			RunCalls(AssembleCallg(MON_RSIO, PARAM_0, PARAM_1, PARAM_2, PARAM_3));

			Assert.That(_mem.ReadMemoryL(PARAM_0), Is.EqualTo(0u),
				"ExecutionMode must be 0 (interactive)");
			Assert.That(_mem.ReadMemoryL(PARAM_1), Is.EqualTo(1u),
				"InputDev must be 1 (the terminal) - 0 was read out of a stale comment, not out of the C");
			Assert.That(_mem.ReadMemoryL(PARAM_2), Is.EqualTo(1u),
				"OutputDev must be 1 (the terminal)");
		}

		// ─────────────────────────────────────────────────────────────
		// 312B MOINF - a one-argument probe is legal
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// MOINF with only the MON number must work: the entry address is an OUTPUT, so a caller
		/// that just wants to know whether a call exists may leave it off.
		/// </summary>
		/// <remarks>
		/// Demanding 2 arguments turned a legal one-argument probe into "missing parameter". The C
		/// accepts one (mon_312B_CheckMonCall.c:26).
		/// </remarks>
		[Test]
		public void MOINF_WithOnlyTheMonNumber_IsAccepted()
		{
			_mem.WriteMemoryL(PARAM_0, 202);   // ask about MOINF itself (312B)

			RunCalls(AssembleCallg(MON_MOINF, PARAM_0));

			Assert.That(_cpu.regs.ST.K, Is.False,
				"A one-argument MOINF probe is legal and must not report a missing parameter");
		}

		/// <summary>
		/// With the output argument supplied, MOINF returns the real L07 MCTAB entry.
		/// </summary>
		/// <remarks>
		/// MOINF is a capability probe against the SYSTEM, not against this emulator: it returns the
		/// call's dispatch-entry address from the carved L07 MCTAB, or 0 if the call is not
		/// generated into that system. NC DEREFERENCES the value for some calls, so a sentinel
		/// would not do. MCTAB[312B] = 032600B, oracle-verified.
		/// </remarks>
		[Test]
		public void MOINF_ReturnsTheCarvedMctabEntry()
		{
			_mem.WriteMemoryL(PARAM_0, 202);     // 312B MOINF
			_mem.WriteMemoryL(PARAM_1, STALE);

			RunCalls(AssembleCallg(MON_MOINF, PARAM_0, PARAM_1));

			Assert.That(_cpu.regs.ST.K, Is.False, "MOINF must succeed");
			// MctabL07[202] = 0x3580 = 032600B, the MOINF dispatch entry named in the L07 symbol table.
			Assert.That(_mem.ReadMemoryL(PARAM_1), Is.EqualTo(0x3580u),
				"MCTAB[312B] must be the carved L07 entry 032600B (0x3580), not a fabricated sentinel");
		}

		/// <summary>
		/// A MON number that the L07 system does not generate reports 0.
		/// </summary>
		/// <remarks>
		/// 037B is one of the 40 empty MCTAB slots. Reporting 0 is the whole point of the call:
		/// "not present in this system".
		/// </remarks>
		[Test]
		public void MOINF_UngeneratedCall_ReportsZero()
		{
			_mem.WriteMemoryL(PARAM_0, 31);      // 37B - an empty MCTAB slot
			_mem.WriteMemoryL(PARAM_1, STALE);

			RunCalls(AssembleCallg(MON_MOINF, PARAM_0, PARAM_1));

			Assert.That(_mem.ReadMemoryL(PARAM_1), Is.EqualTo(0u),
				"An ungenerated MON call must report entry 0, and the stale value must be overwritten");
		}

		// ─────────────────────────────────────────────────────────────
		// 64B ERMSG - a bad argument is the caller's problem, not a failed call
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// ERMSG with the illegal error code 0 warns and carries on - it does not fail the call.
		/// </summary>
		/// <remarks>
		/// The manual calls code 0 illegal, but that is the CALLER's mistake and it does not stop
		/// the call: the C warns and continues. Failing the call instead turned a bad argument into
		/// a monitor-call error the caller then had to handle, which is not what a program printing
		/// a warning expects.
		/// </remarks>
		[Test]
		public void ERMSG_WithErrorCodeZero_StillSucceeds()
		{
			_mem.WriteMemoryL(PARAM_0, 0);

			RunCalls(AssembleCallg(MON_ERMSG, PARAM_0));

			Assert.That(_cpu.regs.ST.K, Is.False,
				"ERMSG must not fail on a caller-side illegal code - it warns and the program continues");
		}

		// ─────────────────────────────────────────────────────────────
		// 321B UEADM - selector range, byte-proven against the L07 worker
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// A selector inside [1..8] succeeds with W1 = 0.
		/// </summary>
		/// <remarks>
		/// The worker's epilogue at 066644B takes the skip return. This used to report an error for
		/// every selector, which is what sent NC down the wrong path.
		/// </remarks>
		[TestCase(1u, TestName = "UEADM_Selector1_Succeeds")]
		[TestCase(8u, TestName = "UEADM_Selector8_Succeeds")]
		public void UEADM_SelectorInRange_Succeeds(uint selector)
		{
			_mem.WriteMemoryL(PARAM_0, selector);
			_mem.WriteMemoryL(PARAM_1, 0);
			_mem.WriteMemoryL(PARAM_2, 0x30);

			RunCalls(AssembleCallg(MON_UEADM, PARAM_0, PARAM_1, PARAM_2));

			Assert.That(_cpu.regs.ST.K, Is.False, $"Selector {selector} is in range [1..8] and must succeed");
			Assert.That(_cpu.regs.I1, Is.EqualTo(0u), "W1 must be 0 on the success path");
		}

		/// <summary>
		/// A selector outside [1..8] fails AND writes 124B back into the selector slot.
		/// </summary>
		/// <remarks>
		/// The range check is at 065461-065467 and the error path stores 124B into the selector slot
		/// itself (065470 LDA 124 / 065471 STA ,X 12). Both halves matter: a caller that reads the
		/// slot back must see the error there, not its own value.
		/// </remarks>
		[TestCase(0u, TestName = "UEADM_Selector0_Fails")]
		[TestCase(9u, TestName = "UEADM_Selector9_Fails")]
		public void UEADM_SelectorOutOfRange_FailsAndWritesTheCodeBack(uint selector)
		{
			_mem.WriteMemoryL(PARAM_0, selector);
			_mem.WriteMemoryL(PARAM_1, 0);
			_mem.WriteMemoryL(PARAM_2, 0x30);

			RunCalls(AssembleCallg(MON_UEADM, PARAM_0, PARAM_1, PARAM_2));

			Assert.That(_cpu.regs.ST.K, Is.True, $"Selector {selector} is out of range [1..8] and must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_ILLEGAL_PARAMETER),
				"W1 must carry 124 decimal (174B Illegal parameter)");
			Assert.That(_mem.ReadMemoryL(PARAM_0), Is.EqualTo(ERR_ILLEGAL_PARAMETER),
				"The worker stores 124B into the SELECTOR SLOT on the error path - the caller reads it back from there");
		}

		// ─────────────────────────────────────────────────────────────
		// 12B SETCM - the comment claimed descriptor support it did not have
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// SETCM must follow a string DESCRIPTOR to the text, not store the descriptor's own bytes.
		/// </summary>
		/// <remarks>
		/// The old comment claimed this "handles FORTRAN descriptors"; it did not - it only read a
		/// plain in-place SINTRAN string, so a caller passing a {length:4, pointer:4} descriptor got
		/// the descriptor's own bytes as its "command". High-level languages pass descriptors. This
		/// is the same trap MON 317B UECOM hit on BOTH emulators.
		/// </remarks>
		[Test]
		public void SETCM_FollowsAStringDescriptor()
		{
			// Descriptor at PARAM_0: {length, pointer}
			_mem.WriteMemoryL(PARAM_0, 5);
			_mem.WriteMemoryL(PARAM_0 + 4, TEXT_BASE);

			WriteBytes(TEXT_BASE, new byte[] { (byte)'H', (byte)'E', (byte)'L', (byte)'L', (byte)'O' });

			RunCalls(AssembleCallg(MON_SETCM, PARAM_0));

			Assert.That(_cpu.regs.ST.K, Is.False, "SETCM must succeed");
			Assert.That(_cpu.SintranEmulation.GetCommandBuffer(), Is.EqualTo("HELLO"),
				"SETCM must store the text the descriptor POINTS AT, not the descriptor's own bytes");
		}

		/// <summary>
		/// SETCM falls back to an in-place SINTRAN string when the argument is not a descriptor,
		/// and keeps the whole string.
		/// </summary>
		/// <remarks>
		/// Two things are locked in here. First the FALLBACK itself: hand-written callers put the
		/// text straight in the argument slot rather than passing a {length, pointer} descriptor,
		/// and both forms have to work.
		/// <para>
		/// Second, the length. ReadSintranString used to treat its argument as a CHARACTER COUNT
		/// while ReadDescriptorString treated the identically-named parameter as a BUFFER SIZE.
		/// Both now mean buffer size, matching the C. A string that runs right up to the limit is
		/// the case that tells the two apart.
		/// </para>
		/// </remarks>
		[Test]
		public void SETCM_WithAnInPlaceString_KeepsTheWholeString()
		{
			// No descriptor: the text sits AT the argument address. A descriptor read of this would
			// see length='LIST' (a huge number) and be rejected, so the fallback has to take over.
			const string command = "LIST-FILES";
			for (int i = 0; i < command.Length; i++)
			{
				_mem.WriteMemory(PARAM_0 + (uint)i, (byte)command[i]);
			}
			_mem.WriteMemory(PARAM_0 + (uint)command.Length, 0);   // SINTRAN terminator

			RunCalls(AssembleCallg(MON_SETCM, PARAM_0));

			Assert.That(_cpu.regs.ST.K, Is.False, "SETCM must succeed on an in-place string");
			Assert.That(_cpu.SintranEmulation.GetCommandBuffer(), Is.EqualTo(command),
				"The whole command must survive - a caller that does not use descriptors must still work");
		}

		// ─────────────────────────────────────────────────────────────
		// Error codes settled after the audit (disagreements #1 and #2)
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// OUTBT to a device number in no known class complains about the DEVICE.
		/// </summary>
		/// <remarks>
		/// 24 decimal = 030B "No such device name". This used to say 46 "no such file name", which
		/// points the caller at a missing FILE when the complaint is the device.
		/// </remarks>
		[Test]
		public void OUTBT_UnknownDeviceClass_ReportsNoSuchDevice()
		{
			_mem.WriteMemoryL(PARAM_0, 200);   // outside characters (0-63), files (64-127), terminals (1024+)
			_mem.WriteMemoryL(PARAM_1, (uint)'X');

			RunCalls(AssembleCallg(MON_OUTBT, PARAM_0, PARAM_1));

			Assert.That(_cpu.regs.ST.K, Is.True, "An unknown device class must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_NO_SUCH_DEVICE),
				"Error must be 24 decimal (030B No such device name) - the complaint is the DEVICE, not a file");
		}

		/// <summary>
		/// OPEN with an access code outside the defined range names the access code.
		/// </summary>
		/// <remarks>
		/// 68 decimal = 104B "No such access code" is the manual's specific error for exactly this.
		/// The port had flattened it to the generic 174B "illegal parameter", which is true but
		/// tells a program nothing about WHICH argument to fix.
		/// See DOCS\ND500_MON_PORT_DISAGREEMENTS.md #1.
		/// </remarks>
		[Test]
		public void OPEN_InvalidAccessCode_ReportsNoSuchAccessCode()
		{
			_mem.WriteMemoryL(PARAM_0, 0);     // FileNo 0 = allocate
			_mem.WriteMemoryL(PARAM_1, 10);    // access codes run 0..9, so 10 is out of range
			_mem.WriteMemoryL(PARAM_2, 0);     // FileName descriptor - never reached
			_mem.WriteMemoryL(PARAM_3, 0);     // FileType descriptor - never reached

			RunCalls(AssembleCallg(MON_OPEN, PARAM_0, PARAM_1, PARAM_2, PARAM_3));

			Assert.That(_cpu.regs.ST.K, Is.True, "An out-of-range access code must set K");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ERR_NO_SUCH_ACCESS_CODE),
				"Error must be 68 decimal (104B No such access code), not the generic 174B");
		}
	}
}
