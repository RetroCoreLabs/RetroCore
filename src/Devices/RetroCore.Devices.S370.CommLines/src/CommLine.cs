//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// A line with its modem: the modem gives the bit clock and the signals clear to send, data set
    /// ready, ring indicator and received line signal detector, and takes data terminal ready and
    /// request to send.
    /// </summary>
    /// <remarks>
    /// <para>A leased line's modem has data set ready on. A switched line rings while the far end is
    /// there and data terminal ready is off, and has data set ready on while both are.</para>
    /// <para>Clear to send follows request to send after the turnaround delay of the settings.</para>
    /// </remarks>
    public sealed class CommLine
    {
        private readonly ILineStation? _station;
        private readonly LineClock _clock;
        private readonly long _turnaround;
        private readonly bool _switched;
        private bool _dataTerminalReady;
        private bool _requestToSend;
        private long _clearToSendAt;

        /// <summary>Make a line.</summary>
        /// <param name="settings">Its settings.</param>
        /// <param name="station">What is at the far end, or null for nothing.</param>
        public CommLine(CommLineSettings settings, ILineStation? station)
        {
            ArgumentNullException.ThrowIfNull(settings);
            Settings = settings;
            _clock = new LineClock(settings.ClockMilliBitsPerSecond);
            _turnaround = settings.TurnaroundNanoseconds;
            _switched = settings.Switched;
            _station = station;
            station?.AttachWake(OnStationWake);
        }

        /// <summary>Raised when the far end changed on its own.</summary>
        public event LineWake? Woken;

        /// <summary>Gets the settings.</summary>
        public CommLineSettings Settings { get; }

        /// <summary>Gets what is at the far end, or null.</summary>
        public ILineStation? Station => _station;

        /// <summary>Gets a value indicating whether data terminal ready is on.</summary>
        public bool DataTerminalReady => _dataTerminalReady;

        /// <summary>Gets a value indicating whether request to send is on.</summary>
        public bool RequestToSend => _requestToSend;

        /// <summary>Gets a value indicating whether data set ready is on.</summary>
        public bool DataSetReady => !_switched || (_dataTerminalReady && _station is { Connected: true });

        /// <summary>Gets a value indicating whether ring indicator is on.</summary>
        public bool RingIndicator => _switched && !_dataTerminalReady && _station is { Connected: true };

        /// <summary>Gets a value indicating whether received line signal detector is on.</summary>
        public bool CarrierDetect => DataSetReady && _station is { Connected: true, Carrier: true };

        /// <summary>Clear to send.</summary>
        /// <param name="time">Machine time.</param>
        /// <returns>True when on.</returns>
        public bool ClearToSend(long time) => _requestToSend && DataSetReady && time >= _clearToSendAt;

        /// <summary>The next bit time.</summary>
        /// <param name="time">Machine time.</param>
        /// <returns>The first one after <paramref name="time"/>.</returns>
        public long NextBit(long time) => _clock.NextAfter(time);

        /// <summary>When the signals or the received data can next change without a new <see cref="SetControls"/>.</summary>
        /// <param name="time">Machine time.</param>
        /// <returns>The time; <paramref name="time"/> itself while data comes in; <see cref="long.MaxValue"/> for never.</returns>
        public long NextChange(long time)
        {
            if (CarrierDetect) return time;
            long next = _station?.NextChange ?? long.MaxValue;
            if (_requestToSend && time < _clearToSendAt && _clearToSendAt < next) next = _clearToSendAt;
            return next;
        }

        /// <summary>Set the signals to the modem.</summary>
        /// <param name="dataTerminalReady">Data terminal ready.</param>
        /// <param name="requestToSend">Request to send.</param>
        /// <param name="time">Machine time.</param>
        /// <returns>True when one of them changed.</returns>
        public bool SetControls(bool dataTerminalReady, bool requestToSend, long time)
        {
            bool changed = dataTerminalReady != _dataTerminalReady;

            // Data terminal ready off on a switched line puts the data set on-hook: a call that is
            // there ends (GA27-2703-2 page 28, Disable: the 'enable' latch reset; page 34, the data
            // set goes "on-hook" when signaled). The far end hears of it if it can hang up.
            if (changed && !dataTerminalReady && _switched && _station is ILineHangUp hangUp && _station.Connected) hangUp.HangUp(time);
            _dataTerminalReady = dataTerminalReady;
            if (requestToSend == _requestToSend) return changed;
            _requestToSend = requestToSend;
            _clearToSendAt = time + _turnaround;
            _station?.LineCarrier(requestToSend, time);
            return true;
        }

        /// <summary>Do what is due at the far end.</summary>
        /// <param name="time">Machine time.</param>
        public void Advance(long time) => _station?.Advance(time);

        /// <summary>One bit time: a bit out while sending is possible, and the received bit (mark without carrier).</summary>
        /// <param name="sending">The transmit mode of the line interface.</param>
        /// <param name="mark">The bit to send.</param>
        /// <param name="time">Machine time.</param>
        /// <returns>The received bit, true for a mark.</returns>
        public bool Bit(bool sending, bool mark, long time)
        {
            if (_station == null) return true;
            _station.Advance(time);
            if (sending && ClearToSend(time)) _station.ReceiveBit(mark);
            return !CarrierDetect || _station.SendBit();
        }

        private void OnStationWake() => Woken?.Invoke();
    }
}
