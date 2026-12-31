//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Shared helpers for the real-ROM integration tests: boot a Model B to the BASIC
    /// prompt, drive the keyboard the way a user would, and read back the MODE 7
    /// screen. Real OS + BASIC ROMs are required; tests that call <see cref="BootToBasic"/>
    /// are IGNORED (not failed) when the ROMs are absent so CI stays green.
    /// </summary>
    internal static class BbcTestHarness
    {
        /// <summary>MODE 7 teletext screen RAM range on the Model B.</summary>
        private const uint Mode7Base = 0x7C00;
        private const uint Mode7End = 0x7FFF;

        // The instructions of one run. Nothing on the screen changes for 15 of them: idle.
        private const int RunCycles = 40_000;
        private const int QuietRuns = 15;

        /// <summary>
        /// Construct a Model B, skip (ignore) the test if the required ROMs are missing,
        /// reset, and run enough frames to reach the BASIC ">" prompt.
        /// </summary>
        /// <returns>The booted machine, or <c>null</c> when the ROMs are absent (the test is ignored).</returns>
        public static BBCMicroMachine? BootToBasic()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms)
            {
                Assert.Ignore("BBC OS 1.20 + BASIC II ROMs not present in the ROMs/ folder — " +
                              "drop the real ROM files in to run the real-ROM gates.");
                return null;
            }

            m.Reset();
            // A deadline of 80 runs for the banner and the prompt.
            for (int frame = 0; frame < 80; frame++)
            {
                m.Run(RunCycles);
                string screen = ScanMode7Text(m);
                int banner = screen.IndexOf("BASIC", System.StringComparison.Ordinal);
                if (banner >= 0 && screen.IndexOf('>', banner) >= 0) break;
            }
            return m;
        }

        /// <summary>
        /// Runs until all queued keys are typed and the screen has then stood still for a while: the
        /// line is carried out and the prompt is back.
        /// </summary>
        /// <param name="m">The machine.</param>
        /// <param name="mostRuns">The deadline, in runs of 40 000 instructions.</param>
        public static void RunUntilQuiet(BBCMicroMachine m, int mostRuns)
        {
            ulong before = 0;
            int still = 0;
            for (int run = 0; run < mostRuns && still < QuietRuns; run++)
            {
                m.Run(RunCycles);
                ulong now = ScreenRamHash(m);
                still = m.Keyboard.QueuedCount == 0 && now == before ? still + 1 : 0;
                before = now;
            }
        }

        /// <summary>Type a line of text followed by RETURN through the real keyboard path and let the OS process it.</summary>
        /// <param name="m">The booted machine.</param>
        /// <param name="line">The text to type (RETURN is appended automatically).</param>
        public static void TypeLine(BBCMicroMachine m, string line)
        {
            IMatrixKeyboardMachine kb = m;
            for (int i = 0; i < line.Length; i++)
                kb.QueueChar(line[i]);
            kb.QueueChar((char)13);   // RETURN — BbcKeyboardMatrix maps char 13 to the RETURN key

            RunUntilQuiet(m, 150);
        }

        // FNV-1a over the RAM that any screen mode can show (MODE 0 starts at 3000 hex).
        private static ulong ScreenRamHash(BBCMicroMachine m)
        {
            const uint LowestScreen = 0x3000;
            ulong hash = 14695981039346656037UL;
            for (uint addr = LowestScreen; addr <= Mode7End; addr++)
            {
                hash = (hash ^ m.Bus.ReadMemory(addr)) * 1099511628211UL;
            }
            return hash;
        }

        /// <summary>Read the MODE 7 screen RAM and map the 7-bit teletext codes to ASCII for scanning.</summary>
        /// <param name="m">The machine to read.</param>
        /// <returns>The screen contents as text (control codes rendered as spaces).</returns>
        public static string ScanMode7Text(BBCMicroMachine m)
        {
            StringBuilder sb = new StringBuilder((int)(Mode7End - Mode7Base + 1));
            for (uint addr = Mode7Base; addr <= Mode7End; addr++)
            {
                byte code = (byte)(m.Bus.ReadMemory(addr) & 0x7F);
                sb.Append(code >= 0x20 ? (char)code : ' ');
            }
            return sb.ToString();
        }
    }
}
