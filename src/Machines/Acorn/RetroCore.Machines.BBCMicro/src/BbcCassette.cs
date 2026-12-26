//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// High-level BBC Micro cassette player — streams the decoded bytes of a UEF
    /// tape image to the MC6850 ACIA's receiver.
    /// </summary>
    /// <remarks>
    /// This is a high-level (byte-stream) model: rather than emulating the 1200 Hz
    /// FSK flux, it parses the UEF tape blocks into a byte stream (see
    /// <see cref="UefParser"/>) and the machine feeds those bytes into the ACIA at
    /// the cassette baud rate while the motor is running. Write/record is not yet
    /// modelled.
    ///
    /// The cassette motor relay on a real BBC is driven through the serial system;
    /// that exact control line is not modelled here, so the host (or a future serial
    /// ULA model) sets <see cref="MotorRunning"/>. Mounting a tape starts the motor
    /// so a freshly inserted tape plays.
    /// </remarks>
    public sealed class BbcCassette
    {
        private byte[] _data = Array.Empty<byte>();
        private int _position;
        private bool _motorRunning;

        /// <summary>Named delegate raised when the cassette motor relay changes state — the machine forwards this to the virtual keyboard's cassette-motor lamp.</summary>
        /// <param name="running">True when the motor is now running.</param>
        public delegate void MotorSignal(bool running);

        /// <summary>Fires when <see cref="MotorRunning"/> changes — only on an actual change.</summary>
        public event MotorSignal? OnMotorChanged;

        /// <summary>True when a tape image is loaded.</summary>
        public bool IsMounted { get; private set; }

        /// <summary>Whether the tape is playing (the host / serial system drives this). Setting it raises <see cref="OnMotorChanged"/> on a change.</summary>
        public bool MotorRunning
        {
            get => _motorRunning;
            set
            {
                if (_motorRunning == value) return;
                _motorRunning = value;
                OnMotorChanged?.Invoke(value);
            }
        }

        /// <summary>Total number of data bytes on the loaded tape.</summary>
        public int Length => _data.Length;

        /// <summary>Current read position within the tape.</summary>
        public int Position => _position;

        /// <summary>True while there are unread bytes ahead of the read head.</summary>
        public bool HasData => _position < _data.Length;

        /// <summary>Load a UEF tape image (optionally gzip-compressed). Starts the motor so the tape plays.</summary>
        /// <param name="uef">Raw UEF file contents.</param>
        public void LoadFromBytes(byte[] uef)
        {
            _data = UefParser.Parse(uef);
            _position = 0;
            IsMounted = _data.Length > 0;
            MotorRunning = IsMounted;
        }

        /// <summary>Eject the tape and stop the motor.</summary>
        public void Unload()
        {
            _data = Array.Empty<byte>();
            _position = 0;
            IsMounted = false;
            MotorRunning = false;
        }

        /// <summary>Rewind to the start of the tape.</summary>
        public void Rewind() => _position = 0;

        /// <summary>Read the next tape byte under the head, advancing the position.</summary>
        /// <param name="value">The byte read.</param>
        /// <returns><c>true</c> when a byte was available; <c>false</c> at end of tape.</returns>
        public bool TryReadByte(out byte value)
        {
            if (_position < _data.Length)
            {
                value = _data[_position++];
                return true;
            }
            value = 0;
            return false;
        }
    }
}
