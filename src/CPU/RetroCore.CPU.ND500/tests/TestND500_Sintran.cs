//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
#if SINTRAN_EMULATION
using RetroCore.CPU.ND500.Sintran;
#endif
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
	/// <summary>
	/// Tests for ND-500 SINTRAN Monitor Call Emulation.
	/// Tests the segment 31 interception and MON call execution.
	///
	/// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
	/// </summary>
	[TestFixture]
	[Category("ND500")]
	[Category("SINTRAN")]
	public class TestND500_Sintran
	{
		private CpuND500 cpu;
		private SystemBusAdapter systemBus;
		private GenericMachineMemory mem;
		private Registers regs;

		// Memory layout constants
		private const uint MEMSIZE = 16 * 1024 * 1024;  // 16MB
		private const uint DITBASE = 0x10000;            // Domain Information Table at 64KB
		private const uint PCB_SIZE = 256;               // PCB is 256 bytes
		private const uint CODE_ADDRESS = 0x1000;        // Test code at 4KB
		private const uint STACK_ADDRESS = 0x8000;       // Stack at 32KB

		// Capability constants
		private const ushort PC_INDIRECT = 0x8000;       // Bit 15 = indirect segment

		[SetUp]
		public void Setup()
		{
			mem = new GenericMachineMemory(MEMSIZE);
			systemBus = new SystemBusAdapter(mem);
			cpu = new CpuND500(new Registers(), systemBus);
			regs = cpu.regs;

			// Initialize DITBASE
			regs.DITBASE = DITBASE;
			regs.CAD = 0;  // Current domain = 0
			regs.CED = 0;  // Code execution domain = 0

			// Set up stack
			regs.TOS = STACK_ADDRESS;
			regs.LL = STACK_ADDRESS - 0x100;
			regs.HL = STACK_ADDRESS + 0x1000;

			// Set up PCB for domain 0 with segment 31 as indirect
			SetupPCBForSintran(0);
		}

		[TearDown]
		public void TearDown()
		{
			cpu = null;
			systemBus = null;
			mem = null;
			regs = null;
		}

		/// <summary>
		/// Set up PCB with segment 31 configured as indirect for SINTRAN calls.
		/// PCB layout:
		///   Offset 0-63: PC[0-31] Program Capabilities (2 bytes each)
		///   Offset 64-127: DC[0-31] Data Capabilities (2 bytes each)
		///   Offset 128+: Other PCB fields
		/// </summary>
		private void SetupPCBForSintran(uint domain)
		{
			uint pcbBase = DITBASE + (domain * PCB_SIZE);

			// Clear PCB
			for (uint i = 0; i < PCB_SIZE; i++)
			{
				mem.WriteMemory(pcbBase + i, 0);
			}

			// Set PC[31] as indirect segment pointing to segment 31
			// Format: bit 15=indirect, bits 13-5=domain (0), bits 4-0=segment (31)
			// Value: 0x8000 | (0 << 5) | 31 = 0x801F
			uint pc31Offset = 31 * 2;  // PC entries are 2 bytes each
			ushort indirectCapability = (ushort)(PC_INDIRECT | 31);  // 0x801F
			mem.WriteMemory(pcbBase + pc31Offset, (byte)(indirectCapability & 0xFF));
			mem.WriteMemory(pcbBase + pc31Offset + 1, (byte)((indirectCapability >> 8) & 0xFF));

			// Also set the capability in the CPU's PCBTable (which GetProgramCapability reads from)
			cpu.SetProgramCapability(domain, 31, indirectCapability);
		}

		/// <summary>
		/// Write a 32-bit word (big-endian) to memory.
		/// </summary>
		private void WriteWord(uint address, uint value)
		{
			mem.WriteMemory(address + 0, (byte)((value >> 24) & 0xFF));
			mem.WriteMemory(address + 1, (byte)((value >> 16) & 0xFF));
			mem.WriteMemory(address + 2, (byte)((value >> 8) & 0xFF));
			mem.WriteMemory(address + 3, (byte)(value & 0xFF));
		}

#if SINTRAN_EMULATION

		// ═══════════════════════════════════════════════════════
		// SINTRAN EMULATION LAYER TESTS
		// ═══════════════════════════════════════════════════════

		[Test]
		public void Test_SintranEmulation_Initialized()
		{
			// Verify SINTRAN emulation layer is initialized
			Assert.That(cpu.SintranEmulation, Is.Not.Null, "SintranEmulation should be initialized");
		}

		[Test]
		public void Test_SintranEmulation_MonitorCallDefined_MON0()
		{
			// MON 0 (LEAVE) should be defined
			Assert.That(cpu.SintranEmulation.IsMonitorCallDefined(0), Is.True, "MON 0 (LEAVE) should be defined");
		}

		[Test]
		public void Test_SintranEmulation_MonitorCallDefined_MON1()
		{
			// MON 1 (INBT) should be defined
			Assert.That(cpu.SintranEmulation.IsMonitorCallDefined(1), Is.True, "MON 1 (INBT) should be defined");
		}

		[Test]
		public void Test_SintranEmulation_MonitorCallDefined_MON2()
		{
			// MON 2 (OUTBT) should be defined
			Assert.That(cpu.SintranEmulation.IsMonitorCallDefined(2), Is.True, "MON 2 (OUTBT) should be defined");
		}

		[Test]
		public void Test_SintranEmulation_MonitorCallImplemented_MON0()
		{
			// MON 0 (LEAVE) should be implemented
			Assert.That(cpu.SintranEmulation.IsMonitorCallImplemented(0), Is.True, "MON 0 (LEAVE) should be implemented");
		}

		[Test]
		public void Test_SintranEmulation_MonitorCallImplemented_MON1()
		{
			// MON 1 (INBT) should be implemented
			Assert.That(cpu.SintranEmulation.IsMonitorCallImplemented(1), Is.True, "MON 1 (INBT) should be implemented");
		}

		[Test]
		public void Test_SintranEmulation_MonitorCallImplemented_MON2()
		{
			// MON 2 (OUTBT) should be implemented
			Assert.That(cpu.SintranEmulation.IsMonitorCallImplemented(2), Is.True, "MON 2 (OUTBT) should be implemented");
		}

		[Test]
		public void Test_SintranEmulation_ExecuteMON0_Leave()
		{
			// Execute MON 0 (LEAVE) - should set StopMode.HALT
			var result = cpu.SintranEmulation.ExecuteMonitorCall(0, 0, new uint[0]);

			Assert.That(result.Halt, Is.True, "MON 0 should request halt");
			Assert.That(result.HaltReason, Does.Contain("LEAVE"), "Halt reason should mention LEAVE");
		}

		[Test]
		public void Test_SintranEmulation_ExecuteMON1_Inbt()
		{
			// MON 1 (INBT) takes 2 CALLG parameters:
			//   param[0] = DeviceNumber (input)
			//   param[1] = ReturnValue  (output, byte read)
			// Device 0 is special (command buffer) — use device 1 (character device)
			// to test the console IO path. Without console IO configured, returns EOF (K=1).
			const uint PARAM_ADDR = 0x9000;
			WriteWord(PARAM_ADDR, 1);      // DeviceNumber = 1 (character device, not command buffer)
			WriteWord(PARAM_ADDR + 4, 0);  // ReturnValue placeholder

			var result = cpu.SintranEmulation.ExecuteMonitorCall(1, 2, new uint[] { PARAM_ADDR, PARAM_ADDR + 4 });

			Assert.That(result.KFlag, Is.True, "K flag should be 1 (EOF - no console IO configured)");
		}

		[Test]
		public void Test_SintranEmulation_ExecuteMON2_Outbt()
		{
			// MON 2 (OUTBT) takes 2 CALLG parameters:
			//   param[0] = DeviceNumber (input)
			//   param[1] = OutputValue  (input, byte to write)
			// Writing to device 0 (console) should succeed even without console IO
			// (falls back to Console.Write)
			const uint PARAM_ADDR = 0x9000;
			WriteWord(PARAM_ADDR, 0);       // DeviceNumber = 0 (console)
			WriteWord(PARAM_ADDR + 4, 0x41); // OutputValue = 'A'

			var result = cpu.SintranEmulation.ExecuteMonitorCall(2, 2, new uint[] { PARAM_ADDR, PARAM_ADDR + 4 });

			Assert.That(result.Success, Is.True, "MON 2 should succeed");
			Assert.That(result.KFlag, Is.False, "K flag should be 0 (success)");
		}

		[Test]
		public void Test_SintranEmulation_UndefinedMON_ThrowsException()
		{
			// Calling an undefined MON should throw UndefinedMonitorCallException
			// MON 999 should not exist
			Assert.Throws<UndefinedMonitorCallException>(() =>
			{
				cpu.SintranEmulation.ExecuteMonitorCall(999, 0, new uint[0]);
			});
		}

		[Test]
		public void Test_SintranEmulation_GetMonitorFunction_MON0()
		{
			// Get MON 0 function info
			var mf = cpu.SintranEmulation.GetMonitorFunction(0);

			Assert.That(mf, Is.Not.Null, "MON 0 should return MonitorFunction");
			Assert.That(mf.Name, Is.EqualTo("LEAVE"), "MON 0 name should be LEAVE");
		}

		[Test]
		public void Test_SintranEmulation_GetMonitorFunction_MON1()
		{
			// Get MON 1 function info
			var mf = cpu.SintranEmulation.GetMonitorFunction(1);

			Assert.That(mf, Is.Not.Null, "MON 1 should return MonitorFunction");
			Assert.That(mf.Name, Is.EqualTo("INBT"), "MON 1 name should be INBT");
		}

		[Test]
		public void Test_SintranEmulation_GetMonitorFunction_MON2()
		{
			// Get MON 2 function info
			var mf = cpu.SintranEmulation.GetMonitorFunction(2);

			Assert.That(mf, Is.Not.Null, "MON 2 should return MonitorFunction");
			Assert.That(mf.Name, Is.EqualTo("OUTBT"), "MON 2 name should be OUTBT");
		}

		// ═══════════════════════════════════════════════════════
		// INDIRECT SEGMENT CAPABILITY TESTS
		// ═══════════════════════════════════════════════════════

		[Test]
		public void Test_GetProgramCapability_Segment31_IsIndirect()
		{
			// Verify segment 31 is configured as indirect
			ushort capability = cpu.GetProgramCapability(0, 31);

			Assert.That(capability & PC_INDIRECT, Is.EqualTo(PC_INDIRECT),
				$"PC[31] should have indirect flag set (capability=0x{capability:X4})");
		}

		[Test]
		public void Test_GetProgramCapability_Segment0_IsDirect()
		{
			// Verify segment 0 is direct (not indirect)
			ushort capability = cpu.GetProgramCapability(0, 0);

			Assert.That(capability & PC_INDIRECT, Is.EqualTo(0),
				$"PC[0] should not have indirect flag set (capability=0x{capability:X4})");
		}

		// ═══════════════════════════════════════════════════════
		// MONITOR FUNCTION TYPE TESTS
		// ═══════════════════════════════════════════════════════

		[Test]
		public void Test_MonitorFunctionType_MON0_IsUnknown()
		{
			// MON 0 LEAVE is classified as Unknown in the implementation
			var mf = cpu.SintranEmulation.GetMonitorFunction(0);
			Assert.That(mf.FunctionType, Is.EqualTo(MonitorFunctionType.Unknown), "MON 0 should be Unknown type");
		}

		[Test]
		public void Test_MonitorFunctionType_MON1_IsDeviceHandling()
		{
			// MON 1 INBT is classified as DeviceHandling (reads from device/file)
			var mf = cpu.SintranEmulation.GetMonitorFunction(1);
			Assert.That(mf.FunctionType, Is.EqualTo(MonitorFunctionType.DeviceHandling), "MON 1 should be DeviceHandling type");
		}

		[Test]
		public void Test_MonitorFunctionType_MON2_IsDeviceHandling()
		{
			// MON 2 OUTBT is classified as DeviceHandling (writes to device/file)
			var mf = cpu.SintranEmulation.GetMonitorFunction(2);
			Assert.That(mf.FunctionType, Is.EqualTo(MonitorFunctionType.DeviceHandling), "MON 2 should be DeviceHandling type");
		}

		// ═══════════════════════════════════════════════════════
		// K FLAG CONVENTION TESTS
		// ═══════════════════════════════════════════════════════

		[Test]
		public void Test_KFlag_Success_IsFalse()
		{
			// K=0 (false) means success in SINTRAN convention
			// MON 2 (OUTBT) needs device number and byte value as CALLG parameters
			const uint PARAM_ADDR = 0x9000;
			WriteWord(PARAM_ADDR, 0);       // DeviceNumber = 0 (console)
			WriteWord(PARAM_ADDR + 4, 0x41); // OutputValue = 'A'
			var result = cpu.SintranEmulation.ExecuteMonitorCall(2, 2, new uint[] { PARAM_ADDR, PARAM_ADDR + 4 });
			Assert.That(result.KFlag, Is.False, "K flag should be false (0) on success");
		}

		// ═══════════════════════════════════════════════════════
		// MONITOR CALL COUNT TESTS
		// ═══════════════════════════════════════════════════════

		[Test]
		public void Test_MonitorCallsDefined_BasicSet()
		{
			// Verify basic MON calls are defined (0-10)
			for (int i = 0; i <= 10; i++)
			{
				Assert.That(cpu.SintranEmulation.IsMonitorCallDefined(i), Is.True,
					$"MON {i} should be defined");
			}
		}

		[Test]
		public void Test_MonitorCallsDefined_MON62_Rmax()
		{
			// MON 62 octal = 50 decimal (RMAX) should be defined and implemented
			int mon62Octal = Convert.ToInt32("62", 8);  // 50 decimal
			Assert.That(cpu.SintranEmulation.IsMonitorCallDefined(mon62Octal), Is.True, "MON 62 (RMAX) should be defined");
			Assert.That(cpu.SintranEmulation.IsMonitorCallImplemented(mon62Octal), Is.True, "MON 62 (RMAX) should be implemented");
		}

		[Test]
		public void Test_MonitorCallsDefined_MON262_Cpust()
		{
			// MON 262 octal = 178 decimal (CPUST) should be defined and implemented
			int mon262Octal = Convert.ToInt32("262", 8);  // 178 decimal
			Assert.That(cpu.SintranEmulation.IsMonitorCallDefined(mon262Octal), Is.True, "MON 262 (CPUST) should be defined");
			Assert.That(cpu.SintranEmulation.IsMonitorCallImplemented(mon262Octal), Is.True, "MON 262 (CPUST) should be implemented");
		}

#endif  // SINTRAN_EMULATION

		// ═══════════════════════════════════════════════════════
		// NON-CONDITIONAL TESTS (always run)
		// ═══════════════════════════════════════════════════════

		[Test]
		public void Test_PCB_Segment31_CapabilitySetup()
		{
			// Verify PCB is properly set up with segment 31 capability
			uint pcbBase = DITBASE + (0 * PCB_SIZE);  // Domain 0
			uint pc31Offset = 31 * 2;

			byte lowByte = (byte)mem.ReadMemory(pcbBase + pc31Offset);
			byte highByte = (byte)mem.ReadMemory(pcbBase + pc31Offset + 1);
			ushort capability = (ushort)(lowByte | (highByte << 8));

			Assert.That(capability, Is.EqualTo(0x801F),
				$"PC[31] should be 0x801F (indirect, segment 31), got 0x{capability:X4}");
		}

		[Test]
		public void Test_DITBASE_Initialized()
		{
			// Verify DITBASE is set
			Assert.That(regs.DITBASE, Is.EqualTo(DITBASE), "DITBASE should be initialized");
		}
	}
}
