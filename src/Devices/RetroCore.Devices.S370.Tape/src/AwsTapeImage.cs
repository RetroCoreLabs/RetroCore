//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using RetroIO.Storage.Compression;

namespace RetroCore.Devices.S370.Tape
{
    /// <summary>
    /// A tape image file in the AWS format, or in the HET format (AWS with compressed blocks).
    /// The tape is a list of blocks and tape marks; the drive moves over it by block number.
    /// </summary>
    /// <remarks>
    /// <para><b>Format.</b> Every piece of data is preceded by a six-byte header:</para>
    /// <para>
    ///  - bytes 0-1: length of the data that follows this header, little endian;
    ///  - bytes 2-3: length of the data that followed the previous header, little endian
    ///    (0 for the first header);
    ///  - byte 4, flags 1: 0x80 start of a block, 0x40 tape mark, 0x20 end of a block; in a HET
    ///    file the low two bits give the compression (1 zlib, 2 bzip2);
    ///  - byte 5, flags 2: 0 (0x80: the block is one zlib stream, see below).
    /// </para>
    /// <para>A block longer than one header can carry is split into several pieces: the first
    /// has the start flag, the last the end flag. A tape mark is a header with the tape-mark flag
    /// and no data. In a HET file the pieces of one compressed block are joined and then
    /// decompressed as one zlib stream.</para>
    /// <para><b>Sources.</b> No IBM document describes this format. The layout is from the
    /// published descriptions at cbttape.org ("AWSTAPE Utilities and Information", Sam Golob,
    /// December 2001) and xmi.readthedocs.io ("Understanding Virtual Tape Files"); the flag-byte
    /// split and the HET compression bits were checked against the published open-source HET
    /// library header as a specification only.</para>
    /// <para>bzip2-compressed HET blocks (compression 2) are decoded with RetroIO's
    /// <see cref="Bzip2Decoder"/>, written from the published bzip2 format description.</para>
    /// <para>Flags byte 2 = 0x80 marks a block as one zlib stream as well (a third-party writer's
    /// way; the block then has no compression bits in flags byte 1). No published description of
    /// it was found at cbttape.org or xmi.readthedocs.io: reference behaviour, no IBM source
    /// found. Both marks on one block make it damaged. Written blocks are always stored
    /// uncompressed, which both formats allow.</para>
    /// </remarks>
    public sealed class AwsTapeImage : IDisposable
    {
        private readonly FileStream _file;
        private readonly string _path;
        private readonly bool _writable;
        private readonly List<Entry> _blocks = new List<Entry>();

        // Sum of the data lengths of blocks 0..i-1, for i = 0..Count (one more than blocks).
        private readonly List<long> _bytesBefore = new List<long>();

        /// <summary>Length of a header in bytes.</summary>
        public const int HeaderLength = 6;

        /// <summary>The most data one header can carry (a 16-bit length).</summary>
        public const int MaxPieceLength = 0xFFFF;

        /// <summary>How long <see cref="Open"/> keeps trying when another program has the file open, in milliseconds.</summary>
        public const int InUseWaitMilliseconds = 2000;

        /// <summary>The pause between two tries of an open that found the file in use, in milliseconds.</summary>
        private const int InUseRetryMilliseconds = 20;

        private const byte FlagStart = 0x80;
        private const byte FlagTapeMark = 0x40;
        private const byte FlagEnd = 0x20;
        private const byte Flags2Zlib = 0x80;
        private const byte CompressionMask = 0x03;
        private const byte CompressionZlib = 0x01;
        private const byte CompressionBzip2 = 0x02;

        /// <summary>CHOSEN: the largest decoded bzip2 block accepted (16 MiB).</summary>
        private const int MaxBzip2BlockLength = 16 * 1024 * 1024;

        private AwsTapeImage(FileStream file, string path, bool writable)
        {
            _file = file;
            _path = path;
            _writable = writable;
            Scan();
        }

        /// <summary>Gets the image file path.</summary>
        public string Path => _path;

        /// <summary>Gets a value indicating whether the image may be written (false = no write enable ring).</summary>
        public bool IsWritable => _writable;

        /// <summary>Gets the number of blocks on the tape, tape marks included.</summary>
        public int BlockCount => _blocks.Count;

