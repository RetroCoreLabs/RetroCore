//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// The block check of binary synchronous communication in EBCDIC: CRC-16, a 16-bit cyclic
    /// accumulation with the polynomial X16 + X15 + X2 + 1, built as the shift register it is in
    /// the hardware, one line bit at a time.
    /// </summary>
    /// <remarks>
    /// <para>Sources: the polynomial, IBM 2701 Component Description GA22-6864-5 page 164 and IBM
    /// 2780 Component Description GA27-3005-3 page 34 ("A 16-bit cyclic accumulation using the
    /// polynomial x16 + x15 + x2 + 1 ... sent as two eight-bit bytes"); "the redundancy-check
    /// character is accumulated serially by bit ... For correct transmission of a record, the
    /// redundancy accumulation must be all zero bits following complete insertion of the
    /// block-check characters" (GA27-3005-3 page 34); bit 7 of the byte is the first bit on the
    /// line (IBM 2703 Component Description GA27-2703-2 page 51, GA22-6864-5 page 164); the
    /// accumulation starts at zero ("BCC resets to zero at this point", General Information -
    /// Binary Synchronous Communications GA27-3004-2 Figure 8).</para>
    /// <para>The register is a polynomial division by the generator, with the message read as a
    /// binary number whose first line bit is the highest power: register bit k (bit 0 the
    /// low-order bit of <see cref="Value"/>) holds the coefficient of X to the (15 - k). Each line
    /// bit is added to the coefficient of X15, the register moves one power up, and when a one
    /// leaves X15 the generator (X15 + X2 + 1 below the X16 that leaves) is subtracted, which in
    /// this bit order is the exclusive or with 0xA001. The remainder goes out on the line as the
    /// division writes it, highest power first: register bit 0 first. So the low-order byte of
    /// <see cref="Value"/> is the first block-check character and its bit 0 its first line bit,
    /// the same order as every other character. None of the manuals found prints the two block
    /// check bytes of an example message; the order follows from the division and the line bit
    /// order above, and a receiver that runs the same register over the block check finds zero.</para>
    /// <para>The RetroIO.Protocols.Hdlc frame check uses X16 + X12 + X5 + 1 with a start value of all ones; it
    /// is another check and is not used here.</para>
    /// </remarks>
    public struct BscBlockCheck
    {
        /// <summary>X15 + X2 + 1 in this register's bit order (X15 in bit 0, X2 in bit 13, X0 in bit 15).</summary>
        private const ushort Generator = 0xA001;

        private ushort _register;

        /// <summary>Gets the register: the remainder so far.</summary>
        public readonly ushort Value => _register;

        /// <summary>Gets a value indicating whether the register is all zero bits: the check of a received block, block check included, is good.</summary>
        public readonly bool IsZero => _register == 0;

        /// <summary>Gets the first block-check character to send.</summary>
        public readonly byte FirstCheckCharacter => (byte)_register;

        /// <summary>Gets the second block-check character to send.</summary>
        public readonly byte SecondCheckCharacter => (byte)(_register >> 8);

        /// <summary>Start a new accumulation (zero).</summary>
        public void Reset() => _register = 0;

        /// <summary>One line bit into the register.</summary>
        /// <param name="one">The bit.</param>
        public void AddBit(bool one)
        {
            int feedback = (_register ^ (one ? 1 : 0)) & 1;
            _register >>= 1;
            if (feedback != 0) _register ^= Generator;
        }

        /// <summary>A character into the register, its eight bits in line order (bit 7 of the byte, the low-order bit, first).</summary>
        /// <param name="character">The character.</param>
        public void AddCharacter(byte character)
        {
            for (int i = 0; i < 8; i++) AddBit(((character >> i) & 1) != 0);
        }
    }
}
