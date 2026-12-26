//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The margin bell of the TDV 2200/9 S, measured on the real firmware for RetroTerm and ndterm
    /// (RetroTerm PLAN item T-B1d, 23 December 2026). The firmware notes (9542) say it rings when the
    /// cursor column equals 48h after a character; the TDV 2115 manual says "enters position 72".
    /// </summary>
    [TestFixture]
    public class Tdv2200MarginBellTests
    {
        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.MarginBellTests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
        }

        [Test]
        public void MarginBell_RingsOnThe72ndCharacter_AndCsi54hTurnsItOff()
        {
            byte[] setup = new byte[11];
            Array.Copy(TDV2200Machine.FactoryParameters, setup, 11);
            setup[3] = Tdv2200SpecGenerator.OnlineSetupByte3;
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, s_nvramScratch);
            rig.SendFromHost(new byte[] { 0x19 });
            rig.RunUntilQuiet();
            rig.TakeHostBytes();

            int bells = 0;
            rig.Machine.Keyboard.OnBell += () => bells++;

            var rangAt = new System.Text.StringBuilder();
            for (int n = 1; n <= 80; n++)
            {
                int before = bells;
                rig.SendFromHost(new byte[] { (byte)'a' });
                rig.RunUntilQuiet();
                if (bells != before)
                {
                    Tdv2200ScreenState s = rig.Snapshot();
                    rangAt.Append("char " + n + " (cursor column " + s.CursorColumn + ") ");
                }
            }

            TestContext.Out.WriteLine("bell after: " + rangAt);
            Assert.That(rangAt.ToString(), Is.EqualTo("char 72 (cursor column 72) "), "factory set-up: one ring, on the 72nd character");
            int beforeBel = bells;
            rig.SendFromHost(new byte[] { 0x07 });
            rig.RunUntilQuiet();
            TestContext.Out.WriteLine("BEL rings: " + (bells - beforeBel));
            Assert.That(bells - beforeBel, Is.EqualTo(1), "BEL rings once");
            var results = new string[2];
            // Mode 54, the Margin Bell set-up: CSI 54 h, then CSI 54 l (Extended Control on first).
            string[] modes = { "\u001b[66h\u001b[54h", "\u001b[54l" };
            for (int m = 0; m < modes.Length; m++)
            {
                rig.SendFromHost(System.Text.Encoding.ASCII.GetBytes(modes[m] + "\r\n"));
                rig.RunUntilQuiet();
                int start = bells;
                var at = new System.Text.StringBuilder();
                for (int n = 1; n <= 80; n++)
                {
                    int before = bells;
                    rig.SendFromHost(new byte[] { (byte)'b' });
                    rig.RunUntilQuiet();
                    if (bells != before) at.Append(n).Append(' ');
                }

                TestContext.Out.WriteLine("bell after " + modes[m].Replace("\u001b", "ESC") + ": " + at + "(total " + (bells - start) + ")");
                results[m] = at.ToString();
            }

            Assert.That(results[0], Is.EqualTo(""), "CSI 54 h: the margin bell is off");
            Assert.That(results[1], Is.EqualTo("72 "), "CSI 54 l: on again, the 72nd character");
        }
    }
}