        /// <summary>
        /// Open an existing image.
        /// </summary>
        /// <param name="path">The image file.</param>
        /// <param name="writable">False opens it read-only (the reel is file protected).</param>
        /// <returns>The open image.</returns>
        /// <exception cref="InvalidDataException">The file is not a well-formed AWS or HET image.</exception>
        public static AwsTapeImage Open(string path, bool writable)
        {
            ArgumentNullException.ThrowIfNull(path);
            FileStream file = OpenFile(path, writable);
            try
            {
                return new AwsTapeImage(file, path, writable);
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Open the image file. When the system says another program has the file open in a way that
        /// shuts this open out (<see cref="IsInUse"/>), the open is tried again every
        /// <see cref="InUseRetryMilliseconds"/> for up to <see cref="InUseWaitMilliseconds"/>, then
        /// the error is passed on unchanged. A file just written is often held for a moment by the
        /// virus scanner or the search indexer right after it is closed. The same wait as
        /// RetroIO's CKD disk image open, which failed this way in the S/370 tests (2026-12-10).
        /// </summary>
        /// <param name="path">The image file.</param>
        /// <param name="writable">True for read/write with read sharing, false for read with full sharing.</param>
        /// <returns>The open file.</returns>
        private static FileStream OpenFile(string path, bool writable)
        {
            long deadline = Environment.TickCount64 + InUseWaitMilliseconds;
            while (true)
            {
                try
                {
                    return new FileStream(path, FileMode.Open, writable ? FileAccess.ReadWrite : FileAccess.Read, writable ? FileShare.Read : FileShare.ReadWrite);
                }
                catch (IOException e) when (IsInUse(e) && Environment.TickCount64 < deadline)
                {
                    Thread.Sleep(InUseRetryMilliseconds);
                }
            }
        }

        /// <summary>True when the error says another program has the file open.</summary>
        /// <remarks>
        /// Windows gives ERROR_SHARING_VIOLATION (32) or ERROR_LOCK_VIOLATION (33). On other systems
        /// .NET puts an advisory lock on the file and passes on the system's own error for a lock
        /// that is taken, EWOULDBLOCK: 11 on Linux (measured with .NET 11, 2026-12-27), 35 on macOS
        /// (its errno.h; not measured). The same numbers mean other things on Windows, so the
        /// system is asked first. That lock is weaker than the Windows rule: only an open that
        /// shares nothing (FileShare.None) shuts others out, so a file open elsewhere for reading,
        /// or for writing with read sharing, is not reported as in use there.
        /// </remarks>
        /// <param name="e">The error.</param>
        /// <returns>True for a file in use.</returns>
        private static bool IsInUse(IOException e)
        {
            int code = e.HResult & 0xFFFF;
            if (OperatingSystem.IsWindows()) return code == 32 || code == 33;
            return code == (OperatingSystem.IsMacOS() ? 35 : 11);
        }

        /// <summary>
        /// Create a new empty (unwritten) tape image, replacing any file of that name.
        /// </summary>
        /// <param name="path">The image file.</param>
        /// <returns>The open, writable image.</returns>
        public static AwsTapeImage Create(string path)
        {
            ArgumentNullException.ThrowIfNull(path);
            FileStream file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
            return new AwsTapeImage(file, path, true);
        }

        /// <summary>Gets a value indicating whether block <paramref name="index"/> is a tape mark.</summary>
        /// <param name="index">The block number, 0 = first block after load point.</param>
        /// <returns>True for a tape mark.</returns>
        public bool IsTapeMark(int index) => _blocks[index].TapeMark;

        /// <summary>Gets the data length of block <paramref name="index"/> (0 for a tape mark).</summary>
        /// <param name="index">The block number.</param>
        /// <returns>The length in bytes, after decompression.</returns>
        public int BlockLength(int index) => _blocks[index].Length;

        /// <summary>Gets the sum of the data lengths of the blocks before block <paramref name="index"/>.</summary>
        /// <param name="index">The block number, 0 to <see cref="BlockCount"/>.</param>
        /// <returns>The number of data bytes between load point and that block.</returns>
        public long BytesBefore(int index) => _bytesBefore[index];

        /// <summary>
        /// Read the data of block <paramref name="index"/>.
        /// </summary>
        /// <param name="index">The block number; must not be a tape mark.</param>
        /// <returns>The data, decompressed.</returns>
        public byte[] ReadBlock(int index)
        {
            Entry e = _blocks[index];
            if (e.TapeMark) throw new InvalidOperationException("Block " + index + " is a tape mark.");
            byte[] raw = ReadPieces(e);
            if (e.Compression == 0) return raw;
            return Decompress(raw, e.Compression, e.Offset);
        }

        /// <summary>
        /// Remove block <paramref name="index"/> and everything after it: the tape is written
        /// from there on, and what lay beyond is no longer readable.
        /// </summary>
        /// <param name="index">The first block to remove, 0 to <see cref="BlockCount"/>.</param>
        public void Truncate(int index)
        {
            ThrowIfReadOnly();
            if (index < 0 || index > _blocks.Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (index == _blocks.Count) return;
            _file.SetLength(_blocks[index].Offset);
            _blocks.RemoveRange(index, _blocks.Count - index);
            _bytesBefore.RemoveRange(index + 1, _bytesBefore.Count - index - 1);
            _file.Flush();
        }

        /// <summary>
        /// Write a data block at the end of the tape (after <see cref="Truncate"/> to the
        /// position), split into pieces of at most <see cref="MaxPieceLength"/> bytes.
        /// </summary>
        /// <param name="data">The block; at least one byte.</param>
        public void AppendBlock(ReadOnlySpan<byte> data)
        {
            ThrowIfReadOnly();
            if (data.Length == 0) throw new ArgumentException("A data block has at least one byte.", nameof(data));
            long offset = _file.Length;
            int previous = PreviousPieceLength();
            int done = 0;
            int pieces = 0;
            int last = 0;
            while (done < data.Length)
            {
                int n = Math.Min(MaxPieceLength, data.Length - done);
                byte flags = 0;
                if (done == 0) flags |= FlagStart;
                if (done + n == data.Length) flags |= FlagEnd;
                WriteHeader(offset + done + (pieces * HeaderLength), n, previous, flags);
                _file.Write(data.Slice(done, n));
                previous = n;
                last = n;
                done += n;
                pieces++;
            }

            _file.Flush();
            AddEntry(new Entry(offset, data.Length, false, 0, last));
        }

        /// <summary>Write a tape mark at the end of the tape.</summary>
        public void AppendTapeMark()
        {
            ThrowIfReadOnly();
            long offset = _file.Length;
            WriteHeader(offset, 0, PreviousPieceLength(), FlagTapeMark);
            _file.Flush();
            AddEntry(new Entry(offset, 0, true, 0, 0));
        }

        /// <inheritdoc/>
        public void Dispose() => _file.Dispose();

        /// <summary>Walk every header once and build the block list.</summary>
        private void Scan()
        {
            _blocks.Clear();
            _bytesBefore.Clear();
            _bytesBefore.Add(0);
            long length = _file.Length;
            long at = 0;
            int previous = 0;
            Span<byte> h = stackalloc byte[HeaderLength];
            while (at < length)
            {
                long blockStart = at;
                ReadHeader(at, length, h);
                int clen = h[0] | (h[1] << 8);
                int plen = h[2] | (h[3] << 8);
                byte f1 = h[4];
                CheckHeader(at, plen, previous, h[5]);
                if ((f1 & FlagTapeMark) != 0)
                {
                    if (clen != 0) throw Bad(at, "a tape mark header with data length " + clen);
                    at += HeaderLength;
                    previous = 0;
                    AddEntry(new Entry(blockStart, 0, true, 0, 0));
                    continue;
                }

                if ((f1 & FlagStart) == 0) throw Bad(at, "a block that does not begin with a start-of-block header");
                byte flags2 = h[5];
                byte compression = (byte)(f1 & CompressionMask);
                if (flags2 != 0)
                {
                    if (compression != 0) throw Bad(at, "a block marked compressed in both flag bytes");
                    compression = CompressionZlib;
                }

                if (compression == CompressionMask) throw Bad(at, "unknown compression method 3");

                // Follow the pieces to the end-of-block header.
                long raw = 0;
                while (true)
                {
                    raw += clen;
                    at += HeaderLength + clen;
                    if (at > length) throw Bad(blockStart, "a block running past the end of the file");
                    previous = clen;
                    if ((f1 & FlagEnd) != 0) break;
                    if (at >= length) throw Bad(blockStart, "a block with no end-of-block header");
                    ReadHeader(at, length, h);
                    clen = h[0] | (h[1] << 8);
                    plen = h[2] | (h[3] << 8);
                    f1 = h[4];
                    CheckHeader(at, plen, previous, h[5]);
                    if ((f1 & (FlagStart | FlagTapeMark)) != 0) throw Bad(at, "a new block or tape mark inside a block");
                    if (h[5] != flags2 || (flags2 == 0 ? (f1 & CompressionMask) != compression : (f1 & CompressionMask) != 0)) throw Bad(at, "pieces of one block with different compression");
                }

                if (raw > int.MaxValue) throw Bad(blockStart, "a block longer than 2 GB");
                int dataLength = (int)raw;
                if (compression != 0)
                {
                    // The block length the drive passes over is the decompressed one.
                    Entry tmp = new Entry(blockStart, (int)raw, false, compression, previous);
                    dataLength = Decompress(ReadPieces(tmp), compression, blockStart).Length;
                }

                AddEntry(new Entry(blockStart, dataLength, false, compression, previous));
            }
        }

        private void CheckHeader(long at, int plen, int previous, byte flags2)
        {
            if (flags2 != 0 && flags2 != Flags2Zlib) throw Bad(at, "flags byte 2 = 0x" + flags2.ToString("X2"));
            if (plen != previous) throw Bad(at, "previous length " + plen + " where the previous piece held " + previous);
        }

        private void ReadHeader(long at, long length, Span<byte> h)
        {
            if (at + HeaderLength > length) throw Bad(at, "a header cut short by the end of the file");
            _file.Position = at;
            _file.ReadExactly(h);
        }

        private byte[] ReadPieces(Entry e)
        {
            // Pass 1: total stored length, so the result is one array.
            Span<byte> h = stackalloc byte[HeaderLength];
            long at = e.Offset;
            long length = _file.Length;
            int total = 0;
            while (true)
            {
                ReadHeader(at, length, h);
                int clen = h[0] | (h[1] << 8);
                total += clen;
                at += HeaderLength + clen;
                if ((h[4] & FlagEnd) != 0) break;
            }

            byte[] data = new byte[total];
            at = e.Offset;
            int done = 0;
            while (done < total || total == 0)
            {
                ReadHeader(at, length, h);
                int clen = h[0] | (h[1] << 8);
                _file.ReadExactly(data, done, clen);
                done += clen;
                at += HeaderLength + clen;
                if ((h[4] & FlagEnd) != 0) break;
            }

            return data;
        }

        private byte[] Decompress(byte[] raw, byte compression, long at)
        {
            if (compression == CompressionBzip2) return DecompressBzip2(raw, at);
            if (compression != CompressionZlib) throw Bad(at, "unknown compression " + compression);
            try
            {
                using MemoryStream input = new MemoryStream(raw, false);
                using ZLibStream z = new ZLibStream(input, CompressionMode.Decompress);
                using MemoryStream output = new MemoryStream();
                z.CopyTo(output);
                return output.ToArray();
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException("Tape image " + _path + " at offset " + at + ": the zlib data of the block does not decompress.", ex);
            }
        }

        /// <summary>
        /// Decode one bzip2-compressed block. The format stores no decoded length, so the
        /// output buffer starts at 64 KiB and doubles while the decoder reports it too small.
        /// CHOSEN limit: 16 MiB, far past any channel block; a block that decodes to more, or
        /// damaged data, is reported as damaged.
        /// </summary>
        private byte[] DecompressBzip2(byte[] raw, long at)
        {
            int size = 64 * 1024;
            while (true)
            {
                byte[] output = new byte[size];
                try
                {
                    int n = Bzip2Decoder.Decompress(raw, output);
                    return output.AsSpan(0, n).ToArray();
                }
                catch (InvalidDataException ex)
                {
                    if (size >= MaxBzip2BlockLength)
                    {
                        throw new InvalidDataException("Tape image " + _path + " at offset " + at + ": the bzip2 data of the block does not decompress.", ex);
                    }

                    size *= 2;
                }
            }
        }

        private void WriteHeader(long at, int clen, int plen, byte flags)
        {
            Span<byte> h = stackalloc byte[HeaderLength];
            h[0] = (byte)clen;
            h[1] = (byte)(clen >> 8);
            h[2] = (byte)plen;
            h[3] = (byte)(plen >> 8);
            h[4] = flags;
            h[5] = 0;
            _file.Position = at;
            _file.Write(h);
        }

        private int PreviousPieceLength() => _blocks.Count == 0 ? 0 : _blocks[_blocks.Count - 1].LastPieceLength;

        private void AddEntry(Entry e)
        {
            _blocks.Add(e);
            _bytesBefore.Add(_bytesBefore[_bytesBefore.Count - 1] + e.Length);
        }

        private void ThrowIfReadOnly()
        {
            if (!_writable) throw new InvalidOperationException("Tape image " + _path + " is read-only.");
        }

        private InvalidDataException Bad(long at, string what) =>
            new InvalidDataException("Tape image " + _path + " at offset " + at + ": " + what + ".");

        /// <summary>One block or tape mark: where its first header is and what it holds.</summary>
        private readonly struct Entry
        {
            public readonly long Offset;
            public readonly int Length;
            public readonly bool TapeMark;
            public readonly byte Compression;
            public readonly int LastPieceLength;

            public Entry(long offset, int length, bool tapeMark, byte compression, int lastPieceLength)
            {
                Offset = offset;
                Length = length;
                TapeMark = tapeMark;
                Compression = compression;
                LastPieceLength = lastPieceLength;
            }
        }
    }
}
