//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>
    /// Behaviour tests for the DisplayChipBase scaffolding — framebuffer
    /// handoff, HasNewFrame latch, VSync / HSync event routing, active-state
    /// toggle.
    /// </summary>
    [TestFixture]
    public class DisplayChipBaseTests
    {
        [Test]
        public void GetDisplayBuffer_ReturnsBackingStore()
        {
            uint[] fb = new uint[] { 0xFF112233, 0xFF445566 };
            FakeDisplayChip chip = new FakeDisplayChip(fb);
            Assert.That(chip.GetDisplayBuffer(), Is.SameAs(fb));
        }

        [Test]
        public void HasNewFrame_IsLatched_ClearsOnRead()
        {
            FakeDisplayChip chip = new FakeDisplayChip(new uint[] { 0 });
            chip.HasFrame(true);
            Assert.That(chip.HasNewFrame, Is.True);
            Assert.That(chip.HasNewFrame, Is.False, "Second read returns false — the flag auto-clears.");
        }

        /// <summary>
        /// Setting the new-frame flag tells the host that a picture is finished; taking it back does not.
        /// </summary>
        [Test]
        public void HasFrame_RaisesPictureDone()
        {
            FakeDisplayChip chip = new FakeDisplayChip(new uint[] { 0 });
            IDisplayChip display = chip;
            int pictures = 0;
            display.PictureDone += () => pictures++;

            chip.HasFrame(true);
            chip.HasFrame(false);

            Assert.That(pictures, Is.EqualTo(1));
        }

        [Test]
        public void VSync_FiresEventWithAssertedFlag()
        {
            FakeDisplayChip chip = new FakeDisplayChip(new uint[] { 0 });
            int vsyncRising = 0;
            int vsyncFalling = 0;
            chip.OnVsync += active => { if (active) vsyncRising++; else vsyncFalling++; };

            chip.VSync(true);
            chip.VSync(false);

            Assert.That(vsyncRising, Is.EqualTo(1));
            Assert.That(vsyncFalling, Is.EqualTo(1));
        }

        [Test]
        public void SetActive_TogglesCapabilityFlag()
        {
            FakeDisplayChip chip = new FakeDisplayChip(new uint[] { 0 });
            chip.SetActive(true);
            Assert.That(chip.Capabilities.IsActive, Is.True);
            chip.SetActive(false);
            Assert.That(chip.Capabilities.IsActive, Is.False);
        }

        [Test]
        public void IsMappedAddress_UsesMemoryBaseRange()
        {
            FakeDisplayChip chip = new FakeDisplayChip(new uint[] { 0 });
            // Fake chip maps 0x0000..0x000F (16 bytes — see ctor).
            Assert.That(chip.IsMappedAddress(0x0000), Is.True);
            Assert.That(chip.IsMappedAddress(0x000F), Is.True);
            Assert.That(chip.IsMappedAddress(0x0010), Is.False);
        }

        // ── Concrete subclass to exercise the base ─────────────────────────
        private sealed class FakeDisplayChip : DisplayChipBase
        {
            private readonly byte[] _vram = new byte[16];

            public FakeDisplayChip(uint[] framebuffer) : base(startAddress: 0, length: 16, name: "Fake")
            {
                Framebuffer = framebuffer;
            }

            public override byte Read(uint address) => _vram[address - StartAddress];
            public override byte PeekByte(uint address) => _vram[address - StartAddress];
            public override void Write(uint address, byte value) => _vram[address - StartAddress] = value;
            public override void Reset() => ResetVideoChip();
        }
    }
}
