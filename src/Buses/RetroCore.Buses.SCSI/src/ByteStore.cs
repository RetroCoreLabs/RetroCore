//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// One of the small types a SCSI target is built from: a store of bytes, the stores a target can send
// from and take into, the line of steps that answer a command, and the working state of a target.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.

using System.Buffers.Binary;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// A store of bytes with the big-endian reads and writes SCSI data is made of.
    /// </summary>
    /// <remarks>
    /// Every field of more than one byte in SCSI has its highest byte first (S2 7.1.1 and the
    /// command and data tables that follow it).
    /// </remarks>
    internal sealed class ByteStore
    {
        // A field and not a property: every byte on the bus goes through it.

        /// <summary>
        /// The bytes.
        /// </summary>
        internal byte[] Bytes;

        /// <summary>
        /// Makes a store around an array. The array is used, not copied.
        /// </summary>
        /// <param name="bytes">
        /// The bytes of the store.
        /// </param>
        public ByteStore(byte[] bytes)
        {
            Bytes = bytes;
        }

        /// <summary>
        /// Makes a store of zero bytes.
        /// </summary>
        /// <param name="len">
        /// The number of bytes.
        /// </param>
        public ByteStore(int len)
        {
            Bytes = new byte[len];
        }

        /// <summary>
        /// Gets the number of bytes.
        /// </summary>
        public int Length => Bytes.Length;

        /// <summary>
        /// Gets the array behind the store.
        /// </summary>
        public byte[] InternalArray => Bytes;

        /// <summary>
        /// Gets or sets one byte.
        /// </summary>
        /// <param name="index">
        /// The position of the byte.
        /// </param>
        public byte this[int index]
        {
            get => Bytes[index];
            set => Bytes[index] = value;
        }

        /// <summary>
        /// Writes 16 bits, highest byte first.
        /// </summary>
        /// <param name="pos">
        /// The position of the first byte.
        /// </param>
        /// <param name="data">
        /// The value.
        /// </param>
        internal void WriteUInt16BigEndian(int pos, ushort data)
        {
            BinaryPrimitives.WriteUInt16BigEndian(Bytes.AsSpan(pos, 2), data);
        }

        /// <summary>
        /// Writes 24 bits, highest byte first.
        /// </summary>
        /// <param name="pos">
        /// The position of the first byte.
        /// </param>
        /// <param name="value">
        /// The value; its top eight bits are not written.
        /// </param>
        internal void WriteUInt24BigEndian(int pos, uint value)
        {
            Bytes[pos] = (byte)(value >> 16);
            Bytes[pos + 1] = (byte)(value >> 8);
            Bytes[pos + 2] = (byte)value;
        }

        /// <summary>
        /// Writes 32 bits, highest byte first.
        /// </summary>
        /// <param name="pos">
        /// The position of the first byte.
        /// </param>
        /// <param name="data">
        /// The value.
        /// </param>
        internal void WriteUInt32BigEndian(int pos, uint data)
        {
            BinaryPrimitives.WriteUInt32BigEndian(Bytes.AsSpan(pos, 4), data);
        }

        /// <summary>
        /// Writes a signed value of 32 bits, highest byte first.
        /// </summary>
        /// <param name="pos">
        /// The position of the first byte.
        /// </param>
        /// <param name="data">
        /// The value.
        /// </param>
        internal void WriteInt32BigEndian(int pos, int data)
        {
            BinaryPrimitives.WriteInt32BigEndian(Bytes.AsSpan(pos, 4), data);
        }

        /// <summary>
        /// Reads 16 bits, highest byte first.
        /// </summary>
        /// <param name="pos">
        /// The position of the first byte.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        internal ushort ReadUInt16BigEndian(int pos)
        {
            return BinaryPrimitives.ReadUInt16BigEndian(Bytes.AsSpan(pos, 2));
        }

        /// <summary>
        /// Reads 24 bits, highest byte first.
        /// </summary>
        /// <param name="pos">
        /// The position of the first byte.
        /// </param>
        /// <returns>
        /// The value, 0 to FFFFFFh.
        /// </returns>
        internal uint ReadUInt24BigEndian(int pos)
        {
            return ((uint)Bytes[pos] << 16) | ((uint)Bytes[pos + 1] << 8) | Bytes[pos + 2];
        }

        /// <summary>
        /// Reads 24 bits, highest byte first, as a signed value.
        /// </summary>
        /// <param name="pos">
        /// The position of the first byte.
        /// </param>
        /// <returns>
        /// The value, -800000h to 7FFFFFh.
        /// </returns>
        internal int ReadInt24BigEndian(int pos)
        {
            // The shift up puts bit 23 into the sign bit; the arithmetic shift down copies it.
            return (int)(ReadUInt24BigEndian(pos) << 8) >> 8;
        }

        /// <summary>
        /// Reads 32 bits, highest byte first.
        /// </summary>
        /// <param name="pos">
        /// The position of the first byte.
        /// </param>
        /// <returns>
        /// The 32 bits as a signed value.
        /// </returns>
        internal int ReadInt32BigEndian(int pos)
        {
            return BinaryPrimitives.ReadInt32BigEndian(Bytes.AsSpan(pos, 4));
        }

        /// <summary>
        /// Sets every byte to one value.
        /// </summary>
        /// <param name="data">
        /// The value.
        /// </param>
        internal void Fill(byte data)
        {
            Bytes.AsSpan().Fill(data);
        }

        /// <summary>
        /// Sets a run of bytes to one value.
        /// </summary>
        /// <param name="start">
        /// The position of the first byte.
        /// </param>
        /// <param name="count">
        /// The number of bytes.
        /// </param>
        /// <param name="data">
        /// The value.
        /// </param>
        internal void Fill(int start, int count, byte data)
        {
            Bytes.AsSpan(start, count).Fill(data);
        }

        /// <summary>
        /// Writes a text, one byte for each character.
        /// </summary>
        /// <param name="start">
        /// The position of the first character.
        /// </param>
        /// <param name="text">
        /// The text. SCSI text fields hold ASCII (S2 8.2.5.1, the vendor and product fields of the
        /// INQUIRY data), so only the low eight bits of each character are written.
        /// </param>
        internal void WriteText(int start, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                Bytes[start + i] = (byte)text[i];
            }
        }

        /// <summary>
        /// Copies a run of bytes into another store.
        /// </summary>
        /// <param name="start">
        /// The position of the first byte in this store.
        /// </param>
        /// <param name="len">
        /// The number of bytes.
        /// </param>
        /// <param name="dest">
        /// The store that takes the bytes.
        /// </param>
        /// <param name="offset">
        /// The position of the first byte in the other store.
        /// </param>
        internal void CopyData(int start, int len, ByteStore dest, int offset)
        {
            Bytes.AsSpan(start, len).CopyTo(dest.Bytes.AsSpan(offset, len));
        }
    }
}
