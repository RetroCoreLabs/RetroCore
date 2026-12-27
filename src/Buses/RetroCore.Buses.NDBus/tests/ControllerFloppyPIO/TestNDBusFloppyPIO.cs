//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerFloppyPIO
{
	[TestFixture]
	public class TestNDBusFloppyPIO
	{
		// Register offsets (matching internal enum Register)
		const int ReadDataBuffer = 0;
		const int WriteDataBuffer = 1;
		const int ReadStatusRegister1 = 2;
		const int WriteControlWord = 3;
		const int ReadStatusRegister2 = 4;
		const int WriteDriveAddress = 5;
		const int ReadTestData = 6;
		const int WriteSector = 7;

		// RSR1 bits (IOX +2, Read)
		const ushort RSR1_InterruptEnabled = 1 << 1;
		const ushort RSR1_DeviceBusy = 1 << 2;
		const ushort RSR1_DeviceReadyForTransfer = 1 << 3;
		const ushort RSR1_InclusiveOrBitsInReg2 = 1 << 4;
		const ushort RSR1_DeleteRecord = 1 << 5;
		const ushort RSR1_ReadWriteComplete = 1 << 6;
		const ushort RSR1_SeekComplete = 1 << 7;
		const ushort RSR1_TimeOut = 1 << 8;

		// WCWD bits (IOX +3, Write)
		const ushort WCWD_EnableInterrupt = 1 << 1;
		const ushort WCWD_Autoload = 1 << 2;
		const ushort WCWD_TestMode = 1 << 3;
		const ushort WCWD_DeviceClear = 1 << 4;
		const ushort WCWD_ClearInterfaceBufferAddress = 1 << 5;

		// RSR2 bits (IOX +4, Read)
		const ushort RSR2_DriveNotReady = 1 << 8;
		const ushort RSR2_WriteProtect = 1 << 9;
		const ushort RSR2_SectorMissing = 1 << 11;

		NDBusFloppyPIO _floppy = null!;

		[SetUp]
		public void Setup()
		{
			Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
			Logger.SetLogLevel(Logger.LogLevel.Error);
			Logger.SetDestination(Logger.LogDestination.Console);

			_floppy = new NDBusFloppyPIO(thumbwheel: 0);
			_floppy.Reset();
		}

		// ===== Reset state tests =====

		[Test]
		public void Reset_StatusRegister1_ReadyForTransferSet()
		{
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_DeviceReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set after Reset");
		}

		[Test]
		public void Reset_StatusRegister1_IENotClearedByReset()
		{
			// Note: Reset() does NOT clear interruptEnabled — it only resets
			// bufferPointer, readyForTransfer, and testmodeByte
			_floppy.Write(WriteControlWord, WCWD_EnableInterrupt);
			_floppy.Reset();
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_InterruptEnabled, Is.Not.Zero,
				"IE should NOT be cleared by Reset (only DeviceClear clears it)");
		}

		[Test]
		public void Reset_StatusRegister2_Zero()
		{
			ushort status2 = _floppy.Read(ReadStatusRegister2);
			Assert.That(status2, Is.EqualTo(0),
				"StatusRegister2 should be 0 after Reset");
		}

		// ===== Control → Status propagation tests =====

		[Test]
		public void WriteControl_EnableInterrupt_ReflectedInStatus()
		{
			_floppy.Write(WriteControlWord, WCWD_EnableInterrupt);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_InterruptEnabled, Is.Not.Zero,
				"IE bit should be set in status");
		}

		[Test]
		public void WriteControl_DisableInterrupt_ClearedInStatus()
		{
			_floppy.Write(WriteControlWord, WCWD_EnableInterrupt);
			_floppy.Write(WriteControlWord, 0);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_InterruptEnabled, Is.Zero,
				"IE bit should be cleared in status");
		}

		[Test]
		public void WriteControl_DeviceClear_SetsReadyForTransfer()
		{
			_floppy.Write(WriteControlWord, WCWD_DeviceClear);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_DeviceReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set after DeviceClear");
		}

		[Test]
		public void WriteControl_ClearBufferAddress_SetsReadyForTransfer()
		{
			_floppy.Write(WriteControlWord, WCWD_ClearInterfaceBufferAddress);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_DeviceReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set after ClearBufferAddress");
		}

		// ===== Interrupt tests =====

		[Test]
		public void WriteControl_IEAndRFT_SetsInterruptBit()
		{
			_floppy.Write(WriteControlWord, WCWD_EnableInterrupt);
			Assert.That(_floppy.InterruptBits, Is.Not.Zero,
				"InterruptBits should be set when IE=1 and RFT=1");
		}

		[Test]
		public void WriteControl_NoIE_NoInterruptBit()
		{
			_floppy.Write(WriteControlWord, 0);
			Assert.That(_floppy.InterruptBits, Is.Zero,
				"InterruptBits should be 0 when IE=0");
		}

		// ===== IDENT tests =====

		[Test]
		public void IDENT_ClearsInterruptEnable()
		{
			_floppy.Write(WriteControlWord, WCWD_EnableInterrupt);
			_floppy.DbgIdent(_floppy.InterruptLevel);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_InterruptEnabled, Is.Zero,
				"IE should be cleared after IDENT");
		}

		[Test]
		public void IDENT_ReturnsIdentCode()
		{
			_floppy.Write(WriteControlWord, WCWD_EnableInterrupt);
			ushort ident = _floppy.DbgIdent(_floppy.InterruptLevel);
			ushort expected = (ushort)Numeric.ParseIntValue("21");
			Assert.That(ident, Is.EqualTo(expected),
				"IDENT should return ident code octal 21");
		}

		// ===== Data buffer tests =====

		[Test]
		public void DataBuffer_WriteAndRead_RoundTrip()
		{
			// Clear buffer address
			_floppy.Write(WriteControlWord, WCWD_ClearInterfaceBufferAddress);

			// Write some data
			_floppy.Write(WriteDataBuffer, 0x1234);
			_floppy.Write(WriteDataBuffer, 0x5678);

			// Clear buffer address again to read from start
			_floppy.Write(WriteControlWord, WCWD_ClearInterfaceBufferAddress);

			ushort val1 = _floppy.Read(ReadDataBuffer);
			ushort val2 = _floppy.Read(ReadDataBuffer);

			Assert.That(val1, Is.EqualTo(0x1234), "First word should match");
			Assert.That(val2, Is.EqualTo(0x5678), "Second word should match");
		}

		// ===== RSR2 error flag tests =====

		[Test]
		public void RSR2_DriveNotReady_WhenNoDriveAttached()
		{
			// Select drive 0, IBM System 32-II format
			_floppy.Write(WriteDriveAddress, (ushort)(0x01 | (0 << 8) | (3 << 14)));

			// Set sector
			_floppy.Write(WriteSector, (ushort)(1 << 8));

			// Try to read (no drive attached) — ReadData command is bit 12
			_floppy.Write(WriteControlWord, (ushort)(1 << 12));

			// Process the delayed IO
			for (int i = 0; i < 500; i++)
				_floppy.Clock();

			ushort rsr2 = _floppy.Read(ReadStatusRegister2);
			Assert.That(rsr2 & RSR2_DriveNotReady, Is.Not.Zero,
				"DriveNotReady should be set when no drive is attached");
		}

		[Test]
		public void RSR1_InclusiveOrBit_SetWhenRSR2HasErrors()
		{
			// Same as above - trigger DriveNotReady
			_floppy.Write(WriteDriveAddress, (ushort)(0x01 | (0 << 8) | (3 << 14)));
			_floppy.Write(WriteSector, (ushort)(1 << 8));
			_floppy.Write(WriteControlWord, (ushort)(1 << 12));

			for (int i = 0; i < 500; i++)
				_floppy.Clock();

			ushort rsr1 = _floppy.Read(ReadStatusRegister1);
			Assert.That(rsr1 & RSR1_InclusiveOrBitsInReg2, Is.Not.Zero,
				"InclusiveOr bit should be set when RSR2 has error bits");
		}

		// ===== Constructor tests =====

		[Test]
		public void InterruptLevel_Is11()
		{
			Assert.That(_floppy.InterruptLevel, Is.EqualTo(11),
				"Floppy PIO interrupt level should be 11");
		}

		[Test]
		public void Constructor_Thumbwheel0_BaseAddress()
		{
			Assert.That(_floppy.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("01560")),
				"Thumbwheel 0 should have base address octal 01560");
		}

		[Test]
		public void Constructor_Thumbwheel1_BaseAddress()
		{
			var floppy1 = new NDBusFloppyPIO(thumbwheel: 1);
			Assert.That(floppy1.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("01570")),
				"Thumbwheel 1 should have base address octal 01570");
			Assert.That(floppy1.IdentCode, Is.EqualTo((ushort)Numeric.ParseIntValue("22")),
				"Thumbwheel 1 ident code should be octal 22");
		}

		// ===== DeviceClear clears RSR2 errors =====

		[Test]
		public void WriteControl_DeviceClear_ClearsRSR2Errors()
		{
			// Trigger an error first
			_floppy.Write(WriteDriveAddress, (ushort)(0x01 | (0 << 8) | (3 << 14)));
			_floppy.Write(WriteSector, (ushort)(1 << 8));
			_floppy.Write(WriteControlWord, (ushort)(1 << 12));
			for (int i = 0; i < 500; i++)
				_floppy.Clock();

			// Verify error is set
			ushort rsr2Before = _floppy.Read(ReadStatusRegister2);
			Assert.That(rsr2Before, Is.Not.Zero, "RSR2 should have error before DeviceClear");

			// DeviceClear
			_floppy.Write(WriteControlWord, WCWD_DeviceClear);
			ushort rsr2After = _floppy.Read(ReadStatusRegister2);
			Assert.That(rsr2After, Is.Zero, "RSR2 should be cleared after DeviceClear");
		}
	}
}
