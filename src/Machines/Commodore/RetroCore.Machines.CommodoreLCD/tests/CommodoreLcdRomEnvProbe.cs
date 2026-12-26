//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: after boot, reports ROM_ENV_A ($0204) — the bitmask of ROM areas where SCAN_ROMS
    /// found the "Commodore LCD" magic. $FF = all 8 16K areas detected (4 EPROMs incl. BASIC in U103).
    /// If only the KERNAL halves are set, the MMU's $FF00 KERN-window paging is wrong.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdRomEnvProbe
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
        [Explicit("Diagnostic — reports ROM_ENV_A after boot.")]
        public void Probe_RomEnvAfterBoot()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(12_000_000);

            byte env = machine.Mmu.Ram[0x0204];
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"\nROM_ENV_A($0204)=${env:X2}  (bit set = magic found in that 16K area)\n");
            // Bit order matches ROM_START_KERN_W_OFFSETS: 0=$20000(u105) ..7=$3C000(u102).
            sb.Append($"  $0200=${machine.Mmu.Ram[0x0200]:X2} $0201=${machine.Mmu.Ram[0x0201]:X2} $0202=${machine.Mmu.Ram[0x0202]:X2} $0203=${machine.Mmu.Ram[0x0203]:X2}\n");

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }
    }
}
