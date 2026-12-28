//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Tests for the Apple II game I/O — the paddle 558 one-shots ($C064-$C067 +
    /// PTRIG $C070), the pushbuttons ($C061-$C063), and the host-joystick wiring.
    /// </summary>
    [TestFixture]
    public class AppleIIGameIoTests
    {
        // ── Soft-switch level: the NE558 paddle timers + buttons ──────────────

        /// <summary>
        /// After PTRIG ($C070) a paddle's bit 7 reads 1 for R x 0.022 uF of CPU cycles: 10K is
        /// 220 us, 224 whole cycles of the 1.022727 MHz clock.
        /// </summary>
        [Test]
        public void PaddleTimer_BitSevenDropsAfterRTimesC()
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches();
            long cycles = 0;
            sw.SetCpuCycleSource(() => cycles);
            sw.SetPaddleOhms(0, 10_000);
            Assert.That(sw.PaddleTimer.PulseClocks(10_000), Is.EqualTo(224));

            sw.Read(0xC070);
            Assert.That(sw.Read(0xC064) & 0x80, Is.EqualTo(0x80));
            cycles = 223;
            Assert.That(sw.Read(0xC064) & 0x80, Is.EqualTo(0x80));
            cycles = 224;
            Assert.That(sw.Read(0xC064) & 0x80, Is.EqualTo(0x00));
        }

        /// <summary>
        /// 150K, the most the manual allows, runs 3.3 ms ("Within about 3 milliseconds", page 42);
        /// a write to any of $C070-$C07F fires the timers too.
        /// </summary>
        [Test]
        public void PaddleTimer_150K_RunsAbout3Milliseconds_AnyC07xFires()
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches();
            long cycles = 0;
            sw.SetCpuCycleSource(() => cycles);
            sw.SetPaddleOhms(1, AppleIISoftSwitches.PaddleMaxOhms);
            long end = sw.PaddleTimer.PulseClocks(AppleIISoftSwitches.PaddleMaxOhms);
            Assert.That(end, Is.EqualTo(3_367), "3300 us x 1.020484 MHz");

            sw.Write(0xC07F, 0);
            cycles = end - 1;
            Assert.That(sw.Read(0xC065) & 0x80, Is.EqualTo(0x80));
            cycles = end;
            Assert.That(sw.Read(0xC065) & 0x80, Is.EqualTo(0x00));
        }

        /// <summary>
        /// Nothing is connected to PDL2 and PDL3: once fired they stay 1 (page 42). Before the
        /// first trigger every timer reads 0.
        /// </summary>
        [Test]
        public void OpenPaddles_StayHigh()
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches();
            long cycles = 0;
            sw.SetCpuCycleSource(() => cycles);
            Assert.That(sw.Read(0xC066) & 0x80, Is.EqualTo(0x00));
            sw.Read(0xC070);
            cycles = 10_000_000;
            Assert.That(sw.Read(0xC066) & 0x80, Is.EqualTo(0x80));
            Assert.That(sw.Read(0xC067) & 0x80, Is.EqualTo(0x80));
            Assert.That(sw.Read(0xC064) & 0x80, Is.EqualTo(0x00), "PDL0, the joystick, has fallen");
        }

        /// <summary>
        /// Without the CPU's cycle count the timers refuse to run instead of reading 0.
        /// </summary>
        [Test]
        public void PaddleTimer_WithoutCycleSource_FailsLoudly()
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches();
            Assert.Throws<System.InvalidOperationException>(() => sw.Read(0xC070));
        }

        [Test]
        public void Buttons_ReadOnC061ToC063()
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches();

            Assert.That(sw.Read(0xC061) & 0x80, Is.EqualTo(0x00));
            sw.SetButton(0, true);
            Assert.That(sw.Read(0xC061) & 0x80, Is.EqualTo(0x80));

            sw.SetButton(1, true);
            Assert.That(sw.Read(0xC062) & 0x80, Is.EqualTo(0x80));

            sw.SetButton(2, true);
            Assert.That(sw.Read(0xC063) & 0x80, Is.EqualTo(0x80));
        }

        [Test]
        public void Button0_AlsoDrivenByOpenApple()
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches();
            sw.OpenAppleDown = true;   // the keyboard's Open-Apple shares PB0
            Assert.That(sw.Read(0xC061) & 0x80, Is.EqualTo(0x80));
        }

        // ── Machine level: host joystick wiring ─────────────────────────────────

        [Test]
        public void HostJoystick_FireButton_DrivesPB0()
        {
            AppleIIeMachine m = new AppleIIeMachine();
            ControllerPort port = m.ControllerPorts.Find("gameport")!;
            port.Set(new ControllerPortState(ControllerDirections.None, 1, 0, 0));
            Assert.That(m.Bus.ReadMemory(0xC061) & 0x80, Is.EqualTo(0x80));

            port.Release();
            Assert.That(m.Bus.ReadMemory(0xC061) & 0x80, Is.EqualTo(0x00));
        }

        [Test]
        public void HostJoystick_Axis_DrivesPaddle()
        {
            AppleIIeMachine m = new AppleIIeMachine();
            ControllerPort port = m.ControllerPorts.Find("gameport")!;
            Assert.That(port.Info.AxisMaximum, Is.EqualTo(150_000));
            port.Set(new ControllerPortState(ControllerDirections.Right, 0, 32767, short.MinValue));
            Assert.That(m.SoftSwitches.PaddleTimer.Resistance(0), Is.EqualTo(150_000), "full right = 150K");
            Assert.That(m.SoftSwitches.PaddleTimer.Resistance(1), Is.EqualTo(0), "full up = 0 ohm");
            m.Bus.ReadMemory(0xC070);                 // PTRIG
            Assert.That(m.Bus.ReadMemory(0xC064) & 0x80, Is.EqualTo(0x80),
                "a 150K paddle reads high right after PTRIG");
        }
    }
}
