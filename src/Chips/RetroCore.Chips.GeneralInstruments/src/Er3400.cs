//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Persistence;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.GeneralInstruments
{
    /// <summary>
    /// Raised when the stored contents change (a write or an erase landed), so the machine can
    /// schedule a save of the non-volatile image.
    /// </summary>
    public delegate void Er3400ContentsChanged();

    /// <summary>
    /// General Instrument ER3400: 4096-bit electrically alterable ROM (EAROM), organised as
    /// 1024 words of 4 bits, MNOS technology.
    /// </summary>
    /// <remarks>
    /// <para><b>What the chip does (GI EAROM handbook 1983, p.29-33)</b></para>
    /// Four modes on the C0/C1 pins, latched with /CE:
    ///  - Read: the addressed word appears on D0-D3.
    ///  - Write: D0-D3 are written into the addressed word. MNOS can only clear bits, so a write
    ///    into a word that was not erased first gives the AND of old and new.
    ///  - Word erase: the addressed word goes to all ones (0xF).
    ///  - Block erase: every word goes to all ones.
    /// Word erase takes 10-20 ms and a write 1-2 ms on the real part; every erase or write is
    /// ended by a dummy read. This model completes each operation at once, which is safe for
    /// firmware that waits the datasheet time (the TDV-2215 does) and reads nothing early.
    /// <para><b>What the chip does not do</b></para>
    /// The chip has no idea of a bus window, of how the mode pins are decoded, or of how an 8-bit
    /// byte is spread over two words: that is board logic and lives in the machine. The packed-byte
    /// helpers below implement the one convention seen so far (TDV-2215: byte n = word n in the low
    /// nibble, word n + 0x200 in the high nibble) for the persistence file.
    /// <para><b>Persistence</b></para>
    /// <see cref="SavePacked"/> and <see cref="LoadPacked"/> move the 1024 words through a 512-byte
    /// packed image. A file whose every low nibble is clear is refused: it was written by an older
    /// reader that masked a 4-bit word with 0xF0, and no real setup has all 512 low nibbles clear.
    /// </remarks>
    [Chip(0,
        Name = "ER3400 EAROM",
        Description = "4096-bit electrically alterable ROM, 1024 words x 4 bits, MNOS (read / write / word erase / block erase)",
        Manufacturer = "General Instrument",
        PartNumber = "ER3400",
        Year = 1979)]
    public sealed class Er3400 : ChipBase, IBatteryBackedMemory
    {
        private readonly byte[] _words = new byte[WordCount];
        private readonly string _nvramId;
        private bool _dirty;

        /// <summary>
        /// Number of 4-bit words on the chip.
        /// </summary>
        public const int WordCount = 1024;

        /// <summary>
        /// Number of bytes in the packed image: two words per byte.
        /// </summary>
        public const int PackedByteCount = WordCount / 2;

        /// <summary>
        /// Value of an erased word: all four bits set.
        /// </summary>
        public const byte ErasedWord = 0x0F;

        /// <summary>
        /// Word address mask (A0-A9).
        /// </summary>
        public const int AddressMask = WordCount - 1;

        /// <summary>
        /// Raised after every write or erase that changed a word.
        /// </summary>
        public event Er3400ContentsChanged? OnContentsChanged;

        /// <summary>
        /// Creates a chip in the erased state (every word 0xF).
        /// </summary>
        /// <param name="name">
        /// Diagnostic name for logging and the chip browser.
        /// </param>
        /// <param name="nvramId">
        /// Identifier of the battery-backed image the machine saves and restores through
        /// <see cref="IBatteryBackedMemory"/>; becomes the file name in the machine's NVRAM folder.
        /// </param>
        public Er3400(string name = "ER3400 EAROM", string nvramId = "er3400")
        {
            Name = name;
            _nvramId = nvramId;
            EraseBlock();
            _dirty = false;
        }

        /// <summary>
        /// True when a write or erase landed since the last <see cref="ClearDirty"/>.
        /// </summary>
        public bool IsDirty => _dirty;

        /// <summary>
        /// Identifier of the battery-backed image, the file name in the machine's NVRAM folder.
        /// </summary>
        public string NvramId => _nvramId;

        /// <summary>
        /// Size of the packed image in bytes: two words per byte.
        /// </summary>
        public int NvramSize => PackedByteCount;

        /// <summary>
        /// True when a write or erase landed since the image was last saved.
        /// </summary>
        public bool NvramDirty => _dirty;

        /// <summary>
        /// The 512-byte packed image, see <see cref="SavePacked"/>.
        /// </summary>
        /// <returns>
        /// A fresh array with the packed contents.
        /// </returns>
        public byte[] GetNvramSnapshot()
        {
            byte[] image = new byte[PackedByteCount];
            SavePacked(image);
            return image;
        }

        /// <summary>
        /// Restores the packed image, see <see cref="LoadPacked"/>. A refused image leaves the
        /// contents alone.
        /// </summary>
        /// <param name="data">
        /// The saved image.
        /// </param>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            LoadPacked(data);
        }

        /// <summary>
        /// Clears the dirty flag after the machine saved the image.
        /// </summary>
        public void ClearNvramDirty()
        {
            _dirty = false;
        }

        /// <summary>
        /// Read mode: returns the addressed 4-bit word on D0-D3 (bits 4-7 are zero).
        /// </summary>
        /// <param name="address">
        /// Word address; only A0-A9 are used.
        /// </param>
        /// <returns>
        /// The stored word, 0x0..0xF.
        /// </returns>
        public byte ReadWord(int address)
        {
            return _words[address & AddressMask];
        }

        /// <summary>
        /// Write mode: stores D0-D3 into the addressed word. MNOS can only clear bits, so the word
        /// becomes old AND new; erase first to store an arbitrary value.
        /// </summary>
        /// <param name="address">
        /// Word address; only A0-A9 are used.
        /// </param>
        /// <param name="data">
        /// The 4-bit word on D0-D3; bits 4-7 are ignored.
        /// </param>
        public void WriteWord(int address, byte data)
        {
            int index = address & AddressMask;
            byte word = (byte)(_words[index] & data & 0x0F);
            if (word != _words[index])
            {
                _words[index] = word;
                MarkDirty();
            }
        }

        /// <summary>
        /// Word erase mode: the addressed word goes to all ones.
        /// </summary>
        /// <param name="address">
        /// Word address; only A0-A9 are used.
        /// </param>
        public void EraseWord(int address)
        {
            int index = address & AddressMask;
            if (_words[index] != ErasedWord)
            {
                _words[index] = ErasedWord;
                MarkDirty();
            }
        }

        /// <summary>
        /// Block erase mode: every word goes to all ones.
        /// </summary>
        public void EraseBlock()
        {
            for (int i = 0; i < WordCount; i++)
            {
                _words[i] = ErasedWord;
            }
            MarkDirty();
        }

        /// <summary>
        /// Programs a word directly (the programmer path: factory contents, file load). Does not
        /// model erase-before-write and does not mark the chip dirty.
        /// </summary>
        /// <param name="address">
        /// Word address; only A0-A9 are used.
        /// </param>
        /// <param name="data">
        /// The 4-bit word; bits 4-7 are ignored.
        /// </param>
        public void ProgramWord(int address, byte data)
        {
            _words[address & AddressMask] = (byte)(data & 0x0F);
        }

        /// <summary>
        /// Programs one packed byte: low nibble into word <paramref name="byteAddress"/>, high nibble
        /// into word <paramref name="byteAddress"/> + 0x200. Programmer path, no dirty flag.
        /// </summary>
        /// <param name="byteAddress">
        /// Packed byte address, 0..511.
        /// </param>
        /// <param name="value">
        /// The byte to store.
        /// </param>
        public void ProgramPackedByte(int byteAddress, byte value)
        {
            int low = byteAddress & (PackedByteCount - 1);
            _words[low] = (byte)(value & 0x0F);
            _words[low + PackedByteCount] = (byte)((value >> 4) & 0x0F);
        }

        /// <summary>
        /// Reads one packed byte: word <paramref name="byteAddress"/> in the low nibble, word
        /// <paramref name="byteAddress"/> + 0x200 in the high nibble.
        /// </summary>
        /// <param name="byteAddress">
        /// Packed byte address, 0..511.
        /// </param>
        /// <returns>
        /// The packed byte.
        /// </returns>
        public byte ReadPackedByte(int byteAddress)
        {
            int low = byteAddress & (PackedByteCount - 1);
            return (byte)(_words[low] | (_words[low + PackedByteCount] << 4));
        }

        /// <summary>
        /// Copies the contents into a 512-byte packed image.
        /// </summary>
        /// <param name="image">
        /// Destination, at least <see cref="PackedByteCount"/> bytes.
        /// </param>
        public void SavePacked(Span<byte> image)
        {
            if (image.Length < PackedByteCount)
            {
                throw new ArgumentException($"image must hold {PackedByteCount} bytes", nameof(image));
            }
            for (int i = 0; i < PackedByteCount; i++)
            {
                image[i] = (byte)(_words[i] | (_words[i + PackedByteCount] << 4));
            }
        }

        /// <summary>
        /// Loads the contents from a 512-byte packed image.
        /// </summary>
        /// <param name="image">
        /// The image. Anything but exactly <see cref="PackedByteCount"/> bytes is refused.
        /// </param>
        /// <returns>
        /// True when the image was loaded. False when the length is wrong or when every low nibble
        /// is clear (an image written by the old broken reader).
        /// </returns>
        public bool LoadPacked(ReadOnlySpan<byte> image)
        {
            if (image.Length != PackedByteCount)
            {
                return false;
            }

            bool anyLowNibbleSet = false;
            for (int i = 0; i < PackedByteCount; i++)
            {
                if ((image[i] & 0x0F) != 0)
                {
                    anyLowNibbleSet = true;
                    break;
                }
            }
            if (!anyLowNibbleSet)
            {
                return false;
            }

            for (int i = 0; i < PackedByteCount; i++)
            {
                _words[i] = (byte)(image[i] & 0x0F);
                _words[i + PackedByteCount] = (byte)((image[i] >> 4) & 0x0F);
            }
            _dirty = false;
            return true;
        }

        /// <summary>
        /// Clears the dirty flag after the machine saved the image.
        /// </summary>
        public void ClearDirty()
        {
            _dirty = false;
        }

        /// <summary>
        /// Power-on reset. Non-volatile contents survive; nothing to do.
        /// </summary>
        public override void Reset()
        {
        }

        private void MarkDirty()
        {
            _dirty = true;
            OnContentsChanged?.Invoke();
        }
    }
}
