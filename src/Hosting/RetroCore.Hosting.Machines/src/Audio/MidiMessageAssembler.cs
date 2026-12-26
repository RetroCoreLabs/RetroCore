//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Audio
{
    /// <summary>
    /// Puts the MIDI bytes a guest sends one at a time together into whole messages for a host
    /// MIDI device, following the MIDI 1.0 Detailed Specification (4.2, 1996): status bytes and
    /// their data byte counts, running status, real-time bytes that may come between the bytes of
    /// another message, and system exclusive data.
    /// </summary>
    /// <remarks>
    /// <para>The rules, from the specification's tables:</para>
    /// <list type="bullet">
    /// <item><description>80h-EFh (channel messages) set the running status; Cxh and Dxh take one
    /// data byte, the others two. Data bytes after a complete message start another with the same
    /// status.</description></item>
    /// <item><description>F8h-FFh (real time) go out at once as one-byte messages and change
    /// nothing else, even between the data bytes of another message.</description></item>
    /// <item><description>F1h and F3h take one data byte, F2h two, F6h none; a system common
    /// message clears the running status. F4h and F5h are undefined: the specification says to
    /// ignore them, and they clear the running status as any system common status does.</description></item>
    /// <item><description>F0h starts system exclusive data; every data byte after it belongs to it
    /// until F7h, or until any other status byte except real time, which the specification says
    /// also ends it. The data goes out as it came; no F7h is added.</description></item>
    /// <item><description>A data byte with no status to belong to is ignored, as the specification
    /// asks of a receiver.</description></item>
    /// </list>
    /// <para>One instance per MIDI line; not thread safe (the machine's thread writes to it).</para>
    /// </remarks>
    public sealed class MidiMessageAssembler
    {
        // ── Fields ──

        // System exclusive data is sent in pieces of this size when a guest sends a long one.
        private const int SystemExclusiveChunk = 4096;

        private readonly IMidiOutputDevice _device;
        private readonly byte[] _sysEx = new byte[SystemExclusiveChunk];

        // The status the next data bytes belong to (0: none), the data bytes it takes, the ones
        // seen, and whether it stays for the next message (channel messages only).
        private byte _status;
        private int _needed;
        private int _have;
        private byte _data1;
        private bool _running;

        // System exclusive data being collected, and how many bytes of it are waiting.
        private bool _inSysEx;
        private int _sysExCount;

        // ── Constructors ──

        /// <summary>
        /// Builds an assembler that sends to a device.
        /// </summary>
        /// <param name="device">
        /// Where the whole messages go.
        /// </param>
        public MidiMessageAssembler(IMidiOutputDevice device)
        {
            _device = device ?? throw new ArgumentNullException(nameof(device));
        }

        // ── Public methods ──

        /// <summary>
        /// Takes the next byte the guest sent.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Write(byte value)
        {
            if (value >= 0xF8)
            {
                // Real time: out at once, nothing else changes.
                _device.SendShort(value, 0, 0, 1);
                return;
            }

            if (value >= 0x80)
            {
                WriteStatus(value);
                return;
            }

            if (_inSysEx)
            {
                AddSysEx(value);
                return;
            }

            if (_status == 0)
            {
                return;
            }

            if (_have == 0)
            {
                _data1 = value;
                _have = 1;
                if (_needed == 1)
                {
                    Complete(_data1, 0, 2);
                }
                return;
            }

            Complete(_data1, value, 3);
        }

        // ── Private methods ──

        private void WriteStatus(byte value)
        {
            // Any status other than real time ends system exclusive data.
            if (_inSysEx)
            {
                if (value == 0xF7)
                {
                    // EOX belongs to the data it ends.
                    AddSysEx(value);
                }
                FlushSysEx();
                _inSysEx = false;
                if (value == 0xF7)
                {
                    _status = 0;
                    _running = false;
                    return;
                }
            }

            if (value < 0xF0)
            {
                byte kind = (byte)(value & 0xF0);
                _status = value;
                _needed = kind == 0xC0 || kind == 0xD0 ? 1 : 2;
                _have = 0;
                _running = true;
                return;
            }

            // System common: clears the running status.
            _status = 0;
            _have = 0;
            _running = false;
            switch (value)
            {
                case 0xF0:
                    _inSysEx = true;
                    _sysExCount = 0;
                    AddSysEx(value);
                    return;
                case 0xF1:
                case 0xF3:
                    _status = value;
                    _needed = 1;
                    return;
                case 0xF2:
                    _status = value;
                    _needed = 2;
                    return;
                case 0xF6:
                    _device.SendShort(value, 0, 0, 1);
                    return;
                default:
                    // F4h, F5h (undefined) and an F7h with no system exclusive data: ignored.
                    return;
            }
        }

        // A message is whole: send it, and keep the status only for a channel message.
        private void Complete(byte data1, byte data2, int length)
        {
            _device.SendShort(_status, data1, data2, length);
            _have = 0;
            if (!_running)
            {
                _status = 0;
            }
        }

        private void AddSysEx(byte value)
        {
            _sysEx[_sysExCount++] = value;
            if (_sysExCount == _sysEx.Length)
            {
                FlushSysEx();
            }
        }

        private void FlushSysEx()
        {
            if (_sysExCount == 0)
            {
                return;
            }
            _device.SendSystemExclusive(_sysEx, _sysExCount);
            _sysExCount = 0;
        }
    }
}
