//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Apple.Video;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Behavioural tests for the classic Macintosh BW (1-bit) video chip.
    ///
    /// The chip is a thin framebuffer-fetch unit — it has no MMIO register
    /// window on the Mac 128K / 512K / Plus / SE. The video base address is
    /// toggled by the VIA's PA6 line via <see cref="MacVDC.SetVideoBaseAddress"/>,
    /// and pixel bytes are fetched from main RAM through the host-supplied
    /// <see cref="MacVideoRamRead"/> callback.
    ///
    /// Pixel polarity is intentionally preserved from the legacy chip:
    /// bit = 1 → black (0xFF000000), bit = 0 → white (0xFFFFFFFF).
    /// </summary>
    [TestFixture]
    public class MacVDCTests
    {
        private const uint Black = 0xFF000000;
        private const uint White = 0xFFFFFFFF;

        private static MacVDC NewChip()
        {
            MacVDC chip = new MacVDC("mac-video-test");
            chip.Reset();
            return chip;
        }

        // ── Geometry / metadata ───────────────────────────────────────────

        [Test]
        public void Geometry_Width_Is_512()
        {
            Assert.That(MacVDC.ScreenWidth, Is.EqualTo(512));
        }

        [Test]
        public void Geometry_Height_Is_342()
        {
            Assert.That(MacVDC.ScreenHeight, Is.EqualTo(342));
        }

        [Test]
        public void Geometry_BitsPerPixel_Is_1()
        {
            Assert.That(MacVDC.ScreenBitsPerPixel, Is.EqualTo(1));
        }

        [Test]
        public void FramebufferSize_Is_21888_Bytes()
        {
            int sizeInBytes = (MacVDC.ScreenWidth * MacVDC.ScreenHeight) / 8;
            Assert.That(sizeInBytes, Is.EqualTo(21888));
        }

        [Test]
        public void DefaultVideoBaseAddress_Matches_Mac128K_MainBuffer()
        {
            Assert.That(MacVDC.DefaultVideoBaseAddress, Is.EqualTo(0x1A700u));
        }

        [Test]
        public void AlternateVideoBaseAddress_Matches_Mac128K_AltBuffer()
        {
            Assert.That(MacVDC.AlternateVideoBaseAddress, Is.EqualTo(0x12700u));
        }

        [Test]
        public void Capabilities_Reports_Mono_512x342()
        {
            MacVDC chip = NewChip();
            Assert.That(chip.Capabilities.Width, Is.EqualTo(512));
            Assert.That(chip.Capabilities.Height, Is.EqualTo(342));
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(1));
        }

        // ── Render path ───────────────────────────────────────────────────

        [Test]
        public void Render_AllZeroBytes_ProducesAllWhite()
        {
            // Polarity convention (matches legacy): bit = 0 → white pen-off, bit = 1 → black pen-on.
            MacVDC chip = NewChip();
            chip.AttachRamRead(_ => 0x00);

            uint[]? fb = chip.GetDisplayBuffer();

            Assert.That(fb, Is.Not.Null);
            Assert.That(fb!.Length, Is.EqualTo(512 * 342));

            // Spot-check several pixels rather than scan everything.
            Assert.That(fb[0], Is.EqualTo(White));
            Assert.That(fb[511], Is.EqualTo(White));
            Assert.That(fb[fb.Length - 1], Is.EqualTo(White));
        }

        [Test]
        public void Render_AllOneBytes_ProducesAllBlack()
        {
            MacVDC chip = NewChip();
            chip.AttachRamRead(_ => 0xFF);

            uint[]? fb = chip.GetDisplayBuffer();

            Assert.That(fb, Is.Not.Null);
            Assert.That(fb![0], Is.EqualTo(Black));
            Assert.That(fb[511], Is.EqualTo(Black));
            Assert.That(fb[fb.Length - 1], Is.EqualTo(Black));
        }

        [Test]
        public void Render_Pattern0xAA_FirstByteHasAlternatingBlackWhite_MsbFirst()
        {
            // 0xAA = 1010 1010 — MSB is leftmost; bit=1 → black, bit=0 → white.
            // Expected pixel sequence (px 0..7): B W B W B W B W
            MacVDC chip = NewChip();
            chip.AttachRamRead(_ => 0xAA);

            uint[]? fb = chip.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);

            Assert.That(fb![0], Is.EqualTo(Black), "px0 (bit7=1) → black");
            Assert.That(fb[1], Is.EqualTo(White), "px1 (bit6=0) → white");
            Assert.That(fb[2], Is.EqualTo(Black), "px2 (bit5=1) → black");
            Assert.That(fb[3], Is.EqualTo(White), "px3 (bit4=0) → white");
            Assert.That(fb[4], Is.EqualTo(Black), "px4 (bit3=1) → black");
            Assert.That(fb[5], Is.EqualTo(White), "px5 (bit2=0) → white");
            Assert.That(fb[6], Is.EqualTo(Black), "px6 (bit1=1) → black");
            Assert.That(fb[7], Is.EqualTo(White), "px7 (bit0=0) → white");
        }

        [Test]
        public void Render_UsesConfiguredVideoBaseAddress_ForFirstByteFetch()
        {
            MacVDC chip = NewChip();

            uint firstAddrSeen = 0xDEADBEEFu;
            bool seen = false;
            chip.AttachRamRead(addr =>
            {
                if (!seen)
                {
                    firstAddrSeen = addr;
                    seen = true;
                }
                return 0x00;
            });

            chip.SetVideoBaseAddress(0x12700u);
            chip.GetDisplayBuffer();

            Assert.That(firstAddrSeen, Is.EqualTo(0x12700u));
        }

        [Test]
        public void Render_ReadsExactlyFramebufferSizeBytes()
        {
            // Confirm the renderer fetches one byte per 8 pixels — total 21888 bytes per frame.
            MacVDC chip = NewChip();
            int callCount = 0;
            chip.AttachRamRead(_ =>
            {
                callCount++;
                return 0x00;
            });

            chip.GetDisplayBuffer();

            Assert.That(callCount, Is.EqualTo(21888));
        }

        [Test]
        public void Render_WithNoCallback_DoesNotCrash()
        {
            MacVDC chip = NewChip();

            // No AttachRamRead — render should return the (uninitialised but allocated) buffer.
            uint[]? fb = null;
            Assert.DoesNotThrow(() => fb = chip.GetDisplayBuffer());

            Assert.That(fb, Is.Not.Null);
            Assert.That(fb!.Length, Is.EqualTo(512 * 342));
        }

        [Test]
        public void Render_SetsHasNewFrameLatch_WhenCallbackWired()
        {
            MacVDC chip = NewChip();
            chip.AttachRamRead(_ => 0x00);

            chip.GetDisplayBuffer();

            Assert.That(chip.HasNewFrame, Is.True);
            // Reading the latch clears it.
            Assert.That(chip.HasNewFrame, Is.False);
        }

        // ── Reset ─────────────────────────────────────────────────────────

        [Test]
        public void Reset_RestoresDefaultVideoBaseAddress()
        {
            MacVDC chip = NewChip();
            chip.SetVideoBaseAddress(0x12700u);
            Assert.That(chip.VideoBaseAddress, Is.EqualTo(0x12700u));

            chip.Reset();

            Assert.That(chip.VideoBaseAddress, Is.EqualTo(MacVDC.DefaultVideoBaseAddress));
        }

        [Test]
        public void Reset_ClearsHasNewFrameLatch()
        {
            MacVDC chip = NewChip();
            chip.AttachRamRead(_ => 0x00);
            chip.GetDisplayBuffer(); // sets the latch
            chip.Reset();

            Assert.That(chip.HasNewFrame, Is.False);
        }

        // ── Address mapping ───────────────────────────────────────────────

        [Test]
        public void HasNoMmioRegisters_ReadReturnsOpenBus_FF()
        {
            // Mac BW video chip has no MMIO register window — reads are open
            // bus (0xFF) and writes are no-ops. This documents the legacy
            // behaviour; the actual screen-buffer toggle is a VIA bit, not
            // a write to this chip.
            MacVDC chip = NewChip();

            Assert.That(chip.Read(0u), Is.EqualTo((byte)0xFF));
            Assert.That(chip.Read(0x1234u), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void HasNoMmioRegisters_WriteIsNoOp()
        {
            MacVDC chip = NewChip();

            Assert.DoesNotThrow(() => chip.Write(0u, 0xAB));
            Assert.DoesNotThrow(() => chip.Write(0x1234u, 0xCD));

            // Read still returns open bus — no state was retained.
            Assert.That(chip.Read(0u), Is.EqualTo((byte)0xFF));
        }
    }
}
