//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Virtual I/O Device (VIRTIO) Version 1.2, OASIS Committee Specification 01, section 5.1
//   "Network Device" (virtqueues 5.1.2, feature bits 5.1.3, configuration layout 5.1.4,
//   the packet header and the legacy header length 5.1.6, transmission 5.1.6.2, receive
//   buffers 5.1.6.3, incoming packets 5.1.6.4).
//

using System;
using RetroCore.Abstractions.Network;
using RetroIO.Network.Ethernet;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// Raised when a VirtIO device has data for a queue whose chains it left waiting, so the
    /// machine can have the transport walk that queue again.
    /// </summary>
    /// <param name="queue">
    /// The queue index.
    /// </param>
    public delegate void VirtioQueueWaiting(int queue);

    /// <summary>
    /// The virtio-net device: one Ethernet port, one receive and one transmit queue, joined to
    /// the machine's Ethernet manager as an <see cref="IEthernetController"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Features offered</b></para>
    /// VIRTIO_F_VERSION_1, VIRTIO_NET_F_MAC and VIRTIO_NET_F_STATUS (the link is always up). No
    /// checksum or segmentation offload, no mergeable receive buffers, no control queue, one
    /// queue pair: every frame crosses whole and fully checksummed, which is what the spec asks
    /// of a device without those features.
    /// <para><b>The packet header</b></para>
    /// Every buffer starts with a virtio_net_hdr: 12 bytes when VIRTIO_F_VERSION_1 was accepted,
    /// 10 bytes (no num_buffers) for a driver that left it out, as the spec's legacy note says.
    /// On transmit the header is skipped (flags and gso_type are never set without the offload
    /// features); on receive it is written with every field 0 and num_buffers 1.
    /// <para><b>Receive</b></para>
    /// Frames from the wire wait in a ring of <see cref="ReceiveSlots"/> frames. A receive
    /// buffer the driver posts is filled at once when a frame waits; otherwise it is left on the
    /// available ring (<see cref="VirtioMmio.NotNow"/>) and <see cref="OnQueueWaiting"/> asks the
    /// machine to serve the queue when the next frame arrives. A frame that does not fit the
    /// buffer, or arrives while the ring is full, is dropped and counted.
    /// </remarks>
    public sealed class VirtioNet : IVirtioDevice, IEthernetController, IEthernetStationAddress
    {
        private readonly byte[] _mac = new byte[6];
        private readonly byte[] _transmit = new byte[MaxFrame];
        private readonly byte[][] _receive = new byte[ReceiveSlots][];
        private readonly int[] _receiveLength = new int[ReceiveSlots];
        private readonly byte[] _header = new byte[HeaderSize];
        private readonly string _name;
        private int _receiveHead;
        private int _receiveCount;
        private ulong _accepted;

        /// <summary>
        /// Device ID of a network device.
        /// </summary>
        public const uint NetworkDeviceId = 1;

        /// <summary>
        /// VIRTIO_NET_F_MAC: the configuration space holds the device's MAC address (bit 5).
        /// </summary>
        public const ulong FeatureMac = 1ul << 5;

        /// <summary>
        /// VIRTIO_NET_F_MRG_RXBUF: the driver can merge receive buffers (bit 15). Not offered;
        /// named because it decides the header length.
        /// </summary>
        public const ulong FeatureMergeReceiveBuffers = 1ul << 15;

        /// <summary>
        /// VIRTIO_NET_F_STATUS: the configuration space holds the link status (bit 16).
        /// </summary>
        public const ulong FeatureStatus = 1ul << 16;

        /// <summary>
        /// VIRTIO_NET_S_LINK_UP in the status field.
        /// </summary>
        public const ushort StatusLinkUp = 1;

        /// <summary>
        /// receiveq1.
        /// </summary>
        public const int ReceiveQueue = 0;

        /// <summary>
        /// transmitq1.
        /// </summary>
        public const int TransmitQueue = 1;

        /// <summary>
        /// The largest frame carried either way: 1514 bytes plus a 4-byte VLAN tag. Without the
        /// segmentation features nothing longer is sent or received.
        /// </summary>
        public const int MaxFrame = 1518;

        /// <summary>
        /// How many received frames can wait for receive buffers.
        /// </summary>
        public const int ReceiveSlots = 64;

        private const int HeaderSize = 12;
        private const int LegacyHeaderSize = 10;
        private const int MinFrame = 14;
        private const int QueueSize = 256;

        /// <summary>
        /// Raised when a frame waits and the receive queue should be walked again.
        /// </summary>
        public event VirtioQueueWaiting? OnQueueWaiting;

        /// <inheritdoc/>
        public event EthernetFrameHandler? FrameTransmitted;

        /// <summary>
        /// Builds the device.
        /// </summary>
        /// <param name="name">
        /// The controller name the Ethernet manager shows.
        /// </param>
        /// <param name="mac">
        /// The six-byte MAC address the configuration space reports.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="mac"/> is not six bytes long.
        /// </exception>
        public VirtioNet(string name, ReadOnlySpan<byte> mac)
        {
            if (mac.Length != 6)
            {
                throw new ArgumentException("A MAC address is six bytes.", nameof(mac));
            }
            _name = name;
            mac.CopyTo(_mac);
            for (int i = 0; i < ReceiveSlots; i++)
            {
                _receive[i] = new byte[MaxFrame];
            }
        }

        /// <summary>
        /// The MAC address QEMU gives its first network device, 52:54:00:12:34:56.
        /// </summary>
        public static ReadOnlySpan<byte> DefaultMac => new byte[] { 0x52, 0x54, 0x00, 0x12, 0x34, 0x56 };

        /// <inheritdoc/>
        public string Name => _name;

        /// <inheritdoc/>
        public uint DeviceId => NetworkDeviceId;

        /// <inheritdoc/>
        public ulong DeviceFeatures => VirtioMmio.FeatureVersion1 | FeatureMac | FeatureStatus;

        /// <inheritdoc/>
        public int QueueCount => 2;

        /// <inheritdoc/>
        public ushort QueueSizeMax => QueueSize;

        /// <summary>
        /// The features the driver accepted at its last FEATURES_OK.
        /// </summary>
        public ulong AcceptedFeatures => _accepted;

        /// <summary>
        /// Received frames waiting for a receive buffer.
        /// </summary>
        public int ReceiveWaiting => _receiveCount;

        /// <summary>
        /// Frames handed to the driver since the device was built.
        /// </summary>
        public long ReceivedFrames { get; private set; }

        /// <summary>
        /// Frames from the wire that were dropped: too short or too long, the waiting ring was
        /// full, or the receive buffer was too small.
        /// </summary>
        public long DroppedFrames { get; private set; }

        /// <summary>
        /// Frames the driver transmitted since the device was built.
        /// </summary>
        public long TransmittedFrames { get; private set; }

        // The header length the driver and the device agreed on.
        private int Header => (_accepted & (VirtioMmio.FeatureVersion1 | FeatureMergeReceiveBuffers)) != 0 ? HeaderSize : LegacyHeaderSize;

        /// <summary>
        /// The MAC address in the configuration space. Fixed: VIRTIO_NET_F_CTRL_MAC_ADDR is not
        /// offered, so the guest cannot change it.
        /// </summary>
        /// <param name="address">Receives the 6-byte address.</param>
        /// <returns><c>true</c> when the address is not all zeros.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="address"/> is shorter than 6 bytes.</exception>
        public bool TryGetStationAddress(Span<byte> address)
        {
            if (address.Length < 6)
            {
                throw new ArgumentException("A station address is 6 bytes.", nameof(address));
            }
            _mac.AsSpan().CopyTo(address);
            for (int i = 0; i < 6; i++)
            {
                if (address[i] != 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Bytes 0-5 hold the MAC address, bytes 6-7 the status (link up), little-endian;
        /// nothing else is offered.
        /// </remarks>
        public byte ReadConfig(uint offset)
        {
            if (offset < 6) return _mac[offset];
            if (offset == 6) return (byte)StatusLinkUp;
            return 0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing is writable: the MAC can only be set through the control queue, which is not offered.
        /// </remarks>
        public void WriteConfig(uint offset, byte value)
        {
        }

        /// <inheritdoc/>
        public void AcceptFeatures(ulong features)
        {
            _accepted = features;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The frames waiting for receive buffers are dropped with the rest of the device state.
        /// </remarks>
        public void Reset()
        {
            _accepted = 0;
            _receiveHead = 0;
            _receiveCount = 0;
        }

        /// <inheritdoc/>
        public uint Process(int queue, VirtqChain chain)
        {
            return queue == ReceiveQueue ? Receive(chain) : Transmit(chain);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Copies the frame into the waiting ring and raises <see cref="OnQueueWaiting"/>.
        /// </remarks>
        public void DeliverFrame(byte[] frame, int offset, int length)
        {
            if (length < MinFrame || length > MaxFrame || _receiveCount == ReceiveSlots)
            {
                DroppedFrames++;
                return;
            }
            int slot = (_receiveHead + _receiveCount) % ReceiveSlots;
            Buffer.BlockCopy(frame, offset, _receive[slot], 0, length);
            _receiveLength[slot] = length;
            _receiveCount++;
            OnQueueWaiting?.Invoke(ReceiveQueue);
        }

        // One receive buffer: the oldest waiting frame that fits, with its header in front.
        // Frames too long for the buffer are dropped on the way; with none left the buffer waits.
        private uint Receive(VirtqChain chain)
        {
            int header = Header;
            while (_receiveCount > 0)
            {
                int slot = _receiveHead;
                int length = _receiveLength[slot];
                _receiveHead = (_receiveHead + 1) % ReceiveSlots;
                _receiveCount--;
                if (header + length > chain.WritableLength)
                {
                    DroppedFrames++;
                    continue;
                }

                // flags, gso_type, hdr_len, gso_size, csum_start, csum_offset all 0; num_buffers 1.
                Array.Clear(_header);
                if (header == HeaderSize)
                {
                    _header[10] = 1;
                }
                if (!chain.Write(0, _header.AsSpan(0, header))) return 0;
                if (!chain.Write((uint)header, _receive[slot].AsSpan(0, length))) return 0;
                ReceivedFrames++;
                return (uint)(header + length);
            }
            return VirtioMmio.NotNow;
        }

        // One transmit chain: the header, then the frame. A chain shorter than the header or a
        // frame longer than MaxFrame is used without sending anything.
        private uint Transmit(VirtqChain chain)
        {
            int header = Header;
            if (chain.ReadableLength < header) return 0;
            uint length = chain.ReadableLength - (uint)header;
            if (length > MaxFrame) return 0;
            if (!chain.Read((uint)header, _transmit.AsSpan(0, (int)length))) return 0;
            TransmittedFrames++;
            FrameTransmitted?.Invoke(_transmit, 0, (int)length);
            return 0;
        }
    }
}
