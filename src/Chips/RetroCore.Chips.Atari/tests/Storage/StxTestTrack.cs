//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace RetroCore.Chips.Atari.Tests.Storage
{
    /// <summary>
    /// One sector for <see cref="StxTestTrack"/>: its descriptor and what belongs to it.
    /// </summary>
    internal sealed class StxTestSector
    {
        public uint DataOffset;
        public int BitPosition;
        public int ReadTime;
        public byte Track;
        public byte Head;
        public byte Number;
        public byte SizeCode = 2;
        public byte CrcFirst;
        public byte CrcSecond;
        public byte Flags;

        /// <summary>
        /// The mask bytes in the fuzzy mask record, or null.
        /// </summary>
        public byte[]? Mask;
    }

    /// <summary>
    /// Writes one track record of a Pasti (.stx) file, record after record as the format description
    /// lists them, with every field free, so that tests can also write wrong ones.
    /// </summary>
    /// <remarks>
    /// Source: Jean Louis-Guérin, "Pasti File Documentation", version 0.5, chapter 2.2: the track
    /// descriptor, the sector descriptors, the fuzzy mask record, the track data record (track image,
    /// then sector images) and the timing record.
    /// </remarks>
    internal sealed class StxTestTrack
    {
        public const int HasDescriptors = 0x01;
        public const int HasImage = 0x40;
        public const int HasSyncOffset = 0x80;
        public const int DescriptorSize = 16;

        public int Flags;
        public int TrackLength = 6250;
        public byte TrackNumber;
        public byte TrackType;

        /// <summary>
        /// The sector count to write, or -1 for the number of <see cref="Sectors"/>.
        /// </summary>
        public int SectorCount = -1;

        /// <summary>
        /// The record size to write, or -1 for the true one.
        /// </summary>
        public long RecordSize = -1;

        /// <summary>
        /// The size of the fuzzy mask record to write, or -1 for the true one.
        /// </summary>
        public long FuzzyCount = -1;

        /// <summary>
        /// The size of the track image to write, or -1 for the true one.
        /// </summary>
        public int ImageSize = -1;

        public readonly List<StxTestSector> Sectors = new List<StxTestSector>();
        public int SyncOffset;
        public byte[] Image = Array.Empty<byte>();

        /// <summary>
        /// The bytes after the track image: the sector images.
        /// </summary>
        public byte[] SectorImages = Array.Empty<byte>();

        /// <summary>
        /// The timing values for the timing record, or null for a track without one.
        /// </summary>
        public int[]? Timing;

        /// <summary>
        /// Bytes at the end of the record that belong to nothing.
        /// </summary>
        public int Padding;

        private static void Word(List<byte> to, int value)
        {
            to.Add((byte)value);
            to.Add((byte)(value >> 8));
        }

        private static void Long(List<byte> to, long value)
        {
            Word(to, (int)(value & 0xFFFF));
            Word(to, (int)((value >> 16) & 0xFFFF));
        }

        /// <summary>
        /// The bytes of the whole track record.
        /// </summary>
        public byte[] ToBytes()
        {
            List<byte> body = new List<byte>();
            int fuzzy = 0;
            if ((Flags & HasDescriptors) != 0)
            {
                for (int i = 0; i < Sectors.Count; i++)
                {
                    StxTestSector sector = Sectors[i];
                    Long(body, sector.DataOffset);
                    Word(body, sector.BitPosition);
                    Word(body, sector.ReadTime);
                    body.Add(sector.Track);
                    body.Add(sector.Head);
                    body.Add(sector.Number);
                    body.Add(sector.SizeCode);
                    body.Add(sector.CrcFirst);
                    body.Add(sector.CrcSecond);
                    body.Add(sector.Flags);
                    body.Add(0); // reserved
                }

                for (int i = 0; i < Sectors.Count; i++)
                {
                    byte[]? mask = Sectors[i].Mask;
                    if (mask != null)
                    {
                        body.AddRange(mask);
                        fuzzy += mask.Length;
                    }
                }
            }

            if ((Flags & HasImage) != 0)
            {
                if ((Flags & HasSyncOffset) != 0)
                {
                    Word(body, SyncOffset);
                }

                Word(body, ImageSize >= 0 ? ImageSize : Image.Length);
                body.AddRange(Image);
            }

            body.AddRange(SectorImages);
            if (Timing != null)
            {
                Word(body, 5);
                Word(body, 4 + (Timing.Length * 2)); // the size counts these four bytes too
                for (int i = 0; i < Timing.Length; i++)
                {
                    body.Add((byte)(Timing[i] >> 8)); // "the only place where big-endian storage is used"
                    body.Add((byte)Timing[i]);
                }
            }

            for (int i = 0; i < Padding; i++)
            {
                body.Add(0xEE);
            }

            List<byte> record = new List<byte>();
            Long(record, RecordSize >= 0 ? RecordSize : DescriptorSize + body.Count);
            Long(record, FuzzyCount >= 0 ? FuzzyCount : fuzzy);
            Word(record, SectorCount >= 0 ? SectorCount : Sectors.Count);
            Word(record, Flags);
            Word(record, TrackLength);
            record.Add(TrackNumber);
            record.Add(TrackType);
            record.AddRange(body);
            return record.ToArray();
        }

        /// <summary>
        /// A whole file: the file descriptor (chapter 2.1) and the track records.
        /// </summary>
        public static byte[] File(byte revision, params StxTestTrack[] tracks)
        {
            List<byte> file = new List<byte>();
            byte[] descriptor = new byte[16];
            descriptor[0] = (byte)'R';
            descriptor[1] = (byte)'S';
            descriptor[2] = (byte)'Y';
            BinaryPrimitives.WriteUInt16LittleEndian(descriptor.AsSpan(4), 3);
            BinaryPrimitives.WriteUInt16LittleEndian(descriptor.AsSpan(6), 1);
            descriptor[10] = (byte)tracks.Length;
            descriptor[11] = revision;
            descriptor[12] = 1;
            file.AddRange(descriptor);
            for (int i = 0; i < tracks.Length; i++)
            {
                file.AddRange(tracks[i].ToBytes());
            }

            return file.ToArray();
        }

        /// <summary>
        /// Bytes that differ from one place to the next and from one seed to another.
        /// </summary>
        public static byte[] Pattern(int length, int seed)
        {
            byte[] bytes = new byte[length];
            for (int i = 0; i < length; i++)
            {
                bytes[i] = (byte)((i * 7) + (i >> 8) + (seed * 41));
            }

            return bytes;
        }
    }
}
