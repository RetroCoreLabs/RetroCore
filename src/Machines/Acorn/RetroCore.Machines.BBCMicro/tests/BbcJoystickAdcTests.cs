//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The BBC Micro's analogue port: the uPD7002 at SHEILA &amp;C0 (Advanced User Guide,
    /// chapter 26), joystick 1 on channels 0 and 1, joystick 2 on 2 and 3, the fire buttons on
    /// system VIA PB4 / PB5.
    /// </summary>
    [TestFixture]
    public class BbcJoystickAdcTests
    {
        private const uint AdcStatus = 0xFEC0;   // write = start, read = status
        private const uint AdcHigh = 0xFEC1;
        private const uint AdcLow = 0xFEC2;
        private const uint SysViaPortB = 0xFE40;

        /// <summary>
        /// The ports are joystick 1 and joystick 2 (the names on the analogue port), one fire
        /// button each.
        /// </summary>
        [Test]
        public void Ports_AreJoystick1And2()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m.ControllerPorts.Ports.Count, Is.EqualTo(2));
            Assert.That(m.ControllerPorts.Ports[0].Id, Is.EqualTo("joystick1"));
            Assert.That(m.ControllerPorts.Ports[1].Id, Is.EqualTo("joystick2"));
        }

        /// <summary>
        /// A centred stick is just under Vref / 2: in 10-bit mode 511 of 1024, the pair 7Fh C0h.
        /// </summary>
        [Test]
        public void Axis_Centre_ReadsMidScale()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Stick(m, 0).Set(ControllerPortState.Idle);

            m.Bus.WriteMemory(AdcStatus, 0x08); // channel 0, 10 bits
            Tick(m, 10_000);
            byte status = m.Bus.ReadMemory(AdcStatus);   // before the high byte: reading that sets bit 7
            int value = (m.Bus.ReadMemory(AdcHigh) << 8) | m.Bus.ReadMemory(AdcLow);
            Assert.That(status & 0x80, Is.EqualTo(0), "bit 7 = 0: conversion completed");
            Assert.That(status & 0x40, Is.Not.EqualTo(0), "bit 6 = 1: not busy");
            Assert.That(value, Is.EqualTo(0x7FC0), "the centre is 899987 uV, just under half of 1.8 V: 511 of 1024");
        }

        /// <summary>
        /// Full left reads the top value and full right 0 ("low = right"); full down reads 0 and
        /// full up the top ("low = down"). Bits 3-0 of the low byte are always 0.
        /// </summary>
        [Test]
        public void Axis_Extremes_FollowTheGuide()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Stick(m, 0).Set(new ControllerPortState(ControllerDirections.Left | ControllerDirections.Down, 0, short.MinValue, short.MaxValue));
            Assert.That(Convert(m, 0x08), Is.EqualTo(0xFFC0), "left = 1023 in 10 bits");
            Assert.That(Convert(m, 0x09), Is.EqualTo(0x0000), "down = 0");

            Stick(m, 1).Set(new ControllerPortState(ControllerDirections.Right | ControllerDirections.Up, 0, short.MaxValue, short.MinValue));
            Assert.That(Convert(m, 0x02), Is.EqualTo(0x0000), "joystick 2 right = 0");
            Assert.That(Convert(m, 0x03), Is.EqualTo(0xFF00), "joystick 2 up = 255 in 8 bits");
            Assert.That(m.Bus.ReadMemory(AdcStatus) & 0x30, Is.EqualTo(0x30), "status bits 5 and 4 = the result's top two bits");
        }

        /// <summary>
        /// An 8-bit conversion takes 4 ms and a 10-bit one 10 ms on the Model B (AUG page 429):
        /// busy until the last 1 MHz tick.
        /// </summary>
        [Test]
        public void ConversionTimes_AreTheGuides()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            m.Bus.WriteMemory(AdcStatus, 0x00);
            Assert.That(m.Bus.ReadMemory(AdcStatus) & 0xC0, Is.EqualTo(0x80), "busy, not completed");
            Tick(m, 3_999);
            Assert.That(m.Adc.Converting, Is.True);
            Tick(m, 1);
            Assert.That(m.Adc.Converting, Is.False, "8 bits: 4000 us");

            m.Bus.WriteMemory(AdcStatus, 0x08);
            Tick(m, 9_999);
            Assert.That(m.Adc.Converting, Is.True);
            Tick(m, 1);
            Assert.That(m.Adc.Converting, Is.False, "10 bits: 10000 us");
        }

        /// <summary>
        /// The End-Of-Conversion line (system VIA CB1) is high while converting and falls at the
        /// end.
        /// </summary>
        [Test]
        public void EndOfConversion_RaisesThenClearsTheLine()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            bool? line = null;
            m.Adc.OnEndOfConversion += converting => line = converting;

            m.Bus.WriteMemory(AdcStatus, 0x00);
            Assert.That(line, Is.True, "EOC line goes high while converting (system VIA CB1)");

            Tick(m, 4_000);
            Assert.That(line, Is.False, "EOC line falls on completion — the OS's ADC interrupt edge");
        }

        /// <summary>
        /// The fire buttons are PB4 (joystick 1) and PB5 (joystick 2), 1 when up, 0 when pressed
        /// (AUG page 418).
        /// </summary>
        [Test]
        public void FireButtons_AppearOnSystemViaPortB_ActiveLow()
        {
            BBCMicroMachine m = new BBCMicroMachine();

            Assert.That(ReadPortB(m) & 0x30, Is.EqualTo(0x30), "both fire lines idle high");

            Stick(m, 0).Set(new ControllerPortState(ControllerDirections.None, 1, 0, 0));
            Assert.That(ReadPortB(m) & 0x10, Is.EqualTo(0), "joystick 1 fire pulls PB4 low");
            Assert.That(ReadPortB(m) & 0x20, Is.Not.EqualTo(0), "joystick 2 fire still high");

            Stick(m, 1).Set(new ControllerPortState(ControllerDirections.None, 1, 0, 0));
            Assert.That(ReadPortB(m) & 0x20, Is.EqualTo(0), "joystick 2 fire pulls PB5 low");

            Stick(m, 0).Release();
            Assert.That(ReadPortB(m) & 0x10, Is.Not.EqualTo(0), "releasing joystick 1 fire lets PB4 idle high again");
        }

        /// <summary>
        /// The Master's converter is at SHEILA &amp;18 with 8 ms 8-bit conversions (Master
        /// Reference Manual F.4-3 and F.6); &amp;C0 is not the converter there.
        /// </summary>
        [Test]
        public void Master_AdcAtFe18_With8MsEightBitConversions()
        {
            BBCMicroMachine m = new BBCMicroMachine("master128");
            Assert.That(m.Adc.StartAddress, Is.EqualTo(0xFE18u));
            Assert.That(m.Adc.EightBitMicroseconds, Is.EqualTo(8_000));
            m.ControllerPorts.Ports[0].Set(new ControllerPortState(ControllerDirections.Left, 0, short.MinValue, 0));

            m.Bus.WriteMemory(0xFEC0, 0x00);
            Assert.That(m.Adc.Converting, Is.False, "&C0 does not start the Master's converter");

            m.Bus.WriteMemory(0xFE18, 0x00);
            Tick(m, 7_999);
            Assert.That(m.Adc.Converting, Is.True);
            Tick(m, 1);
            Assert.That(m.Bus.ReadMemory(0xFE19), Is.EqualTo(0xFF), "full left, 8 bits");
        }

        // Starts a conversion with the given latch byte, runs it out and gives the 16-bit pair.
        private static int Convert(BBCMicroMachine m, byte latch)
        {
            m.Bus.WriteMemory(AdcStatus, latch);
            Tick(m, 10_000);
            return (m.Bus.ReadMemory(AdcHigh) << 8) | m.Bus.ReadMemory(AdcLow);
        }

        private static void Tick(BBCMicroMachine m, int ticks)
        {
            for (int i = 0; i < ticks; i++) m.Adc.Tick();
        }

        // Joystick 1 or 2 (index 0 or 1): the machine's controller ports in that order.
        private static ControllerPort Stick(BBCMicroMachine m, int index)
        {
            return m.ControllerPorts.Ports[index];
        }

        private static byte ReadPortB(BBCMicroMachine m) => m.SystemVia.ReadByte(SysViaPortB);

        /// <summary>
        /// "Read operation of High Byte resets the EOC (STATUS and EOC pin)" (NEC uPD7002 data sheet,
        /// Linear Products data book 1986, page 6-63); a debugger's read does not.
        /// </summary>
        [Test]
        public void ReadingTheHighByte_ResetsEndOfConversion()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            m.Bus.WriteMemory(AdcStatus, 0x08);
            Tick(m, 10_000);
            bool line = false;
            m.Adc.OnEndOfConversion += converting => line = converting;

            m.Adc.PeekByte(AdcHigh);
            m.Bus.ReadMemory(AdcLow);
            Assert.That(m.Bus.ReadMemory(AdcStatus) & 0xC0, Is.EqualTo(0x40), "completed, not busy");
            Assert.That(line, Is.False);

            m.Bus.ReadMemory(AdcHigh);
            Assert.That(m.Bus.ReadMemory(AdcStatus) & 0xC0, Is.EqualTo(0xC0), "not completed, not busy");
            Assert.That(line, Is.True);
        }

        /// <summary>
        /// "A1 = high, A0 = either reads the low data byte" (NEC, page 6-65): the fourth register is the
        /// third.
        /// </summary>
        [Test]
        public void FourthRegister_ReadsTheLowByte()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            m.Adc.SetChannelMicrovolts(0, Upd7002Adc.ReferenceMicrovolts);
            Convert(m, 0x08);
            Assert.That(m.Bus.ReadMemory(AdcLow), Is.EqualTo(0xC0));
            Assert.That(m.Bus.ReadMemory(AdcLow + 1), Is.EqualTo(0xC0));
        }

        /// <summary>
        /// The data and status bits 5-0 are the "previous conversion data" (NEC, page 6-66, note 1) until
        /// the new conversion ends.
        /// </summary>
        [Test]
        public void DuringAConversion_ThePreviousResultStays()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            m.Adc.SetChannelMicrovolts(1, Upd7002Adc.ReferenceMicrovolts);
            m.Adc.SetChannelMicrovolts(2, 0);
            Convert(m, 0x09);

            m.Bus.WriteMemory(AdcStatus, 0x06);
            Assert.That(m.Bus.ReadMemory(AdcStatus), Is.EqualTo(0x80 | 0x30 | 0x09));
            Assert.That(m.Bus.ReadMemory(AdcHigh), Is.EqualTo(0xFF));
            Tick(m, 4_000);
            Assert.That(m.Bus.ReadMemory(AdcStatus), Is.EqualTo(0x40 | 0x06));
            Assert.That(m.Bus.ReadMemory(AdcHigh), Is.EqualTo(0x00));
        }

        /// <summary>
        /// Only a write with A1 = A0 = 0 starts a conversion (NEC, page 6-66, control terminal functions).
        /// </summary>
        /// <param name="register">The register written.</param>
        [TestCase(1u)]
        [TestCase(2u)]
        [TestCase(3u)]
        public void WriteToAnotherRegister_DoesNotStart(uint register)
        {
            BBCMicroMachine m = new BBCMicroMachine();
            m.Bus.WriteMemory(AdcStatus + register, 0x08);
            Assert.That(m.Adc.Converting, Is.False);
        }
    }
}
