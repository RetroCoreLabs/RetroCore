//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// PACKED18 image loading and per-word odd-parity verification against the real
    /// CONT-STORE-10611 (147456 bytes, 8192 x 18).
    /// </summary>
    [TestFixture]
    public class ControlStoreImageTests
    {
        /// <summary>
        /// The real image is exactly 8192 words and every word satisfies odd parity
        /// over all 144 bits (proven property, FIELD-EXTRACTION-NOTES.md 2026-08-10).
        /// </summary>
        [Test]
        public void RealImage_Loads_With_Zero_ParityErrors()
        {
            ControlStore cs = TestImage.LoadStore();
            Assert.That(cs.ParityErrorCount, Is.EqualTo(0),
                $"first parity violation at CS {Convert.ToString(cs.FirstParityErrorAddress, 8)}B");
            Assert.That(cs.FirstParityErrorAddress, Is.EqualTo(-1));
        }

        /// <summary>
        /// Word 0's CS0 part carries the assembler identifier stamp: 24563 octal =
        /// 10611 decimal - the number the file is named after, and the value MICFU
        /// function 1 (read micro program version) answers with.
        /// </summary>
        [Test]
        public void Word0_Identifier_Is_24563_Octal()
        {
            ControlStore cs = TestImage.LoadStore();
            Assert.That(cs.ReadIdentifier(), Is.EqualTo(0x2973)); // 24563B = 10611 decimal
            Assert.That(cs.ReadIdentifier(), Is.EqualTo(10611));
        }

        /// <summary>
        /// A wrong-sized buffer is rejected.
        /// </summary>
        [Test]
        public void WrongSize_Throws()
        {
            ControlStore cs = new ControlStore();
            byte[] tooShort = new byte[ControlStore.ImageSize - 1];
            Assert.That(() => cs.LoadImage(tooShort), Throws.InstanceOf<System.IO.InvalidDataException>());
        }

        /// <summary>
        /// Flipping a single bit in one word must be detected as exactly one parity
        /// violation at that address (odd parity is per word over all 144 bits).
        /// </summary>
        [Test]
        public void SingleBitFlip_Is_Detected_As_One_ParityError()
        {
            byte[] image = File.ReadAllBytes(TestImage.Path);
            // Flip bit 0 of word 100's last byte (bit 0 of the 144-bit word).
            const int victim = 100;
            image[victim * ControlStore.BytesPerWord + 17] ^= 0x01;

            ControlStore cs = new ControlStore();
            cs.LoadImage(image);
            Assert.That(cs.ParityErrorCount, Is.EqualTo(1));
            Assert.That(cs.FirstParityErrorAddress, Is.EqualTo(victim));
        }
    }
}
