//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The boot-to-banner regression gate: a real OS 1.20 + BASIC II boot must reach
    /// the MODE 7 sign-on "BBC Computer 32K" with a ">" prompt.
    /// </summary>
    /// <remarks>
    /// This test needs the real (copyrighted) OS and BASIC ROM files, which do NOT
    /// ship in the repo — drop them into the machine's <c>ROMs/</c> folder (resolved
    /// by <see cref="BBCMicroMachine"/>'s <c>[MachineRom]</c> slots). When the ROMs
    /// are absent the test is IGNORED (not failed) so CI stays green; when present it
    /// runs the boot and scans the teletext screen RAM for the banner.
    /// </remarks>
    [TestFixture]
    public class BBCMicroBootTests
    {
        private const uint Mode7Base = 0x7C00;
        private const uint Mode7End = 0x7FFF;

        [TestCase("a", "BBC Computer 16K")]
        [TestCase("b", "BBC Computer 32K")]
        [Timeout(60_000)]
        public void ModelAAndB_Boot_ProducesBannerAndPrompt(string model, string banner)
        {
            BBCMicroMachine m = new BBCMicroMachine(model);
            if (m.HasMissingRequiredRoms)
            {
                Assert.Ignore("BBC OS 1.20 + BASIC II ROMs not present in the ROMs/ folder — " +
                              "drop the real ROM files in to run the boot-banner gate. " +
                              DescribeMissingRoms(m));
                return;
            }

            m.Reset();

            const string Prompt = ">";
            bool sawBanner = false;
            bool sawPrompt = false;

            // Run up to ~50 emulated frames, sampling the MODE 7 screen each frame.
            for (int frame = 0; frame < 50 && !(sawBanner && sawPrompt); frame++)
            {
                m.Run(40_000);   // ~one 50 Hz frame of 2 MHz CPU
                string screen = ScanMode7Text(m);
                if (!sawBanner && screen.Contains(banner)) sawBanner = true;
                if (sawBanner && screen.Contains(Prompt)) sawPrompt = true;
            }

            Assert.That(sawBanner, Is.True, "MODE 7 screen never showed the '" + banner + "' banner");
            Assert.That(sawPrompt, Is.True, "MODE 7 screen never showed the '>' prompt after the banner");
        }

        /// <summary>Read the MODE 7 screen RAM and map the 7-bit teletext codes to ASCII for scanning.</summary>
        private static string ScanMode7Text(BBCMicroMachine m)
        {
            StringBuilder sb = new StringBuilder((int)(Mode7End - Mode7Base + 1));
            for (uint addr = Mode7Base; addr <= Mode7End; addr++)
            {
                byte code = (byte)(m.Bus.ReadMemory(addr) & 0x7F);
                // Displayable teletext codes 0x20-0x7F map straight to ASCII; control
                // codes render as spaces for the purpose of text scanning.
                sb.Append(code >= 0x20 ? (char)code : ' ');
            }
            return sb.ToString();
        }

        private static string DescribeMissingRoms(BBCMicroMachine m)
        {
            StringBuilder sb = new StringBuilder("Missing/required slots: ");
            for (int i = 0; i < m.RomReport.Count; i++)
            {
                var r = m.RomReport[i];
                if (!r.IsSatisfied) sb.Append(r.Slot).Append(' ');
            }
            return sb.ToString();
        }
    }
}
