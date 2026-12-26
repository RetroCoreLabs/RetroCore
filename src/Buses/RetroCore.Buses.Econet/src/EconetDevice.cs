//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.Econet
{
    /// <summary>
    /// Abstract base for anything on the Econet bus — the host station (a BBC with an
    /// ADLC) and any peer (another machine, an HLE file server). A device has a station
    /// number, transmits frames with <see cref="SendFrame"/>, and receives frames
    /// addressed to it in <see cref="OnFrameReceived"/>.
    /// </summary>
    /// <remarks>
    /// Templated on <c>IECDevice</c>, but Econet routes whole FRAMES by destination
    /// station rather than wired line states — the four-way handshake is performed by the
    /// stations' own ROMs (or the HLE server logic), one ADLC frame at a time.
    /// </remarks>
    public abstract class EconetDevice
    {
        private EconetBus? _bus;

        /// <summary>
        /// Raised when this device joins a bus (<see cref="EconetBus.AddDevice"/>) or leaves the one
        /// it is on (<see cref="EconetBus.RemoveDevice"/>). A machine uses it to keep its list of
        /// debuggable buses true to the bus its station is really on.
        /// </summary>
        public event EconetBusChangedHandler? BusChanged;

        /// <summary>The bus this device is attached to, or null before attachment.</summary>
        protected EconetBus? Bus => _bus;

        /// <summary>Construct a device with its Econet station number (1-254).</summary>
        /// <param name="stationNumber">The station address on the network.</param>
        protected EconetDevice(int stationNumber)
        {
            StationNumber = stationNumber;
        }

        /// <summary>
        /// This device's Econet station number (1-254). Settable because a real station's
        /// number is configured (DIP switches / *CONFIGURE) before it joins the network;
        /// set it before attaching to a bus. The bus reads it live when routing.
        /// </summary>
        public int StationNumber { get; set; }

        /// <summary>Attach this device to a bus. Called by <see cref="EconetBus.AddDevice"/>.</summary>
        /// <param name="bus">The bus to attach to.</param>
        internal void AttachBus(EconetBus bus)
        {
            EconetBus? previous = _bus;
            _bus = bus;
            if (!ReferenceEquals(previous, bus))
            {
                BusChanged?.Invoke(previous, bus);
            }
        }

        /// <summary>
        /// Detach this device from <paramref name="bus"/>. Called by <see cref="EconetBus.RemoveDevice"/>.
        /// A device that has since joined another bus stays on that one: only the bus it is on now
        /// can let it go.
        /// </summary>
        /// <param name="bus">
        /// The bus the device is being removed from.
        /// </param>
        internal void DetachBus(EconetBus bus)
        {
            if (!ReferenceEquals(_bus, bus))
            {
                return;
            }
            _bus = null;
            BusChanged?.Invoke(bus, null);
        }

        /// <summary>Deliver an inbound frame addressed to this station. Called by the bus.</summary>
        /// <param name="frame">The frame bytes.</param>
        internal void DeliverFrame(ReadOnlySpan<byte> frame)
        {
            OnFrameReceived(frame);
        }

        /// <summary>Transmit a frame onto the bus; the bus routes it to the destination station(s).</summary>
        /// <param name="frame">The frame: <c>[destStn, destNet, srcStn, srcNet, control, port, data...]</c>.</param>
        protected void SendFrame(ReadOnlySpan<byte> frame)
        {
            _bus?.RouteFrame(this, frame);
        }

        /// <summary>Handle a frame the bus delivered to this station. Implemented by each station kind.</summary>
        /// <param name="frame">The received frame bytes.</param>
        protected abstract void OnFrameReceived(ReadOnlySpan<byte> frame);

        /// <summary>Reset the device. Override to clear protocol state.</summary>
        public virtual void Reset()
        {
        }
    }
}
