//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerPapertapeReader
{
	[TestFixture]
	public class TestNDBusPapertapeReader
	{
		// Register offsets (matching internal enum Register)
		const int ReadDataRegister = 0;
		const int WriteDataBuffer = 1;
		const int ReadStatusRegister = 2;
		const int WriteControlWord = 3;

		// Status register bits (IOX +2, Read)
		const ushort Status_InterruptEnabled = 1 << 0;
		const ushort Status_ReadActive = 1 << 2;
		const ushort Status_ReadyForTransfer = 1 << 3;

		// Control word bits (IOX +3, Write)
		const ushort Control_InterruptEnable = 1 << 0;
		const ushort Control_ReadActive = 1 << 2;
		const ushort Control_ReadyForTransfer = 1 << 3;
		const ushort Control_DeviceClear = 1 << 4;

		NDBusPapertapeReader _ptr = null!;

		[SetUp]
		public void Setup()
		{
			Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
			Logger.SetLogLevel(Logger.LogLevel.Error);
			Logger.SetDestination(Logger.LogDestination.Console);

			_ptr = new NDBusPapertapeReader(thumbwheel: 0);
			_ptr.Reset();
		}

		// ===== Reset state tests =====

		[Test]
		public void Reset_StatusRegister_HasReadyForTransfer()
		{
			ushort status = _ptr.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set after Reset");
		}

		[Test]
		public void Reset_StatusRegister_IECleared()
		{
			_ptr.Write(WriteControlWord, Control_InterruptEnable);
			_ptr.Reset();
			ushort status = _ptr.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"IE should be cleared after Reset");
		}

		[Test]
		public void Reset_StatusRegister_ReadActiveCleared()
		{
			_ptr.Reset();
			ushort status = _ptr.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadActive, Is.Zero,
				"ReadActive should be cleared after Reset");
		}

		[Test]
		public void Reset_DataRegister_ReturnsZero()
		{
			_ptr.Reset();
			ushort data = _ptr.Read(ReadDataRegister);
			Assert.That(data, Is.EqualTo(0),
				"Data register should be 0 after Reset");
		}

		// ===== Control → Status propagation tests =====

		[Test]
		public void WriteControl_EnableInterrupt_ReflectedInStatus()
		{
			_ptr.Write(WriteControlWord, Control_InterruptEnable);
			ushort status = _ptr.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Not.Zero,
				"IE bit should be set in status");
		}

		[Test]
		public void WriteControl_DisableInterrupt_ClearedInStatus()
		{
			_ptr.Write(WriteControlWord, Control_InterruptEnable);
			_ptr.Write(WriteControlWord, 0);
			ushort status = _ptr.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"IE bit should be cleared in status");
		}

		[Test]
		public void WriteControl_DeviceClear_ClearsReadActive()
		{
			_ptr.Write(WriteControlWord, Control_DeviceClear);
			ushort status = _ptr.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadActive, Is.Zero,
				"ReadActive should be cleared after DeviceClear");
		}

		// ===== IDENT tests =====

		[Test]
		public void IDENT_ClearsInterruptEnable()
		{
			_ptr.Write(WriteControlWord, Control_InterruptEnable | Control_ReadyForTransfer);
			_ptr.DbgIdent(_ptr.InterruptLevel);
			ushort status = _ptr.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"IE should be cleared after IDENT");
		}

		[Test]
		public void IDENT_ReturnsIdentCode()
		{
			_ptr.Write(WriteControlWord, Control_InterruptEnable | Control_ReadyForTransfer);
			ushort ident = _ptr.DbgIdent(_ptr.InterruptLevel);
			ushort expected = (ushort)Numeric.ParseIntValue("02");
			Assert.That(ident, Is.EqualTo(expected),
				"IDENT should return ident code octal 02");
		}

		// ===== Constructor tests =====

		[Test]
		public void InterruptLevel_Is12()
		{
			Assert.That(_ptr.InterruptLevel, Is.EqualTo(12),
				"Papertape reader interrupt level should be 12");
		}

		[Test]
		public void Constructor_Thumbwheel0_BaseAddress()
		{
			Assert.That(_ptr.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("0400")),
				"Thumbwheel 0 should have base address octal 0400");
		}

		[Test]
		public void Constructor_Thumbwheel1_BaseAddress()
		{
			var ptr1 = new NDBusPapertapeReader(thumbwheel: 1);
			Assert.That(ptr1.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("0404")),
				"Thumbwheel 1 should have base address octal 0404");
			Assert.That(ptr1.IdentCode, Is.EqualTo((ushort)Numeric.ParseIntValue("022")),
				"Thumbwheel 1 ident code should be octal 022");
		}

		// ===== ReadDataRegister clears ReadyForTransfer =====

		[Test]
		public void ReadDataRegister_ClearsReadyForTransfer()
		{
			// After Reset, RFT is set. Reading data should clear it.
			_ptr.Read(ReadDataRegister);
			ushort status = _ptr.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Zero,
				"ReadyForTransfer should be cleared after reading data register");
		}
	}
}
