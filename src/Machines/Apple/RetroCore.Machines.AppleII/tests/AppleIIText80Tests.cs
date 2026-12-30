//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// PR#3 on the models with an 80-column card in the auxiliary slot: the firmware in the machine's
    /// own ROM switches to 80 columns, and programs write and draw in 80-column modes.
    /// </summary>
    [TestFixture]
    public class AppleIIText80Tests
    {
        private static readonly Type[] Models =
        {
            typeof(AppleIIeMachine), typeof(AppleIIeEnhancedMachine), typeof(AppleIICloneMachine),
        };

        [TestCaseSource(nameof(Models))]
        public void Pr3_ShowsEightyColumns(Type model)
        {
            AppleIIMachine machine = AppleIIBasic.Start(model);
            AppleIIBasic.Type(machine, "PR#3\r");
            AppleIIBasic.Type(machine, "10 FOR I=1 TO 70:PRINT CHR$(64+I-26*INT((I-1)/26));:NEXT\rRUN\r");

            string[] screen = machine.ReadScreenText();
            string all = string.Join("\n", screen);
            Assert.That(screen[0].Length, Is.EqualTo(80), all);
            Assert.That(all, Does.Contain("ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEFGHIJKLMNOPQRSTUVWXYZABCDEFGHIJKLMNOPQR"));
            machine.Video.RenderFrame();
            Assert.That(machine.Video.GetDisplayStatistics().VideoMode, Is.EqualTo("80x24 text"));
        }

        /// <summary>
        /// Double high resolution from BASIC: 80 columns, high resolution and $C05E, the auxiliary half
        /// of the picture written with 80STORE and PAGE2. The bytes are the orange of Table 2-8.
        /// </summary>
        [TestCaseSource(nameof(Models))]
        public void DoubleHighRes_FromBasic(Type model)
        {
            AppleIIMachine machine = AppleIIBasic.Start(model);
            AppleIIBasic.Type(machine, "PR#3\r");
            AppleIIBasic.Type(machine,
                "10 HGR:POKE 49165,0:POKE 49153,0:POKE 49246,0\r"
                + "20 POKE 49237,0:FOR X=8192 TO 8230 STEP 2:POKE X,76:POKE X+1,51:NEXT\r"
                + "30 POKE 49236,0:FOR X=8192 TO 8230 STEP 2:POKE X,25:POKE X+1,102:NEXT\rRUN\r");

            machine.Video.RenderFrame();
            uint[] picture = machine.Video.GetDisplayBuffer()!;
            Assert.That(machine.Video.GetDisplayStatistics().VideoMode, Is.EqualTo("560x192 DHGR"));
            for (int x = 4; x < 556; x++) Assert.That(picture[x], Is.EqualTo(0xFFFF6600), "dot " + x);
        }
    }
}
