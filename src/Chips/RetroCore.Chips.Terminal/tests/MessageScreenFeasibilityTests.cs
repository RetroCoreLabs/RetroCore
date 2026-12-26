//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Terminal.Tests
{
    /// <summary>
    /// Proves a host can paint an arbitrary human-readable message onto a display surface with
    /// nothing but <see cref="TerminalDisplay"/> — no machine, no ROM, no per-machine support.
    ///
    /// <para>This is the feasibility check behind showing a "required ROM missing" screen instead
    /// of a black window: <see cref="TerminalDisplay"/> is a standalone <see cref="IDisplayChip"/>,
    /// so a host can construct one, write text into it, and blit its buffer exactly as it would
    /// blit a real machine's framebuffer.</para>
    /// </summary>
    [TestFixture]
    public class MessageScreenFeasibilityTests
    {
        /// <summary>Write a whole string into the terminal, one byte at a time.</summary>
        /// <param name="display">Target display.</param>
        /// <param name="text">Text to write; use \r\n for line breaks.</param>
        private static void Write(TerminalDisplay display, string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            for (int i = 0; i < bytes.Length; i++) display.WriteByte(bytes[i]);
        }

        [Test]
        public void TerminalDisplay_CanPaintAMessage_AsRealPixels()
        {
            TerminalDisplay display = new TerminalDisplay(80, 25);

            // A blank terminal must start dark, so any lit pixel below is genuinely our text.
            uint[]? blank = display.GetDisplayBuffer();
            Assert.That(blank, Is.Not.Null, "TerminalDisplay must expose a framebuffer.");
            int litBefore = CountLit(blank!);

            Write(display,
                "REQUIRED ROM MISSING\r\n" +
                "machine : Mac IIci\r\n" +
                "slot    : rom\r\n" +
                "searched: RetroCore/Machines/Macintosh/ROMs\r\n");

            uint[]? painted = display.GetDisplayBuffer();
            Assert.That(painted, Is.Not.Null);

            int litAfter = CountLit(painted!);
            TestContext.Out.WriteLine($"lit pixels before={litBefore} after={litAfter}");

            Assert.That(litAfter, Is.GreaterThan(litBefore),
                "Writing text must light pixels — this is what makes an on-screen error message possible.");

            DisplayCapabilities caps = display.Capabilities;
            Assert.That(painted!.Length, Is.EqualTo(caps.Width * caps.Height),
                "Buffer must match reported capabilities so a host can blit it like any framebuffer.");
        }

        /// <summary>Count pixels with any non-zero colour channel.</summary>
        /// <param name="frame">ARGB frame.</param>
        /// <returns>Number of lit pixels.</returns>
        private static int CountLit(uint[] frame)
        {
            int n = 0;
            for (int i = 0; i < frame.Length; i++)
            {
                if ((frame[i] & 0x00FFFFFFu) != 0) n++;
            }
            return n;
        }
    }
}
