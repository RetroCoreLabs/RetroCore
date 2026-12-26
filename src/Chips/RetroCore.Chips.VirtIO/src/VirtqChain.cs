//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Virtual I/O Device (VIRTIO) Version 1.2, section 2.7.5 "The Virtqueue Descriptor Table"
//   and 2.7.4 "Message Framing".
//

using System;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// The buffers of one descriptor chain: the device-readable ones first, then the
    /// device-writable ones, each read or written as one run of bytes.
    /// </summary>
    /// <remarks>
    /// Message framing does not depend on how the driver split the request into descriptors
    /// (section 2.7.4), so a device reads its header and data at offsets into the readable run
    /// and writes its data and status at offsets into the writable run. A failed DMA sets
    /// <see cref="Faulted"/>; the transport then marks the device as needing a reset.
    /// One instance per transport is reused for every chain.
    /// </remarks>
    public sealed class VirtqChain
    {
        private readonly ulong[] _address;
        private readonly uint[] _length;
        private readonly VirtioDmaRead _read;
        private readonly VirtioDmaWrite _write;
        private int _count;
        private int _firstWritable;
        private uint _readable;
        private uint _writable;
        private bool _faulted;

        /// <summary>
        /// Builds an empty chain that holds up to <paramref name="capacity"/> descriptors.
        /// </summary>
        /// <param name="capacity">
        /// Most descriptors one chain can have: the largest queue size.
        /// </param>
        /// <param name="read">
        /// Guest memory read.
        /// </param>
        /// <param name="write">
        /// Guest memory write.
        /// </param>
        public VirtqChain(int capacity, VirtioDmaRead read, VirtioDmaWrite write)
        {
            _address = new ulong[capacity];
            _length = new uint[capacity];
            _read = read;
            _write = write;
        }

        /// <summary>
        /// Total length of the device-readable buffers.
        /// </summary>
        public uint ReadableLength => _readable;

        /// <summary>
        /// Total length of the device-writable buffers.
        /// </summary>
        public uint WritableLength => _writable;

        /// <summary>
        /// Number of descriptors in the chain.
        /// </summary>
        public int Count => _count;

        /// <summary>
        /// True once a guest memory access failed.
        /// </summary>
        public bool Faulted => _faulted;

        /// <summary>
        /// Reads bytes from the device-readable run.
        /// </summary>
        /// <param name="offset">
        /// Offset into the readable run.
        /// </param>
        /// <param name="destination">
        /// Receives the bytes.
        /// </param>
        /// <returns>
        /// False when the run is shorter than <paramref name="offset"/> plus the length, or the
        /// guest memory read failed.
        /// </returns>
        public bool Read(uint offset, Span<byte> destination)
        {
            if ((ulong)offset + (ulong)destination.Length > _readable) return false;
            return Copy(0, _firstWritable, offset, destination, ReadOnlySpan<byte>.Empty);
        }

        /// <summary>
        /// Writes bytes into the device-writable run.
        /// </summary>
        /// <param name="offset">
        /// Offset into the writable run.
        /// </param>
        /// <param name="source">
        /// The bytes.
        /// </param>
        /// <returns>
        /// False when the run is shorter than <paramref name="offset"/> plus the length, or the
        /// guest memory write failed.
        /// </returns>
        public bool Write(uint offset, ReadOnlySpan<byte> source)
        {
            if ((ulong)offset + (ulong)source.Length > _writable) return false;
            return Copy(_firstWritable, _count, offset, Span<byte>.Empty, source);
        }

        /// <summary>
        /// Empties the chain before the transport walks the next one.
        /// </summary>
        internal void Clear()
        {
            _count = 0;
            _firstWritable = 0;
            _readable = 0;
            _writable = 0;
            _faulted = false;
        }

        /// <summary>
        /// Appends one descriptor.
        /// </summary>
        /// <param name="address">
        /// Guest physical address of the buffer.
        /// </param>
        /// <param name="length">
        /// Buffer length.
        /// </param>
        /// <param name="writable">
        /// True for a device-writable buffer (VIRTQ_DESC_F_WRITE).
        /// </param>
        /// <returns>
        /// False when the chain is full, or a readable buffer follows a writable one, which the
        /// driver must never do (section 2.7.4.2).
        /// </returns>
        internal bool Add(ulong address, uint length, bool writable)
        {
            if (_count == _address.Length) return false;
            if (writable)
            {
                _writable += length;
            }
            else
            {
                if (_writable != 0 || _firstWritable != _count) return false;
                _readable += length;
                _firstWritable = _count + 1;
            }
            _address[_count] = address;
            _length[_count] = length;
            _count++;
            return true;
        }

        // Copies between the run made of descriptors first..end-1 and a host buffer. Exactly one
        // of into and from is non-empty: into for a read from the guest, from for a write to it.
        private bool Copy(int first, int end, uint offset, Span<byte> into, ReadOnlySpan<byte> from)
        {
            int remaining = into.Length + from.Length;
            int done = 0;
            for (int i = first; i < end && remaining > 0; i++)
            {
                uint length = _length[i];
                if (offset >= length)
                {
                    offset -= length;
                    continue;
                }
                int piece = (int)Math.Min((uint)remaining, length - offset);
                ulong address = _address[i] + offset;
                bool ok = into.Length != 0
                    ? _read(address, into.Slice(done, piece))
                    : _write(address, from.Slice(done, piece));
                if (!ok)
                {
                    _faulted = true;
                    return false;
                }
                done += piece;
                remaining -= piece;
                offset = 0;
            }
            return true;
        }
    }
}
