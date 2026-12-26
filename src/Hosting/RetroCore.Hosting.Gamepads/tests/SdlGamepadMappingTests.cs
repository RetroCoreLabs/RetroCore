//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using NUnit.Framework;
using SDL3;

namespace RetroCore.Hosting.Gamepads.Tests
{
    /// <summary>
    /// Covers the parts of the SDL3 pad reader that need no pad: the button table, the trigger
    /// threshold, the axis signs, and finding the pads that came and went.
    /// </summary>
    [TestFixture]
    public sealed class SdlGamepadMappingTests
    {
        /// <summary>
        /// Every SDL3 button read has its own bit, and the two tables line up.
        /// </summary>
        [Test]
        public void ButtonTable_OneBitEach()
        {
            Assert.That(SdlGamepadMapping.Bits.Length, Is.EqualTo(SdlGamepadMapping.Buttons.Length));
            GamepadButtons seen = GamepadButtons.None;
            for (int i = 0; i < SdlGamepadMapping.Bits.Length; i++)
            {
                Assert.That(seen & SdlGamepadMapping.Bits[i], Is.EqualTo(GamepadButtons.None), "bit used twice at " + i);
                seen |= SdlGamepadMapping.Bits[i];
            }
            Assert.That(SdlGamepadMapping.Buttons[0], Is.EqualTo(SDL.GamepadButton.South));
            Assert.That(SdlGamepadMapping.Bits[0], Is.EqualTo(GamepadButtons.South));
            int dpadUp = System.Array.IndexOf(SdlGamepadMapping.Buttons, SDL.GamepadButton.DPadUp);
            Assert.That(SdlGamepadMapping.Bits[dpadUp], Is.EqualTo(GamepadButtons.DPadUp));
        }

        /// <summary>
        /// The axes pass through with their signs (Y positive down, as SDL3 gives it), and a
        /// trigger counts as pressed from half way.
        /// </summary>
        [Test]
        public void ToState_AxesAndTriggers()
        {
            bool[] pressed = new bool[SdlGamepadMapping.Buttons.Length];
            pressed[1] = true;   // East

            GamepadState state = SdlGamepadMapping.ToState(pressed, -100, 200, 300, -400, SdlGamepadMapping.TriggerPressed, (short)(SdlGamepadMapping.TriggerPressed - 1));

            Assert.That(state.LeftX, Is.EqualTo((short)-100));
            Assert.That(state.LeftY, Is.EqualTo((short)200));
            Assert.That(state.RightY, Is.EqualTo((short)-400));
            Assert.That(state.Buttons, Is.EqualTo(GamepadButtons.East | GamepadButtons.LeftTrigger));
            Assert.That(state.RightTrigger, Is.EqualTo((short)(SdlGamepadMapping.TriggerPressed - 1)));
        }

        /// <summary>
        /// Hot-plug by instance id: a listed id not open is new, an open id not listed is gone.
        /// </summary>
        [Test]
        public void Compare_FindsAddedAndRemoved()
        {
            List<uint> open = new List<uint> { 5, 9 };
            List<uint> added = new List<uint>();
            List<uint> removed = new List<uint>();

            SdlGamepadMapping.Compare(new uint[] { 9, 12, 0 }, 2, open, added, removed);

            Assert.That(added, Is.EqualTo(new List<uint> { 12 }));
            Assert.That(removed, Is.EqualTo(new List<uint> { 5 }));

            SdlGamepadMapping.Compare(null, 0, open, added, removed);
            Assert.That(added, Is.Empty);
            Assert.That(removed, Is.EqualTo(new List<uint> { 5, 9 }), "SDL3 lists nothing: every open pad is gone");
        }

        /// <summary>
        /// The real SDL3 library loads and its gamepad part starts and stops without a window,
        /// and every pad it opens gets a number in the inbox. (With no pad attached, which is how
        /// this was written, no pad opens; the test still proves SDL3.dll is found and starts.)
        /// </summary>
        [Test]
        public void Reader_StartsAndStopsSdl3()
        {
            GamepadInbox inbox = new GamepadInbox();
            using SdlGamepadReader reader = new SdlGamepadReader(inbox);

            Assert.That(reader.Start(out string problem), Is.True, problem);
            reader.Poll();
            Assert.That(inbox.ConnectedCount, Is.EqualTo(reader.OpenCount));

            reader.Stop();
            Assert.That(reader.IsStarted, Is.False);
            Assert.That(inbox.ConnectedCount, Is.EqualTo(0), "stopping lets every pad go");
        }
    }
}
