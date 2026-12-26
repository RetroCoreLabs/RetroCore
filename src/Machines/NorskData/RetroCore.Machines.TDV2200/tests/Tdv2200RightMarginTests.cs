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
    /// What the TDV 2200/9 S firmware does with characters past the last column, with the factory set-up.
    /// </summary>
    /// <remarks>
    /// Read 18 December 2026 in the U93/U32 listing: after a character is written, 94E3 moves the cursor
    /// right without wrapping; at the margin it reaches 94E7, which returns at once when End of Line Wrap
    /// (5F23) is off, so the cursor stays on the last column and every further character overwrites it.
    /// This is why the first run of Tdv2200GraphicSetsTests (768 page characters with no CR LF) found
    /// FFh in column 79 of row 0: the last character sent was ESC L 5Fh, stored as C0h + 3Fh = FFh.
    /// </remarks>
    [TestFixture]
    public class Tdv2200RightMarginTests
    {
        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.RightMarginTests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
        }

        [Test]
        public void CharactersPastTheLastColumn_OverwriteIt_WhenWrapIsOff()
        {
            byte[] setup = new byte[11];
            Array.Copy(TDV2200Machine.FactoryParameters, setup, 11);
            setup[3] = Tdv2200SpecGenerator.OnlineSetupByte3;
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, s_nvramScratch);
            rig.SendFromHost(new byte[] { 0x19 });
            rig.RunUntilQuiet();
            rig.TakeHostBytes();

            // 79 'A', then 'B' (column 79, the last), then 'C' and 'D' past it.
            byte[] host = new byte[82];
            for (int i = 0; i < 79; i++)
            {
                host[i] = (byte)'A';
            }
            host[79] = (byte)'B';
            host[80] = (byte)'C';
            host[81] = (byte)'D';
            rig.SendFromHost(host);
            rig.RunUntilQuiet();

            Tdv2200ScreenState state = rig.Snapshot();
            TestContext.Out.WriteLine("row 0: " + rig.RowText(0));
            TestContext.Out.WriteLine("row 1: " + rig.RowText(1));
            TestContext.Out.WriteLine("cursor row " + state.CursorRow + " column " + state.CursorColumn);
            Assert.That(state.Characters[78], Is.EqualTo((byte)'A'), "column 78");
            Assert.That(state.Characters[79], Is.EqualTo((byte)'D'), "column 79 holds the last character sent");
            Assert.That(state.Characters[80], Is.Not.EqualTo((byte)'C'), "nothing wrapped to row 1");
        }
    }
}
