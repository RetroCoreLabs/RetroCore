//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerLinePrinter
{
	[TestFixture]
	public class TestNDBusLinePrinter
	{
		// Register offsets (matching internal enum Register)
		const int ReadDataRegister = 0;
		const int WriteDataBuffer = 1;
		const int ReadStatusRegister = 2;
		const int WriteControlWord = 3;

		// Status register bits (IOX +2, Read)
		const ushort Status_InterruptEnabled = 1 << 0;
		const ushort Status_Active = 1 << 2;
		const ushort Status_ReadyForTransfer = 1 << 3;

		// Control word bits (IOX +3, Write)
		const ushort Control_InterruptEnable = 1 << 0;
		const ushort Control_Activate = 1 << 2;
		const ushort Control_DeviceClear = 1 << 4;

		NDBusLinePrinter _lp = null!;

		[SetUp]
		public void Setup()
		{
			Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
			Logger.SetLogLevel(Logger.LogLevel.Error);
			Logger.SetDestination(Logger.LogDestination.Console);

			_lp = new NDBusLinePrinter(thumbwheel: 0);
			_lp.Reset();
		}

		// ===== Reset state tests =====

		[Test]
		public void Reset_StatusRegister_IEAndActiveClear()
		{
			// First set some bits
			_lp.Write(WriteControlWord, Control_InterruptEnable | Control_Activate);
			_lp.Reset();
			ushort status = _lp.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"IE should be cleared after Reset");
			Assert.That(status & Status_Active, Is.Zero,
				"Active should be cleared after Reset");
		}

		// ===== Control → Status propagation tests =====

		[Test]
		public void WriteControl_EnableInterrupt_ReflectedInStatus()
		{
			_lp.Write(WriteControlWord, Control_InterruptEnable);
			ushort status = _lp.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Not.Zero,
				"IE bit should be set in status");
		}

		[Test]
		public void WriteControl_DisableInterrupt_ClearedInStatus()
		{
			_lp.Write(WriteControlWord, Control_InterruptEnable);
			_lp.Write(WriteControlWord, 0);
			ushort status = _lp.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"IE bit should be cleared in status");
		}

		[Test]
		public void WriteControl_Activate_ReflectedInStatus()
		{
			_lp.Write(WriteControlWord, Control_Activate);
			ushort status = _lp.Read(ReadStatusRegister);
			Assert.That(status & Status_Active, Is.Not.Zero,
				"Active bit should be set in status");
		}

		[Test]
		public void WriteControl_ReadyForTransfer_SetAfterControl()
		{
			_lp.Write(WriteControlWord, Control_InterruptEnable);
			ushort status = _lp.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Not.Zero,
				"ReadyForTransfer should be set");
		}

		// ===== Interrupt tests =====

		[Test]
		public void WriteControl_IEAndRFT_SetsInterruptBit()
		{
			_lp.Write(WriteControlWord, Control_InterruptEnable);
			Assert.That(_lp.InterruptBits, Is.Not.Zero,
				"InterruptBits should be set when IE=1 and RFT=1");
		}

		[Test]
		public void WriteControl_NoIE_NoInterruptBit()
		{
			_lp.Write(WriteControlWord, 0);
			Assert.That(_lp.InterruptBits, Is.Zero,
				"InterruptBits should be 0 when IE=0");
		}

		// ===== IDENT tests =====

		[Test]
		public void IDENT_ClearsInterruptEnable()
		{
			_lp.Write(WriteControlWord, Control_InterruptEnable);
			_lp.DbgIdent(_lp.InterruptLevel);
			ushort status = _lp.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"IE should be cleared after IDENT");
		}

		[Test]
		public void IDENT_ReturnsIdentCode()
		{
			_lp.Write(WriteControlWord, Control_InterruptEnable);
			ushort ident = _lp.DbgIdent(_lp.InterruptLevel);
			ushort expected = (ushort)Numeric.ParseIntValue("03");
			Assert.That(ident, Is.EqualTo(expected),
				"IDENT should return ident code octal 03");
		}

		// ===== Constructor tests =====

		[Test]
		public void InterruptLevel_Is10()
		{
			Assert.That(_lp.InterruptLevel, Is.EqualTo(10),
				"Line Printer interrupt level should be 10");
		}

		[Test]
		public void Constructor_Thumbwheel0_BaseAddress()
		{
			Assert.That(_lp.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("0430")),
				"Thumbwheel 0 should have base address octal 0430");
		}

		[Test]
		public void Constructor_Thumbwheel1_BaseAddress()
		{
			var lp1 = new NDBusLinePrinter(thumbwheel: 1);
			Assert.That(lp1.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("0434")),
				"Thumbwheel 1 should have base address octal 0434");
			Assert.That(lp1.IdentCode, Is.EqualTo((ushort)Numeric.ParseIntValue("023")),
				"Thumbwheel 1 ident code should be octal 023");
		}

		// ===== Read data register =====

		[Test]
		public void ReadDataRegister_ReturnsZero()
		{
			ushort data = _lp.Read(ReadDataRegister);
			Assert.That(data, Is.EqualTo(0),
				"ReadDataRegister should return 0 (nop)");
		}
	}
}
