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
    /// The Model B+ 64K boot-to-banner regression gate: a real B+ MOS + BASIC II boot
    /// must reach the MODE 7 sign-on banner with a ">" prompt, proving the B+ banked
    /// memory (<see cref="BbcBPlusMemory"/>) and the $FE34 shadow decode do not derail
    /// the boot. ROM-gated — IGNORED when the B+ MOS is absent so CI stays green.
    /// </summary>
    [TestFixture]
    public class BbcBPlus64BootTests
    {
        private const uint Mode7Base = 0x7C00;
        private const uint Mode7End = 0x7FFF;

        [Test]
        [Timeout(60_000)]
        public void BPlus64_Boot_ProducesBannerAndPrompt()
        {
            BBCMicroMachine m = new BbcModelBPlus64Machine();
            if (m.HasMissingRequiredRoms)
            {
                Assert.Ignore("BBC B+ MOS (bpos.rom) + BASIC II ROMs not present in the ROMs/ folder — " +
                              "drop the real ROM files in to run the B+ boot-banner gate. " +
                              DescribeMissingRoms(m));
                return;
            }

            m.Reset();

            // The B+ MOS signs on as "Acorn OS 64K" (verified against the real B+ MOS),
            // followed by the filing-system + language banners and the ">" prompt.
            // "Acorn OS" + ">" is the robust late anchor.
            const string Banner = "Acorn OS";
            const string Prompt = ">";
            bool sawBanner = false;
            bool sawPrompt = false;
            string lastScreen = string.Empty;

            for (int frame = 0; frame < 60 && !(sawBanner && sawPrompt); frame++)
            {
                m.Run(40_000);
                lastScreen = ScanMode7Text(m);
                if (!sawBanner && lastScreen.Contains(Banner)) sawBanner = true;
                if (sawBanner && lastScreen.Contains(Prompt)) sawPrompt = true;
            }

            Assert.That(sawBanner, Is.True,
                "MODE 7 screen never showed the 'BBC Computer' banner. Last screen:\n" + Dump(lastScreen));
            Assert.That(sawPrompt, Is.True,
                "MODE 7 screen never showed the '>' prompt after the banner. Last screen:\n" + Dump(lastScreen));
        }

        /// <summary>Read the MODE 7 screen RAM and map the 7-bit teletext codes to ASCII for scanning.</summary>
        private static string ScanMode7Text(BBCMicroMachine m)
        {
            StringBuilder sb = new StringBuilder((int)(Mode7End - Mode7Base + 1));
            for (uint addr = Mode7Base; addr <= Mode7End; addr++)
            {
                byte code = (byte)(m.Bus.ReadMemory(addr) & 0x7F);
                sb.Append(code >= 0x20 ? (char)code : ' ');
            }
            return sb.ToString();
        }

        /// <summary>Render the 40x25 MODE 7 screen as lines so a failure message shows what booted.</summary>
        private static string Dump(string screen)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25 && row * 40 < screen.Length; row++)
            {
                int start = row * 40;
                int len = System.Math.Min(40, screen.Length - start);
                sb.Append('|').Append(screen.Substring(start, len)).Append("|\n");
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
