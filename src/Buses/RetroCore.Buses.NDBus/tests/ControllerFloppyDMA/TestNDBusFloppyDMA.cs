//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Tests.ControllerFloppyDMA
{
	[TestFixture]
	public class TestNDBusFloppyDMA
	{
		// Register offsets (matching internal enum Register)
		const int ReadData = 0;
		const int NotUsed1 = 1;
		const int ReadStatusRegister1 = 2;
		const int LoadControlWord = 3;
		const int ReadStatusRegister2 = 4;
		const int LoadPointerHigh = 5;
		const int NotUsed6 = 6;
		const int LoadPointerLow = 7;

		// RSR1 bits (IOX +2, Read)
		const ushort RSR1_InterruptEnabled = 1 << 1;
		const ushort RSR1_DeviceActive = 1 << 2;
		const ushort RSR1_DeviceReadyForTransfer = 1 << 3;
		const ushort RSR1_InclusiveOrBitsInReg2 = 1 << 4;
		const ushort RSR1_DeletedRecord = 1 << 5;
		const ushort RSR1_RetryOnController = 1 << 6;
		const ushort RSR1_HardError = 1 << 7;
		const ushort RSR1_DualDensityController = 1 << 15;

		// WCWD bits (IOX +3, Write)
		const ushort WCWD_EnableInterrupt = 1 << 1;
		const ushort WCWD_ActivateAutoload = 1 << 2;
		const ushort WCWD_TestMode = 1 << 3;
		const ushort WCWD_DeviceClear = 1 << 4;
		const ushort WCWD_EnableStreamer = 1 << 5;
		const ushort WCWD_ExecuteCommand = 1 << 8;

		NDBusFloppyDMA _floppy = null!;

		[SetUp]
		public void Setup()
		{
			Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
			Logger.SetLogLevel(Logger.LogLevel.Error);
			Logger.SetDestination(Logger.LogDestination.Console);

			_floppy = new NDBusFloppyDMA(thumbwheel: 0);
			_floppy.Reset();
		}

		// ===== Reset state tests =====

		[Test]
		public void Reset_StatusRegister1_DualDensityBitAlwaysSet()
		{
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_DualDensityController, Is.Not.Zero,
				"DualDensity (bit 15) should always be set in RSR1");
		}

		[Test]
		public void Reset_StatusRegister1_NoIEAfterReset()
		{
			// Reset() is empty — IE should not be set after construction+Reset
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_InterruptEnabled, Is.Zero,
				"IE should not be set after construction and Reset");
		}

		[Test]
		public void Reset_RSR1AndRSR2_ReturnSameValue()
		{
			// Both registers return CalculateStatusRegister1() for microprogram compat
			ushort rsr1 = _floppy.Read(ReadStatusRegister1);
			ushort rsr2 = _floppy.Read(ReadStatusRegister2);
			Assert.That(rsr2, Is.EqualTo(rsr1),
				"RSR1 and RSR2 should return the same value");
		}

		// ===== Control → Status propagation tests =====

		[Test]
		public void WriteControl_EnableInterrupt_ReflectedInStatus()
		{
			_floppy.Write(LoadControlWord, WCWD_EnableInterrupt);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_InterruptEnabled, Is.Not.Zero,
				"IE bit should be set in status");
		}

		[Test]
		public void WriteControl_DisableInterrupt_ClearedInStatus()
		{
			_floppy.Write(LoadControlWord, WCWD_EnableInterrupt);
			_floppy.Write(LoadControlWord, 0);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_InterruptEnabled, Is.Zero,
				"IE bit should be cleared in status");
		}

		[Test]
		public void WriteControl_DeviceClear_SetsReadyForTransfer()
		{
			_floppy.Write(LoadControlWord, WCWD_DeviceClear);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_DeviceReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set after DeviceClear");
		}

		[Test]
		public void WriteControl_DeviceClear_DeselectsDrive()
		{
			// DeviceClear should deselect drive (selectedDrive = -1)
			// We verify indirectly — after DeviceClear the RSR1 should not have Active set
			_floppy.Write(LoadControlWord, WCWD_DeviceClear);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_DeviceActive, Is.Zero,
				"DeviceActive should not be set after DeviceClear");
		}

		// ===== Interrupt tests =====

		[Test]
		public void WriteControl_IEAndDeviceClear_SetsInterruptBit()
		{
			// DeviceClear sets ReadyForTransfer, EnableInterrupt sets IE
			// Both together should trigger interrupt
			_floppy.Write(LoadControlWord, (ushort)(WCWD_EnableInterrupt | WCWD_DeviceClear));
			Assert.That(_floppy.InterruptBits, Is.Not.Zero,
				"InterruptBits should be set when IE=1 and RFT=1");
		}

		[Test]
		public void WriteControl_NoIE_NoInterruptBit()
		{
			_floppy.Write(LoadControlWord, 0);
			Assert.That(_floppy.InterruptBits, Is.Zero,
				"InterruptBits should be 0 when IE=0");
		}

		[Test]
		public void WriteControl_IEOnly_NoInterruptBitWithoutRFT()
		{
			// After construction, readyForTransfer is false (Reset is empty)
			// So IE alone should not trigger interrupt
			_floppy.Write(LoadControlWord, WCWD_EnableInterrupt);
			Assert.That(_floppy.InterruptBits, Is.Zero,
				"InterruptBits should be 0 when IE=1 but RFT=0");
		}

		// ===== IDENT tests =====

		[Test]
		public void IDENT_ClearsInterruptEnable()
		{
			_floppy.Write(LoadControlWord, (ushort)(WCWD_EnableInterrupt | WCWD_DeviceClear));
			_floppy.DbgIdent(_floppy.InterruptLevel);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_InterruptEnabled, Is.Zero,
				"IE should be cleared after IDENT");
		}

		[Test]
		public void IDENT_ReturnsIdentCode()
		{
			_floppy.Write(LoadControlWord, (ushort)(WCWD_EnableInterrupt | WCWD_DeviceClear));
			ushort ident = _floppy.DbgIdent(_floppy.InterruptLevel);
			ushort expected = (ushort)Numeric.ParseIntValue("21");
			Assert.That(ident, Is.EqualTo(expected),
				"IDENT should return ident code octal 21");
		}

		// ===== ReadData register test =====

		[Test]
		public void ReadData_AfterReset_ReadsFirmwareResetValue()
		{
			// The Z80 firmware reset (ROM 34300G 003FH-0045H) leaves DLO = 8, DHI = 0 in the
			// data-out register, and a passed self-test writes nothing more. TPE
			// ACTIVATE-SELFTEST reads IOX +0 bits 9-14 as the self-test error code (0 here).
			ushort data = _floppy.Read(ReadData);
			Assert.That(data, Is.EqualTo(0x0008),
				"ReadData (IOX +0) should read 0008H after reset (ROM 003FH-0045H)");
		}

		// ===== Pointer register tests =====

		[Test]
		public void LoadPointerRegisters_NoSideEffectsOnStatus()
		{
			_floppy.Write(LoadControlWord, WCWD_DeviceClear); // Set RFT
			ushort statusBefore = _floppy.Read(ReadStatusRegister1);

			_floppy.Write(LoadPointerHigh, 0x00FF);
			_floppy.Write(LoadPointerLow, 0x1234);

			ushort statusAfter = _floppy.Read(ReadStatusRegister1);
			Assert.That(statusAfter, Is.EqualTo(statusBefore),
				"Loading pointer registers should not change status");
		}

		// ===== Constructor tests =====

		[Test]
		public void InterruptLevel_Is11()
		{
			Assert.That(_floppy.InterruptLevel, Is.EqualTo(11),
				"Floppy DMA interrupt level should be 11");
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
			var floppy1 = new NDBusFloppyDMA(thumbwheel: 1);
			Assert.That(floppy1.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("01570")),
				"Thumbwheel 1 should have base address octal 01570");
			Assert.That(floppy1.IdentCode, Is.EqualTo((ushort)Numeric.ParseIntValue("22")),
				"Thumbwheel 1 ident code should be octal 22");
		}

		// ===== RSR1 bit 15 always set =====

		[Test]
		public void RSR1_DualDensityBit_AlwaysSetAfterControl()
		{
			_floppy.Write(LoadControlWord, WCWD_EnableInterrupt);
			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_DualDensityController, Is.Not.Zero,
				"DualDensity (bit 15) should always be set regardless of control writes");
		}

		// ===== Autoload (control word bit 2 = "Load floppy monitor") =====

		// IODELAY_FLOPPY = 300 ticks; flush a bit past that so the queued completion fires.
		private void FlushIoDelay()
		{
			for (int i = 0; i < 305; i++)
				_floppy.Clock();
		}

		[Test]
		public void Autoload_Success_SetsReadyForTransfer_NoError()
		{
			// Host handler reports a valid bootstrap start address.
			_floppy.OnAutoloadRequest = (unit) => 0x1000;

			_floppy.Write(LoadControlWord, WCWD_ActivateAutoload);
			FlushIoDelay();

			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_DeviceReadyForTransfer, Is.Not.Zero,
				"Successful autoload should set ready-for-transfer");
			Assert.That(status & RSR1_HardError, Is.Zero,
				"Successful autoload should not set hard error");
			Assert.That(status & RSR1_InclusiveOrBitsInReg2, Is.Zero,
				"Successful autoload should not set OR-of-errors");
		}

		[Test]
		public void Autoload_Success_WithInterruptEnabled_RaisesInterrupt()
		{
			_floppy.OnAutoloadRequest = (unit) => 0x1000;

			_floppy.Write(LoadControlWord, (ushort)(WCWD_EnableInterrupt | WCWD_ActivateAutoload));
			FlushIoDelay();

			Assert.That(_floppy.InterruptBits, Is.Not.Zero,
				"Autoload completion should raise an interrupt when IE=1");
		}

		[Test]
		public void Autoload_InvokesHandlerWithUnitZeroByDefault()
		{
			int seenUnit = -1;
			_floppy.OnAutoloadRequest = (unit) => { seenUnit = unit; return 0x1000; };

			_floppy.Write(LoadControlWord, WCWD_ActivateAutoload);

			Assert.That(seenUnit, Is.EqualTo(0),
				"Autoload should default to unit 0 when no drive is selected");
		}

		[Test]
		public void Autoload_NoHandler_ReportsHardError()
		{
			// No host handler wired -> no bootstrap can be loaded -> error 50 (hard error class).
			_floppy.OnAutoloadRequest = null;

			_floppy.Write(LoadControlWord, WCWD_ActivateAutoload);
			FlushIoDelay();

			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_DeviceReadyForTransfer, Is.Not.Zero,
				"Failed autoload should still complete (ready-for-transfer set)");
			Assert.That(status & RSR1_HardError, Is.Not.Zero,
				"Failed autoload should set hard error");
			Assert.That(status & RSR1_InclusiveOrBitsInReg2, Is.Not.Zero,
				"Failed autoload should set OR-of-errors");
		}

		[Test]
		public void Autoload_HandlerReturnsFailure_ReportsHardError()
		{
			// Handler present but reports no bootstrap (e.g. blank/unreadable diskette).
			_floppy.OnAutoloadRequest = (unit) => -1;

			_floppy.Write(LoadControlWord, WCWD_ActivateAutoload);
			FlushIoDelay();

			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_HardError, Is.Not.Zero,
				"Autoload with a -1 (no-bootstrap) result should set hard error");
		}

		[Test]
		public void Autoload_Failure_DmasLoadErrorImageToFirstPage()
		{
			// Capture DMA writes (no DMABus attached in the unit test, so DMAWrite falls back
			// to the OnWriteWordByVirtualAddress event).
			var memory = new System.Collections.Generic.Dictionary<uint, ushort>();
			_floppy.OnWriteWordByVirtualAddress += (address, data) => memory[address] = data;

			_floppy.OnAutoloadRequest = (unit) => -1; // boot fails

			_floppy.Write(LoadControlWord, WCWD_ActivateAutoload);

			// The controller DMAs the on-card LOAD-ERROR image into the first page so the ND-100
			// can print "  ** LOAD-ERROR:    50 **". These are the exact Z80 ROM bytes @1a92.
			Assert.That(memory.ContainsKey(0), Is.True,
				"LOAD-ERROR image should be DMA'd starting at word 0");
			Assert.That(memory[0], Is.EqualTo((ushort)0x500D),
				"First image word (ND-100 code) should match the captured LOAD-ERROR image");

			// Word 16 = 0x2A2A ('**') and word 25 = the two ASCII error digits, patched with the
			// octal code. NO_BOOTSTRAP = oct 50 -> '5','0' -> 0x3530.
			Assert.That(memory[16], Is.EqualTo((ushort)0x2A2A),
				"Message text word should be present ('**')");
			Assert.That(memory[25], Is.EqualTo((ushort)0x3530),
				"Error digits should be patched to '50' (octal error code 50 = no bootstrap)");

			// The message text should decode to "  ** LOAD-ERROR:    50 **".
			var sb = new System.Text.StringBuilder();
			for (uint w = 15; w <= 27; w++)
			{
				sb.Append((char)(memory[w] >> 8));
				sb.Append((char)(memory[w] & 0xFF));
			}
			Assert.That(sb.ToString(), Does.Contain("LOAD-ERROR:"),
				"DMA'd image should contain the 'LOAD-ERROR:' message text");
			Assert.That(sb.ToString(), Does.Contain("50"),
				"DMA'd image should contain the patched octal error code '50'");
		}

		// ===== Write protection + command completion (ExecuteFloppyGo) =====

		// Wire a memory-backed command block + capture, returning the memory dictionary.
		private System.Collections.Generic.Dictionary<uint, ushort> WireMemory()
		{
			var mem = new System.Collections.Generic.Dictionary<uint, ushort>();
			_floppy.OnReadWordByVirtualAddress += (uint addr, out int data) =>
			{ data = mem.TryGetValue(addr, out var v) ? v : 0; };
			_floppy.OnWriteWordByVirtualAddress += (addr, d) => mem[addr] = d;
			return mem;
		}

		[Test]
		public void WriteData_OnWriteProtectedFloppy_ReportsError16_NoWrite()
		{
			var mem = WireMemory();
			_floppy.ControllerId = "floppy0";
			_floppy.IsMountedCallback = (id, u) => true;
			_floppy.DeviceInfoCallback = (id, u) =>
				new RetroCore.Abstractions.Storage.DeviceInfo { Size = 1261568, IsReadOnly = true };
			bool wrote = false;
			_floppy.BlockWriteCallback = (id, u, pos, data) => { wrote = true; };

			// Command block at word 0x100: WriteData (func=1), unit 0, memAddr 0x200, word count 1.
			uint cb = 0x100;
			mem[cb + 0] = 0x0001; // command word: WriteData, unit 0
			mem[cb + 3] = 0x0200; // mem address lo
			mem[cb + 4] = 0x8000; // options: bit15=1 => word count
			mem[cb + 5] = 0x0001; // word count = 1

			_floppy.Write(LoadPointerHigh, 0x0000);
			_floppy.Write(LoadPointerLow, (ushort)cb);
			_floppy.Write(LoadControlWord, WCWD_ExecuteCommand);

			// Status Word 1 (CB+6) must carry error code 14 (=octal 16 write-protected) in bits 9-14.
			ushort status1 = mem[cb + 6];
			int code = (status1 >> 9) & 0x3F;
			Assert.That(code, Is.EqualTo(14),
				"Write-protected write should report error 16 oct (14 dec) in Status Word 1 bits 9-14");
			Assert.That(status1 & RSR1_InclusiveOrBitsInReg2, Is.Not.Zero,
				"OR-of-errors (bit 4) should be set on a write-protect error");
			Assert.That(wrote, Is.False,
				"No data should be written to a write-protected floppy");

			// Two-status-word split: Status Word 1 (CB+6) carries the error code but bit 15
			// (dual density) must be CLEAR there -- dual density belongs only on the IOX word.
			Assert.That(status1 & RSR1_DualDensityController, Is.Zero,
				"Status Word 1 (CB+6) must NOT set bit 15 dual-density");
			// The IOX hardware status word, by contrast, sets bit 15 and carries NO error code.
			ushort hwStatus = _floppy.Read(ReadStatusRegister1);
			Assert.That(hwStatus & RSR1_DualDensityController, Is.Not.Zero,
				"Hardware status word (IOX +2) must set bit 15 dual-density");
			// Bits 9-13 (no label in the ND-11.021.1 section 3.7 table) stay 0; bit 14 is the
			// "Streamer interface" strap of the 3106/3112 card and is always 1 here.
			Assert.That((hwStatus >> 9) & 0x1F, Is.EqualTo(0),
				"Hardware status word must NOT carry the numeric error code");
			Assert.That(hwStatus & (1 << 14), Is.Not.Zero,
				"Hardware status word bit 14 'Streamer interface' must be set on a 3112");
		}

		/// <summary>
		/// Format code 2 (command word bits 8-9 = 10) is 128 bytes per sector (ND-11.021.1 3.1:
		/// 00 = 512, 01 = 256, 10 = 128, 11 = 1024). Reading one sector at logical sector 3 must
		/// read 128 bytes from byte 3 * 128 = 384 of the disk image. The emulator had 123 here.
		/// </summary>
		[Test]
		public void ReadData_Format128_ReadsOneSectorOf128BytesAtSectorTimes128()
		{
			var mem = WireMemory();
			_floppy.ControllerId = "floppy0";
			_floppy.IsMountedCallback = (id, u) => true;
			_floppy.DeviceInfoCallback = (id, u) =>
				new RetroCore.Abstractions.Storage.DeviceInfo { Size = 1261568, IsReadOnly = false };
			long readPosition = -1;
			int readCount = -1;
			_floppy.BlockReadCallback = (id, u, pos, count) =>
			{
				readPosition = pos;
				readCount = count;
				return new byte[count];
			};

			// Command block at word 0x100: ReadData (func=0), unit 0, format 2 (bits 8-9),
			// logical sector 3, memAddr 0x200, sector count 1 (CB+4 bit 15 = 0).
			uint cb = 0x100;
			mem[cb + 0] = 0x0200; // command word: ReadData, unit 0, format 10 = 128 bytes/sector
			mem[cb + 1] = 0x0003; // logical sector 3
			mem[cb + 3] = 0x0200; // mem address lo
			mem[cb + 4] = 0x0000; // options: bit15=0 => sector count
			mem[cb + 5] = 0x0001; // one sector

			_floppy.Write(LoadPointerHigh, 0x0000);
			_floppy.Write(LoadPointerLow, (ushort)cb);
			_floppy.Write(LoadControlWord, WCWD_ExecuteCommand);
			FlushIoDelay();

			Assert.That(readPosition, Is.EqualTo(384), "logical sector 3 of a 128-byte format starts at byte 384");
			Assert.That(readCount, Is.EqualTo(128), "one sector of the 128-byte format is 128 bytes");
		}

		[Test]
		public void IdentifyFloppy_Completes_SetsReadyForTransferAndInterrupt()
		{
			var mem = WireMemory();
			_floppy.ControllerId = "floppy0";
			_floppy.IsMountedCallback = (id, u) => true;
			_floppy.DeviceInfoCallback = (id, u) =>
				new RetroCore.Abstractions.Storage.DeviceInfo { Size = 1261568, IsReadOnly = false };

			uint cb = 0x100;
			mem[cb + 0] = 0x0038; // IdentifyFloppy = 0x38, unit 0
			mem[cb + 4] = 0x8000; // word count mode
			mem[cb + 5] = 0x0000; // count 0

			_floppy.Write(LoadPointerHigh, 0);
			_floppy.Write(LoadPointerLow, (ushort)cb);
			_floppy.Write(LoadControlWord, (ushort)(WCWD_EnableInterrupt | WCWD_ExecuteCommand));

			// IDENTIFY must not hang: it queues completion. Flush the IO delay.
			FlushIoDelay();

			ushort status = _floppy.Read(ReadStatusRegister1);
			Assert.That(status & RSR1_DeviceReadyForTransfer, Is.Not.Zero,
				"IDENTIFY must complete with ready-for-transfer set (not silently drop)");
			Assert.That(_floppy.InterruptBits, Is.Not.Zero,
				"IDENTIFY completion should raise an interrupt when IE=1");
		}
	}
}
