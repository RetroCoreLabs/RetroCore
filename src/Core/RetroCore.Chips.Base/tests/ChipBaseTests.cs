//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Base.Tests
{
    [TestFixture]
    public class ChipBaseTests
    {
        [Test]
        public void DefaultChipType_MatchesConcreteTypeName()
        {
            TestChip chip = new TestChip("chip-1");
            Assert.That(chip.ChipType, Is.EqualTo(nameof(TestChip)));
        }

        [Test]
        public void IsEnabled_DefaultsToTrue()
        {
            TestChip chip = new TestChip("chip-1");
            Assert.That(chip.IsEnabled, Is.True);
        }

        /// <summary>
        /// Switching a chip off or on is told once, after the switch has changed; setting it to what it is
        /// tells nothing.
        /// </summary>
        [Test]
        public void EnabledChanged_IsRaisedOncePerChange()
        {
            TestChip chip = new TestChip("chip-1");
            string heard = string.Empty;
            chip.EnabledChanged += () => heard += chip.IsEnabled ? "on " : "off ";

            chip.IsEnabled = true;
            chip.IsEnabled = false;
            chip.IsEnabled = false;
            chip.IsEnabled = true;

            Assert.That(heard, Is.EqualTo("off on "));
        }

        [Test]
        public void Reset_CallsDerivedImplementation()
        {
            TestChip chip = new TestChip("chip-1");
            chip.Reset();
            Assert.That(chip.ResetCalls, Is.EqualTo(1));
        }

        [Test]
        public void Tick_DefaultIsNoOp_DoesNotThrow()
        {
            TestChip chip = new TestChip("chip-1");
            // Default ChipBase.Tick is a no-op — just confirm it's safely callable.
            Assert.DoesNotThrow(() => { chip.Tick(); chip.Tick(); });
        }

        [Test]
        public void Name_IsReadableAndSetInCtor()
        {
            TestChip chip = new TestChip("chip-1");
            Assert.That(chip.Name, Is.EqualTo("chip-1"));
        }

        private sealed class TestChip : ChipBase
        {
            public int ResetCalls;

            public TestChip(string name)
            {
                Name = name;
            }

            public override void Reset()
            {
                ResetCalls++;
            }
        }
    }
}
