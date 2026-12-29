//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// What a long pipe needs from the DBRI it is part of: the SBus master and the interrupt queue.
    /// </summary>
    internal interface ISunDbriPipeHost
    {
        /// <summary>
        /// True while the long pipes may move data: master mode is on (D clear) and the pipes are not
        /// halted for analysis (H clear, page 18).
        /// </summary>
        bool PipesMayRun { get; }

        /// <summary>
        /// REG1's BO bit: the data buffers are little endian (page 19).
        /// </summary>
        bool LittleEndianData { get; }

        /// <summary>
        /// Reads a word as SBus master, with the retry and the stop of page 57.
        /// </summary>
        /// <param name="address">
        /// The DVMA address, a multiple of four.
        /// </param>
        /// <param name="what">
        /// What is read, for the log.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        /// <returns>
        /// False when nothing answered; the DBRI has then set MRR and D.
        /// </returns>
        bool TryReadWord(uint address, string what, out uint value);

        /// <summary>
        /// Writes a word as SBus master, with the retry and the stop of page 57.
        /// </summary>
        /// <param name="address">
        /// The DVMA address, a multiple of four.
        /// </param>
        /// <param name="what">
        /// What is written, for the log.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        /// <returns>
        /// False when nothing answered; the DBRI has then set MRR and D.
        /// </returns>
        bool TryWriteWord(uint address, string what, uint value);

        /// <summary>
        /// Puts an interrupt word in the queue.
        /// </summary>
        /// <param name="pipe">
        /// The pipe, which is the interrupt channel.
        /// </param>
        /// <param name="code">
        /// The interrupt code (page 38).
        /// </param>
        /// <param name="field">
        /// The interrupt field, 20 bits.
        /// </param>
        void PostPipeInterrupt(uint pipe, uint code, uint field);
    }

    /// <summary>
    /// One long data pipe of the DBRI (pipes 0 to 15) in transparent mode: data between a list of
    /// buffers in system memory and the time slots of a serial interface.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// The T5900FC data sheet named at <see cref="SunDbri"/>: SDP and CDP (pages 24 to 27), the
    /// interrupts (pages 39 to 43), and "Memory Structure" (pages 44 to 49).
    /// <para><b>Sending (D set)</b></para>
    /// The pipe follows the transmit descriptors (four words: flags and count, buffer address, address
    /// of the next descriptor, status). It keeps up to 80 bytes on the chip (page 13). When the last
    /// byte of a buffer has been read from memory it writes the status with TBC set and goes on to the
    /// next descriptor. A NULL pointer to the next descriptor stops the list with an EOL interrupt, and
    /// the pipe repeats what it sent in the last time slot (pages 40, 45: "repeats the last byte(s)")
    /// until a CDP or SDP gives it a new pointer. An XCMP interrupt is made when the last byte of a
    /// buffer with the F and B bits set leaves the chip (page 40).
    /// <para><b>Receiving (D clear)</b></para>
    /// The bytes of the time slot go into the buffer of a receive descriptor. A full buffer gets C, F
    /// and its count written into the first word, a BRDY interrupt if B is set, and the pipe goes on to
    /// the next descriptor (pages 39, 47, 48). After a NULL pointer the bytes are lost; the first
    /// buffer filled after that has OVRN in its status (page 49).
    /// <para><b>Assumptions</b></para>
    /// These are not in the data sheet:
    ///  - when the chip reads memory: here a sending pipe reads on as soon as 16 bytes (one 4-word
    ///    burst) fit, once in every frame, and a receiving pipe writes each word as it is complete.
    ///  - what a sending pipe sends before its first byte: ones.
    /// </remarks>
    internal sealed class SunDbriLongPipe
    {
        private readonly ISunDbriPipeHost _host;
        private readonly uint _pipe;

        // The bytes on the chip of a sending pipe, and the place in the byte stream (counted from the
        // last clear) of the oldest one.
        private readonly byte[] _buffer = new byte[BufferBytes];
        private int _first;
        private int _held;
        private long _sent;

        // Where in the byte stream a frame with an XCMP interrupt ends.
        private readonly long[] _frameEnds = new long[BufferBytes + 1];
        private int _firstFrameEnd;
        private int _frameEndsHeld;

        // The byte being sent or put together, and how many of its bits are done.
        private byte _shift;
        private int _shiftBits;

        // The bits of the last time slot sent, for a pipe that has nothing new.
        private readonly byte[] _lastSlot = new byte[MaxSlotBits];

        private uint _command;

        // The open descriptor: its address, where its data goes on, and how many bytes are left.
        private bool _open;
        private uint _descriptor;
        private uint _flags;
        private uint _data;
        private uint _left;
        private uint _length;

        // Where the pointer to the next descriptor stands in memory; 0 when the list ended with an SDP
        // that gave NULL.
        private uint _link;

        // A pointer from an SDP that waits for the end of the current frame.
        private bool _hasPointer;
        private uint _pointer;

        // A descriptor has been opened since the pipe was cleared or its list ended, so the pointer of an
        // SDP waits for the end of its frame.
        private bool _betweenBuffers;

        // A NULL pointer was read: nothing more until a CDP or SDP.
        private bool _stopped = true;
        private bool _lost;
        private bool _underrunReported;
        private bool _ranDry;
        private uint _word;

        /// <summary>
        /// The bytes a long pipe holds on the chip (page 13).
        /// </summary>
        public const int BufferBytes = 80;

        // The longest time slot: LEN has 8 bits (Table 23, page 29).
        private const int MaxSlotBits = 256;
        private const int BurstBytes = 16;

        // The most descriptors opened in one go, so a ring of empty ones cannot hold the emulator.
        private const int MaxDescriptorsAtOnce = 32;

        private const uint SdpUnderrun = 1u << 18;
        private const uint SdpEndOfList = 1u << 17;
        private const uint SdpDirection = 1u << 12;
        private const uint SdpMsbFirst = 1u << 11;
        private const uint SdpPointer = 1u << 10;
        private const uint SdpClear = 1u << 7;

        private const uint EndOfFrame = 1u << 31;
        private const uint Completed = 1u << 30;
        private const uint FinalInterrupt = 1u << 15;
        private const uint MarkerInterrupt = 1u << 14;
        private const uint StatusBufferComplete = 1u << 0;
        private const uint StatusUnderrun = 1u << 3;
        private const uint StatusOverrun = 1u << 3;
        private const uint CountMask = 0x1FFFu;

        private const uint CodeBrdy = 0x1;
        private const uint CodeMint = 0x2;
        private const uint CodeEol = 0x5;
        private const uint CodeXcmp = 0x8;
        private const uint CodeUndr = 0xF;

        /// <summary>
        /// Builds a pipe that is not set up.
        /// </summary>
        /// <param name="host">
        /// The DBRI.
        /// </param>
        /// <param name="pipe">
        /// The pipe's number, 0 to 15.
        /// </param>
        public SunDbriLongPipe(ISunDbriPipeHost host, uint pipe)
        {
            _host = host;
            _pipe = pipe;
            Array.Fill(_lastSlot, (byte)1);
        }

        /// <summary>
        /// The SDP command the pipe was set up with; 0 when it is not.
        /// </summary>
        public uint Command => _command;

        /// <summary>
        /// True for a pipe set up in transparent mode, the only one that moves data here.
        /// </summary>
        public bool IsTransparent => _command != 0 && ((_command >> 13) & 7u) == 0;

        /// <summary>
        /// True for a pipe that sends (D set in its SDP).
        /// </summary>
        public bool Sends => (_command & SdpDirection) != 0;

        /// <summary>
        /// Clears the pipe, as a reset of the chip does (page 19).
        /// </summary>
        public void Reset()
        {
            _command = 0;
            _link = 0;
            _hasPointer = false;
            _stopped = true;
            Clear();
        }

        /// <summary>
        /// An SDP command for this pipe (pages 24 to 26).
        /// </summary>
        /// <param name="command">
        /// The command word.
        /// </param>
        /// <param name="pointer">
        /// Its second word, the first descriptor.
        /// </param>
        public void Setup(uint command, uint pointer)
        {
            bool turned = ((command ^ _command) & SdpDirection) != 0;
            _command = command;
            if ((command & SdpClear) != 0 || turned)
            {
                Clear();
            }
            if ((command & SdpPointer) != 0)
            {
                _hasPointer = true;
                _pointer = pointer;
                _stopped = false;
            }
            Service();
        }

        /// <summary>
        /// A CDP command for this pipe (page 27): after a NULL pointer it is read again. A pipe that has
        /// not met one ignores the command.
        /// </summary>
        public void Continue()
        {
            if (_stopped && _link != 0)
            {
                _stopped = false;
                Service();
            }
        }

        /// <summary>
        /// Moves data between memory and the chip, as far as there is something to do.
        /// </summary>
        public void Service()
        {
            if (!IsTransparent || !_host.PipesMayRun)
            {
                return;
            }
            for (int opened = 0; opened <= MaxDescriptorsAtOnce; opened++)
            {
                if (_open && _left != 0)
                {
                    if (!Sends || !Fill())
                    {
                        return;
                    }
                }
                if (_open && !CloseDescriptor())
                {
                    return;
                }
                if (!OpenNextDescriptor())
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Sends one time slot.
        /// </summary>
        /// <param name="slot">
        /// The bit times of the slot, to be filled.
        /// </param>
        public void Send(Span<byte> slot)
        {
            Service();
            for (int i = 0; i < slot.Length; i++)
            {
                if (_shiftBits == 0)
                {
                    if (_held == 0)
                    {
                        // Nothing to send: the rest of the slot is what it was the last time.
                        if (_open && !_underrunReported)
                        {
                            _underrunReported = true;
                            _ranDry = true;
                            Post(SdpUnderrun, CodeUndr, 0);
                        }
                        _lastSlot.AsSpan(i, slot.Length - i).CopyTo(slot.Slice(i));
                        return;
                    }
                    _shift = _buffer[_first];
                    _first = (_first + 1) % BufferBytes;
                    _held--;
                    _sent++;
                    _shiftBits = 8;
                    _underrunReported = false;
                    ReportFrameEnd();
                }
                _shiftBits--;
                int bit = (_command & SdpMsbFirst) != 0 ? _shiftBits : 7 - _shiftBits;
                slot[i] = (byte)((_shift >> bit) & 1);
                _lastSlot[i] = slot[i];
            }
        }

        /// <summary>
        /// Takes in one bit of a time slot.
        /// </summary>
        /// <param name="bit">
        /// The bit, 0 or 1.
        /// </param>
        public void Receive(byte bit)
        {
            _shift = (_command & SdpMsbFirst) != 0
                ? (byte)((_shift << 1) | bit)
                : (byte)((_shift >> 1) | (bit << 7));
            _shiftBits++;
            if (_shiftBits < 8)
            {
                return;
            }
            _shiftBits = 0;
            if (!_open)
            {
                Service();
            }
            if (!_open || !_host.PipesMayRun)
            {
                _lost = true;
                return;
            }
            int lane = (int)(_data & 3u);
            if (lane == 0)
            {
                _word = 0;
            }
            _word |= (uint)_shift << LaneShift(lane);
            _data++;
            _left--;
            if (lane == 3)
            {
                if (!_host.TryWriteWord(_data - 4, "receive buffer", _word))
                {
                    return;
                }
            }
            if (_left == 0)
            {
                Service();
            }
        }

        // Page 26, C: "Any frame or interframe data in the pipe is lost!"
        private void Clear()
        {
            _first = 0;
            _held = 0;
            _sent = 0;
            _firstFrameEnd = 0;
            _frameEndsHeld = 0;
            _shift = 0;
            _shiftBits = 0;
            _open = false;
            _left = 0;
            _betweenBuffers = false;
            _lost = false;
            _ranDry = false;
            _underrunReported = false;
            Array.Fill(_lastSlot, (byte)1);
        }

        // Reads from the transmit buffer. True when all of it has been read.
        private bool Fill()
        {
            while (_left != 0)
            {
                int room = BufferBytes - _held;
                if (room < BurstBytes && (uint)room < _left)
                {
                    return false;
                }
                if (!_host.TryReadWord(_data & ~3u, "transmit buffer", out uint word))
                {
                    return false;
                }
                do
                {
                    _buffer[(_first + _held) % BufferBytes] = (byte)(word >> LaneShift((int)(_data & 3u)));
                    _held++;
                    _data++;
                    _left--;
                }
                while (_left != 0 && (_data & 3u) != 0);
            }
            return true;
        }

        // The buffer is used up or full: the status goes into the descriptor.
        private bool CloseDescriptor()
        {
            if (Sends)
            {
                uint status = StatusBufferComplete | (_ranDry ? StatusUnderrun : 0u);
                if (!_host.TryWriteWord(_descriptor + 12, "transmit status", status))
                {
                    return false;
                }
                _ranDry = false;
                if ((_flags & (EndOfFrame | FinalInterrupt)) == (EndOfFrame | FinalInterrupt) && _length != 0)
                {
                    _frameEnds[(_firstFrameEnd + _frameEndsHeld) % _frameEnds.Length] = _sent + _held;
                    _frameEndsHeld++;
                }
            }
            else
            {
                uint status = EndOfFrame | Completed | (_length << 16) | (_lost ? StatusOverrun : 0u);
                if (!_host.TryWriteWord(_descriptor, "receive status", status))
                {
                    return false;
                }
                _lost = false;
                if ((_flags & FinalInterrupt) != 0)
                {
                    _host.PostPipeInterrupt(_pipe, CodeBrdy, _descriptor & 0xFFFFFu);
                }
            }
            _open = false;
            return true;
        }

        // Follows the pointer to the next descriptor. False when there is none.
        private bool OpenNextDescriptor()
        {
            if (_stopped)
            {
                return false;
            }
            uint next;
            uint link;
            // The pointer of an SDP is "used following the current frame" (page 26). In transparent mode
            // a receive buffer is a frame (page 48); a transmit frame ends with the F bit.
            if (_hasPointer && (!_betweenBuffers || !Sends || (_flags & EndOfFrame) != 0))
            {
                next = _pointer;
                link = 0;
                _hasPointer = false;
            }
            else
            {
                link = _link;
                if (link == 0)
                {
                    _stopped = true;
                    return false;
                }
                if (!_host.TryReadWord(link, "next descriptor pointer", out next))
                {
                    return false;
                }
            }
            if (next == 0)
            {
                _stopped = true;
                _link = link;
                _betweenBuffers = false;
                // Page 40: the field is the address of the NULL pointer, or 0 after an SDP with NULL.
                Post(SdpEndOfList, CodeEol, link & 0xFFFFFu);
                return false;
            }
            next &= ~3u;
            if (!_host.TryReadWord(next, "descriptor", out uint word0)
                || !_host.TryReadWord(next + 4, "descriptor", out uint address)
                || (!TakeReceiveLength(next, ref word0)))
            {
                return false;
            }
            _descriptor = next;
            _link = next + 8;
            _flags = word0;
            _data = Sends ? address : address & ~3u;
            _length = Sends ? (word0 >> 16) & CountMask : word0 & CountMask & ~3u;
            _left = _length;
            _open = true;
            _betweenBuffers = true;
            if ((word0 & MarkerInterrupt) != 0)
            {
                _host.PostPipeInterrupt(_pipe, CodeMint, next & 0xFFFFFu);
            }
            return true;
        }

        // A receive descriptor has its flags and size in the fourth word (Table 35, page 47).
        private bool TakeReceiveLength(uint descriptor, ref uint flags)
            => Sends || _host.TryReadWord(descriptor + 12, "descriptor", out flags);

        // An XCMP interrupt when the byte just taken was the last of its frame.
        private void ReportFrameEnd()
        {
            while (_frameEndsHeld != 0 && _frameEnds[_firstFrameEnd] <= _sent)
            {
                _firstFrameEnd = (_firstFrameEnd + 1) % _frameEnds.Length;
                _frameEndsHeld--;
                _host.PostPipeInterrupt(_pipe, CodeXcmp, 0);
            }
        }

        // An interrupt the SDP command can turn off.
        private void Post(uint enable, uint code, uint field)
        {
            if ((_command & enable) != 0)
            {
                _host.PostPipeInterrupt(_pipe, code, field);
            }
        }

        // Where the byte at a place in a word is: byte 0 is the most significant one, or the least
        // significant one with BO set (page 19).
        private int LaneShift(int lane) => (_host.LittleEndianData ? lane : 3 - lane) * 8;
    }
}
