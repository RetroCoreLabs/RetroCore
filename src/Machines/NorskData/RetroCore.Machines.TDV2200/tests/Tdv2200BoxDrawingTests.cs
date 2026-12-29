//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using RetroCore.Machines.TdvFamily;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// What the real 9 S firmware does with the box-drawing bytes the nd-120 FPGA terminal was
    /// built around (owner question 2026-12-08). Four cases, each on a freshly booted terminal
    /// whose screen is first erased with EM (19), as the spec generator does:
    /// ESC 6 then 60..6A; SS2 (ESC N) before each of 60..6A; the codes with bit 7 set (E0..EA);
    /// ESC 1 then 60..6A as the plain case.
    /// </summary>
    /// <remarks>
    /// <para>
    /// nd-120 has no byte capture of SCONF: its ESC 6 support (nd-120 commit 33899754,
    /// 31-AUG-2026) was made from what the screen showed (cell 60 drawn as a backtick), and its
    /// testbench sends ESC 6 60 then ESC 1 60. Those are the first and last cases here; the
    /// middle two are the other ways a host can reach character set 2.
    /// </para>
    /// <para>
    /// This test records, it does not judge: the cells of row 0 (character/attribute) go to the
    /// test output and to a .txt beside each picture in screenshots/box-drawing in the package
    /// folder. Explicit: eight boots, about five minutes.
    /// </para>
    /// </remarks>
    [TestFixture]
    [Explicit("eight terminal boots, about five minutes")]
    public class Tdv2200BoxDrawingTests
    {
        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.BoxDrawingTests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
        }

        [Test]
        public void BoxDrawingBytes_DefaultSetup()
        {
            RecordAll(TDV2200Machine.FactoryParameters, "default-sgr");
        }

        [Test]
        public void BoxDrawingBytes_Tdv2115Setup()
        {
            RecordAll(TDV2200Machine.Tdv2115CompatibleParameters, "setup-tdv2115");
        }

        private static void RecordAll(byte[] setup, string setupName)
        {
            byte[] esc6 = new byte[13];
            byte[] ss2 = new byte[33];
            byte[] high = new byte[11];
            byte[] esc1 = new byte[13];
            esc6[0] = 0x1B;
            esc6[1] = 0x36;
            esc1[0] = 0x1B;
            esc1[1] = 0x31;
            for (int i = 0; i < 11; i++)
            {
                esc6[2 + i] = (byte)(0x60 + i);
                esc1[2 + i] = (byte)(0x60 + i);
                high[i] = (byte)(0xE0 + i);
                ss2[3 * i] = 0x1B;
                ss2[(3 * i) + 1] = 0x4E;
                ss2[(3 * i) + 2] = (byte)(0x60 + i);
            }
            StringBuilder all = new StringBuilder();
            all.Append(Record(setup, setupName, "esc6", "ESC 6, 60..6A", esc6));
            all.Append(Record(setup, setupName, "ss2", "ESC N before each of 60..6A", ss2));
            all.Append(Record(setup, setupName, "high", "E0..EA", high));
            all.Append(Record(setup, setupName, "esc1", "ESC 1, 60..6A", esc1));
            TestContext.Out.WriteLine(all.ToString());
        }

        private static string Record(byte[] setup, string setupName, string caseName, string label, byte[] hostBytes)
        {
            byte[] bytes = new byte[11];
            Array.Copy(setup, bytes, 11);
            bytes[3] = Tdv2200SpecGenerator.OnlineSetupByte3; // 21h, as the spec generator and every host-line test boot
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(bytes, s_nvramScratch);
            rig.SendFromHost(new byte[] { 0x19 });
            rig.RunUntilQuiet();
            rig.TakeHostBytes();
            rig.SendFromHost(hostBytes);
            rig.RunUntilQuiet();
            rig.Machine.Run(2_000_000);

            Tdv2200ScreenState state = rig.Snapshot();
            StringBuilder text = new StringBuilder();
            text.Append(setupName).Append(", ").Append(label).Append(" (host bytes ").Append(Convert.ToHexString(hostBytes)).Append(")\n");
            text.Append("row 0 cells 0-15:");
            for (int col = 0; col < 16; col++)
            {
                text.Append(' ').Append(state.Characters[col].ToString("X2")).Append('/').Append(state.Attributes[col].ToString("X2"));
            }
            text.Append("\ncursor row ").Append(state.CursorRow).Append(" column ").Append(state.CursorColumn);
            text.Append(", host replied: '").Append(Convert.ToHexString(rig.TakeHostBytes())).Append("'\n");

            IDisplayChip screen = ((IGraphicsMachine)rig.Machine).Display;
            uint[] frame = screen.GetDisplayBuffer()!;
            string folder = Path.Combine(PackageFolder(), "screenshots", "box-drawing");
            Directory.CreateDirectory(folder);
            string png = Path.Combine(folder, setupName + "-" + caseName + ".png");
            RetroCore.Desktop.Tests.ScreenPng.Write(png, frame, Tdv2200CombinedDisplay.PixelWidth, Tdv2200CombinedDisplay.PixelHeight);
            text.Append("frame: ").Append(Path.GetFileName(png)).Append("\n\n");
            File.WriteAllText(Path.ChangeExtension(png, ".txt"), text.ToString());
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
            Assert.That(frame.Length, Is.GreaterThan(0));
            return text.ToString();
        }

        // This file is src/Machines/NorskData/RetroCore.Machines.TDV2200/tests/Tdv2200BoxDrawingTests.cs.
        private static string PackageFolder([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
            => Path.GetDirectoryName(Path.GetDirectoryName(sourceFile)!)!;
    }
}
