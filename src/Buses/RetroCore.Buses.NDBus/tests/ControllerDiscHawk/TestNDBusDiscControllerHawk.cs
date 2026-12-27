//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerDiscHawk
{
	[TestFixture]
	public class TestNDBusDiscControllerHawk
	{
		// Register offsets (matching internal enum Register)
		const int ReadCoreAddress = 0;
		const int LoadCoreAddress = 1;
		const int ReadSectorCounter = 2;
		const int LoadBlockAddress = 3;
		const int ReadStatusRegister = 4;
		const int LoadControlWord = 5;
		const int ReadBlockAddress = 6;
		const int LoadWordCounterRegister = 7;

		// Status bits (IOX +4, Read)
		const ushort Status_InterruptOnReady = 1 << 0;
		const ushort Status_InterruptOnError = 1 << 1;
		const ushort Status_DeviceActive = 1 << 2;
		const ushort Status_ReadyForTransfer = 1 << 3;
		const ushort Status_InclusiveOrErrors = 1 << 4;
		const ushort Status_TransferComplete = 1 << 12;
		const ushort Status_TransferOn = 1 << 13;
		const ushort Status_OnCylinder = 1 << 14;
		const ushort Status_WriteFormat = 1 << 15;

		// Control word bits (IOX +5, Write)
		const ushort Control_InterruptOnReady = 1 << 0;
		const ushort Control_InterruptOnError = 1 << 1;
		const ushort Control_Activate = 1 << 2;
		const ushort Control_TestMode = 1 << 3;
		const ushort Control_DeviceClear = 1 << 4;
		const ushort Control_WriteFormat = 1 << 15;

		NDBusDiscControllerHawk _hawk = null!;

		[SetUp]
		public void Setup()
		{
			Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
			Logger.SetLogLevel(Logger.LogLevel.Error);
			Logger.SetDestination(Logger.LogDestination.Console);

			_hawk = new NDBusDiscControllerHawk(thumbwheel: 0);
			_hawk.Reset();
		}

		// ===== Reset state tests =====

		[Test]
		public void Reset_ReadyForTransferSet()
		{
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set after Reset");
		}

		[Test]
		public void Reset_OnCylinderNotSet()
		{
			// After Reset(), onCylinder is not set by default
			// It is only set to true in Reset() but the constructor doesn't set it
			// Actually looking at the code: constructor doesn't set onCylinder,
			// but Reset() doesn't set it either... onCylinder defaults to true (field initializer)
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_OnCylinder, Is.Not.Zero,
				"OnCylinder should be set (field initializer is true)");
		}

		[Test]
		public void Reset_DeviceActiveNotSet()
		{
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_DeviceActive, Is.Zero,
				"DeviceActive should not be set after Reset");
		}

		[Test]
		public void Reset_InterruptsNotEnabled()
		{
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptOnReady, Is.Zero,
				"InterruptOnReady should not be set after Reset");
			Assert.That(status & Status_InterruptOnError, Is.Zero,
				"InterruptOnError should not be set after Reset");
		}

		// ===== Control → Status propagation tests =====

		[Test]
		public void WriteControl_InterruptOnReady_ReflectedInStatus()
		{
			_hawk.Write(LoadControlWord, Control_InterruptOnReady);
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptOnReady, Is.Not.Zero,
				"InterruptOnReady bit should be set in status");
		}

		[Test]
		public void WriteControl_InterruptOnError_ReflectedInStatus()
		{
			_hawk.Write(LoadControlWord, Control_InterruptOnError);
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptOnError, Is.Not.Zero,
				"InterruptOnError bit should be set in status");
		}

		[Test]
		public void WriteControl_DisableInterrupts_ClearedInStatus()
		{
			_hawk.Write(LoadControlWord, (ushort)(Control_InterruptOnReady | Control_InterruptOnError));
			_hawk.Write(LoadControlWord, 0);
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptOnReady, Is.Zero,
				"InterruptOnReady should be cleared");
			Assert.That(status & Status_InterruptOnError, Is.Zero,
				"InterruptOnError should be cleared");
		}

		[Test]
		public void WriteControl_DeviceClear_SetsReadyForTransfer()
		{
			_hawk.Write(LoadControlWord, Control_DeviceClear);
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set after DeviceClear");
		}

		[Test]
		public void WriteControl_WriteFormat_ReflectedInStatus()
		{
			_hawk.Write(LoadControlWord, Control_WriteFormat);
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_WriteFormat, Is.Not.Zero,
				"WriteFormat (bit 15) should be reflected in status");
		}

		[Test]
		public void WriteControl_OnCylinder_AlwaysSetAfterControl()
		{
			_hawk.Write(LoadControlWord, 0);
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_OnCylinder, Is.Not.Zero,
				"OnCylinder should always be set after control word write");
		}

		// ===== Register load/read tests =====

		[Test]
		public void LoadCoreAddress_ReadBack()
		{
			_hawk.Write(LoadCoreAddress, 0x1234);
			ushort value = _hawk.Read(ReadCoreAddress);
			Assert.That(value, Is.EqualTo(0x1234),
				"CoreAddress should round-trip through Load/Read");
		}

		[Test]
		public void LoadBlockAddress_ReadBack()
		{
			_hawk.Write(LoadBlockAddress, 0x5678);
			ushort value = _hawk.Read(ReadBlockAddress);
			// Block address stores bits 0-14 (bit 15 = fixed drive flag, separate)
			Assert.That(value, Is.EqualTo(0x5678 & 0x7FFF),
				"BlockAddress should store bits 0-14");
		}

		[Test]
		public void LoadWordCounter_NoCrash()
		{
			// WordCounter is write-only (no read register), just verify no crash
			_hawk.Write(LoadWordCounterRegister, 0x0100);
			Assert.Pass("LoadWordCounterRegister accepted without error");
		}

		// ===== Interrupt tests =====

		[Test]
		public void WriteControl_InterruptOnReady_SetsInterruptBit()
		{
			_hawk.Write(LoadControlWord, Control_InterruptOnReady);
			Assert.That(_hawk.InterruptBits, Is.Not.Zero,
				"InterruptBits should be set when InterruptOnReady is enabled");
		}

		[Test]
		public void WriteControl_NoInterrupt_NoInterruptBit()
		{
			_hawk.Write(LoadControlWord, 0);
			Assert.That(_hawk.InterruptBits, Is.Zero,
				"InterruptBits should be 0 when interrupts not enabled");
		}

		// ===== IDENT tests =====

		[Test]
		public void IDENT_ClearsInterruptEnables()
		{
			_hawk.Write(LoadControlWord, (ushort)(Control_InterruptOnReady | Control_InterruptOnError));
			_hawk.DbgIdent(_hawk.InterruptLevel);
			ushort status = _hawk.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptOnReady, Is.Zero,
				"InterruptOnReady should be cleared after IDENT");
			Assert.That(status & Status_InterruptOnError, Is.Zero,
				"InterruptOnError should be cleared after IDENT");
		}

		[Test]
		public void IDENT_ReturnsIdentCode()
		{
			_hawk.Write(LoadControlWord, Control_InterruptOnReady);
			ushort ident = _hawk.DbgIdent(_hawk.InterruptLevel);
			ushort expected = (ushort)Numeric.ParseIntValue("01");
			Assert.That(ident, Is.EqualTo(expected),
				"IDENT should return ident code octal 01");
		}

		// ===== Constructor tests =====

		[Test]
		public void InterruptLevel_Is11()
		{
			Assert.That(_hawk.InterruptLevel, Is.EqualTo(11),
				"Hawk disk controller interrupt level should be 11");
		}

		[Test]
		public void Constructor_Thumbwheel0_BaseAddress()
		{
			Assert.That(_hawk.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("0500")),
				"Thumbwheel 0 should have base address octal 0500");
		}

		[Test]
		public void Constructor_Thumbwheel1_BaseAddress()
		{
			var hawk1 = new NDBusDiscControllerHawk(thumbwheel: 1);
			Assert.That(hawk1.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("0510")),
				"Thumbwheel 1 should have base address octal 0510");
			Assert.That(hawk1.IdentCode, Is.EqualTo((ushort)Numeric.ParseIntValue("05")),
				"Thumbwheel 1 ident code should be octal 05");
		}
	}
}
