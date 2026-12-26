//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Terminal;
using RetroCore.Desktop.Themes;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The terminal colour picker must offer entries whose names match what they paint.
    ///
    /// <para>This matters more than it sounds. The chip's <c>ColorStyle</c> names do not describe
    /// their own colours: <c>WhiteOnBlack</c> renders BLACK on WHITE, <c>BlueOnBlack</c> paints
    /// amber, and <c>OrangeOnBlack</c> paints cyan. Binding that enum straight to a combo box would
    /// have handed the user a menu of lies — and it already bit this codebase once, when the notice
    /// screen picked the name-obvious preset and rendered a full white page.</para>
    ///
    /// <para>So every entry is checked against the pixels the chip actually produces, not against
    /// the enum member it names.</para>
    /// </summary>
    [TestFixture]
    public class TerminalColourChoiceTests
    {
        /// <summary>Build a terminal on a choice and report the pair it paints.</summary>
        /// <param name="choice">The picker entry.</param>
        /// <param name="foreground">Text colour, packed 0xAARRGGBB.</param>
        /// <param name="background">Screen colour, packed 0xAARRGGBB.</param>
        private static void ColoursOf(TerminalColourChoice choice, out int foreground, out int background)
        {
            TerminalDisplay display = new TerminalDisplay(8, 2, choice.Style);
            foreground = display.ForegroundArgb;
            background = display.BackgroundArgb;
        }

        /// <summary>Rough brightness of a packed colour.</summary>
        /// <param name="argb">Packed 0xAARRGGBB.</param>
        /// <returns>Sum of the three channels.</returns>
        private static int Brightness(int argb)
        {
            uint v = unchecked((uint)argb);
            return (int)(((v >> 16) & 0xFF) + ((v >> 8) & 0xFF) + (v & 0xFF));
        }

        [Test]
        public void EveryPresetPaintsLightTextOnADarkGround()
        {
            // All the offered presets say "... on black". If one of them is inverted the user picks
            // "White on black" and gets a white screen, which is precisely the trap the chip's own
            // enum sets.
            for (int i = 0; i < TerminalColourChoice.All.Length; i++)
            {
                TerminalColourChoice choice = TerminalColourChoice.All[i];
                if (choice.Id == TerminalColourChoice.CustomId) continue;

                ColoursOf(choice, out int fg, out int bg);
                TestContext.Out.WriteLine(choice.Name + ": fg=" + fg.ToString("X8") + " bg=" + bg.ToString("X8"));

                Assert.That(Brightness(bg), Is.LessThan(Brightness(fg)),
                    choice.Name + " paints dark text on a light ground — its name says otherwise.");
            }
        }

        [Test]
        public void TheWhiteEntryReallyIsWhiteOnBlack()
        {
            // The specific trap: ColorStyle.WhiteOnBlack sets background=white. The picker's
            // "White on black" entry must therefore map to WhiteOnBlackReverse.
            TerminalColourChoice white = TerminalColourChoice.ById("white");
            ColoursOf(white, out int fg, out int bg);

            Assert.That(bg & 0x00FFFFFF, Is.EqualTo(0x000000), "Background must be black.");
            Assert.That(fg & 0x00FFFFFF, Is.EqualTo(0xFFFFFF), "Foreground must be white.");
        }

        [Test]
        public void PresetsAreDistinctFromOneAnother()
        {
            // A picker with two entries that look identical is a picker with a copy-paste bug.
            for (int i = 0; i < TerminalColourChoice.All.Length; i++)
            {
                if (TerminalColourChoice.All[i].Id == TerminalColourChoice.CustomId) continue;
                ColoursOf(TerminalColourChoice.All[i], out int fgA, out _);

                for (int j = i + 1; j < TerminalColourChoice.All.Length; j++)
                {
                    if (TerminalColourChoice.All[j].Id == TerminalColourChoice.CustomId) continue;
                    ColoursOf(TerminalColourChoice.All[j], out int fgB, out _);

                    Assert.That(fgA, Is.Not.EqualTo(fgB),
                        TerminalColourChoice.All[i].Name + " and " + TerminalColourChoice.All[j].Name
                        + " paint the same foreground.");
                }
            }
        }

        [Test]
        public void AnUnknownSavedIdFallsBackInsteadOfThrowing()
        {
            // Preferences files get hand-edited and outlive code changes.
            TerminalColourChoice choice = TerminalColourChoice.ById("no-such-scheme");

            Assert.That(choice, Is.Not.Null);
            Assert.That(choice.Id, Is.EqualTo(TerminalColourChoice.DefaultId));
        }

        [Test]
        public void CustomColoursReachTheTerminalAndAreForcedOpaque()
        {
            TerminalDisplay display = new TerminalDisplay(8, 2);

            // Fully transparent input: a saved 00-alpha value would otherwise produce an invisible
            // terminal, which looks exactly like a broken emulator.
            display.SetCustomColor(0x00123456, 0x00654321);

            Assert.That(display.ForegroundArgb, Is.EqualTo(unchecked((int)0xFF123456)));
            Assert.That(display.BackgroundArgb, Is.EqualTo(unchecked((int)0xFF654321)));
        }

        [Test]
        public void ChangingColoursMarksAFrameSoTheScreenRepaints()
        {
            // Without this the user changes the colour, nothing redraws, and the setting looks
            // broken until the machine happens to print something.
            TerminalDisplay display = new TerminalDisplay(8, 2);
            _ = display.HasNewFrame;   // reading clears the latch

            display.SetCustomColor(unchecked((int)0xFF00FF00), unchecked((int)0xFF000000));

            Assert.That(display.HasNewFrame, Is.True,
                "A colour change must latch a new frame, or the console keeps showing the old one.");
        }
    }
}
