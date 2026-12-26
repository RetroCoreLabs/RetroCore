//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Controllers;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Buses.Isa.GamePort;

namespace RetroCore.Chips.Creative.Tests
{
    /// <summary>
    /// The Sound Blaster's joystick port: the PC game port at 200h to 207h, switched by the jumper
    /// JP1 (Sound Blaster User Reference Manual 1.5, chapter 3 and appendix B).
    /// </summary>
    [TestFixture]
    public class SoundBlaster20JoystickPortTests
    {
        /// <summary>
        /// With JP1 on (the card's default) the card claims 200h-207h; with JP1 off it does not.
        /// </summary>
        [Test]
        public void Jp1_DecidesWhetherTheCardClaims200hTo207h()
        {
            SoundBlaster20 card = new SoundBlaster20();
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(SoundBlaster20));
            Assert.That(SoundBlaster20.JoystickPortOn(settings), Is.True, "JP1 on by default");
            Assert.That(card.GetResources(settings).CoversPorts(0x200, 0x207), Is.True);

            settings.Set(SoundBlaster20.JoystickJumper, "off");
            Assert.That(card.GetResources(settings).CoversPorts(0x200, 0x200), Is.False);
            Assert.That(card.GetResources(settings).CoversPorts(0x207, 0x207), Is.False);
        }

        /// <summary>
        /// Every address of 200h-207h is the game port: a write to any of them fires the
        /// one-shots, a read of any of them gives the buttons and the one-shots, and each one-shot
        /// runs for IBM's time on the machine's clock.
        /// </summary>
        /// <param name="port">
        /// The address used.
        /// </param>
        [TestCase(0x200u)]
        [TestCase(0x201u)]
        [TestCase(0x207u)]
        public void EveryAddress_IsTheGamePort(uint port)
        {
            TestSlot slot = new TestSlot();
            SoundBlaster20 card = Fitted(slot, joystick: true);
            card.GamePort.SetResistance(PcGamePort.JoystickAX, 0);          // 24.2 us
            card.GamePort.SetResistance(PcGamePort.JoystickAY, 100_000);    // 1124.2 us

            Assert.That(slot.In(port), Is.EqualTo((byte)0xF0), "buttons up, one-shots at rest");
            slot.Out(port, 0x00);
            Assert.That(slot.In(port) & 0x03, Is.EqualTo(0x03));
            slot.Now = 24_199;
            Assert.That(slot.In(0x201) & 0x01, Is.EqualTo(0x01), "A X still running");
            slot.Now = 24_200;
            Assert.That(slot.In(0x201) & 0x03, Is.EqualTo(0x02), "A X fell at 24.2 us");
            slot.Now = 1_124_200;
            Assert.That(slot.In(0x206) & 0x03, Is.EqualTo(0x00), "A Y fell at 1124.2 us");
        }

        /// <summary>
        /// With JP1 off nothing answers at 200h-207h.
        /// </summary>
        [Test]
        public void Jp1Off_NothingAnswers()
        {
            TestSlot slot = new TestSlot();
            Fitted(slot, joystick: false);
            Assert.Throws<InvalidOperationException>(() => slot.In(0x201));
        }

        /// <summary>
        /// The joysticks reach the card through the same game port code as the IBM card: a stick
        /// full right and down is 100 K; button 1 of joystick B reads 0 on bit 6.
        /// </summary>
        [Test]
        public void ControllerState_DrivesTheCardsGamePort()
        {
            TestSlot slot = new TestSlot();
            SoundBlaster20 card = Fitted(slot, joystick: true);
            card.GamePort.SetJoystick(1, new ControllerPortState(ControllerDirections.None, 1, short.MaxValue, short.MaxValue));

            Assert.That(card.GamePort.Resistance(PcGamePort.JoystickBX), Is.EqualTo(100_000));
            Assert.That(card.GamePort.Resistance(PcGamePort.JoystickBY), Is.EqualTo(100_000));
            Assert.That(slot.In(0x201), Is.EqualTo((byte)0xB0));
        }

        private static SoundBlaster20 Fitted(TestSlot slot, bool joystick)
        {
            SoundBlaster20 card = new SoundBlaster20();
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(SoundBlaster20));
            settings.Set(SoundBlaster20.JoystickJumper, joystick ? "on" : "off");
            card.Install(slot, settings, SoundBlaster20BoardTests.Rom(0x80, 0xFE));
            Assert.That(card.GamePortFitted, Is.EqualTo(joystick));
            return card;
        }
    }
}
