//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerDiscWinchester
{
	[TestFixture]
	public class TestNDBusDiscControllerWinchester
	{
		// Register offsets (matching internal enum Register)
		const int ReadMemoryAddress = 0;
		const int LoadMemoryAddress = 1;
		const int ReadSectorCounter = 2;
		const int LoadBlockAddress = 3;
		const int ReadStatusRegister = 4;
		const int LoadControlWord = 5;
		const int ReadBlockAddress = 6;
		const int LoadWordCounterRegister = 7;

		// Status register bits (IOX +4, Read)
		const ushort Status_InterruptEnabled = 1 << 0;
		const ushort Status_ErrorInterruptEnabled = 1 << 1;
		const ushort Status_Active = 1 << 2;
		const ushort Status_ReadyForTransfer = 1 << 3;
		const ushort Status_InclusiveOrErrors = 1 << 4;
		const ushort Status_RtzViolation = 1 << 5; // 3041: read or write while performing RTZ (sec 3.5). Was named WriteProtectViolation.
		const ushort Status_Timeout = 1 << 6;
		const ushort Status_DiskFault = 1 << 7; // "Disk fault or missing clocks" (sec 3.5). Was named SeekError.
		const ushort Status_AddressMismatch = 1 << 8;
		const ushort Status_ParityError = 1 << 9;
		const ushort Status_CompareError = 1 << 10;
		const ushort Status_DMAError = 1 << 11;
		const ushort Status_Controller3041 = 1 << 13;
		const ushort Status_OnCylinder = 1 << 14;

		// Control word bits (IOX +5, Write)
		const ushort Control_EnableInterrupt = 1 << 0;
		const ushort Control_EnableErrorInterrupt = 1 << 1;
		const ushort Control_Activate = 1 << 2;
		const ushort Control_TestMode = 1 << 3;
		const ushort Control_DeviceClear = 1 << 4;

		NDBusDiscControllerWinchester _win = null!;

		[SetUp]
		public void Setup()
		{
			Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
			Logger.SetLogLevel(Logger.LogLevel.Error);
			Logger.SetDestination(Logger.LogDestination.Console);

			_win = new NDBusDiscControllerWinchester(thumbwheel: 0);
			_win.Reset();
		}

		// ===== Reset state tests =====

		[Test]
		public void Reset_ReadyForTransferNotSet()
		{
			// After Reset()/Clear(), readyForTransfer = false
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Zero,
				"ReadyForTransfer should not be set after Reset");
		}

		[Test]
		public void Reset_InterruptsNotEnabled()
		{
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"InterruptEnabled should not be set after Reset");
		}

		[Test]
		public void Reset_DeviceNotActive()
		{
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_Active, Is.Zero,
				"Active should not be set after Reset");
		}

		[Test]
		public void Reset_Controller3041_BitSet()
		{
			// Controller_3041 always sets bit 13
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_Controller3041, Is.Not.Zero,
				"Bit 13 should always be set for 3041 controller");
		}

		// ===== Control → Status propagation tests =====

		[Test]
		public void WriteControl_InterruptEnabled_ReflectedInStatus()
		{
			_win.Write(LoadControlWord, Control_EnableInterrupt);
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Not.Zero,
				"InterruptEnabled bit should be set in status");
		}

		[Test]
		public void WriteControl_DisableInterrupts_ClearedInStatus()
		{
			_win.Write(LoadControlWord, Control_EnableInterrupt);
			_win.Write(LoadControlWord, 0);
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"InterruptEnabled should be cleared");
		}

		[Test]
		public void WriteControl_ReadyForTransfer_SetAfterControlWord()
		{
			// Any control word write sets readyForTransfer=true
			_win.Write(LoadControlWord, 0);
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set after control word write");
		}

		[Test]
		public void WriteControl_OnCylinder_ComesFromTheUnit()
		{
			// On cylinder (status bit 14) is the selected drive's line (sec 3.5). It used to be
			// forced on by every control word, even with no pack on the unit.
			_win.Write(LoadControlWord, 0);
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_OnCylinder, Is.Zero,
				"No pack mounted on unit 0: not on cylinder");

			_win.IsMountedCallback = (cid, unit) => unit == 0;
			_win.Write(LoadControlWord, 0);
			status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_OnCylinder, Is.Not.Zero,
				"Pack mounted on unit 0, arm on cylinder 0 after master clear: on cylinder");
		}

		[Test]
		public void WriteControl_DeviceClear_LeavesReadyForTransfer()
		{
			// A device clear is a control word without the activate bit, and such a word
			// leaves the controller ready (sec 4.1; the disc-tema trace at the end of
			// NDBusDiscControllerWinchester.cs shows a real 3041 reading back bit 3 after
			// control words 0 and 100000). This test used to expect bit 3 cleared.
			_win.Write(LoadControlWord, 0); // Sets RFT=true
			_win.Write(LoadControlWord, Control_DeviceClear);
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set after a DeviceClear without activation");
		}

		[Test]
		public void WriteControl_DeviceClear_ClearsActive()
		{
			_win.Write(LoadControlWord, Control_DeviceClear);
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_Active, Is.Zero,
				"Active should be cleared after DeviceClear");
		}

		// ===== Register load/read tests =====

		[Test]
		public void LoadMemoryAddress_ReadBack()
		{
			// First write = HI bits, second write = LO bits (16 bit)
			_win.Write(LoadMemoryAddress, 0x00); // HI bits (8 bits)
			_win.Write(LoadMemoryAddress, 0x1234); // LO bits (16 bits)
			// Read back: first read = LO, second = HI
			ushort lo = _win.Read(ReadMemoryAddress);
			Assert.That(lo, Is.EqualTo(0x1234),
				"Memory address LO should round-trip");
		}

		[Test]
		public void LoadBlockAddress_ReadBack()
		{
			// Block address packs sector (bits 0-4) and cylinder (bits 5-15)
			_win.Write(LoadBlockAddress, 0x1234);
			// Sec 3.1 gives IOX 506 with no test mode qualifier; the test mode word here is
			// kept from the original test and does not matter.
			_win.Write(LoadControlWord, Control_TestMode);
			ushort value = _win.Read(ReadBlockAddress);
			Assert.That(value, Is.EqualTo(0x1234),
				"BlockAddress should round-trip in test mode");
		}

		[Test]
		public void LoadWordCounter_NoCrash()
		{
			_win.Write(LoadWordCounterRegister, 0x0100);
			Assert.Pass("LoadWordCounterRegister accepted without error");
		}

		// ===== Interrupt tests =====

		[Test]
		public void WriteControl_InterruptEnabled_SetsInterruptBit()
		{
			// Control word with IE=1, readyForTransfer=true (from control word write)
			_win.Write(LoadControlWord, Control_EnableInterrupt);
			Assert.That(_win.InterruptBits, Is.Not.Zero,
				"InterruptBits should be set when IE=1 and RFT=1");
		}

		[Test]
		public void WriteControl_NoInterrupt_NoInterruptBit()
		{
			_win.Write(LoadControlWord, 0);
			Assert.That(_win.InterruptBits, Is.Zero,
				"InterruptBits should be 0 when IE=0");
		}

		// ===== IDENT tests =====

		[Test]
		public void IDENT_ClearsInterruptEnabled()
		{
			_win.Write(LoadControlWord, Control_EnableInterrupt);
			_win.DbgIdent(_win.InterruptLevel);
			ushort status = _win.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"InterruptEnabled should be cleared after IDENT");
		}

		[Test]
		public void IDENT_ReturnsIdentCode()
		{
			_win.Write(LoadControlWord, Control_EnableInterrupt);
			ushort ident = _win.DbgIdent(_win.InterruptLevel);
			ushort expected = (ushort)Numeric.ParseIntValue("1");
			Assert.That(ident, Is.EqualTo(expected),
				"IDENT should return ident code octal 1");
		}

		// ===== Constructor tests =====

		[Test]
		public void InterruptLevel_Is11()
		{
			Assert.That(_win.InterruptLevel, Is.EqualTo(11),
				"Winchester controller interrupt level should be 11");
		}

		[Test]
		public void Constructor_Thumbwheel0_BaseAddress()
		{
			Assert.That(_win.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("500")),
				"Thumbwheel 0 should have base address octal 500");
		}

		[Test]
		public void Constructor_Thumbwheel1_BaseAddress()
		{
			var win1 = new NDBusDiscControllerWinchester(thumbwheel: 1);
			Assert.That(win1.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("510")),
				"Thumbwheel 1 should have base address octal 510");
			Assert.That(win1.IdentCode, Is.EqualTo((ushort)Numeric.ParseIntValue("5")),
				"Thumbwheel 1 ident code should be octal 5");
		}

		// ===== ReadStatus clears flip-flops =====

		[Test]
		public void ReadStatus_ClearsMemoryAddressFlipFlops()
		{
			// Write HI then LO
			_win.Write(LoadMemoryAddress, 0x00); // HI
			_win.Write(LoadMemoryAddress, 0x5678); // LO

			// Reading status clears flip-flops
			_win.Read(ReadStatusRegister);

			// Now write should start from HI again
			_win.Write(LoadMemoryAddress, 0x00); // HI
			_win.Write(LoadMemoryAddress, 0xABCD); // LO

			ushort lo = _win.Read(ReadMemoryAddress);
			Assert.That(lo, Is.EqualTo(0xABCD),
				"After ReadStatus clears flip-flops, memory address should be updated");
		}
	}
}
