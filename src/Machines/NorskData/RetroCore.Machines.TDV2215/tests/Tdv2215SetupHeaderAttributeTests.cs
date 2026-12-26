//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The setup screen's double-width header lines ("T D V 2 2 1 5", "C O N F I G U R A T I O N
    /// M E N U") vanished from the rendered picture once attributes were drawn, while their text is
    /// still in the character RAM. This reads the attribute the firmware gives those cells and the
    /// pixels the renderer produces for them.
    /// </summary>
    [TestFixture]
    public class Tdv2215SetupHeaderAttributeTests
    {
        private static void Chord(TDV2215Machine machine, HostKey key)
        {
            machine.KeyDown(HostKey.LeftAlt);
            machine.KeyDown(key);
            machine.KeyUp(key);
            machine.KeyUp(HostKey.LeftAlt);
        }

        [Test]
        public void HeaderRows_AttributesAndPixels()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            Chord(machine, HostKey.M);
            machine.Run(300_000);
            Chord(machine, HostKey.M);
            machine.Run(6_000_000);

            StringBuilder report = new StringBuilder();
            int[] rows = { 2, 4, 7, 9, 16 };
            for (int r = 0; r < rows.Length; r++)
            {
                int row = rows[r];
                report.Append("row ").Append(row.ToString("D2")).Append(": ");
                for (int col = 0; col < 60; col++)
                {
                    uint address = (uint)(0x6000 + (row << 8) + col);
                    byte ch = machine.Display.ReadCharacter(address);
                    byte attr = machine.Display.ReadAttribute(address);
                    if (ch != 0 && ch != 0x20)
                    {
                        report.Append((char)(ch >= 0x20 && ch < 0x7F ? ch : (byte)'.')).Append('/').Append(attr.ToString("X")).Append(' ');
                    }
                }
                report.Append('\n');
            }
            report.Append("row 02 cells 20..50 (col:char/attr): ");
            for (int col = 20; col <= 50; col++)
            {
                uint address = (uint)(0x6000 + (2 << 8) + col);
                byte ch = machine.Display.ReadCharacter(address);
                byte attr = machine.Display.ReadAttribute(address);
                report.Append(col).Append(':').Append(ch.ToString("X2")).Append('/').Append(attr.ToString("X")).Append(' ');
            }
            report.Append('\n');
            uint[] pixels = machine.Display.GetDisplayBuffer()!;
            for (int r = 0; r < rows.Length; r++)
            {
                int lit = 0;
                for (int y = rows[r] * 14; y < rows[r] * 14 + 14; y++)
                {
                    for (int x = 0; x < TdvDisplay.PixelWidth; x++)
                    {
                        if (pixels[y * TdvDisplay.PixelWidth + x] != TdvDisplay.BackgroundColour) lit++;
                    }
                }
                report.Append("row ").Append(rows[r].ToString("D2")).Append(" lit pixels: ").Append(lit).Append('\n');
            }
            TestContext.Out.WriteLine(report.ToString());
            Assert.That(machine.Display.GetRowText(2), Does.Contain("T D V   2 2 1 5"));

            // The two double-width header rows (attribute 0xE) must be drawn: they vanished once
            // 0xE was read as blink + underline + low intensity.
            int litRow2 = 0;
            int litRow7 = 0;
            for (int y = 0; y < 14; y++)
            {
                for (int x = 0; x < TdvDisplay.PixelWidth; x++)
                {
                    if (pixels[(2 * 14 + y) * TdvDisplay.PixelWidth + x] == TdvDisplay.ForegroundColour) litRow2++;
                    if (pixels[(7 * 14 + y) * TdvDisplay.PixelWidth + x] == TdvDisplay.ForegroundColour) litRow7++;
                }
            }
            Assert.That(litRow2, Is.GreaterThan(100), "the double-width 'T D V 2 2 1 5' header must be drawn at full intensity");
            Assert.That(litRow7, Is.GreaterThan(300), "the double-width 'CONFIGURATION MENU' header must be drawn at full intensity");
        }
    }
}
