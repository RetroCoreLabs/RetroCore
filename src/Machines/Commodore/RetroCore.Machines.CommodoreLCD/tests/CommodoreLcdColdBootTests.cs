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
    /// Cold-boot landing: a fresh machine (exactly what the UI does — parameterless ctor then run)
    /// must establish and auto-start the COMMAND/TSHELL "BUILT IN APPLICATIONS" picker, NOT fall to the
    /// hidden recovery monitor. This locks in the 65C02 <c>BIT #immediate</c> ($89) fix: that opcode
    /// previously ran as a NOP, leaving a stale Z flag that derailed the KERNAL's app dispatcher
    /// (<c>bit #$01</c> at $8477) so the auto-start app never launched and the boot fell to the monitor.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdColdBootTests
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
        public void ColdBoot_ReachesTheBuiltInApplicationsPicker()
        {
            // No BootToApp, no force-format — just construct and run, like the Avalonia/SDL hosts.
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(30_000_000);

            Assert.That(ScreenContains(machine, "BUILT IN APPLICATIONS"), Is.True,
                "Cold boot did not reach the OS app picker — regressed to the recovery monitor (check 65C02 BIT #imm).");
            // The picker lists the built-in apps it can launch.
            Assert.That(ScreenContains(machine, "BASIC"), Is.True, "Picker did not list the BASIC app.");
            Assert.That(ScreenContains(machine, "TERMINAL"), Is.True, "Picker did not list the TERMINAL app.");
        }

        // True when the decoded visible screen contains the given uppercase text on any row.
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
