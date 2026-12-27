//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerDiscSMD
{
	[TestFixture]
	public class TestNDBusDiscControllerSMD
	{
		// Register offsets (matching internal enum Register)
		const int ReadMemoryAddress = 0;
		const int LoadMemoryAddress = 1;
		const int ReadSeekCondition = 2;
		const int LoadBlockAddress = 3;
		const int ReadStatusRegister = 4;
		const int LoadControlWord = 5;
		const int ReadBlockAddress = 6;
		const int LoadWordCounterRegister = 7;

		// Status register bits (IOX +4, Read, CWRBit=0)
		const ushort Status_InterruptEnabled = 1 << 0;
		const ushort Status_ErrorInterruptEnabled = 1 << 1;
		const ushort Status_Active = 1 << 2;
		const ushort Status_ReadyForTransfer = 1 << 3;
		const ushort Status_InclusiveOrErrors = 1 << 4;
		const ushort Status_IllegalLoad = 1 << 5;
		const ushort Status_Timeout = 1 << 6;
		const ushort Status_HardwareError = 1 << 7;
		const ushort Status_AddressMismatch = 1 << 8;
		const ushort Status_ComparerError = 1 << 10;
		const ushort Status_DiskUnitNotReady = 1 << 13;
		const ushort Status_OnCylinder = 1 << 14;
		const ushort Status_RegisterMultiplex = unchecked((ushort)(1 << 15));

		// Control word bits (IOX +5, Write)
		const ushort Control_EnableInterrupt = 1 << 0;
		const ushort Control_EnableErrorInterrupt = 1 << 1;
		const ushort Control_Activate = 1 << 2;
		const ushort Control_TestMode = 1 << 3;
		const ushort Control_DeviceClear = 1 << 4;
		const ushort Control_RegisterMultiplex = unchecked((ushort)(1 << 15));

		NDBusDiscControllerSMD _smd = null!;

		[SetUp]
		public void Setup()
		{
			Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
			Logger.SetLogLevel(Logger.LogLevel.Error);
			Logger.SetDestination(Logger.LogDestination.Console);

			_smd = new NDBusDiscControllerSMD(ControllerType.ECC_DISC_CONTR, thumbwheel: 0);
			_smd.Reset();
		}

		// Helper: Write control word to select unit 0 (CWRBit=0)
		void SelectUnit0()
		{
			_smd.Write(LoadControlWord, 0);
		}

		// Helper: a pack on unit 0. A unit with no pack is a powered-off drive: NOT READY (b13)
		// and not ON CYLINDER (ND-11.020.01 sec 2.5; DISC-TEMA checks b13 "by the selection of
		// specified units and by reading from non-specified units", sec 5 item 14). The status
		// tests below that expect a ready drive need one mounted; only whether it is mounted is
		// asked, no transfer is made.
		void MountUnit0()
		{
			_smd.IsMountedCallback = (cid, unit) => unit == 0;
		}

		// ===== Reset state tests =====

		[Test]
		public void Reset_StatusReadable_WhenNoDiskSelected()
		{
			// The status register is a CONTROLLER register - it must stay
			// readable with no unit selected, reporting disk-unit-not-ready
			// (b13). It used to return 0 unconditionally, which meant the very
			// error a GO on a not-specified unit raises could never be observed:
			// DISC-TEMA reports that as "Read (from NOT specified unit), Status
			// Bit 7b is 0 !". This test previously asserted that bug.
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_DiskUnitNotReady, Is.Not.Zero,
				"Disk-unit-not-ready (b13) must be set when no disk is selected");
			Assert.That(status & Status_Active, Is.Zero,
				"Controller must not report active after reset");
		}

		[Test]
		public void AfterSelectUnit_ReadyForTransferSet()
		{
			SelectUnit0();
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set after selecting unit");
		}

		[Test]
		public void AfterSelectUnit_OnCylinderSet()
		{
			// With a pack: a drive that has loaded its heads sits on cylinder 0. This test had no
			// pack, and so asserted ON CYLINDER for a powered-off drive (failing since the
			// controller learned that an empty unit is not ready, commit 016080cfa).
			MountUnit0();
			SelectUnit0();
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_OnCylinder, Is.Not.Zero,
				"OnCylinder should be set after selecting unit");
		}

		[Test]
		public void AfterSelectUnit_NoPack_NotReadyAndNotOnCylinder()
		{
			SelectUnit0();
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_DiskUnitNotReady, Is.Not.Zero,
				"a unit with no pack is NOT READY (b13)");
			Assert.That(status & Status_OnCylinder, Is.Zero,
				"a unit with no pack is not ON CYLINDER (b14)");
		}

		[Test]
		public void AfterSelectUnit_InterruptsNotEnabled()
		{
			SelectUnit0();
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"InterruptEnabled should not be set");
			Assert.That(status & Status_ErrorInterruptEnabled, Is.Zero,
				"ErrorInterruptEnabled should not be set");
		}

		[Test]
		public void AfterSelectUnit_DeviceNotActive()
		{
			SelectUnit0();
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_Active, Is.Zero,
				"Active should not be set");
		}

		[Test]
		public void AfterSelectUnit_NoErrors()
		{
			// With a pack (see MountUnit0): b13 is the drive's not-ready, which an empty unit
			// always shows.
			MountUnit0();
			SelectUnit0();
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_InclusiveOrErrors, Is.Zero,
				"InclusiveOrErrors should not be set");
			Assert.That(status & Status_DiskUnitNotReady, Is.Zero,
				"DiskUnitNotReady should not be set");
		}

		// ===== Control → Status propagation tests =====

		[Test]
		public void WriteControl_InterruptEnabled_ReflectedInStatus()
		{
			_smd.Write(LoadControlWord, Control_EnableInterrupt);
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Not.Zero,
				"InterruptEnabled bit should be set in status");
		}

		[Test]
		public void WriteControl_ErrorInterruptEnabled_ReflectedInStatus()
		{
			_smd.Write(LoadControlWord, Control_EnableErrorInterrupt);
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_ErrorInterruptEnabled, Is.Not.Zero,
				"ErrorInterruptEnabled bit should be set in status");
		}

		[Test]
		public void WriteControl_DisableInterrupts_ClearedInStatus()
		{
			_smd.Write(LoadControlWord, (ushort)(Control_EnableInterrupt | Control_EnableErrorInterrupt));
			_smd.Write(LoadControlWord, 0);
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"InterruptEnabled should be cleared");
			Assert.That(status & Status_ErrorInterruptEnabled, Is.Zero,
				"ErrorInterruptEnabled should be cleared");
		}

		[Test]
		public void WriteControl_DeviceClear_ClearsReadyForTransfer()
		{
			SelectUnit0(); // Sets RFT=true
			_smd.Write(LoadControlWord, Control_DeviceClear);
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Zero,
				"ReadyForTransfer should be cleared after DeviceClear");
		}

		[Test]
		public void WriteControl_DeviceClear_ClearsActive()
		{
			SelectUnit0();
			_smd.Write(LoadControlWord, Control_DeviceClear);
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_Active, Is.Zero,
				"Active should be cleared after DeviceClear");
		}

		// ===== Register load/read tests =====

		[Test]
		public void LoadCoreAddress_ReadBack_ECC()
		{
			// ECC controller has no flip-flop, single write/read for coreAddress
			SelectUnit0();
			_smd.Write(LoadMemoryAddress, 0x1234);
			ushort value = _smd.Read(ReadMemoryAddress);
			Assert.That(value, Is.EqualTo(0x1234),
				"CoreAddress should round-trip through Load/Read on ECC controller");
		}

		[Test]
		public void LoadBlockAddressI_ReadBack()
		{
			// CWRBit=0 by default after SelectUnit0
			SelectUnit0();
			_smd.Write(LoadBlockAddress, 0x1234);
			ushort value = _smd.Read(ReadBlockAddress);
			Assert.That(value, Is.EqualTo(0x1234),
				"BlockAddressI should round-trip through Load/Read");
		}

		[Test]
		public void LoadBlockAddressII_ReadBack_WithCWRBit()
		{
			// Set CWRBit=1 via control word bit 15
			_smd.Write(LoadControlWord, Control_RegisterMultiplex);
			_smd.Write(LoadBlockAddress, 0x00AB);

			// Read back BlockAddress II (CWRBit=1)
			ushort value = _smd.Read(ReadBlockAddress);
			Assert.That(value, Is.EqualTo(0x00AB),
				"BlockAddressII should round-trip when CWRBit=1");
		}

		[Test]
		public void LoadWordCounter_NoCrash()
		{
			SelectUnit0();
			_smd.Write(LoadWordCounterRegister, 0x0100);
			Assert.Pass("LoadWordCounterRegister accepted without error");
		}

		// ===== Interrupt tests =====

		[Test]
		public void WriteControl_InterruptEnabled_SetsInterruptBit()
		{
			// Control word with IE=1, readyForTransfer is set by control word write
			_smd.Write(LoadControlWord, Control_EnableInterrupt);
			Assert.That(_smd.InterruptBits, Is.Not.Zero,
				"InterruptBits should be set when IE=1 and RFT=1");
		}

		[Test]
		public void WriteControl_NoInterrupt_NoInterruptBit()
		{
			_smd.Write(LoadControlWord, 0);
			Assert.That(_smd.InterruptBits, Is.Zero,
				"InterruptBits should be 0 when IE=0");
		}

		// ===== IDENT tests =====

		[Test]
		public void IDENT_ClearsInterruptEnabled()
		{
			_smd.Write(LoadControlWord, Control_EnableInterrupt);
			_smd.DbgIdent(_smd.InterruptLevel);
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"InterruptEnabled should be cleared after IDENT");
		}

		[Test]
		public void IDENT_ReturnsIdentCode()
		{
			_smd.Write(LoadControlWord, Control_EnableInterrupt);
			ushort ident = _smd.DbgIdent(_smd.InterruptLevel);
			ushort expected = (ushort)Numeric.ParseIntValue("17");
			Assert.That(ident, Is.EqualTo(expected),
				"IDENT should return ident code octal 17");
		}

		// ===== Constructor tests =====

		[Test]
		public void InterruptLevel_Is11()
		{
			Assert.That(_smd.InterruptLevel, Is.EqualTo(11),
				"SMD controller interrupt level should be 11");
		}

		[Test]
		public void Constructor_Thumbwheel0_BaseAddress()
		{
			Assert.That(_smd.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("01540")),
				"Thumbwheel 0 should have base address octal 01540");
		}

		[Test]
		public void Constructor_Thumbwheel1_BaseAddress()
		{
			var smd1 = new NDBusDiscControllerSMD(ControllerType.ECC_DISC_CONTR, thumbwheel: 1);
			Assert.That(smd1.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("01550")),
				"Thumbwheel 1 should have base address octal 01550");
			Assert.That(smd1.IdentCode, Is.EqualTo((ushort)Numeric.ParseIntValue("20")),
				"Thumbwheel 1 ident code should be octal 20");
		}

		[Test]
		public void Constructor_Thumbwheel2_BaseAddress()
		{
			var smd2 = new NDBusDiscControllerSMD(ControllerType.ECC_DISC_CONTR, thumbwheel: 2);
			Assert.That(smd2.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("540")),
				"Thumbwheel 2 should have base address octal 540");
			Assert.That(smd2.IdentCode, Is.EqualTo((ushort)Numeric.ParseIntValue("2")),
				"Thumbwheel 2 ident code should be octal 2");
		}

		[Test]
		public void NotReadyAlone_SetsInclusiveOrErrors()
		{
			// Status bit 4 is the "Inclusive OR of errors (bits 5-13)" (ND-11.020.01 sec 2.5) and
			// "inclusive OR of status bits 5,6,7,8,9,10,11,12, and 13" (sec 3.7.1). A unit with no
			// pack shows not ready (b13) and nothing else, so b4 must follow it. It used to OR
			// bits 5-11 only.
			SelectUnit0();
			ushort status = _smd.Read(ReadStatusRegister);
			Assert.That(status & Status_DiskUnitNotReady, Is.Not.Zero, "no pack: not ready (b13)");
			Assert.That(status & 0x0FE0, Is.Zero, "no other error bit (5-11) is set");
			Assert.That(status & Status_InclusiveOrErrors, Is.Not.Zero, "b4 includes b13");
		}

		// ===== CWRBit register multiplexing =====

		[Test]
		public void CWRBit_SwitchesReadStatusToECCPattern()
		{
			// Write control word with CWRBit=1
			_smd.Write(LoadControlWord, Control_RegisterMultiplex);

			// Read status register — should return ECC pattern, not status
			ushort value = _smd.Read(ReadStatusRegister);

			// ECC pattern: bits 11-13 are always 1, bit 15 = CWRBit readback
			Assert.That(value & (0b111 << 11), Is.EqualTo(0b111 << 11),
				"ECC pattern bits 11-13 should always be 1");
			Assert.That(value & Status_RegisterMultiplex, Is.Not.Zero,
				"ECC pattern bit 15 should be set (CWRBit readback)");
		}

		[Test]
		public void ReadStatus_ClearsFlipFlops()
		{
			// After reading status register (CWRBit=0), flip-flops should be cleared
			SelectUnit0();

			// Write to memory address to set the flip-flop
			_smd.Write(LoadMemoryAddress, 0x1111);

			// Reading status clears flip-flops
			_smd.Read(ReadStatusRegister);

			// Now write another value — should go to coreAddress (not HI bits)
			_smd.Write(LoadMemoryAddress, 0x2222);
			ushort value = _smd.Read(ReadMemoryAddress);
			Assert.That(value, Is.EqualTo(0x2222),
				"After ReadStatus clears flip-flops, next LoadMemoryAddress should go to coreAddress");
		}
	}
}
