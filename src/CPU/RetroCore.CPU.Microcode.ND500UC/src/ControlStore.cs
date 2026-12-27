//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The classic ND-500 writable control store: 8192 microwords of 144 bits
    /// (board 5401, 8K x 144-bit RAM).
    /// </summary>
    /// <remarks>
    /// <para><b>Hardware</b></para>
    /// The ND-500 has no microcode ROM - the store is EMPTY at power-on and is loaded
    /// word by word from the ND-100 through the 5015 CONTROL II card (per 144-bit word,
    /// nine 16-bit parts via the WA/BREAK/CSCNT registers), then MASTER-CLEAR and
    /// MICRO-START 0 (ND-05.012.01 §16.4; deep-dive section 2).
    /// <para><b>On-disk format (PACKED18)</b></para>
    /// 18 bytes per word, big-endian, control-store part CS8 first:
    /// bytes 0-1 = CS8 (bits 143-128) ... bytes 16-17 = CS0 (bits 15-0).
    /// A full image is 8192 x 18 = 147456 bytes. CONT-STORE-10611.DATA and the
    /// ND110Compile round-trip output CONT-STORE-10611.CODE are byte-identical.
    /// <para><b>Storage</b></para>
    /// Each word is kept as three raw pieces matching the record layout:
    /// <see cref="Hi"/> bits 143-80 (bytes 0-7), <see cref="Mid"/> bits 79-16
    /// (bytes 8-15), <see cref="Arg"/> bits 15-0 (bytes 16-17 = CS0).
    /// <para><b>Parity</b></para>
    /// Bit 143 is ODD parity over the whole 144-bit word - empirically proven for all
    /// 8192 words of CONT-STORE-10611 (FIELD-EXTRACTION-NOTES.md 2026-08-10). The
    /// loader verifies it and counts violations.
    /// </remarks>
    public sealed class ControlStore
    {
        /// <summary>
        /// The number of microwords in the control store (8K).
        /// </summary>
        public const int WordCount = 8192;

        /// <summary>
        /// Bytes per on-disk word record (nine 16-bit parts).
        /// </summary>
        public const int BytesPerWord = 18;

        /// <summary>
        /// The size in bytes of a full PACKED18 control-store image.
        /// </summary>
        public const int ImageSize = WordCount * BytesPerWord;

        /// <summary>
        /// Raw bits 143-80 of each microword (image bytes 0-7, big-endian), indexed by
        /// control-store address. Public array (not a property) per the CPU hot-path
        /// rules.
        /// </summary>
        public readonly ulong[] Hi = new ulong[WordCount];

        /// <summary>
        /// Raw bits 79-16 of each microword (image bytes 8-15).
        /// </summary>
        public readonly ulong[] Mid = new ulong[WordCount];

        /// <summary>
        /// Raw bits 15-0 of each microword (image bytes 16-17 = control-store part CS0;
        /// word 0 carries the assembler identifier stamp 24563B = 10611 decimal here).
        /// </summary>
        public readonly ushort[] Arg = new ushort[WordCount];

        /// <summary>
        /// Number of words in the last loaded image whose odd-parity bit 143 does not
        /// make the total 144-bit popcount odd. 0 for a healthy image.
        /// </summary>
        public int ParityErrorCount;

        /// <summary>
        /// Control-store address of the first parity violation in the last loaded
        /// image, or -1 when there is none.
        /// </summary>
        public int FirstParityErrorAddress = -1;

        /// <summary>
        /// Words written through <see cref="WriteWord"/> whose odd parity does not hold.
        /// </summary>
        /// <remarks>
        /// <para>Separate from <see cref="ParityErrorCount"/>, which covers a whole-image load. This
        /// counts the CS-LOAD route - SINTRAN feeding the store word by word through the 5015 TAG
        /// path - where the nine parts are assembled by the caller and a mapping error is both easy
        /// to make and hard to attribute. Plan item 3D.3.</para>
        /// <para>Non-zero means either a genuinely corrupt word or, far more likely, that the part
        /// assembly is wrong. Zero across a real SINTRAN load is positive evidence the part-to-CS
        /// mapping is right, which is otherwise only known from one 2026-08-18 measurement.</para>
        /// </remarks>
        public int WrittenWordParityErrors;

        /// <summary>
        /// Control-store address of the first <see cref="WriteWord"/> parity violation, or -1.
        /// </summary>
        public int FirstWrittenParityErrorAddress = -1;

        /// <summary>
        /// Delegate for control-store write notifications.
        /// </summary>
        /// <param name="address">
        /// The control-store address that was written.
        /// </param>
        public delegate void ControlStoreWritten(int address);

        /// <summary>
        /// Raised after a word is written via <see cref="WriteWord"/> or a bulk load.
        /// Used to keep the pre-decoded <see cref="MicrowordCache"/> in sync.
        /// </summary>
        public event ControlStoreWritten? OnWordWritten;

        /// <summary>
        /// Loads a full 147456-byte PACKED18 control-store image from a file.
        /// </summary>
        /// <param name="path">
        /// Path to the image file (.DATA dump or ND110Compile .CODE output - the
        /// formats are byte-identical).
        /// </param>
        /// <exception cref="InvalidDataException">
        /// Thrown when the file is not exactly <see cref="ImageSize"/> bytes.
        /// </exception>
        public void LoadImage(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            LoadImage(data);
        }

        /// <summary>
        /// Loads a full PACKED18 control-store image from a byte buffer and verifies
        /// the per-word odd parity.
        /// </summary>
        /// <param name="data">
        /// The image bytes: 8192 words x 18 bytes, big-endian, CS8 part first.
        /// </param>
        /// <exception cref="InvalidDataException">
        /// Thrown when <paramref name="data"/> is not exactly <see cref="ImageSize"/>
        /// bytes.
        /// </exception>
        public void LoadImage(ReadOnlySpan<byte> data)
        {
            if (data.Length != ImageSize)
            {
                throw new InvalidDataException(
                    $"Control-store image must be {ImageSize} bytes (PACKED18, 8192 x 18), got {data.Length}");
            }

            ParityErrorCount = 0;
            FirstParityErrorAddress = -1;

            for (int address = 0; address < WordCount; address++)
            {
                int offset = address * BytesPerWord;
                ulong hi = 0;
                ulong mid = 0;
                // Big-endian: bytes 0-7 = bits 143-80, bytes 8-15 = bits 79-16,
                // bytes 16-17 = bits 15-0 (part CS0).
                for (int b = 0; b < 8; b++)
                {
                    hi = (hi << 8) | data[offset + b];
                    mid = (mid << 8) | data[offset + 8 + b];
                }
                ushort arg = (ushort)((data[offset + 16] << 8) | data[offset + 17]);

                Hi[address] = hi;
                Mid[address] = mid;
                Arg[address] = arg;

                // Odd parity over ALL 144 bits including bit 143 itself (proven for
                // every word of CONT-STORE-10611; chart right, guide ch.3 wrong).
                int popCount = BitOperations.PopCount(hi) + BitOperations.PopCount(mid)
                    + BitOperations.PopCount(arg);
                if ((popCount & 1) == 0)
                {
                    ParityErrorCount++;
                    if (FirstParityErrorAddress < 0)
                    {
                        FirstParityErrorAddress = address;
                    }
                }

                OnWordWritten?.Invoke(address);
            }

            HasContent = true;
        }

        /// <summary>
        /// True once microcode has been put into this store by any route.
        /// </summary>
        /// <remarks>
        /// <para>Set by <see cref="LoadImage(ReadOnlySpan{byte})"/> and by every
        /// <see cref="WriteWord"/> - the two ways a store gets filled, the second being SINTRAN
        /// loading it word by word through the 5015 TAG path.</para>
        /// <para>It replaces a CONTENT heuristic in the adapter, which asked whether word 0 was
        /// non-zero and called the store empty if it was not (plan item 10.3). That reasoning was
        /// sound for the images we have - word 0 carries the assembler identifier, 24563B on
        /// CONT-STORE-10611 - but it is a guess about an image rather than a fact about a load, and
        /// a legitimately loaded image whose word 0 happened to be zero would have read as empty.
        /// Recording the load is exact and cannot be fooled by contents.</para>
        /// </remarks>
        public bool HasContent { get; private set; }

        /// <summary>
        /// Writes one microword, as the 5015 CS-load path does per 144-bit word.
        /// </summary>
        /// <param name="address">
        /// The control-store address (0 to <see cref="WordCount"/> - 1).
        /// </param>
        /// <param name="hi">
        /// Bits 143-80 of the word.
        /// </param>
        /// <param name="mid">
        /// Bits 79-16 of the word.
        /// </param>
        /// <param name="arg">
        /// Bits 15-0 of the word.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="address"/> is outside the control store.
        /// </exception>
        public void WriteWord(int address, ulong hi, ulong mid, ushort arg)
        {
            if ((uint)address >= WordCount)
            {
                throw new ArgumentOutOfRangeException(nameof(address), address,
                    $"Control-store address must be 0..{WordCount - 1}");
            }
            Hi[address] = hi;
            Mid[address] = mid;
            Arg[address] = arg;
            // Microcode has arrived, whatever its value. This is the SINTRAN route: the
            // ND-100 loads the store word by word through the 5015 TAG path rather than
            // through LoadImage, so recording the fact here is what lets HasContent be
            // exact instead of a guess about word 0's contents. See its remarks.
            HasContent = true;

            // ── PARITY ON THE CS-LOAD PATH (2026-09-28, plan item 3D.3). LoadImage has
            // always checked odd parity; this route never did, and it is the route where a
            // wrong answer is most likely and most expensive - NDBusND500IF assembles all
            // nine 5015 parts into one 144-bit word here, and getting that mapping wrong has
            // ALREADY happened: reading parts 0..8 as CS8..CS0 put the version word in the
            // top of `hi`, and the only symptom was a downstream "COND code 0B tested at CS
            // 0B" throw. A parity count would have named it at the load instead.
            //
            // COUNTED, NOT THROWN, deliberately. A real 5401 flags a parity error, but making
            // this fatal could break a SINTRAN boot on a word SINTRAN legitimately patches,
            // and that boot is slow and env-gated - so the count comes first and the decision
            // to enforce waits on measuring it. Same order as D,SETLIM.
            int popCount = BitOperations.PopCount(hi) + BitOperations.PopCount(mid)
                + BitOperations.PopCount(arg);
            if ((popCount & 1) == 0)
            {
                WrittenWordParityErrors++;
                if (FirstWrittenParityErrorAddress < 0)
                {
                    FirstWrittenParityErrorAddress = address;
                }
            }
            OnWordWritten?.Invoke(address);
        }

        /// <summary>
        /// Reads the assembler identifier stamp from word 0's CS0 part.
        /// </summary>
        /// <returns>
        /// The identifier; 24563 octal = 10611 decimal for CONT-STORE-10611 (the file
        /// is named after it, and MICFU function 1 "read micro program version"
        /// answers with this value).
        /// </returns>
        public int ReadIdentifier()
        {
            return Arg[0];
        }
    }
}
