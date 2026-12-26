//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Devices.S370.CommLines.Tests
{
    /// <summary>
    /// The BSC block check (CRC-16, X16 + X15 + X2 + 1, GA22-6864-5 page 164, GA27-3005-3 page 34)
    /// and the BSC character tests (GA27-2703-2 pages 49 and 49.1).
    /// </summary>
    [TestFixture]
    public sealed class BscBlockCheckTests
    {
        /// <summary>A text block of the kind the 2780 sends: data then ETX (the STX that starts the block is not counted, GA27-2703-2 page 47).</summary>
        private static readonly byte[] Block = { 0xC1, 0xC2, 0xC3, 0x40, 0xF1, 0xF2, 0x10, 0x32, 0x00, 0xFF, BscCharacters.Etx };

        [Test]
        public void A_block_followed_by_its_own_check_characters_leaves_the_accumulation_all_zero()
        {
            // GA27-3005-3 page 34: "the redundancy accumulation must be all zero bits following
            // complete insertion of the block-check characters".
            var sender = new BscBlockCheck();
            for (int i = 0; i < Block.Length; i++) sender.AddCharacter(Block[i]);

            var receiver = new BscBlockCheck();
            for (int i = 0; i < Block.Length; i++) receiver.AddCharacter(Block[i]);
            receiver.AddCharacter(sender.FirstCheckCharacter);
            receiver.AddCharacter(sender.SecondCheckCharacter);

            Assert.That(sender.Value, Is.Not.EqualTo(0));
            Assert.That(receiver.IsZero, Is.True);
        }

        [Test]
        public void The_register_is_the_remainder_of_the_line_bits_divided_by_X16_X15_X2_1()
        {
            // An independent long division over the line bits, first line bit the highest power,
            // the message multiplied by X16: the remainder's coefficient of X15 is the first check
            // bit on the line, which is bit 0 of the register.
            int bits = Block.Length * 8;
            var poly = new bool[bits + 16];
            for (int i = 0; i < Block.Length; i++)
            {
                for (int b = 0; b < 8; b++) poly[(i * 8) + b] = ((Block[i] >> b) & 1) != 0;
            }

            // Generator coefficients from X16 down to X0: X16, X15, X2, X0.
            for (int i = 0; i < bits; i++)
            {
                if (!poly[i]) continue;
                poly[i] = !poly[i];
                poly[i + 1] = !poly[i + 1];
                poly[i + 14] = !poly[i + 14];
                poly[i + 16] = !poly[i + 16];
            }

            int expected = 0;
            for (int k = 0; k < 16; k++)
            {
                if (poly[bits + k]) expected |= 1 << k;
            }

            var check = new BscBlockCheck();
            for (int i = 0; i < Block.Length; i++) check.AddCharacter(Block[i]);
            Assert.That(check.Value, Is.EqualTo(expected));
        }

        [Test]
        public void One_wrong_line_bit_leaves_a_remainder()
        {
            var sender = new BscBlockCheck();
            for (int i = 0; i < Block.Length; i++) sender.AddCharacter(Block[i]);

            var receiver = new BscBlockCheck();
            for (int i = 0; i < Block.Length; i++) receiver.AddCharacter(i == 3 ? (byte)(Block[i] ^ 0x08) : Block[i]);
            receiver.AddCharacter(sender.FirstCheckCharacter);
            receiver.AddCharacter(sender.SecondCheckCharacter);

            Assert.That(receiver.IsZero, Is.False);
        }

        [Test]
        public void Reset_starts_the_accumulation_at_zero()
        {
            var check = new BscBlockCheck();
            check.AddCharacter(0xC1);
            check.Reset();
            Assert.That(check.Value, Is.EqualTo(0));
        }

        [Test]
        public void A_pad_is_valid_when_the_first_four_bits_on_the_line_are_ones()
        {
            // GA27-2703-2 page 49: only the first four bits received are checked.
            Assert.That(BscCharacters.IsValidPad(0xFF), Is.True);
            Assert.That(BscCharacters.IsValidPad(0x0F), Is.True);
            Assert.That(BscCharacters.IsValidPad(0xF0), Is.False);
            Assert.That(BscCharacters.IsValidPad(BscCharacters.Syn), Is.False);
        }

        [Test]
        public void ACK0_ACK1_WACK_and_RVI_are_the_DLE_stick_replies()
        {
            Assert.That(BscCharacters.IsStick(0x70), Is.True);
            Assert.That(BscCharacters.IsStick(0x61), Is.True);
            Assert.That(BscCharacters.IsStick(0x6B), Is.True);
            Assert.That(BscCharacters.IsStick(0x7C), Is.True);
            Assert.That(BscCharacters.IsStick(BscCharacters.Stx), Is.False);
        }
    }
}
