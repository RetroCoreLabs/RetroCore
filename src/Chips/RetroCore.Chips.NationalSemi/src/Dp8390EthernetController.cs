//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Network;
using RetroIO.Network.Ethernet;

namespace RetroCore.Chips.NationalSemi
{
    /// <summary>
    /// The <see cref="IEthernetController"/> adapter for the DP8390: connects the chip's wire to a
    /// machine's Ethernet manager with one <c>Register</c> call.
    /// </summary>
    /// <remarks>
    /// Frames the chip sends (<see cref="Dp8390.FrameTransmitted"/>) are raised as
    /// <see cref="FrameTransmitted"/>; frames from the host network go to
    /// <see cref="Dp8390.ReceiveFrame"/>, which queues them for the chip's wire.
    /// </remarks>
    public sealed class Dp8390EthernetController : IEthernetController, IEthernetStationAddress
    {
        // ── Fields ──

        // The chip, and the controller's name in tools.
        private readonly Dp8390 _chip;
        private readonly string _name;

        // ── Events ──

        /// <inheritdoc/>
        public event EthernetFrameHandler? FrameTransmitted;

        // ── Constructors ──

        /// <summary>
        /// Builds the adapter over a DP8390.
        /// </summary>
        /// <param name="name">
        /// The controller's name, for example <c>"ne2000"</c>.
        /// </param>
        /// <param name="chip">
        /// The chip to connect.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="chip"/> is null.
        /// </exception>
        public Dp8390EthernetController(string name, Dp8390 chip)
        {
            _chip = chip ?? throw new ArgumentNullException(nameof(chip));
            _name = string.IsNullOrEmpty(name) ? "dp8390" : name;
            _chip.FrameTransmitted += OnChipTransmitted;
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
            _chip.ReceiveFrame(frame, offset, length);
        }

        /// <summary>
        /// Lets go of the chip's transmit event, for a card that is taken out.
        /// </summary>
        public void Detach()
        {
            _chip.FrameTransmitted -= OnChipTransmitted;
        }

        // ── Private methods ──

        // A frame the chip sent goes out in the controller's shape.
        private void OnChipTransmitted(byte[] frame, int length)
        {
            FrameTransmitted?.Invoke(frame, 0, length);
        }
    }
}
