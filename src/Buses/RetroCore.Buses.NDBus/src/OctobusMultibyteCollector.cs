//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Reassembles one octobus multibyte message (SOMB .. body bytes .. EOMB)
    /// from the individual frames delivered to a station.
    ///
    /// Every octobus station that consumes multibyte messages needs exactly the
    /// same accumulation mechanics: a SOMB (C=1, M=1, S=1) opens the message and
    /// records the sender, each following data frame (C=0) contributes one body
    /// byte, and the EOMB (C=1, M=1, S=0) closes it and hands the collected bytes
    /// to the consumer. Only the FRAME ROUTING around this differs per station
    /// (which OMD numbers a station serves, whether other OMDs go to a
    /// microprogram, idle gating, ...), so the routing stays in each station's
    /// HandleFrame while THIS collector is the single shared implementation of
    /// the accumulation itself.
    ///
    /// Shared by OctobusSimpleStation (OMD-0 test protocol) and
    /// OctobusND5000Station (OMD-0/3 ACCP), and reused by any new station (e.g.
    /// the SCSI DIOC). Composed, not inherited: a station owns one collector per
    /// independent message stream it reassembles.
    ///
    /// The wire envelope this matches is byte-verified in
    /// NDInsight SINTRAN\ND5000\OCTOBUS-TEST-PROTOCOL-RE.md section 1.
    /// </summary>
    public sealed class OctobusMultibyteCollector
    {
        // The body bytes accumulated between SOMB and EOMB. A List is fine here:
        // messages are short (max 255 payload bytes) and arrive one frame at a
        // time, so this is not a hot path.
        private readonly List<byte> _bytes = new List<byte>();
        private bool _open;
        private byte _source;

        /// <summary>
        /// True while a SOMB has been seen but the matching EOMB has not.
        /// </summary>
        public bool IsOpen => _open;

        /// <summary>
        /// Station number that sent the message being collected (recorded at
        /// SOMB). Replies go back here.
        /// </summary>
        public byte Source => _source;

        /// <summary>
        /// Number of body bytes collected so far.
        /// </summary>
        public int Count => _bytes.Count;

        /// <summary>
        /// SOMB seen: start a fresh message and remember who sent it. Any
        /// half-collected previous message is discarded (a new SOMB always wins).
        /// </summary>
        public void Begin(byte source)
        {
            _bytes.Clear();
            _open = true;
            _source = source;
        }

        /// <summary>
        /// Data frame body byte: append it, but only while a message is open
        /// (stray data frames outside a SOMB/EOMB pair are ignored, matching the
        /// old per-station guard).
        /// </summary>
        public void AddByte(byte value)
        {
            if (_open)
                _bytes.Add(value);
        }

        /// <summary>
        /// EOMB seen: close the message and return a COPY of the collected bytes
        /// (the internal buffer is reused for the next message). <see cref="Source"/>
        /// stays valid after this so the caller can address the reply.
        /// </summary>
        public byte[] Complete()
        {
            _open = false;
            byte[] message = new byte[_bytes.Count];
            for (int i = 0; i < _bytes.Count; i++)
                message[i] = _bytes[i];
            return message;
        }

        /// <summary>
        /// Drop any in-progress message (used on station reset / master clear).
        /// </summary>
        public void Reset()
        {
            _bytes.Clear();
            _open = false;
        }
    }
}
