//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Loads the real MICRO-5800 control-store images and proves the field partition is
    /// lossless over every word: extracting all partition fields and re-inserting them
    /// must reproduce the exact 128-bit word.
    /// </summary>
    [TestFixture]
    public class ControlStoreImageTests
    {
        /// <summary>
        /// Resolves an image path in the test output MC directory.
        /// </summary>
        private static string ImagePath(string fileName)
        {
            return Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", fileName);
        }

        /// <summary>
        /// B30 is the SINTRAN VSX K (work mode 500) ND-5800 image; model byte must be 0x38
        /// and the version constant in word 1 must match the byte-verified value.
        /// </summary>
        [Test]
        public void LoadB30_ModelAndVersion_MatchByteVerifiedValues()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));

            Assert.That(cs.ReadModelByte(), Is.EqualTo(0x38), "word 7 model byte: (type<<4)|model for ND-5800");
            // Version constant = low halfword of word 1 (byte-verified against the raw image).
            Assert.That(cs.Lo[1] & 0xFFFF, Is.EqualTo(0x2E9AUL), "word 1 version constant");
        }

        /// <summary>
        /// Decode-reencode identity over all 16384 words of the B30 image.
        /// </summary>
        [Test]
        public void B30_AllWords_DecodeReencodeLossless()
        {
            AssertImageLossless("MICRO-5800-B30.DATA");
        }

        /// <summary>
        /// Decode-reencode identity over all 16384 words of the A30 (work mode 406) image.
        /// </summary>
        [Test]
        public void A30_AllWords_DecodeReencodeLossless()
        {
            AssertImageLossless("MICRO-5800-A30.DATA");
        }

        /// <summary>
        /// A wrong-size image must be rejected.
        /// </summary>
        [Test]
        public void LoadImage_WrongSize_Throws()
        {
            ControlStore cs = new ControlStore();
            byte[] tooSmall = new byte[16];
            Assert.Throws<InvalidDataException>(() => cs.LoadImage(tooSmall));
        }

        private static void AssertImageLossless(string fileName)
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath(fileName));

            MicroField[] partition = MicroFields.Partition;
            int mismatches = 0;
            for (int address = 0; address < ControlStore.WordCount; address++)
            {
                ulong hi = cs.Hi[address];
                ulong lo = cs.Lo[address];

                ulong hi2 = 0;
                ulong lo2 = 0;
                for (int f = 0; f < partition.Length; f++)
                {
                    ulong value = Bits128.Extract(hi, lo, in partition[f]);
                    Bits128.Insert(ref hi2, ref lo2, partition[f].HighBit, partition[f].LowBit, value);
                }

                if (hi2 != hi || lo2 != lo)
                {
                    mismatches++;
                    if (mismatches <= 3)
                    {
                        TestContext.Out.WriteLine(
                            $"word {Convert.ToString(address, 8)}: {hi:X16}{lo:X16} != {hi2:X16}{lo2:X16}");
                    }
                }
            }

            Assert.That(mismatches, Is.EqualTo(0), $"{fileName}: words that failed decode-reencode");
        }
    }
}
