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
using RetroCore.CPU.ND500.Sintran;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
	/// <summary>
	/// Regression coverage for the ONE shared landing spot every unimplemented monitor call now
	/// goes through - <see cref="SintranEmulation.UnimplementedMon"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// What this locks in:
	/// </para>
	/// <list type="number">
	/// <item><description>
	/// With the DEFAULT behaviour (Continue) the program is NOT stopped: it gets K=1 and the
	/// documented error 201B / 129 "Illegal function code" and keeps running. Before this change
	/// every stub threw and halted the machine, so a program that would have coped never got the
	/// chance.
	/// </description></item>
	/// <item><description>
	/// With Halt the machine really does stop, because that is the setting you use when you are
	/// hunting for the next call to implement and want the run to stop at the gap.
	/// </description></item>
	/// <item><description>
	/// The hit counter records the calls, so the shell's MON-UNIMPLEMENTED REPORT can answer
	/// "what did this program actually need?".
	/// </description></item>
	/// </list>
	/// <para>
	/// Every call is driven the way a guest program drives it - a real CALLG through the segment-31
	/// indirect MON path - so this exercises dispatch, not just the method in isolation.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Category("ND500")]
	[Category("Sintran")]
	[Category("MonitorCalls")]
	public class TestMON_UnimplementedHandler
	{
		private CpuND500 _cpu;
		private SystemBusAdapter _systemBus;
		private GenericMachineMemory _mem;

		// Memory layout mirrors TestMON_PortedTerminalDeviceCalls so the MMU setup stays comparable.
		private const uint CODE_START = 0x1000;
		private const uint DATA_START = 0x2000;
		private const uint PARAM_0 = 0x2200;
		private const uint PARAM_1 = 0x2204;
		private const uint PCB_BASE = 0x100000;
		private const uint PST_BASE = 0x110000;
		private const uint DITBASE = 0x100000;

		// ND-500 segment 31 indirect address for MON calls; the offset is the DECIMAL MON number.
		private const uint SEGMENT_31_BASE = 0xF8000000;

		/// <summary>MON 5B RDISK (ReadScratchFile) - a stub in BOTH emulators, so a safe subject.</summary>
		private const uint MON_RDISK = SEGMENT_31_BASE + 5;

		/// <summary>MON 6B WDISK (WriteScratchFile) - the second stub, used to prove per-call counting.</summary>
		private const uint MON_WDISK = SEGMENT_31_BASE + 6;

		/// <summary>201B decimal - "Illegal function code", the documented code the shared handler returns.</summary>
		private const uint ILLEGAL_FUNCTION_CODE = 129;

		/// <summary>Whatever the behaviour was before this fixture ran, so we put it back.</summary>
		private MonUnimplBehavior _savedBehavior;

		[SetUp]
		public void Setup()
		{
			_mem = new GenericMachineMemory(16 * 1024 * 1024);
			_systemBus = new SystemBusAdapter(_mem);
			_mem.SetEndian(Endian.BigEndian);

			_cpu = new CpuND500(new Registers(), _systemBus);

			// The behaviour is STATIC (it is a debugging switch for the whole process), so save and
			// restore it rather than leaving a test's choice behind for the next fixture.
			_savedBehavior = SintranEmulation.UnimplBehavior;
			SintranEmulation.ResetUnimplementedMonReport();

			SetupMMUForSintran();
		}

		[TearDown]
		public void TearDown()
		{
			SintranEmulation.UnimplBehavior = _savedBehavior;
			SintranEmulation.ResetUnimplementedMonReport();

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
		/// Load the given CALLG blocks and run them. Returns the number of cycles executed.
		/// </summary>
		/// <remarks>
		/// Stops on HALT as well as on running past the last block, because the Halt test WANTS the
		/// machine to stop and must not then spin to the cycle cap.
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
		}

		// ─────────────────────────────────────────────────────────────
		// Continue - the DEFAULT
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// The shipped default must be Continue, not Halt.
		/// </summary>
		/// <remarks>
		/// This is asserted on its own because it is a DECISION, not an accident of initialisation:
		/// a program that hits a gap should get an error and the chance to cope, and only a
		/// deliberate MON-UNIMPLEMENTED HALT should stop the machine.
		/// </remarks>
		[Test]
		public void DefaultBehavior_IsContinue()
		{
			Assert.That(_savedBehavior, Is.EqualTo(MonUnimplBehavior.Continue),
				"The default unimplemented-MON behaviour must be Continue - halting on every gap kills runs that would otherwise cope");
		}

		/// <summary>
		/// An unimplemented MON call with Continue returns the documented error and does NOT stop
		/// the machine.
		/// </summary>
		[Test]
		public void UnimplementedMon_Continue_ReturnsIllegalFunctionCodeAndKeepsRunning()
		{
			SintranEmulation.UnimplBehavior = MonUnimplBehavior.Continue;

			_mem.WriteMemoryL(PARAM_0, 1);   // BlockNumber - value is irrelevant, the call is a stub

			RunCalls(AssembleCallg(MON_RDISK, PARAM_0));

			Assert.That((_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)), Is.EqualTo((StopMode)0),
				"Continue must NOT stop the machine - that was the whole point of the setting");
			Assert.That(_cpu.regs.ST.K, Is.True,
				"An unimplemented MON call must set K - claiming success would be the silent-success bug all over again");
			Assert.That(_cpu.regs.I1, Is.EqualTo(ILLEGAL_FUNCTION_CODE),
				"Error must be 129 decimal (201B Illegal function code) - the documented code, not the C's -1 stub marker");
		}

		/// <summary>
		/// Execution really does carry on: a second call after the unimplemented one still runs.
		/// </summary>
		/// <remarks>
		/// Without this, "did not halt" could still mean the CPU quietly stopped advancing. Here the
		/// SECOND stub is what leaves its mark, so the PC must have moved past the first.
		/// </remarks>
		[Test]
		public void UnimplementedMon_Continue_LaterCallsStillExecute()
		{
			SintranEmulation.UnimplBehavior = MonUnimplBehavior.Continue;

			_mem.WriteMemoryL(PARAM_0, 1);
			_mem.WriteMemoryL(PARAM_1, 2);

			RunCalls(
				AssembleCallg(MON_RDISK, PARAM_0),
				AssembleCallg(MON_WDISK, PARAM_1));

			string report = SintranEmulation.GetUnimplementedMonReport();

			Assert.That(report, Does.Contain("MON 5B"),
				"The first unimplemented call must be recorded");
			Assert.That(report, Does.Contain("MON 6B"),
				"The second call must have executed too - if it did not, the machine stopped after the first");
		}

		/// <summary>
		/// Repeated hits on the same call are counted, not just noted once.
		/// </summary>
		[Test]
		public void UnimplementedMon_Continue_CountsRepeatedHits()
		{
			SintranEmulation.UnimplBehavior = MonUnimplBehavior.Continue;

			_mem.WriteMemoryL(PARAM_0, 1);

			RunCalls(
				AssembleCallg(MON_RDISK, PARAM_0),
				AssembleCallg(MON_RDISK, PARAM_0),
				AssembleCallg(MON_RDISK, PARAM_0));

			Assert.That(SintranEmulation.GetUnimplementedMonReport(), Does.Contain("MON 5B (5) x3"),
				"All three hits must be counted - the report is how you find the call worth implementing next");
		}

		/// <summary>
		/// With nothing hit, the report says so rather than printing an empty list.
		/// </summary>
		[Test]
		public void UnimplementedMonReport_Empty_SaysNothingWasHit()
		{
			Assert.That(SintranEmulation.GetUnimplementedMonReport(), Does.Contain("No unimplemented MON calls"),
				"An empty report must say so plainly");
		}

		// ─────────────────────────────────────────────────────────────
		// Halt - the opt-in "stop at the gap" setting
		// ─────────────────────────────────────────────────────────────

		/// <summary>
		/// With Halt the machine stops at the unimplemented call.
		/// </summary>
		/// <remarks>
		/// The CPU turns <see cref="NotImplementedMonitorCallException"/> into a HALT stop mode
		/// (CpuND500.IndirectSegments.cs), so what a test can observe is the stop mode, not the
		/// exception - it never escapes the instruction loop.
		/// </remarks>
		[Test]
		public void UnimplementedMon_Halt_StopsTheMachine()
		{
			SintranEmulation.UnimplBehavior = MonUnimplBehavior.Halt;

			_mem.WriteMemoryL(PARAM_0, 1);

			RunCalls(AssembleCallg(MON_RDISK, PARAM_0));

			Assert.That((_cpu.CpuRegisters.stopMode & StopMode.HALT), Is.EqualTo(StopMode.HALT),
				"Halt must stop the machine at the unimplemented call - that is what makes it useful for finding the next gap");
		}

		/// <summary>
		/// Halt still records the hit, so the report is usable after a stopped run.
		/// </summary>
		[Test]
		public void UnimplementedMon_Halt_StillRecordsTheHit()
		{
			SintranEmulation.UnimplBehavior = MonUnimplBehavior.Halt;

			_mem.WriteMemoryL(PARAM_0, 1);

			RunCalls(AssembleCallg(MON_RDISK, PARAM_0));

			Assert.That(SintranEmulation.GetUnimplementedMonReport(), Does.Contain("MON 5B"),
				"The call that stopped the run is exactly the one you want named in the report");
		}
	}
}
