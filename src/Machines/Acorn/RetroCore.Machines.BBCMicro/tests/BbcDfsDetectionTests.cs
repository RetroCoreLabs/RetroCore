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
    /// Verifies that a real Acorn 1770 DFS 2.24 ROM, dropped into the <c>dfs</c>
    /// slot, is detected and serviced by the OS at boot — the OS paged-ROM type
    /// table records bank 14 as a service ROM and the bank pages in with the
    /// "DFS 2.24" header. ADFS in bank 13 is checked the same way.
    /// </summary>
    /// <remarks>
    /// This is the boot-side counterpart to the hardware-side
    /// <see cref="BbcFloppyTests"/> (which proves the WD1770 reads a real disc).
    /// Together they show the DFS software stack is present and the disc hardware
    /// works; driving a *CAT interactively additionally needs the keyboard-input
    /// path, which is not yet complete. The test auto-ignores when the ROMs are
    /// absent so CI stays green.
    /// </remarks>
    [TestFixture]
    public class BbcDfsDetectionTests
    {
        // The BBC OS stores one ROM-type byte per sideways bank at $02A1..$02B0.
        private const uint RomTypeTable = 0x02A1;
        private const uint Romsel = 0xFE30;

        [Test]
        [Timeout(60_000)]
        public void Boot_Dfs224_IsDetectedAsServiceRom()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }

            // The dfs slot is optional — only assert when a DFS ROM is actually present.
            if (!IsSlotSatisfied(m, "dfs")) { Assert.Ignore("No DFS ROM in the dfs slot"); return; }

            m.Reset();
            for (int frame = 0; frame < 60; frame++) m.Run(40_000);

            // Bank 14 (DFS) must be flagged in the OS ROM-type table (non-zero = present).
            byte dfsType = m.Bus.ReadMemory(RomTypeTable + 14);
            Assert.That(dfsType, Is.Not.EqualTo(0), "OS ROM-scan did not record a ROM in bank 14 (DFS)");
            Assert.That(dfsType & 0x80, Is.Not.EqualTo(0), "bank 14 ROM-type byte should have the service-entry bit set");

            // Page in bank 14 and confirm it really is an Acorn 1770 DFS 2.x.
            m.Bus.WriteMemory(Romsel, 14);
            Assert.That(ReadRomTitle(m), Does.Contain("DFS 2."), "bank 14 header is not an Acorn DFS 2.x");
        }

        [Test]
        [Timeout(60_000)]
        public void Boot_Adfs_IsDetectedAsServiceRom()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }
            if (!IsSlotSatisfied(m, "adfs")) { Assert.Ignore("No ADFS ROM in the adfs slot"); return; }

            m.Reset();
            for (int frame = 0; frame < 60; frame++) m.Run(40_000);

            byte adfsType = m.Bus.ReadMemory(RomTypeTable + 13);
            Assert.That(adfsType, Is.Not.EqualTo(0), "OS ROM-scan did not record a ROM in bank 13 (ADFS)");

            m.Bus.WriteMemory(Romsel, 13);
            Assert.That(ReadRomTitle(m), Does.Contain("ADFS"), "bank 13 header is not ADFS");
        }

        private static bool IsSlotSatisfied(BBCMicroMachine m, string slot)
        {
            for (int i = 0; i < m.RomReport.Count; i++)
            {
                var r = m.RomReport[i];
                if (string.Equals(r.Slot, slot, System.StringComparison.OrdinalIgnoreCase))
                    return r.IsSatisfied;
            }
            return false;
        }

        /// <summary>Read the sideways-ROM title string (from $8009 up to the first control byte).</summary>
        private static string ReadRomTitle(BBCMicroMachine m)
        {
            StringBuilder sb = new StringBuilder();
            for (uint a = 0x8009; a < 0x8030; a++)
            {
                byte c = (byte)(m.Bus.ReadMemory(a) & 0x7F);
                sb.Append(c >= 0x20 ? (char)c : ' ');
            }
            return sb.ToString();
        }
    }
}
