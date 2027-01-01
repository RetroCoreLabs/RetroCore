//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// NOT DOCUMENTED: the chip with 65 clocks as it behaves here today. [B] (see <see cref="Vic2Bench"/>) says that the clock
    /// numbers of its rules for the counters and the sprites hold for the 6569, and gives none for the 6567. These tests
    /// take the same clocks for the counters and one clock later for the DMA and display checks of the sprites. A
    /// measurement on a real 6567R8 counts more than any test in this fixture.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2LongLineUndocumentedTodayTests
    {
        /// <summary>
        /// The bad line condition comes in clock 1 to 54; VC and RC are set in clock 14.
        /// </summary>
        /// <param name="byDen">
        /// DEN and not YSCROLL.
        /// </param>
        [Test]
        public void ConditionComes_InAnyClockOfAnIdleLine([Values] bool byDen)
        {
            Assert.That(Vic2BadLineTests.ConditionComes(new Vic2Bench(true), byDen), Is.Empty);
        }

        /// <summary>
        /// The bad line condition goes before clock 14; RC steps in clock 58.
        /// </summary>
        [Test]
        public void ConditionGoes_BeforeClock14_SkipsTheRow()
        {
            Assert.That(Vic2BadLineTests.ConditionGoesEarly(new Vic2Bench(true)), Is.Empty);
        }

        /// <summary>
        /// The DMA of the sprites is looked at in clocks 56 and 57.
        /// </summary>
        /// <param name="byY">
        /// By the Y register and not by $D015.
        /// </param>
        /// <param name="on">
        /// Switched on and not off.
        /// </param>
        [Test]
        public void SpriteSwitched_InAnyClock([Values] bool byY, [Values] bool on)
        {
            Assert.That(Vic2SpriteTests.SwitchDiffers(SpriteBench(), byY, on, 56), Is.Empty);
        }

        /// <summary>
        /// The display of the sprites is switched on in clock 59.
        /// </summary>
        [Test]
        public void SpriteMovedBetweenDmaAndDisplay_IsShownLater()
        {
            Vic2Bench bench = SpriteBench();
            Assert.That(Vic2SpriteTests.MovedBeforeDisplayDiffers(bench, 59), Is.Empty);
        }

        /// <summary>
        /// The Y expansion bit taken off in clock 15 gives the mixture of the counters.
        /// </summary>
        [Test]
        public void ExpansionTakenOff_InAnyClock()
        {
            Assert.That(Vic2SpriteTests.ExpansionOffDiffers(SpriteBench()), Is.Empty);
        }

        /// <summary>
        /// The mixture for every value of the counter.
        /// </summary>
        /// <param name="sprite">
        /// A sprite read behind the picture, and one read before it.
        /// </param>
        [Test]
        public void Mixture_ForEveryValueOfTheCounter([Values(0, 5)] int sprite)
        {
            Assert.That(Vic2SpriteTests.MixtureDiffers(SpriteBench(), sprite), Is.Empty);
        }

        private static Vic2Bench SpriteBench()
        {
            return Vic2SpriteTests.NewBench(true);
        }
    }
}
