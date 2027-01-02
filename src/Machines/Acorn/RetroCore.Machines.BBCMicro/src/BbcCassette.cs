//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Storage;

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
    /// <para><b>The keys, the state and the time</b></para>
    /// The deck is an <see cref="ITapeTransport"/>. Because the computer's motor line is not modelled, <see cref="MotorRunning"/> is the play key of this deck:
    /// <see cref="Play"/> sets it and <see cref="Stop"/> clears it, and the deck says that the computer does not
    /// switch its motor (<see cref="MotorControlled"/> is false). The place and the length are the data bytes
    /// divided by <see cref="BytesPerSecond"/>, the rate at which the machine feeds them to the ACIA. The tones
    /// between the blocks of a real tape are not in the byte stream, so they are not in the time either. The deck
    /// does not record and reads no file names from the tape.
    /// </remarks>
    public sealed class BbcCassette : ITapeTransport
    {
        /// <summary>
        /// The data bytes of the tape that pass in one second: 1200 baud with 10 bits to the byte (start bit, eight
        /// data bits, stop bit), the rate the machine feeds the ACIA at.
        /// </summary>
        public const int BytesPerSecond = 120;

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

        #region ITapeTransport

        /// <summary>
        /// Gets what the deck is doing: playing while the motor runs and bytes are left, at the end when none are
        /// left, stopped otherwise.
        /// </summary>
        public TapeDeckState State
        {
            get
            {
                if (!IsMounted) return TapeDeckState.NoTape;
                if (_position >= _data.Length) return TapeDeckState.AtEnd;
                return _motorRunning ? TapeDeckState.Playing : TapeDeckState.Stopped;
            }
        }

        /// <summary>
        /// Gets false: the motor line of the computer is not modelled, so nothing but the keys starts and stops this
        /// tape.
        /// </summary>
        public bool MotorControlled => false;

        /// <summary>
        /// Gets where the tape stands, in seconds: the bytes read, at <see cref="BytesPerSecond"/>.
        /// </summary>
        public double PositionSeconds => _position / (double)BytesPerSecond;

        /// <summary>
        /// Gets how long the tape is, in seconds: its data bytes, at <see cref="BytesPerSecond"/>.
        /// </summary>
        public double LengthSeconds => _data.Length / (double)BytesPerSecond;

        /// <summary>
        /// Gets an empty text: the deck reads no file names from the tape.
        /// </summary>
        public string CurrentBlockName => string.Empty;

        /// <summary>
        /// Gets <see cref="TapeRecordMode.None"/>: the deck does not record.
        /// </summary>
        public TapeRecordMode RecordMode => TapeRecordMode.None;

        /// <summary>
        /// Gets what the time of this deck leaves out, while a tape is in.
        /// </summary>
        public string Note => IsMounted
            ? "The time counts the data bytes of the tape, 120 a second. The tones between the files are not played and not counted. This deck does not record."
            : string.Empty;

        /// <summary>
        /// Gets 0: the deck reads no file names from the tape.
        /// </summary>
        public int BlockCount => 0;

        /// <summary>
        /// Presses the play key: the motor runs. With no tape nothing happens.
        /// </summary>
        public void Play()
        {
            if (IsMounted) MotorRunning = true;
        }

        /// <summary>
        /// Presses the stop key: the motor stops and the tape stands where it is.
        /// </summary>
        public void Stop() => MotorRunning = false;

        /// <summary>
        /// Does nothing: the deck does not record.
        /// </summary>
        public void Record()
        {
        }

        /// <summary>
        /// Winds the tape to its end.
        /// </summary>
        public void WindToEnd() => _position = _data.Length;

        /// <summary>
        /// Moves the tape to the data byte that is read at a time.
        /// </summary>
        /// <param name="seconds">
        /// Seconds of tape from the start; below 0 is the start, past the end is the end.
        /// </param>
        public void SeekSeconds(double seconds)
        {
            double bytes = seconds > 0 ? seconds * BytesPerSecond : 0;
            _position = bytes >= _data.Length ? _data.Length : (int)bytes;
        }

        /// <summary>
        /// Not used: the deck has no named places.
        /// </summary>
        /// <param name="index">
        /// The number of a named place.
        /// </param>
        /// <returns>
        /// Nothing: it always throws.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Always: <see cref="BlockCount"/> is 0.
        /// </exception>
        public TapeBlockInfo GetBlock(int index)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "This deck reads no names from the tape.");
        }

        /// <summary>
        /// Not used: the deck has no named places.
        /// </summary>
        /// <param name="index">
        /// The number of a named place.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Always: <see cref="BlockCount"/> is 0.
        /// </exception>
        public void SeekBlock(int index)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "This deck reads no names from the tape.");
        }

        #endregion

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
