//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// The built-in V1541 RAM disk (device 1) is a KERNAL-implemented virtual drive in the
    /// battery-backed RAM. This exercises it end-to-end from BASIC via the soft-key bar
    /// (F3 = DIRECTORY, F5 = DSAVE"): an empty formatted disk reads back, a saved program appears in
    /// the directory afterwards. The whole path only works once the 65C02 core is conformant (the
    /// V1541 driver leans on decimal-mode and BIT/branch behaviour the prior CPU got wrong).
    /// </summary>
    [TestFixture]
    public class CommodoreLcdV1541Tests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        [Test]
        public void V1541_SaveThenDirectory_ShowsTheFile()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            // Pin the RTC so the boot timing is deterministic (live DateTime.Now jitters the
            // keyboard-scan phase against the paste — see CommodoreLcdScaffoldTests for the detail).
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Basic);

            // Empty disk: DIRECTORY (F3) reports the formatted "VIRTUAL 1541" with 0 blocks used.
            Tap(machine, HostKey.F3);
            machine.Run(6_000_000);
            Assert.That(ScreenContains(machine, "VIRTUAL 1541"), Is.True, "DIRECTORY did not read the V1541.");
            Assert.That(ScreenContains(machine, "0 BLOCKS USED"), Is.True, "Fresh V1541 should be empty.");

            // Save a one-line program to the V1541 via the F5 (DSAVE") soft-key.
            Type(machine, "10 PRINT\"HELLO\"\r");
            Tap(machine, HostKey.F5);          // inserts the DSAVE" token
            Type(machine, "T\r");              // filename + RETURN
            Assert.That(ScreenContains(machine, "ERROR"), Is.False, "DSAVE to the V1541 reported an error.");

            // The directory now lists the saved PRG file — proves the write reached the RAM disk.
            // (Don't assert "0 BLOCKS USED" is gone — the first DIRECTORY's output is still scrolled
            // on screen; the presence of a PRG entry and a "1 BLOCKS USED" line is the real evidence.)
            Tap(machine, HostKey.F3);
            machine.Run(6_000_000);
            Assert.That(ScreenContains(machine, "PRG"), Is.True, "Saved file is not in the V1541 directory.");
        }

        // ── helpers ────────────────────────────────────────────────────────

        private static void Type(CommodoreLcdMachine m, string s)
        {
            for (int i = 0; i < s.Length; i++) m.Keyboard.QueueChar(s[i]);
            for (int t = 0; t < 200 && m.Keyboard.QueuedCount > 0; t++) m.Run(250_000);
            m.Run(4_000_000);
        }

        private static void Tap(CommodoreLcdMachine m, HostKey k)
        {
            m.Keyboard.KeyDown(k);
            m.Run(700_000);
            m.Keyboard.KeyUp(k);
            m.Run(2_000_000);
        }

        private static bool ScreenContains(CommodoreLcdMachine machine, string text)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            for (int r = 0; r < 16; r++)
            {
                System.Text.StringBuilder line = new System.Text.StringBuilder();
                for (int c = 0; c < 80; c++)
                {
                    byte code = (byte)(ram[(scanBase + r * 128 + c) & (ram.Length - 1)] & 0x7F);
                    char ch = code == 0x20 ? ' ' : (code >= 0x01 && code <= 0x1A ? (char)('A' + code - 1) : (code >= 0x30 && code <= 0x3F ? (char)code : (code >= 32 && code < 127 ? (char)code : ' ')));
                    line.Append(ch);
                }
                if (line.ToString().Contains(text)) return true;
            }
            return false;
        }
    }
}
