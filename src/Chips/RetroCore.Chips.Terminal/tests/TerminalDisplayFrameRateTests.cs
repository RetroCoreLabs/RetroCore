//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Terminal.Tests
{
    /// <summary>
    /// The terminal reports its live frame rate like every other display chip. Before, its
    /// <see cref="DisplayStatistics.CurrentFPS"/> stayed 0, so the window app's status bar said
    /// "0.0 fps" for a console machine (the S/370) while the screen was being drawn.
    /// </summary>
    [TestFixture]
    public sealed class TerminalDisplayFrameRateTests
    {
        /// <summary>Frames handed out across more than one second give a frame rate above zero.</summary>
        [Test]
        public void Frames_handed_out_give_a_live_frame_rate()
        {
            TerminalDisplay display = new TerminalDisplay(80, 25);
            Assert.That(display.GetDisplayStatistics().CurrentFPS, Is.EqualTo(0.0), "no frame yet");

            // The tracker measures over a one-second window of the wall clock (FrameRateTracker):
            // hand out frames until a window has completed, with a deadline. This polls the real
            // signal; it is not a wait before an assert.
            Stopwatch clock = Stopwatch.StartNew();
            long frames = 0;
            while (display.GetDisplayStatistics().CurrentFPS == 0.0 && clock.ElapsedMilliseconds < 5000)
            {
                display.WriteByte((byte)'A');
                if (display.GetDisplayBuffer() != null) frames++;
                System.Threading.Thread.Sleep(5);
            }

            DisplayStatistics stats = display.GetDisplayStatistics();
            Assert.That(frames, Is.GreaterThan(0), "the terminal handed out frames");
            Assert.That(stats.FrameCount, Is.EqualTo(frames));
            Assert.That(stats.CurrentFPS, Is.GreaterThan(0.0), "a live frame rate after a full second of frames");

            display.Reset();
            Assert.That(display.GetDisplayStatistics().CurrentFPS, Is.EqualTo(0.0), "reset starts the count again");
        }
    }
}
