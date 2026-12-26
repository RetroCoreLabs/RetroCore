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
    /// The Master 128 boot-to-banner regression gate: a real MOS 3.20 + BASIC IV boot
    /// must reach the MODE 7 "Acorn MOS" sign-on with a ">" prompt. This exercises the
    /// CMOS 65C02, the full Master ROM set at the correct banks, the Master memory map
    /// (shadow + Hazel), the ACCCON read-back (the MOS clears RAM with a TRB $FE34
    /// read-modify-write), and the HD146818 CMOS/RTC read (default language / mode).
    /// ROM-gated — IGNORED when the Master ROMs are absent so CI stays green.
    /// </summary>
    [TestFixture]
    public class BbcMaster128BootTests
    {
        private const uint Mode7Base = 0x7C00;
        private const uint Mode7End = 0x7FFF;

        [Test]
        [Timeout(90_000)]
        public void Master128_Boot_ProducesAcornMosBannerAndPrompt()
        {
            BBCMicroMachine m = new BbcMaster128Machine();
            if (m.HasMissingRequiredRoms)
            {
                Assert.Ignore("BBC Master MOS 3.20 (mos320_master.rom) + BASIC IV ROMs not present — " +
                              "drop them in to run the Master boot-banner gate.");
                return;
            }

            m.Reset();

            // The Master 128 signs on as "Acorn MOS" then the filing system + language
            // banners and the ">" prompt. The Master boot does a full RAM clear + CMOS
            // read, so it needs more frames than the Model B / B+.
            const string Banner = "Acorn MOS";
            const string Prompt = ">";
            bool sawBanner = false;
            bool sawPrompt = false;

            for (int frame = 0; frame < 500 && !(sawBanner && sawPrompt); frame++)
            {
                m.Run(40_000);
                string screen = ScanMode7Text(m);
                if (!sawBanner && screen.Contains(Banner)) sawBanner = true;
                if (sawBanner && screen.Contains(Prompt)) sawPrompt = true;
            }

            Assert.That(sawBanner, Is.True, "Master MODE 7 screen never showed the 'Acorn MOS' banner");
            Assert.That(sawPrompt, Is.True, "Master MODE 7 screen never showed the '>' prompt after the banner");
        }

        /// <summary>Read the Master's MODE 7 screen RAM (shadow-aware) and map the teletext codes to ASCII.</summary>
        private static string ScanMode7Text(BBCMicroMachine m)
        {
            BbcMasterMemory mem = ((BbcMaster128Machine)m).MasterMemory!;
            StringBuilder sb = new StringBuilder((int)(Mode7End - Mode7Base + 1));
            for (uint addr = Mode7Base; addr <= Mode7End; addr++)
            {
                byte code = (byte)(mem.ReadDisplayByte(addr) & 0x7F);
                sb.Append(code >= 0x20 ? (char)code : ' ');
            }
            return sb.ToString();
        }
    }
}
