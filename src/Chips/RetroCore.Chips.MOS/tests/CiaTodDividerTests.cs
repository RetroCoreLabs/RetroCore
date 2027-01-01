//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The divider between the TOD pin and the tenths of the 6526: five pulses for 50 Hz, six for 60 Hz. Sources: MOS
    /// 6526 data sheet, section Control registers; the hzsync programs of the C64 test programs; the transistor-level
    /// study of the 8521, section 5b. The pin gives a pulse every 20 clocks. Writes and reads come in the middle between
    /// two pulses, since the chip looks at the pin only on every fourth clock.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaTodDividerTests
    {
        private const int Fifty = 0x80;
        private const int Sixty = 0x00;

        private static CiaTestChip Pulsed(int control)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetTodPinRate(1000, 50);
            cia.Write(ControlA, control);
            cia.Run(10);
            return cia;
        }

        // Pulses until the tenths change.
        private static int PulsesToTheNextTenth(CiaTestChip cia)
        {
            byte tenths = cia.Read(Tenths);
            for (int pulses = 1; pulses < 40; pulses++)
            {
                cia.Run(20);
                if (cia.Read(Tenths) != tenths)
                {
                    return pulses;
                }
            }
            return -1;
        }

        /// <summary>
        /// The divider stands at 0 while the clock is stopped, so the first tenth takes all its pulses, however long the
        /// clock has been standing; and so do the ones after it (hzsync0, hzsync3, hzsync5).
        /// </summary>
        /// <param name="control">
        /// Control A.
        /// </param>
        /// <param name="wait">
        /// Pulses before the start.
        /// </param>
        [Test]
        public void Start_TheFirstTenthIsAWholeOne([Values(Fifty, Sixty)] int control, [Range(0, 7)] int wait)
        {
            CiaTestChip cia = Pulsed(control);
            cia.Run(20 * wait);
            cia.Write(Tenths, 0);
            for (int i = 0; i < 12; i++)
            {
                Assert.That(PulsesToTheNextTenth(cia), Is.EqualTo(control == Fifty ? 5 : 6), $"tenth {i + 1}");
            }
        }

        /// <summary>
        /// A stop at any place of the divider brings it back to 0 (hzsync0, hzsync3, hzsync5).
        /// </summary>
        /// <param name="control">
        /// Control A.
        /// </param>
        /// <param name="pulses">
        /// Pulses counted before the stop.
        /// </param>
        [Test]
        public void Stop_ClearsTheDivider([Values(Fifty, Sixty)] int control, [Range(0, 11)] int pulses)
        {
            CiaTestChip cia = Pulsed(control);
            cia.Write(Tenths, 0);
            cia.Run(20 * pulses);
            cia.Write(Hours, 1);
            cia.Run(20 * 3);
            cia.Write(Tenths, 0);
            Assert.That(PulsesToTheNextTenth(cia), Is.EqualTo(control == Fifty ? 5 : 6));
        }

        /// <summary>
        /// Seconds and minutes written while the clock runs leave the divider (hzsync2).
        /// </summary>
        /// <param name="control">
        /// Control A.
        /// </param>
        /// <param name="pulses">
        /// Pulses counted before the write.
        /// </param>
        /// <param name="register">
        /// Register written.
        /// </param>
        [Test]
        public void WriteWhileRunning_LeavesTheDivider(
            [Values(Fifty, Sixty)] int control, [Range(0, 4)] int pulses, [Values(Seconds, Minutes)] uint register)
        {
            CiaTestChip cia = Pulsed(control);
            cia.Write(Tenths, 0);
            cia.Run(20 * pulses);
            cia.Write(register, 0x15);
            Assert.That(PulsesToTheNextTenth(cia), Is.EqualTo((control == Fifty ? 5 : 6) - pulses));
        }

        /// <summary>
        /// Bit 7 of control A changed in the middle of a tenth: the divider goes on and is compared with the new value
        /// (hzsync4).
        /// </summary>
        /// <param name="after">
        /// Control A after the change.
        /// </param>
        /// <param name="pulses">
        /// Pulses counted before it.
        /// </param>
        [Test]
        public void ChangeWhileRunning_TakesTheNewLastPulse([Values(Fifty, Sixty)] int after, [Range(0, 4)] int pulses)
        {
            CiaTestChip cia = Pulsed(after ^ 0x80);
            cia.Write(Tenths, 0);
            cia.Run(20 * pulses);
            cia.Write(ControlA, after);
            int whole = after == Fifty ? 5 : 6;
            Assert.That(PulsesToTheNextTenth(cia), Is.EqualTo(whole - pulses));
            Assert.That(PulsesToTheNextTenth(cia), Is.EqualTo(whole), "the next one is a whole one");
        }

        /// <summary>
        /// From 60 to 50 Hz when five pulses have been counted: the fifth was the last chance, so the sixth brings the
        /// divider to 0 without a tenth, and five more are needed (hzsync6).
        /// </summary>
        [Test]
        public void ChangeToFifty_AfterFivePulses_MissesTheTenth()
        {
            CiaTestChip cia = Pulsed(Sixty);
            cia.Write(Tenths, 0);
            cia.Run(20 * 5);
            Assert.That(cia.Read(Tenths), Is.Zero);
            cia.Write(ControlA, Fifty);
            Assert.That(PulsesToTheNextTenth(cia), Is.EqualTo(6));
            Assert.That(PulsesToTheNextTenth(cia), Is.EqualTo(5), "then as always");
        }
    }
}
