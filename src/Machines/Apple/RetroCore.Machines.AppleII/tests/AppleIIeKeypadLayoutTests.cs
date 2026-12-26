//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.AppleII;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Verifies the Apple //e virtual-keyboard layout includes the numeric keypad.
    /// </summary>
    [TestFixture]
    public sealed class AppleIIeKeypadLayoutTests
    {
        /// <summary>
        /// The //e layout exposes a "keypad" section containing the digit keys.
        /// </summary>
        [Test]
        public void AppleIIe_Layout_HasNumericKeypadSection()
        {
            AppleIIeMachine machine = new AppleIIeMachine();
            KeyboardLayout layout = ((IVirtualKeyboardMachine)machine).GetKeyboardLayout();

            KeyboardSection? keypad = null;
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                if (layout.Sections[s].Name == "keypad")
                {
                    keypad = layout.Sections[s];
                    break;
                }
            }

            Assert.That(keypad, Is.Not.Null, "no 'keypad' section in the Apple //e layout");

            // Count the digit keys 0-9 among the keypad's key outputs.
            int digits = 0;
            for (int k = 0; k < keypad!.Keys.Count; k++)
            {
                KeyDefinition key = keypad.Keys[k];
                for (int o = 0; o < key.Outputs.Count; o++)
                {
                    char c = key.Outputs[o].Character;
                    if (c >= '0' && c <= '9')
                    {
                        digits++;
                        break;
                    }
                }
            }

            Assert.That(digits, Is.EqualTo(10), "keypad should have all ten digit keys 0-9");

            // And the keypad sits to the right of the main keyboard (non-zero origin column).
            Assert.That(keypad.OriginColumn, Is.GreaterThan(0));
        }
    }
}
