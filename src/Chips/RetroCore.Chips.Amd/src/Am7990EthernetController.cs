//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Network;
using RetroIO.Network.Ethernet;

namespace RetroCore.Chips.Amd
{
    /// <summary>
    /// The standard <see cref="IEthernetController"/> adapter for the AMD Am7990 LANCE.
    /// Wraps a <see cref="Am7990Lance"/>'s native transmit event + receive-inject method
    /// in the uniform controller shape so a machine can route its traffic through
    /// <c>MachineBase.Ethernet</c> with one <c>Register</c> call — no machine-specific
    /// frame wiring.
    /// </summary>
    /// <remarks>
    /// The chip itself is untouched: this adapter subscribes to
    /// <see cref="Am7990Lance.OnPacketTransmit"/> and re-raises it as
    /// <see cref="FrameTransmitted"/>, and routes <see cref="DeliverFrame"/> into
    /// <see cref="Am7990Lance.EnqueueReceivedPacket"/>. Used by the Sun-3 / Sun-4m
    /// "le" interface and any other machine that wires an Am7990.
    /// </remarks>
    public sealed class Am7990EthernetController : IEthernetController, IEthernetStationAddress
    {
        // ── Fields ──

        /// <summary>
        /// The wrapped LANCE chip.
        /// </summary>
        private readonly Am7990Lance _chip;

        /// <summary>
        /// Length of the Ethernet frame check sequence.
        /// </summary>
        private const int FcsBytes = 4;

        /// <summary>
        /// The controller's stable name (device alias).
        /// </summary>
        private readonly string _name;

        // ── Events ──

        /// <inheritdoc/>
        public event EthernetFrameHandler? FrameTransmitted;

        // ── Constructors ──

        /// <summary>
        /// Initializes a new <see cref="Am7990EthernetController"/> over a LANCE chip.
        /// </summary>
        /// <param name="name">
        /// The controller alias (e.g. <c>"le"</c>).
        /// </param>
        /// <param name="chip">
        /// The Am7990 LANCE to adapt.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="chip"/> is <c>null</c>.
        /// </exception>
        public Am7990EthernetController(string name, Am7990Lance chip)
        {
            _name = name ?? "le";
            _chip = chip ?? throw new ArgumentNullException(nameof(chip));

            // The LANCE raises OnPacketTransmit(data, length) when the guest driver
            // completes a transmit; surface it in the uniform controller shape.
            _chip.OnPacketTransmit += OnChipTransmit;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string Name => _name;

        // ── Public methods ──

        /// <inheritdoc/>
        public bool TryGetStationAddress(Span<byte> address) => _chip.CopyPhysicalAddress(address);

        /// <inheritdoc/>
        public void DeliverFrame(byte[] frame, int offset, int length)
        {
            if (frame == null || length <= 0)
            {
                return;
            }

            // EnqueueReceivedPacket takes a zero-based buffer; slice only when needed.
            if (offset == 0)
            {
                _chip.EnqueueReceivedPacket(frame, length);
                return;
            }

            byte[] slice = new byte[length];
            Array.Copy(frame, offset, slice, 0, length);
            _chip.EnqueueReceivedPacket(slice, length);
        }

        // ── Private methods ──

        /// <summary>
        /// Re-raises a LANCE transmit as the uniform <see cref="FrameTransmitted"/> event.
        /// </summary>
        /// <remarks>
        /// The LANCE gives the packet as it is on the wire, and the last four bytes there are the
        /// frame check sequence: the chip's own, or the software's when MODE bit DTCR is set. A
        /// host network takes a frame without it, 1514 bytes at most (<c>IEthernetBackend</c>).
        /// </remarks>
        /// <param name="data">
        /// The packet, with its frame check sequence.
        /// </param>
        /// <param name="length">
        /// Its length in bytes.
        /// </param>
        private void OnChipTransmit(byte[] data, int length)
        {
            if (length > FcsBytes)
            {
                FrameTransmitted?.Invoke(data, 0, length - FcsBytes);
            }
        }
    }
}
