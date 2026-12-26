//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Drives a machine the way the host does, so queued click work can play out.
    /// </summary>
    /// <remarks>
    /// <para><b>Why tests need this</b></para>
    /// A click on the LCD no longer does its work on the spot. It used to: tapping an application
    /// name ran a 28-million-instruction relaunch inside the click, which took about 24 seconds on
    /// the emulation thread while the host held the engine lock — and the host's watchdog stops a
    /// machine that stays in one tick for 2000 ms, which is what produced "Machine stopped: it
    /// stopped responding" on 11 September 2026.
    ///
    /// <para>So a click now QUEUES the work and the machine plays it out a frame at a time. The
    /// host does that automatically, sixty times a second. A test has to do the same, and this is
    /// that: run frame-sized budgets until the queued work is finished.</para>
    /// </remarks>
    internal static class CommodoreLcdPump
    {
        /// <summary>One frame's instruction budget at 60 fps, as the host uses.</summary>
        private const int FrameBudget = 16_666;

        /// <summary>
        /// Most frames to run before giving up, so a test fails rather than hangs.
        /// </summary>
        /// <remarks>
        /// A full application relaunch is 28 million instructions, about 1700 frames. This allows
        /// well over double that.
        /// </remarks>
        private const int MaxFrames = 6000;

        /// <summary>
        /// Runs the machine until every queued click action has finished.
        /// </summary>
        /// <param name="machine">
        /// The machine to drive.
        /// </param>
        /// <param name="extraFrames">
        /// Extra frames to run once the queue is empty, letting the application settle.
        /// </param>
        public static void SettleAfterClick(CommodoreLcdMachine machine, int extraFrames = 60)
        {
            int frames = 0;
            while ((machine.AppLaunchPending || machine.KeyTapsPending) && frames < MaxFrames)
            {
                machine.Run(FrameBudget);
                frames++;
            }

            for (int i = 0; i < extraFrames; i++)
            {
                machine.Run(FrameBudget);
            }
        }
    }
}
