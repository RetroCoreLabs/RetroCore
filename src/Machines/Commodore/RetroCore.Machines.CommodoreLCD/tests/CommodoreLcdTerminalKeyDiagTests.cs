//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

using RetroCore.Abstractions.Input;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: whether TERMINAL sees a function key at all, and how long it must be held.
    /// </summary>
    /// <remarks>
    /// <para><b>What is already established</b></para>
    /// A tap on TERMINAL's soft-key bar changes nothing, while the same tap in BASIC works — see
    /// <see cref="CommodoreLcdTerminalSoftKeyDiagTests"/>. The bar is on the same text row in both,
    /// and the tap reaches the machine, so the difference is in what the key does once pressed.
    ///
    /// <para><b>What this separates</b></para>
    /// Two possibilities remain, and they need different fixes:
    ///  - the KERNAL never decodes the key, so nothing was ever pressed as far as the ROM knows.
    ///  - the KERNAL decodes it but TERMINAL is somewhere that ignores it.
    /// Watching the KERNAL's decoded-key byte at <c>$041D</c> tells the two apart. The hold length
    /// is swept as well, because the tap uses a fixed one that was tuned against BASIC.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdTerminalKeyDiagTests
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

        /// <summary>
        /// The KERNAL's decoded-key byte, as used by the cold-init dispatcher.
        /// </summary>
        private const uint DecodedKeyAddress = 0x041D;

        /// <summary>
        /// Reads one byte of the machine's RAM.
        /// </summary>
        /// <param name="machine">
        /// The machine to read.
        /// </param>
        /// <param name="address">
        /// The RAM address.
        /// </param>
        /// <returns>
        /// The byte at that address.
        /// </returns>
        private static byte Peek(CommodoreLcdMachine machine, uint address)
        {
            byte[] ram = machine.Mmu.Ram;
            return ram[address & ((uint)ram.Length - 1)];
        }

        /// <summary>
        /// Reads a text row out of screen RAM, honouring the scroll registers.
        /// </summary>
        /// <param name="machine">
        /// The machine to read.
        /// </param>
        /// <param name="row">
        /// The text row, zero at the top.
        /// </param>
        /// <returns>
        /// The row as readable text.
        /// </returns>
        private static string ReadRow(CommodoreLcdMachine machine, int row)
        {
            byte[] ram = machine.Mmu.Ram;
            int mask = ram.Length - 1;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);

            StringBuilder text = new StringBuilder(80);
            for (int col = 0; col < 80; col++)
            {
                byte code = (byte)(ram[(scanBase + row * 128 + col) & mask] & 0x7F);
                char ch;
                if (code == 0x20) ch = ' ';
                else if (code >= 1 && code <= 26) ch = (char)('A' + code - 1);
                else if (code >= 0x30 && code < 0x7F) ch = (char)code;
                else ch = '.';
                text.Append(ch);
            }
            return text.ToString();
        }

        /// <summary>
        /// Presses each function key in TERMINAL and reports the decoded key byte and the screen.
        /// </summary>
        /// <remarks>
        /// The key goes in through the machine's own keyboard, not the tap, so this measures the
        /// key path with the pointer taken out of the picture entirely.
        /// </remarks>
        [Test]
        [Explicit("Diagnostic — presses F1..F8 in TERMINAL and reports what the KERNAL decoded.")]
        public void Terminal_PressingEachFunctionKey_ReportsDecodedByte()
        {
            HostKey[] keys =
            {
                HostKey.F1, HostKey.F2, HostKey.F3, HostKey.F4,
                HostKey.F5, HostKey.F6, HostKey.F7, HostKey.F8,
            };

            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine);

            for (int i = 0; i < keys.Length; i++)
            {
                CommodoreLcdMachine machine = new CommodoreLcdMachine();
                machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
                machine.BootToApp(CommodoreLcdApp.Terminal);

                string barBefore = ReadRow(machine, 15);
                byte keyBefore = Peek(machine, DecodedKeyAddress);

                machine.Keyboard.KeyDown(keys[i]);
                machine.Run(2_000_000);
                byte keyHeld = Peek(machine, DecodedKeyAddress);
                machine.Keyboard.KeyUp(keys[i]);
                machine.Run(8_000_000);

                string barAfter = ReadRow(machine, 15);
                byte keyAfter = Peek(machine, DecodedKeyAddress);

                report.Append(keys[i].ToString())
                      .Append("  $041D before=").Append(keyBefore.ToString("X2"))
                      .Append(" held=").Append(keyHeld.ToString("X2"))
                      .Append(" after=").Append(keyAfter.ToString("X2"))
                      .Append(barBefore == barAfter ? "  BAR UNCHANGED" : "  BAR CHANGED")
                      .Append(Environment.NewLine)
                      .Append("      bar |").Append(barAfter).Append('|')
                      .Append(Environment.NewLine)
                      .Append("      row0 |").Append(ReadRow(machine, 0)).Append('|')
                      .Append(Environment.NewLine);
            }

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }

        /// <summary>
        /// Presses F3 in BASIC the same way, as the known-good comparison.
        /// </summary>
        /// <remarks>
        /// BASIC's F3 is DIRECTORY, which visibly changes the screen. Running the identical code
        /// against a screen that is known to respond proves the probe itself works — without that,
        /// a silent TERMINAL and a broken probe look exactly the same.
        /// </remarks>
        [Test]
        [Explicit("Diagnostic — the known-good comparison: F3 (DIRECTORY) in BASIC.")]
        public void Basic_PressingF3_ReportsDecodedByte()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Basic);

            byte keyBefore = Peek(machine, DecodedKeyAddress);
            machine.Keyboard.KeyDown(HostKey.F3);
            machine.Run(2_000_000);
            byte keyHeld = Peek(machine, DecodedKeyAddress);
            machine.Keyboard.KeyUp(HostKey.F3);
            machine.Run(8_000_000);

            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine)
                  .Append("BASIC F3  $041D before=").Append(keyBefore.ToString("X2"))
                  .Append(" held=").Append(keyHeld.ToString("X2"))
                  .Append(" after=").Append(Peek(machine, DecodedKeyAddress).ToString("X2"))
                  .Append(Environment.NewLine);

            for (int row = 0; row < 6; row++)
            {
                report.Append("      row").Append(row).Append(" |")
                      .Append(ReadRow(machine, row)).Append('|').Append(Environment.NewLine);
            }

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }
    }
}
