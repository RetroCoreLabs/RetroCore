//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Virtual I/O Device (VIRTIO) Version 1.2, OASIS Committee Specification 01, sections 2.1
//   (device status), 2.2 (feature bits), 2.4 (device reset), 2.7 (split virtqueues).
//

using System;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// Reads guest memory for a VirtIO device (descriptors, rings and buffers).
    /// </summary>
    /// <param name="address">
    /// Guest physical address.
    /// </param>
    /// <param name="destination">
    /// Receives the bytes; its length is the number of bytes to read.
    /// </param>
    /// <returns>
    /// False when some byte is not in memory the machine lets a device reach.
    /// </returns>
    public delegate bool VirtioDmaRead(ulong address, Span<byte> destination);

    /// <summary>
    /// Writes guest memory for a VirtIO device (used ring and device-writable buffers).
    /// </summary>
    /// <param name="address">
    /// Guest physical address.
    /// </param>
    /// <param name="source">
    /// The bytes to write.
    /// </param>
    /// <returns>
    /// False when some byte is not in memory the machine lets a device reach.
    /// </returns>
    public delegate bool VirtioDmaWrite(ulong address, ReadOnlySpan<byte> source);

    /// <summary>
    /// Raised when a VirtIO transport's interrupt line changes level.
    /// </summary>
    /// <param name="asserted">
    /// True while some bit of the interrupt status is set.
    /// </param>
    public delegate void VirtioInterruptChanged(bool asserted);

    /// <summary>
    /// A VirtIO device type (block, network, ...) as the transport sees it.
    /// </summary>
    /// <remarks>
    /// The transport owns the registers, the feature handshake and the virtqueues. It walks each
    /// descriptor chain the driver makes available, hands it to <see cref="Process"/>, and puts
    /// the head on the used ring with the byte count the device returns.
    /// </remarks>
    public interface IVirtioDevice
    {
        /// <summary>
        /// The device ID (section 5): 2 for a block device.
        /// </summary>
        uint DeviceId { get; }

        /// <summary>
        /// The feature bits the device offers, including <see cref="VirtioMmio.FeatureVersion1"/>.
        /// </summary>
        ulong DeviceFeatures { get; }

        /// <summary>
        /// Number of virtqueues.
        /// </summary>
        int QueueCount { get; }

        /// <summary>
        /// Largest queue size the device takes (QueueNumMax).
        /// </summary>
        ushort QueueSizeMax { get; }

        /// <summary>
        /// Reads one byte of the device configuration space.
        /// </summary>
        /// <param name="offset">
        /// Offset from the start of the configuration space.
        /// </param>
        /// <returns>
        /// The byte; 0 past the end of the structure.
        /// </returns>
        byte ReadConfig(uint offset);

        /// <summary>
        /// Writes one byte of the device configuration space.
        /// </summary>
        /// <param name="offset">
        /// Offset from the start of the configuration space.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        void WriteConfig(uint offset, byte value);

        /// <summary>
        /// Tells the device which features the driver accepted, when the transport sets FEATURES_OK.
        /// </summary>
        /// <param name="features">
        /// The accepted bits, a subset of <see cref="DeviceFeatures"/>.
        /// </param>
        void AcceptFeatures(ulong features);

        /// <summary>
        /// Returns the device to its state after a reset (a status write of 0).
        /// </summary>
        void Reset();

        /// <summary>
        /// Handles one request: a descriptor chain the driver made available on a queue.
        /// </summary>
        /// <param name="queue">
        /// The queue index.
        /// </param>
        /// <param name="chain">
        /// The chain's buffers.
        /// </param>
        /// <returns>
        /// Number of bytes the device wrote into the chain's device-writable buffers, for the
        /// used ring's len field; or <see cref="VirtioMmio.NotNow"/> to leave the chain on the
        /// available ring until the device has something for it (nothing may be written then).
        /// </returns>
        uint Process(int queue, VirtqChain chain);
    }
}
