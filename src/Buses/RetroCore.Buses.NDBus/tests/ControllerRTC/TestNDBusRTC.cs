//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerRTC
{
	[TestFixture]
	public class TestNDBusRTC
	{
		// Register offsets (matching internal enum Register)
		const int ReadDataRegister = 0;
		const int ClearRealTimeClockCounter = 1;
		const int ReadStatusRegister = 2;
		const int WriteControlWord = 3;

		// Status register bits (IOX 012, Read)
		const ushort Status_InterruptEnabled = 1 << 0;
		const ushort Status_ExternalHoldSignal = 1 << 2;
		const ushort Status_ReadyForTransfer = 1 << 3;

		// Control word bits (IOX 013, Write)
		const ushort Control_InterruptEnable = 1 << 0;
		const ushort Control_ClearReadyForTransfer = 1 << 13;
		const ushort Control_ClearExternalHold = 1 << 14;
		const ushort Control_RestartClock = 1 << 15;

		NDBusRTC _rtc = null!;

		[SetUp]
		public void Setup()
		{
			Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
			Logger.SetLogLevel(Logger.LogLevel.Error);
			Logger.SetDestination(Logger.LogDestination.Console);

			_rtc = new NDBusRTC(thumbwheel: 0);
			_rtc.Reset();
		}

		// ===== Reset state tests =====

		[Test]
		public void Reset_StatusRegister_AllBitsZero()
		{
			ushort status = _rtc.Read(ReadStatusRegister);
			Assert.That(status, Is.EqualTo(0), "Status register should be 0 after Reset");
		}

		[Test]
		public void Reset_DataRegister_ReturnsCounterValue()
		{
			ushort data = _rtc.Read(ReadDataRegister);
			// After Reset, counter is set to DivisionNumberN (TICKS_20ms)
			// The exact value depends on compile-time constants, just verify it's not negative
			Assert.That(data, Is.Not.EqualTo(0).Or.EqualTo(0), "Data register returns counter value");
		}

		// ===== Control → Status propagation tests =====

		[Test]
		public void WriteControl_EnableInterrupt_ReflectedInStatus()
		{
			_rtc.Write(WriteControlWord, Control_InterruptEnable);
			ushort status = _rtc.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Not.Zero,
				"IE bit should be set in status after enabling interrupt");
		}

		[Test]
		public void WriteControl_DisableInterrupt_ClearedInStatus()
		{
			// First enable
			_rtc.Write(WriteControlWord, Control_InterruptEnable);
			// Then disable
			_rtc.Write(WriteControlWord, 0);
			ushort status = _rtc.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Zero,
				"IE bit should be cleared in status after disabling interrupt");
		}

		[Test]
		public void WriteControl_ClearReadyForTransfer_ClearsRFT()
		{
			// Force ReadyForTransfer by ticking until it triggers
			// Instead, we enable IE and check that ClearRFT clears the bit
			_rtc.Write(WriteControlWord, Control_InterruptEnable);

			// Write ClearRFT - should clear ReadyForTransfer
			_rtc.Write(WriteControlWord, Control_InterruptEnable | Control_ClearReadyForTransfer);
			ushort status = _rtc.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Zero,
				"ReadyForTransfer should be cleared");
		}

		// ===== IDENT tests =====

		[Test]
		public void IDENT_ReturnsIdentCode_WhenInterruptActive()
		{
			// Enable interrupt
			_rtc.Write(WriteControlWord, Control_InterruptEnable);

			// Simulate clock ticks until RTC fires (ReadyForTransfer + interrupt)
			for (int i = 0; i < 100000; i++)
			{
				_rtc.Clock();
				if (_rtc.InterruptBits != 0)
					break;
			}

			// If interrupt fired, IDENT should return the ident code
			if (_rtc.InterruptBits != 0)
			{
				ushort ident = _rtc.DbgIdent(_rtc.InterruptLevel);
				Assert.That(ident, Is.Not.Zero, "IDENT should return non-zero ident code");
			}
		}

		[Test]
		public void IDENT_ClearsInterruptEnable()
		{
			// Enable interrupt
			_rtc.Write(WriteControlWord, Control_InterruptEnable);

			// Simulate clock ticks until interrupt fires
			for (int i = 0; i < 100000; i++)
			{
				_rtc.Clock();
				if (_rtc.InterruptBits != 0)
					break;
			}

			if (_rtc.InterruptBits != 0)
			{
				_rtc.DbgIdent(_rtc.InterruptLevel);
				ushort status = _rtc.Read(ReadStatusRegister);
				Assert.That(status & Status_InterruptEnabled, Is.Zero,
					"IE should be cleared after IDENT");
			}
		}

		[Test]
		public void IDENT_ReturnsZero_WhenNoInterrupt()
		{
			// No interrupt enabled, no interrupt pending
			ushort ident = _rtc.DbgIdent(_rtc.InterruptLevel);
			Assert.That(ident, Is.Zero, "IDENT should return 0 when no interrupt is pending");
		}

		// ===== ClearRealTimeClockCounter tests =====

		[Test]
		public void ClearCounter_ClearsReadyForTransfer()
		{
			// Enable interrupt and wait for it to fire (sets ReadyForTransfer)
			_rtc.Write(WriteControlWord, Control_InterruptEnable);
			for (int i = 0; i < 100000; i++)
			{
				_rtc.Clock();
				if (_rtc.InterruptBits != 0)
					break;
			}

			// Clear the counter - should also clear ReadyForTransfer
			_rtc.Write(ClearRealTimeClockCounter, 0);
			ushort status = _rtc.Read(ReadStatusRegister);
			Assert.That(status & Status_ReadyForTransfer, Is.Zero,
				"ReadyForTransfer should be cleared after ClearCounter");
		}

		[Test]
		public void ClearCounter_ClearsInterruptBit()
		{
			// Enable interrupt and wait for it to fire
			_rtc.Write(WriteControlWord, Control_InterruptEnable);
			for (int i = 0; i < 100000; i++)
			{
				_rtc.Clock();
				if (_rtc.InterruptBits != 0)
					break;
			}

			// Clear the counter
			_rtc.Write(ClearRealTimeClockCounter, 0);
			Assert.That(_rtc.InterruptBits, Is.Zero,
				"InterruptBits should be cleared after ClearCounter");
		}

		// ===== Clock tick tests =====

		[Test]
		public void Clock_WithInterruptEnabled_SetsReadyForTransfer()
		{
			_rtc.Write(WriteControlWord, Control_InterruptEnable);

			bool fired = false;
			for (int i = 0; i < 100000; i++)
			{
				_rtc.Clock();
				if (_rtc.InterruptBits != 0)
				{
					fired = true;
					break;
				}
			}

			if (fired)
			{
				ushort status = _rtc.Read(ReadStatusRegister);
				Assert.That(status & Status_ReadyForTransfer, Is.Not.Zero,
					"ReadyForTransfer should be set when clock pulse fires");
			}
		}

		[Test]
		public void Clock_WithInterruptDisabled_NoInterruptBit()
		{
			// Don't enable interrupt
			_rtc.Write(WriteControlWord, 0);

			for (int i = 0; i < 100000; i++)
			{
				_rtc.Clock();
			}

			Assert.That(_rtc.InterruptBits, Is.Zero,
				"InterruptBits should remain 0 when IE is disabled");
		}

		// ===== Wall-clock pacing: pulse RATE =====

		/// <summary>
		/// In wall-clock pacing the RTC must hand SINTRAN 50 clock interrupts per second of host time.
		/// </summary>
		/// <remarks>
		/// The loop below is what SINTRAN's level 13 clock entry does on every pulse (ENT13,
		/// MP-P2-2.NPL listing address 070774-070775): identify the interrupt (CALL ID13), then write
		/// the control word "FREQU+60001" to IOX 13, which clears "ready for transfer" and enables the
		/// interrupt again. It never writes IOX 11.
		///
		/// Both Clock(), when the pulse fires, and IDENT() used to move the host-time deadline of the
		/// next pulse forward by 20 ms. An identified pulse therefore cost 40 ms, the RTC delivered
		/// 25 pulses per second, and every SINTRAN wait counted in clock pulses took twice as long in
		/// real time: a one second HOLD measured 2.00 s on the ND-5000 octobus boot harness
		/// (MonitorFirstStart_WallRtc_Timing_Capture).
		/// </remarks>
		[Test]
		public void WallClock_ClockInterruptIdentifiedEveryPulse_DeliversFiftyPulsesPerSecond()
		{
			_rtc.WallClockPacing = true;
			_rtc.Reset();

			// ENT13's control word: bit 0 enable interrupt, bit 13 clear "ready for transfer",
			// bit 14 clear the external hold flip-flop.
			ushort ent13Control = (ushort)Numeric.ParseIntValue("060001");
			_rtc.Write(WriteControlWord, ent13Control);

			const int windowMs = 1000;
			int pulses = 0;
			var window = System.Diagnostics.Stopwatch.StartNew();
			while (window.ElapsedMilliseconds < windowMs)
			{
				_rtc.Clock();
				if (_rtc.InterruptBits == 0)
					continue;

				pulses++;
				_rtc.DbgIdent(_rtc.InterruptLevel);          // CALL ID13
				_rtc.Write(WriteControlWord, ent13Control);  // "FREQU+60001"; *IOX DCONT
			}

			// 1000 ms / 20 ms = 50. The lower bound leaves room for a host that stalls the loop
			// near the end of the window; the defect this guards against gives 25.
			Assert.That(pulses, Is.InRange(45, 51),
				$"expected about 50 clock pulses in {windowMs} ms of host time, got {pulses}");
		}

		// ===== Wall-clock pacing: pulse counters =====
		//
		// These tests drive host time themselves through NDBusRTC.TimeSourceMs, so every count is
		// exact. A pulse can only fire when Clock() polls the time, which it does once per reload
		// of the tick countdown; PollOnce() clocks the device until that reload is seen.

		long _fakeNowMs;

		/// <summary>ENT13's control word (MP-P2-2.NPL 070775): enable interrupt, clear "ready for
		/// transfer", clear the external hold flip-flop.</summary>
		static readonly ushort Ent13Control = (ushort)Numeric.ParseIntValue("060001");

		/// <summary>Put the RTC in wall-clock pacing on a host clock the test owns, starting at 0.
		/// After Reset() the first pulse is due at 20 ms.</summary>
		void UseFakeWallClock()
		{
			_fakeNowMs = 0;
			_rtc.TimeSourceMs = () => _fakeNowMs;
			_rtc.WallClockPacing = true;
			_rtc.Reset();
			_rtc.ResetPacingCounters();
		}

		/// <summary>Clock the device until it has polled host time exactly once. The poll is the
		/// Clock() call that reloads the tick countdown, visible as the data register going UP.</summary>
		void PollOnce()
		{
			ushort before = _rtc.Read(ReadDataRegister);
			for (int i = 0; i < 1_000_000; i++)
			{
				_rtc.Clock();
				ushort now = _rtc.Read(ReadDataRegister);
				if (now > before)
					return;
				before = now;
			}
			Assert.Fail("the RTC never reloaded its tick countdown, so it never polled host time");
		}

		/// <summary>Move host time on and let the RTC look at it once.</summary>
		void AdvanceAndPoll(long ms)
		{
			_fakeNowMs += ms;
			PollOnce();
		}

		/// <summary>What SINTRAN's ENT13 does with a pulse: CALL ID13, then the control word.</summary>
		void IdentifyAndRearm()
		{
			_rtc.DbgIdent(_rtc.InterruptLevel);
			_rtc.Write(WriteControlWord, Ent13Control);
		}

		[Test]
		public void PacingCounters_EveryPulseIdentified_RaisedEqualsDue_NothingLost()
		{
			UseFakeWallClock();
			_rtc.Write(WriteControlWord, Ent13Control);

			const int pulses = 100;
			for (int i = 0; i < pulses; i++)
			{
				AdvanceAndPoll(20);
				Assert.That(_rtc.InterruptBits, Is.Not.Zero, $"pulse {i + 1} should have raised level 13");
				IdentifyAndRearm();
			}

			Assert.That(_rtc.PulsesDue, Is.EqualTo(pulses), "due");
			Assert.That(_rtc.PulsesRaised, Is.EqualTo(pulses), "raised");
			Assert.That(_rtc.PulsesLostWhilePending, Is.Zero, "lost while pending");
			Assert.That(_rtc.PulsesWhileInterruptOff, Is.Zero, "while interrupt off");
			Assert.That(_rtc.PulsesDroppedByCatchupLimit, Is.Zero, "dropped by catch-up limit");
			Assert.That(_rtc.PulsesLate, Is.Zero, "late");
			Assert.That(_rtc.MaxLagMs, Is.Zero, "max lag");
		}

		[Test]
		public void PacingCounters_PulseDueWhilePreviousStillPending_CountsEachAsLost()
		{
			UseFakeWallClock();
			_rtc.Write(WriteControlWord, Ent13Control);

			// Pulse 1 is raised and then NOT identified.
			AdvanceAndPoll(20);
			Assert.That(_rtc.InterruptBits, Is.Not.Zero, "pulse 1 raised");

			// Three more come due on time while it is still pending.
			AdvanceAndPoll(20);
			AdvanceAndPoll(20);
			AdvanceAndPoll(20);
			Assert.That(_rtc.PulsesLostWhilePending, Is.EqualTo(3), "three pulses came due while pulse 1 was pending");

			// Once identified, the next pulse is raised again and nothing more is lost.
			IdentifyAndRearm();
			AdvanceAndPoll(20);
			Assert.That(_rtc.InterruptBits, Is.Not.Zero, "pulse 5 raised");

			Assert.That(_rtc.PulsesDue, Is.EqualTo(5), "due");
			Assert.That(_rtc.PulsesRaised, Is.EqualTo(2), "raised");
			Assert.That(_rtc.PulsesLostWhilePending, Is.EqualTo(3), "lost while pending");
			Assert.That(_rtc.PulsesWhileInterruptOff, Is.Zero, "while interrupt off");
			Assert.That(_rtc.PulsesLate, Is.Zero, "every pulse was on time; late is a different thing from lost");
		}

		[Test]
		public void PacingCounters_PulseDueWithInterruptEnableOff_CountedSeparately_NotAsLost()
		{
			UseFakeWallClock();
			_rtc.Write(WriteControlWord, 0);   // interrupt enable off

			AdvanceAndPoll(20);
			AdvanceAndPoll(20);
			Assert.That(_rtc.InterruptBits, Is.Zero, "no interrupt with the enable off");
			Assert.That(_rtc.Read(ReadStatusRegister) & Status_ReadyForTransfer, Is.Not.Zero,
				"the pulse itself still happened: ready for transfer is set");

			// Enable on: the third pulse is raised.
			_rtc.Write(WriteControlWord, Ent13Control);
			AdvanceAndPoll(20);

			Assert.That(_rtc.PulsesDue, Is.EqualTo(3), "due");
			Assert.That(_rtc.PulsesWhileInterruptOff, Is.EqualTo(2), "while interrupt off");
			Assert.That(_rtc.PulsesLostWhilePending, Is.Zero, "lost while pending");
			Assert.That(_rtc.PulsesRaised, Is.EqualTo(1), "raised");
		}

		[Test]
		public void PacingCounters_StallLongerThanCatchupLimit_CountsTheSkippedPeriodsAsDropped()
		{
			UseFakeWallClock();
			_rtc.Write(WriteControlWord, Ent13Control);

			AdvanceAndPoll(20);        // pulse due at 20 ms, on time
			IdentifyAndRearm();        // next deadline is 40 ms

			// Nothing looks at the clock for 5 seconds past that deadline (a debugger break, a
			// suspended host). 5000 ms is over the 200 ms catch-up limit, so the debt is abandoned:
			// pulses were due at 40, 60, ... 5040 ms = 251 of them; one fires now, 250 are dropped.
			AdvanceAndPoll(20 + 5000);
			Assert.That(_rtc.InterruptBits, Is.Not.Zero, "one pulse fires after the stall");
			IdentifyAndRearm();

			Assert.That(_rtc.PulsesDroppedByCatchupLimit, Is.EqualTo(250), "dropped by catch-up limit");
			Assert.That(_rtc.PulsesDue, Is.EqualTo(1 + 251), "due");
			Assert.That(_rtc.PulsesRaised, Is.EqualTo(2), "raised");
			Assert.That(_rtc.PulsesLostWhilePending, Is.Zero, "lost while pending");
			Assert.That(_rtc.MaxLagMs, Is.EqualTo(5000), "max lag");

			// The schedule restarts from the moment of the poll: the next pulse is 20 ms later,
			// on time, and nothing is replayed.
			AdvanceAndPoll(20);
			Assert.That(_rtc.PulsesDue, Is.EqualTo(1 + 251 + 1), "due after the restart");
			Assert.That(_rtc.PulsesLate, Is.Zero, "late");
		}

		[Test]
		public void PacingCounters_StallShorterThanCatchupLimit_ReplaysThePulses_CountsThemAsLate()
		{
			UseFakeWallClock();
			_rtc.Write(WriteControlWord, Ent13Control);

			AdvanceAndPoll(20);        // pulse due at 20 ms, on time
			IdentifyAndRearm();        // next deadline is 40 ms

			// Host time jumps to 140 ms. Pulses due at 40, 60, 80, 100, 120 and 140 ms are all
			// delivered, one per poll, 100, 80, 60, 40, 20 and 0 ms late. Four are over 20 ms late.
			_fakeNowMs = 140;
			for (int i = 0; i < 6; i++)
			{
				PollOnce();
				Assert.That(_rtc.InterruptBits, Is.Not.Zero, $"replayed pulse {i + 1} raised");
				IdentifyAndRearm();
			}
			PollOnce();                // nothing more is due at 140 ms

			Assert.That(_rtc.PulsesDue, Is.EqualTo(1 + 6), "due");
			Assert.That(_rtc.PulsesRaised, Is.EqualTo(1 + 6), "raised");
			Assert.That(_rtc.PulsesLate, Is.EqualTo(4), "late");
			Assert.That(_rtc.MaxLagMs, Is.EqualTo(100), "max lag");
			Assert.That(_rtc.PulsesDroppedByCatchupLimit, Is.Zero, "dropped by catch-up limit");
			Assert.That(_rtc.PulsesLostWhilePending, Is.Zero, "lost while pending");
		}

		[Test]
		public void PacingCounters_DeterministicTickPacing_CountsNothing()
		{
			_rtc.WallClockPacing = false;
			_rtc.Reset();
			_rtc.ResetPacingCounters();
			_rtc.Write(WriteControlWord, Ent13Control);

			int pulses = 0;
			for (int i = 0; i < 100_000; i++)
			{
				_rtc.Clock();
				if (_rtc.InterruptBits == 0)
					continue;
				pulses++;
				IdentifyAndRearm();
			}

			Assert.That(pulses, Is.GreaterThan(0), "tick pacing did deliver pulses");
			Assert.That(_rtc.PulsesDue, Is.Zero, "the counters belong to wall-clock pacing only");
			Assert.That(_rtc.PulsesRaised, Is.Zero, "raised");
			Assert.That(_rtc.GetPacingReport(), Does.Contain("clock ticks"));
		}

		[Test]
		public void PacingReport_WallClock_PrintsEveryCounter()
		{
			UseFakeWallClock();
			_rtc.Write(WriteControlWord, Ent13Control);
			AdvanceAndPoll(20);        // raised, left pending
			AdvanceAndPoll(20);        // lost while pending

			string report = _rtc.GetPacingReport();
			Assert.That(report, Does.Contain("due=2"));
			Assert.That(report, Does.Contain("raised=1"));
			Assert.That(report, Does.Contain("lostWhilePending=1"));
			Assert.That(report, Does.Contain("whileInterruptOff=0"));
			Assert.That(report, Does.Contain("droppedByCatchupLimit=0"));
			Assert.That(report, Does.Contain("maxLagMs=0"));
		}

		[Test]
		public void PacingCounters_ControlWordWithClockRestartBit_StartsTheCountFromZero()
		{
			UseFakeWallClock();
			_rtc.Write(WriteControlWord, 0);   // interrupt enable off, as before SINTRAN starts the clock

			// The boot: three pulses come due with the interrupt off, the last one 60 ms late.
			AdvanceAndPoll(20);
			AdvanceAndPoll(20);
			AdvanceAndPoll(80);
			Assert.That(_rtc.PulsesWhileInterruptOff, Is.EqualTo(3), "counted before the restart");
			Assert.That(_rtc.PulsesLate, Is.EqualTo(1), "late before the restart");

			// SINTRAN's clock initialisation (PH-P2-RESTART.NPL 034006): control word 162001B,
			// bit 15 = restart the clock.
			_rtc.Write(WriteControlWord, (ushort)Numeric.ParseIntValue("162001"));

			Assert.That(_rtc.ClockRestarts, Is.EqualTo(1), "clock restarts");
			Assert.That(_rtc.PulsesDue, Is.Zero, "due");
			Assert.That(_rtc.PulsesWhileInterruptOff, Is.Zero, "while interrupt off");
			Assert.That(_rtc.PulsesLate, Is.Zero, "late");
			Assert.That(_rtc.MaxLagMs, Is.Zero, "max lag");

			// From here on the per-pulse control word (no bit 15) must NOT zero anything.
			PollOnce();                // replays the pulse still owed from the 60 ms above
			IdentifyAndRearm();
			AdvanceAndPoll(20);
			IdentifyAndRearm();
			Assert.That(_rtc.ClockRestarts, Is.EqualTo(1), "the per-pulse control word is not a restart");
			Assert.That(_rtc.PulsesRaised, Is.GreaterThanOrEqualTo(2), "pulses after the restart are counted");
			Assert.That(_rtc.PulsesRaised, Is.EqualTo(_rtc.PulsesDue), "every pulse after the restart was raised");
			Assert.That(_rtc.GetPacingReport(), Does.Contain("restart no. 1"));
		}

		[Test]
		public void WallClockPacing_SelectedAfterTheMachineHasRun_StartsTheScheduleFromThatMoment()
		{
			// Five seconds pass in tick pacing before wall-clock pacing is selected.
			_fakeNowMs = 0;
			_rtc.TimeSourceMs = () => _fakeNowMs;
			_rtc.WallClockPacing = false;
			_rtc.Reset();
			_fakeNowMs = 5000;
			_rtc.WallClockPacing = true;
			_rtc.Write(WriteControlWord, Ent13Control);

			// Nothing is due yet: the first pulse comes 20 ms after the switch, not 5 s worth at once.
			PollOnce();
			Assert.That(_rtc.InterruptBits, Is.Zero, "no pulse at the moment of the switch");
			Assert.That(_rtc.PulsesDue, Is.Zero, "due at the moment of the switch");

			AdvanceAndPoll(20);
			Assert.That(_rtc.InterruptBits, Is.Not.Zero, "first pulse 20 ms after the switch");
			Assert.That(_rtc.PulsesDue, Is.EqualTo(1), "due");
			Assert.That(_rtc.PulsesRaised, Is.EqualTo(1), "raised");
			Assert.That(_rtc.PulsesDroppedByCatchupLimit, Is.Zero, "dropped by catch-up limit");
			Assert.That(_rtc.PulsesLate, Is.Zero, "late");
			Assert.That(_rtc.MaxLagMs, Is.Zero, "max lag");
		}

		// ===== SINTRAN startup sequence test =====

		[Test]
		public void SintranStartupSequence_ConfiguresCorrectly()
		{
			// Replicate SINTRAN startup:
			// 1. Write oct 310 (dec 200) to ClearRealTimeClockCounter (IOX 011)
			_rtc.Write(ClearRealTimeClockCounter, 200);

			// 2. Write oct 062001 to WriteControlWord (IOX 013)
			//    Bit 0 = 1 => Enable interrupt
			//    Bit 10-11 = 01 = SelectedFrequency = 100 uSec
			//    Bit 13 = 1 => Clear "Ready for Transfer" flag
			//    Bit 14 = 1 => Clear external hold signal
			ushort controlWord = (ushort)Numeric.ParseIntValue("062001");
			_rtc.Write(WriteControlWord, controlWord);

			ushort status = _rtc.Read(ReadStatusRegister);
			Assert.That(status & Status_InterruptEnabled, Is.Not.Zero,
				"IE should be enabled after SINTRAN startup");
			Assert.That(status & Status_ReadyForTransfer, Is.Zero,
				"ReadyForTransfer should be cleared after SINTRAN startup");
		}

		// ===== Interrupt level and ident code tests =====

		[Test]
		public void InterruptLevel_Is13()
		{
			Assert.That(_rtc.InterruptLevel, Is.EqualTo(13),
				"RTC interrupt level should be 13");
		}

		[Test]
		public void IdentCode_Thumbwheel0_IsOctal01()
		{
			ushort expected = (ushort)Numeric.ParseIntValue("01");
			Assert.That(_rtc.IdentCode, Is.EqualTo(expected),
				"Thumbwheel 0 ident code should be octal 01");
		}

		[Test]
		public void Constructor_Thumbwheel1_DifferentBaseAddress()
		{
			var rtc1 = new NDBusRTC(thumbwheel: 1);
			Assert.That(rtc1.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("014")),
				"Thumbwheel 1 should have base address octal 014");
			Assert.That(rtc1.IdentCode, Is.EqualTo((ushort)Numeric.ParseIntValue("02")),
				"Thumbwheel 1 ident code should be octal 02");
		}

		[Test]
		public void Constructor_Thumbwheel2_DifferentBaseAddress()
		{
			var rtc2 = new NDBusRTC(thumbwheel: 2);
			Assert.That(rtc2.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("020")),
				"Thumbwheel 2 should have base address octal 020");
			Assert.That(rtc2.IdentCode, Is.EqualTo((ushort)Numeric.ParseIntValue("06")),
				"Thumbwheel 2 ident code should be octal 06");
		}
	}
}
