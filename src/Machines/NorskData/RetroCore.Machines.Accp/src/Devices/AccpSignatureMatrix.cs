//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Accp.Devices
{
    /// <summary>
    /// Builds the sixteen <c>0x220000</c> word reads that make the ACCP firmware's
    /// signature matrix come out as intended.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// <para>
    /// The firmware derives the ND-5000 CPU model CLASS by probing a 16-word matrix at
    /// <c>0x00114550</c> for the value <c>0x7F55</c>. That matrix is not a hardware
    /// register and must not be written from outside: the routine at <c>0x7D26</c>
    /// clears it and rebuilds it from the datapath on every call, so anything seeded
    /// there is simply overwritten.
    /// </para>
    /// <para>
    /// The builder does three things:
    /// </para>
    /// <para>
    /// Phase 1, <c>0x7D2E</c>..<c>0x7D4C</c>: zero all sixteen words.
    /// </para>
    /// <para>
    /// Phase 2, <c>0x7D4E</c>..<c>0x7D74</c>: read <c>0x00220000</c> sixteen times.
    /// </para>
    /// <para>
    /// Phase 3, <c>0x7D76</c>..<c>0x7DCE</c>: a 16x16 bit transpose, verified at
    /// <c>0x7D7E</c> and <c>0x7DA2</c>:
    /// </para>
    /// <code>
    /// for (bit = 0; bit &lt; 16; bit++)
    ///     for (w = 0; w &lt; 16; w++)
    ///         matrix[bit] bit w = read[w] bit bit
    /// </code>
    /// <para>
    /// So <c>matrix[s]</c> is the s-th bit of every read, gathered into one word. The
    /// only way to control the matrix is therefore to control what those sixteen reads
    /// return, which is what <see cref="ReadsForMatrix"/> computes.
    /// </para>
    /// <para><b>Which matrix words the class check looks at</b></para>
    /// <para>
    /// The chain at <c>0x110A</c> tests matrix words 3, 6 and 2 - byte offsets
    /// <c>+6</c>, <c>+0x0C</c> and <c>+4</c> - against <c>0x7F55</c>, and every path
    /// requires words 6 and 2 to be something other than <c>0x7F55</c> unless ALL three
    /// match:
    /// </para>
    /// <para>
    ///  - word3 == 0x7F55, word6 == 0x7F55, word2 == 0x7F55 gives class 1 (accepts ND-5200).
    ///  - word3 == 0x7F55, word6 and word2 both other, gives class 2 (accepts ND-5400/5500/5700).
    ///  - word3, word6 and word2 all other, gives class 3 (accepts ND-5800/5900).
    ///  - any other combination clears the class and rejects every model.
    /// </para>
    /// <para>
    /// Note class 2 does NOT accept ND-5600 in this EPROM revision, even though
    /// ND-60230-5-EN Function 156a WRSYSINFO lists 5600 under CPU type 2. The firmware
    /// makes exactly three comparisons at <c>0x1194</c>, <c>0x119A</c> and <c>0x11A0</c>
    /// - <c>0x5400</c>, <c>0x5500</c>, <c>0x5700</c> - and there is no <c>0x5600</c>
    /// test. Conversely the firmware DOES accept <c>0x5900</c> at <c>0x11E8</c>, which
    /// WRSYSINFO predates.
    /// </para>
    /// </remarks>
    public static class AccpSignatureMatrix
    {
        /// <summary>
        /// Number of words in the matrix, and equally the number of reads that build it.
        /// </summary>
        public const int WordCount = 16;

        /// <summary>
        /// The value the firmware compares matrix words against.
        /// </summary>
        /// <remarks>
        /// Bits 11-14 of this value are all ones, which is also the "absent" case for
        /// the ECO-level field read out of the same matrix
        /// (<c>eco(s) = (matrix[s] &gt;&gt; 11) &amp; 0x0F</c>, where <c>0x0F</c> prints
        /// as <c>00</c>). That is why it reads as an "absent or invalid slot" sentinel.
        /// </remarks>
        public const ushort AbsentSentinel = 0x7F55;

        /// <summary>
        /// Matrix word index the class chain tests first, at <c>0x1132</c>.
        /// </summary>
        public const int ClassSelectorWord = 3;

        /// <summary>
        /// Second matrix word index tested, at <c>0x113E</c> and <c>0x1172</c>.
        /// </summary>
        public const int SecondaryWordA = 6;

        /// <summary>
        /// Third matrix word index tested, at <c>0x1148</c> and <c>0x117C</c>.
        /// </summary>
        public const int SecondaryWordB = 2;

        /// <summary>
        /// Inverts the firmware's transpose: given the sixteen matrix words you want,
        /// returns the sixteen values <c>0x220000</c> must yield.
        /// </summary>
        /// <param name="matrixWords">
        /// The desired matrix, sixteen entries, indexed the way the firmware indexes it
        /// (word <c>s</c> lives at byte offset <c>s*2</c>).
        /// </param>
        /// <returns>
        /// Sixteen words, in the order the firmware reads them.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="matrixWords"/> is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="matrixWords"/> does not have exactly
        /// <see cref="WordCount"/> entries.
        /// </exception>
        public static ushort[] ReadsForMatrix(ushort[] matrixWords)
        {
            if (matrixWords == null) throw new ArgumentNullException(nameof(matrixWords));
            if (matrixWords.Length != WordCount)
                throw new ArgumentException(
                    $"The matrix has exactly {WordCount} words; got {matrixWords.Length}.",
                    nameof(matrixWords));

            ushort[] reads = new ushort[WordCount];

            // The transpose is its own inverse over this square: the firmware does
            // matrix[bit] bit w = read[w] bit bit, so read[w] bit s = matrix[s] bit w.
            // Indexed loops rather than LINQ or foreach - this is a tiny pure function
            // and there is no reason to allocate an enumerator.
            for (int w = 0; w < WordCount; w++)
            {
                ushort value = 0;
                for (int s = 0; s < WordCount; s++)
                {
                    if (((matrixWords[s] >> w) & 1) != 0)
                        value |= (ushort)(1 << s);
                }
                reads[w] = value;
            }

            return reads;
        }

        /// <summary>
        /// Applies the builder's phase-4 rewrite to one matrix word.
        /// </summary>
        /// <param name="word">
        /// The word as phase 3 left it.
        /// </param>
        /// <returns>
        /// The word as the class chain and the ECO reader will see it.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Carved from <c>0x7DD0</c>..<c>0x7EA4</c>, which runs once per matrix word after
        /// the transpose finishes:
        /// </para>
        /// <para>
        ///  - bit 11 is overwritten with bit 10 (<c>0x7DF4</c> btst 10, <c>0x7E0E</c> bclr 11, <c>0x7E16</c> bset 11).
        ///  - bits 11-14 are then kept as they stand (<c>0x7E28</c> and #0x7800).
        ///  - bits 8-10 are replaced by bits 5-7 (<c>0x7E3C</c> asl #3, and #0x700).
        ///  - bits 5-6 are replaced by bits 8-9 (<c>0x7E52</c> asr #3, and #0x60).
        ///  - bits 0-4 are kept (<c>0x7E6A</c> and #0x1F).
        ///  - the assembled 7-bit low field goes through the Gray decoder at <c>0x7CA2</c>.
        /// </para>
        /// <para>
        /// Bits 7 and 15 appear in no output field, so they are DROPPED - which is why
        /// this rewrite is not invertible without choosing values for them.
        /// </para>
        /// <para>
        /// Checked against the machine, not just against the listing: a phase-3 word of
        /// <c>0x7F55</c> comes out of the real firmware as <c>0x7A59</c>, and so does this
        /// function.
        /// </para>
        /// </remarks>
        public static ushort Phase4Forward(ushort word)
        {
            // Bit 11 takes the value of bit 10 before anything else is sampled.
            ushort m = (ushort)(word & ~(1 << 11));
            if (((word >> 10) & 1) != 0) m |= 1 << 11;

            int hi = m & 0x7800;                             // bits 11-14 unchanged
            int mid = (m << 3) & 0x700;                      // bits 8-10 from bits 5-7
            int low = ((m >> 3) & 0x60) | (m & 0x1F);        // bits 5-6 from bits 8-9

            return (ushort)(hi | mid | GrayToBinary7(low));
        }

        /// <summary>
        /// Finds a phase-3 word that phase 4 turns into the wanted value.
        /// </summary>
        /// <param name="wanted">
        /// The word the class chain should end up reading.
        /// </param>
        /// <returns>
        /// A word which, passed through <see cref="Phase4Forward"/>, yields
        /// <paramref name="wanted"/>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Phase 4 drops bits 7 and 15, so the inverse is not unique; this returns the
        /// representative with both of those bits zero. Bit 11 of the input is likewise
        /// free, because phase 4 overwrites it from bit 10, so it is also left zero.
        /// </para>
        /// <para>
        /// Values of <paramref name="wanted"/> with bit 15 set cannot be produced by phase
        /// 4 at all. Rather than fail silently the caller should check by running the
        /// result back through <see cref="Phase4Forward"/> - the tests do exactly that.
        /// </para>
        /// </remarks>
        public static ushort Phase4Inverse(ushort wanted)
        {
            // Undo the Gray decode to recover the assembled low field.
            int low = BinaryToGray7(wanted & 0x7F);

            int m = 0;
            m |= low & 0x1F;                       // bits 0-4 were kept as they stand
            m |= ((low >> 5) & 0x3) << 8;          // low bits 5,6 came from m bits 8,9
            m |= ((wanted >> 8) & 0x7) << 5;       // wanted bits 8-10 came from m bits 5-7
            m |= ((wanted >> 11) & 1) << 10;       // wanted bit 11 is m bit 10
            m |= wanted & 0x7000;                  // bits 12-14 pass straight through

            return (ushort)m;
        }

        /// <summary>
        /// The seven-bit Gray-to-binary decoder the builder calls at <c>0x7CA2</c>.
        /// </summary>
        /// <param name="gray">
        /// The encoded value; only bits 0-6 are considered.
        /// </param>
        /// <returns>
        /// The decoded value, in bits 0-6.
        /// </returns>
        /// <remarks>
        /// The routine copies bit 6 straight across (<c>0x7CB4</c>), then walks bit index
        /// 5 down to 0 computing <c>out[i] = in[i] XOR out[i+1]</c> (<c>0x7CFC</c> eor).
        /// That is the standard Gray decode, over 7 bits rather than 16.
        /// </remarks>
        public static int GrayToBinary7(int gray)
        {
            int result = gray & 0x40;
            for (int i = 5; i >= 0; i--)
            {
                int bit = ((gray >> i) & 1) ^ ((result >> (i + 1)) & 1);
                result |= bit << i;
            }
            return result;
        }

        /// <summary>
        /// The inverse of <see cref="GrayToBinary7"/>.
        /// </summary>
        /// <param name="binary">
        /// The value to encode; only bits 0-6 are considered.
        /// </param>
        /// <returns>
        /// The Gray-encoded value, in bits 0-6.
        /// </returns>
        public static int BinaryToGray7(int binary)
        {
            int b = binary & 0x7F;
            return (b ^ (b >> 1)) & 0x7F;
        }

        /// <summary>
        /// Builds the sixteen <c>0x220000</c> reads that select a given CPU model class.
        /// </summary>
        /// <param name="cpuClass">
        /// The class to establish: 1, 2 or 3. These are the same values the firmware
        /// stores in <c>0x001131F6</c>, and they correspond to the CPU type field of
        /// ND-60230-5-EN Function 156a WRSYSINFO.
        /// </param>
        /// <returns>
        /// Sixteen words, in read order.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="cpuClass"/> is not 1, 2 or 3.
        /// </exception>
        public static ushort[] ReadsForCpuClass(int cpuClass)
        {
            if (cpuClass < 1 || cpuClass > 3)
                throw new ArgumentOutOfRangeException(nameof(cpuClass), cpuClass,
                    "The firmware only establishes classes 1, 2 and 3.");

            ushort[] matrix = new ushort[WordCount];

            // Every entry starts at 0, which is "not the sentinel" - the condition both
            // class 2 and class 3 need from words 6 and 2.
            if (cpuClass == 1)
            {
                matrix[ClassSelectorWord] = AbsentSentinel;
                matrix[SecondaryWordA] = AbsentSentinel;
                matrix[SecondaryWordB] = AbsentSentinel;
            }
            else if (cpuClass == 2)
            {
                matrix[ClassSelectorWord] = AbsentSentinel;
            }

            // class 3 needs all three words to be anything but the sentinel, which the
            // all-zero matrix already satisfies. That is exactly why an unmodelled
            // datapath - reading zeros - always lands on class 3 and ND-5800.

            // The class chain reads the matrix AFTER phase 4 rewrites it, so the values
            // above are what phase 4 must OUTPUT. Work back to what phase 3 must produce
            // before inverting the transpose. Phase 4 maps 0 to 0, so the untouched
            // entries are unaffected.
            ushort[] phase3 = new ushort[WordCount];
            for (int i = 0; i < WordCount; i++)
                phase3[i] = Phase4Inverse(matrix[i]);

            return ReadsForMatrix(phase3);
        }
    }
}
