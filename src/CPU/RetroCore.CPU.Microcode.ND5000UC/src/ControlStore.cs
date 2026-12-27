//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// The ND-5000 writable control store: 16384 microwords of 128 bits.
    /// </summary>
    /// <remarks>
    /// <para><b>Hardware</b></para>
    /// The ND-5000 has no microcode ROM. The control store (part 324707, 16K words, ND-05.020.01
    /// chapter 8) is loaded by the ACCP via the LOCSD/LOCSM commands (ND-05.020.01 sections
    /// 5.3.17-5.3.18) before STARTMIC. The CPU model is baked into word <c>000007</c> as
    /// <c>(type &lt;&lt; 4) | model</c> (5800 = <c>0x38</c>) and the microprogram version into
    /// word 1's LARG constant.
    /// <para><b>Storage</b></para>
    /// Each word is two 64-bit halves: <see cref="Hi"/> holds bits 127-64, <see cref="Lo"/>
    /// bits 63-0. Image files are big-endian, byte 0 = bits 127-120.
    /// <para><b>File formats</b></para>
    /// Two accepted formats, both 262144 bytes for a full store:
    ///  - <c>.DATA</c> - raw dump, 16384 x 16 bytes big-endian (the preserved MICRO-*.DATA corpus).
    ///  - <c>.CODE</c> - ND110Compile ND5000Compiler output; byte-identical to <c>.DATA</c>.
    /// </remarks>
    public sealed class ControlStore
    {
        /// <summary>
        /// The number of microwords in the standard control store.
        /// </summary>
        public const int WordCount = 16384;

        /// <summary>
        /// The size in bytes of a full control-store image (16384 words x 16 bytes).
        /// </summary>
        public const int ImageSize = WordCount * 16;

        /// <summary>
        /// Bits 127-64 of each microword, indexed by control-store address.
        /// </summary>
        /// <remarks>
        /// Public array (not a property) per the CPU hot-path rules: the sequencer reads it
        /// every tick.
        /// </remarks>
        public readonly ulong[] Hi = new ulong[WordCount];

        /// <summary>
        /// Bits 63-0 of each microword, indexed by control-store address.
        /// </summary>
        public readonly ulong[] Lo = new ulong[WordCount];

        /// <summary>
        /// Delegate for control-store write notifications.
        /// </summary>
        /// <param name="address">
        /// The control-store address that was written.
        /// </param>
        public delegate void ControlStoreWritten(int address);

        /// <summary>
        /// Raised after a word is written via <see cref="WriteWord"/> or a bulk load.
        /// Used to invalidate the pre-decoded microword cache.
        /// </summary>
        public event ControlStoreWritten? OnWordWritten;

        /// <summary>
        /// Loads a full 262144-byte control-store image (<c>.DATA</c> dump or compiler
        /// <c>.CODE</c> output; the formats are byte-identical).
        /// </summary>
        /// <param name="path">
        /// Path to the image file.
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
        /// Loads a full control-store image from a byte buffer.
        /// </summary>
        /// <param name="data">
        /// The image bytes: 16384 words x 16 bytes, big-endian, byte 0 = bits 127-120.
        /// </param>
        /// <exception cref="InvalidDataException">
        /// Thrown when <paramref name="data"/> is not exactly <see cref="ImageSize"/> bytes.
        /// </exception>
        public void LoadImage(ReadOnlySpan<byte> data)
        {
            if (data.Length != ImageSize)
            {
                throw new InvalidDataException(
                    $"Control-store image must be {ImageSize} bytes, got {data.Length}");
            }

            for (int address = 0; address < WordCount; address++)
            {
                int offset = address * 16;
                ulong hi = 0;
                ulong lo = 0;
                // Big-endian: byte 0 = bits 127-120 ... byte 7 = bits 71-64 (hi half),
                // byte 8 = bits 63-56 ... byte 15 = bits 7-0 (lo half).
                for (int b = 0; b < 8; b++)
                {
                    hi = (hi << 8) | data[offset + b];
                    lo = (lo << 8) | data[offset + 8 + b];
                }
                Hi[address] = hi;
                Lo[address] = lo;
                OnWordWritten?.Invoke(address);
            }
        }

        /// <summary>
        /// Writes one microword, as the ACCP LOCSD command does per 128-bit record.
        /// </summary>
        /// <param name="address">
        /// The control-store address (0 to <see cref="WordCount"/> - 1).
        /// </param>
        /// <param name="hi">
        /// Bits 127-64 of the word.
        /// </param>
        /// <param name="lo">
        /// Bits 63-0 of the word.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="address"/> is outside the control store.
        /// </exception>
        public void WriteWord(int address, ulong hi, ulong lo)
        {
            if ((uint)address >= WordCount)
            {
                throw new ArgumentOutOfRangeException(nameof(address), address,
                    $"Control-store address must be 0..{WordCount - 1}");
            }
            Hi[address] = hi;
            Lo[address] = lo;
            OnWordWritten?.Invoke(address);
        }

        /// <summary>
        /// Reads the baked CPU model byte from control-store word <c>000007</c>.
        /// </summary>
        /// <returns>
        /// The model byte <c>(type &lt;&lt; 4) | model</c>; <c>0x38</c> for an ND-5800 image.
        /// </returns>
        /// <remarks>
        /// Read by the microcode CPU_READ routine (B30 address <c>017130</c>) and composed
        /// into CPUPAR; the ACCP compares it against the hardware model and rejects a
        /// mismatch with OCB fault 202B/203B "Wrong microprogram".
        /// </remarks>
        public int ReadModelByte()
        {
            // The model byte sits in the low bits of word 7's argument field.
            return (int)(Lo[7] & 0xFF);
        }
    }
}
