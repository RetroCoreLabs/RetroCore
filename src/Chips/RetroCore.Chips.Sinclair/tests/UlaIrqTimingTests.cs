//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sinclair.Tests
{
    [TestFixture]
    public class UlaIrqTimingTests
    {
        [Test]
        public void FortyEightK_FiresOneInterruptPerFrame()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            int irqs = 0;
            ula.OnInterruptRaised += () => irqs++;

            for (int t = 0; t < UlaConstants.TStatesPerFrame48K; t++) ula.Tick();
            Assert.That(irqs, Is.EqualTo(1), "exactly one IM 1 interrupt per 69888 T-states");

            for (int t = 0; t < UlaConstants.TStatesPerFrame48K; t++) ula.Tick();
            Assert.That(irqs, Is.EqualTo(2), "second frame -> second interrupt");
        }

        /// <summary>
        /// The interrupt request ends 32 T-states after it began, once in each frame.
        /// </summary>
        [Test]
        public void TheInterruptRequestLasts32TStates()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            int tick = 0;
            int began = -1;
            int ended = -1;
            int ends = 0;
            ula.OnInterruptRaised += () => began = tick;
            ula.OnInterruptEnded += () => { ended = tick; ends++; };

            for (tick = 1; tick <= UlaConstants.TStatesPerFrame48K + 100; tick++) ula.Tick();

            Assert.That(began, Is.EqualTo(UlaConstants.TStatesPerFrame48K));
            Assert.That(ended - began, Is.EqualTo(32));
            Assert.That(ends, Is.EqualTo(1));
        }

        [Test]
        public void OneHundredTwentyEightK_UsesLongerFrame()
        {
            Ula ula = new Ula(UlaVariant.Ula128K);
            Assert.That(ula.TStatesPerFrame, Is.EqualTo(70908));

            int irqs = 0;
            ula.OnInterruptRaised += () => irqs++;
            for (int t = 0; t < UlaConstants.TStatesPerFrame128K; t++) ula.Tick();
            Assert.That(irqs, Is.EqualTo(1));
        }

        [Test]
        public void Vsync_FiresOncePerFrame()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            int vsyncs = 0;
            ula.OnVsync += active => { if (active) vsyncs++; };

            for (int t = 0; t < UlaConstants.TStatesPerFrame48K; t++) ula.Tick();
            Assert.That(vsyncs, Is.EqualTo(1));
            Assert.That(ula.HasNewFrame, Is.True, "frame latch set; reading clears it");
            Assert.That(ula.HasNewFrame, Is.False);
        }

        [Test]
        public void FlashState_TogglesEverySixteenFrames()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            bool initial = ula.FlashState;

            // 15 frames: still initial phase.
            for (int f = 0; f < 15; f++)
                for (int t = 0; t < UlaConstants.TStatesPerFrame48K; t++) ula.Tick();
            Assert.That(ula.FlashState, Is.EqualTo(initial));

            // 16th frame flips it.
            for (int t = 0; t < UlaConstants.TStatesPerFrame48K; t++) ula.Tick();
            Assert.That(ula.FlashState, Is.EqualTo(!initial));
        }
    }
}
