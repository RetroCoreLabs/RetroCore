//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Virtual I/O Device (VIRTIO), "Entropy Device" chapter (device ID 4, one requestq, no
//   feature bits, no configuration; "Device Operation" and its device requirements), read in
//   the specification's source at revision virtio-v1.4-cs01.
//

using System;
using System.Security.Cryptography;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// Fills a buffer with entropy for a <see cref="VirtioRng"/>.
    /// </summary>
    /// <param name="destination">
    /// The bytes to fill.
    /// </param>
    public delegate void VirtioEntropySource(Span<byte> destination);

    /// <summary>
    /// The virtio-rng (entropy) device: one request queue whose device-writable buffers it fills
    /// with random bytes.
    /// </summary>
    /// <remarks>
    /// <para><b>Operation</b></para>
    /// The driver posts write-only buffers on requestq; the device writes as many random bytes
    /// as each chain can take and puts it on the used ring with that count. The spec lets a
    /// device return fewer bytes than asked; this one always fills the whole chain.
    /// <para><b>Where the bytes come from</b></para>
    /// A <see cref="VirtioEntropySource"/>: by default the host's cryptographic generator, as a
    /// real entropy device draws on the host. A test passes its own source to get the same bytes
    /// on every run.
    /// </remarks>
    public sealed class VirtioRng : IVirtioDevice
    {
        private readonly byte[] _scratch = new byte[ChunkSize];
        private readonly VirtioEntropySource _source;

        /// <summary>
        /// Device ID of an entropy source.
        /// </summary>
        public const uint EntropyDeviceId = 4;

        /// <summary>
        /// requestq, the only queue.
        /// </summary>
        public const int RequestQueue = 0;

        // Bytes written to guest memory per step.
        private const int ChunkSize = 256;
        private const int QueueSize = 64;

        /// <summary>
        /// Builds the device with the host's cryptographic generator as its source.
        /// </summary>
        public VirtioRng()
            : this(RandomNumberGenerator.Fill)
        {
        }

        /// <summary>
        /// Builds the device with a given source.
        /// </summary>
        /// <param name="source">
        /// Fills each buffer the driver posts.
        /// </param>
        public VirtioRng(VirtioEntropySource source)
        {
            _source = source;
        }

        /// <inheritdoc/>
        public uint DeviceId => EntropyDeviceId;

        /// <inheritdoc/>
        /// <remarks>
        /// The entropy device has no feature bits of its own.
        /// </remarks>
        public ulong DeviceFeatures => VirtioMmio.FeatureVersion1;

        /// <inheritdoc/>
        public int QueueCount => 1;

        /// <inheritdoc/>
        public ushort QueueSizeMax => QueueSize;

        /// <summary>
        /// Random bytes handed to the driver since the device was built.
        /// </summary>
        public long BytesSupplied { get; private set; }

        /// <inheritdoc/>
        /// <remarks>
        /// There is no configuration space.
        /// </remarks>
        public byte ReadConfig(uint offset)
        {
            return 0;
        }

        /// <inheritdoc/>
        public void WriteConfig(uint offset, byte value)
        {
        }

        /// <inheritdoc/>
        public void AcceptFeatures(ulong features)
        {
        }

        /// <inheritdoc/>
        public void Reset()
        {
        }

        /// <inheritdoc/>
        public uint Process(int queue, VirtqChain chain)
        {
            uint total = chain.WritableLength;
            uint done = 0;
            while (done < total)
            {
                int n = (int)Math.Min((uint)ChunkSize, total - done);
                Span<byte> chunk = _scratch.AsSpan(0, n);
                _source(chunk);
                if (!chain.Write(done, chunk)) break;
                done += (uint)n;
            }
            BytesSupplied += done;
            return done;
        }
    }
}
