//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// The SNA half of a remote IBM 3274 on an SDLC line: its physical unit (PU type 2) and its
    /// display logical units (LU type 2). GA23-0061-2 chapter 5 gives what the 3274 does;
    /// GA27-3136-5 (SNA Reference Summary) gives the formats of the transmission header (FID2),
    /// the request/response header and the requests and responses.
    /// </summary>
    /// <remarks>
    /// <para>It answers what the manuals say the 3274 answers, and nothing more: a request it does
    /// not carry out gets a negative response with sense X'1003' (function not supported) and a
    /// <see cref="Ibm3274SdlcStation.Problem"/> that names it. Every value the manuals leave open
    /// is named where it is used and in BUGS.md.</para>
    /// <para>Everything runs on the machine thread: messages come in from the station's
    /// <see cref="Ibm3274SdlcStation.MessageReceived"/>, and what the logical units have to send is
    /// queued when the station is polled (<see cref="Ibm3274SdlcStation.Answering"/>), which is when
    /// a real 3274 may send.</para>
    /// </remarks>
    public sealed class Ibm3274Sna
    {
        /// <summary>Sense X'0845': the device is powered off, the code in effect after ACTPU (GA23-0061-2 page 5-9).</summary>
        public const uint SensePowerOff = 0x08450000;

        /// <summary>Sense X'080A': power off, after a negative response to Notify (page 5-9).</summary>
        public const uint SensePowerOffNoNotify = 0x080A0000;

        /// <summary>The largest part of a request or response unit in one path information unit: "segment elements containing 256 data bytes each" (GA23-0061-2 chapter 5, "Segmenting Description").</summary>
        public const int SegmentBytes = 256;

        /// <summary>The PIUs kept to send. A chosen value: room for a screen of 1920 bytes sent in 256-byte segments by every logical unit at once is not needed; more than this is a problem.</summary>
        public const int MaximumWaiting = 64;

        internal const byte Response = 0x80;
        internal const byte CategoryMask = 0x60;
        internal const byte CategoryFmd = 0x00;
        internal const byte CategoryNc = 0x20;
        internal const byte CategoryDfc = 0x40;
        internal const byte CategorySc = 0x60;
        internal const byte FormatIndicator = 0x08;
        internal const byte SenseIndicator = 0x04;
        internal const byte BeginChain = 0x02;
        internal const byte EndChain = 0x01;
        internal const byte DefiniteResponse1 = 0x80;
        internal const byte DefiniteResponse2 = 0x20;
        internal const byte ExceptionResponse = 0x10;
        internal const byte QueuedResponse = 0x02;
        internal const byte Pacing = 0x01;
        internal const byte BeginBracket = 0x80;
        internal const byte EndBracket = 0x40;
        internal const byte ChangeDirection = 0x20;

        private const byte ActivatePhysicalUnit = 0x11;
        private const byte DeactivatePhysicalUnit = 0x12;

        // TH0 (GA27-3136-5 page 2-3): FID 0010 in bits 0-3, mapping field in bits 4-5 (10 first,
        // 00 middle, 01 last, 11 only segment), bit 6 ODAI, bit 7 expedited flow.
        private const byte Fid2 = 0x20;
        private const byte MappingFirst = 0x08;
        private const byte MappingLast = 0x04;
        private const byte Expedited = 0x01;

        private readonly ISnaPeripheralLink _station;
        private readonly Ibm3274SnaUnit[] _units;
        private readonly byte[][] _waiting = new byte[MaximumWaiting][];
        private readonly int[] _waitingLength = new int[MaximumWaiting];
        private readonly byte[][] _segments;
        private readonly int[] _segmentLength;
        private int _waitingHead;
        private int _waitingCount;

        /// <summary>Make the SNA half and attach it to the station.</summary>
        /// <param name="station">What carries its messages: the SDLC station on a line of a real 3705, or the boundary function of the high-level emulation of NCP.</param>
        /// <param name="units">Display logical units, 1 to 32 (local addresses 2 to 33).</param>
        /// <param name="model">The 3278 model of the displays, 2 to 5.</param>
        /// <exception cref="ArgumentOutOfRangeException">A count or model out of range.</exception>
        public Ibm3274Sna(ISnaPeripheralLink station, int units, int model)
        {
            ArgumentNullException.ThrowIfNull(station);
            if (units < 1 || units > 32) throw new ArgumentOutOfRangeException(nameof(units), "A 3274 has 1 to 32 logical units here.");
            if (model < 2 || model > 5) throw new ArgumentOutOfRangeException(nameof(model), "A 3278 is model 2, 3, 4 or 5.");
            _station = station;
            _units = new Ibm3274SnaUnit[units];
            for (int i = 0; i < units; i++) _units[i] = new Ibm3274SnaUnit(this, (byte)(i + 2), model);
            for (int i = 0; i < MaximumWaiting; i++) _waiting[i] = new byte[Ibm3274SdlcStation.MaximumInformation];

            // One buffer per destination for an outbound message that comes in segments: the PU
            // and every LU. A whole chain element is at most what the station can carry times
            // the segments; 4096 bytes is a chosen limit, and more is a problem.
            _segments = new byte[units + 1][];
            _segmentLength = new int[units + 1];
            for (int i = 0; i <= units; i++) _segments[i] = new byte[4096];

            station.MessageReceived += Received;
            station.LinkReset += LinkReset;
            station.Answering += Answering;
        }

        /// <summary>Gets the display logical units, local address 2 first.</summary>
        public ReadOnlySpan<Ibm3274SnaUnit> Units => _units;

        /// <summary>Gets a value indicating whether the SSCP-PU session is active (ACTPU answered).</summary>
        public bool PhysicalUnitActive { get; private set; }

        /// <summary>Gets the SSCP's address (the OAF' of the ACTPU).</summary>
        public byte SscpAddress { get; private set; }

        /// <summary>Gets the sense a BIND gets when the device is powered off: X'0845', or X'080A' after a negative response to Notify (page 5-9).</summary>
        public uint PowerOffSense { get; internal set; } = SensePowerOff;

        /// <summary>Gets the PIUs waiting to be sent.</summary>
        public int Waiting => _waitingCount;

        /// <summary>Report a problem through the station.</summary>
        /// <param name="message">The problem.</param>
        internal void Report(string message) => _station.Report(message);

        /// <summary>
        /// Queue one PIU: the transmission header is built here (FID2, DAF' and OAF', the sequence
        /// number), and a unit longer than <see cref="SegmentBytes"/> goes in segments.
        /// </summary>
        /// <param name="daf">Destination (the host's address).</param>
        /// <param name="oaf">Origin (the local address).</param>
        /// <param name="snf">Sequence number.</param>
        /// <param name="expedited">Expedited flow.</param>
        /// <param name="rh">The three bytes of request/response header.</param>
        /// <param name="ru">The unit.</param>
        /// <returns>False when the queue is full; the problem is reported.</returns>
        internal bool Queue(byte daf, byte oaf, ushort snf, bool expedited, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            int at = 0;
            bool first = true;
            do
            {
                int part = Math.Min(SegmentBytes, ru.Length - at);
                bool last = at + part == ru.Length;
                if (_waitingCount == MaximumWaiting)
                {
                    Report("IBM 3274: more than " + MaximumWaiting + " messages wait to be sent; the rest is not sent.");
                    return false;
                }

                byte[] piu = _waiting[(_waitingHead + _waitingCount) % MaximumWaiting];
                piu[0] = (byte)(Fid2 | (first ? MappingFirst : 0) | (last ? MappingLast : 0) | (expedited ? Expedited : 0));
                piu[1] = 0;
                piu[2] = daf;
                piu[3] = oaf;
                BinaryPrimitives.WriteUInt16BigEndian(piu.AsSpan(4), snf);
                int n = 6;
                if (first)
                {
                    rh.CopyTo(piu.AsSpan(6));
                    n += 3;
                }

                ru.Slice(at, part).CopyTo(piu.AsSpan(n));
                _waitingLength[(_waitingHead + _waitingCount) % MaximumWaiting] = n + part;
                _waitingCount++;
                at += part;
                first = false;
            }
            while (at < ru.Length);
            return true;
        }

        /// <summary>
        /// Answer a request: a positive response when one is asked for (definite response), a
        /// negative one when <paramref name="sense"/> is not 0 and any response is asked for
        /// (GA27-3136-5 page 3-3: DR1I, DR2I, ERI). A negative response carries the sense and the
        /// first three bytes of the request's unit, or all of it when shorter.
        /// </summary>
        /// <param name="th">The request's transmission header.</param>
        /// <param name="rh">The request's request header.</param>
        /// <param name="ru">The request's unit.</param>
        /// <param name="sense">0, or the sense of a negative response.</param>
        /// <param name="positive">The unit of a positive response.</param>
        /// <param name="pacing">Whether this response carries the pacing response.</param>
        /// <returns>True when a response was queued.</returns>
        internal bool Respond(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru, uint sense, ReadOnlySpan<byte> positive, bool pacing)
        {
            byte modes = (byte)(rh[1] & (DefiniteResponse1 | DefiniteResponse2 | ExceptionResponse));
            if (modes == 0) return false;
            bool exception = (rh[1] & ExceptionResponse) != 0;
            if (sense == 0 && exception) return false;

            byte category = (byte)(rh[0] & CategoryMask);
            Span<byte> header = stackalloc byte[3];

            // Byte 0: response, the same category, FI 1 for every category but FMD, sense data
            // with a negative response, only element of the chain (GA27-3136-5 page 3-5).
            header[0] = (byte)(Response | category | (category != CategoryFmd ? FormatIndicator : 0) | (sense != 0 ? SenseIndicator : 0) | BeginChain | EndChain);
            header[1] = (byte)((rh[1] & (DefiniteResponse1 | DefiniteResponse2 | QueuedResponse)) | (sense != 0 ? ExceptionResponse : 0) | (pacing ? Pacing : 0));
            header[2] = 0;
            ushort snf = BinaryPrimitives.ReadUInt16BigEndian(th.Slice(4));
            bool expedited = (th[0] & Expedited) != 0;
            if (sense == 0) return Queue(th[3], th[2], snf, expedited, header, positive);

            Span<byte> negative = stackalloc byte[7];
            BinaryPrimitives.WriteUInt32BigEndian(negative, sense);
            int copied = Math.Min(3, ru.Length);
            ru.Slice(0, copied).CopyTo(negative.Slice(4));
            return Queue(th[3], th[2], snf, expedited, header, negative.Slice(0, 4 + copied));
        }

        /// <summary>
        /// Send an isolated pacing response: a response with only the pacing indicator, no unit
        /// (GA23-0061-2 chapter 5, "Pacing"; GA27-3136-5 page 3-3, "Reserved except in IPR").
        /// </summary>
        /// <param name="th">The paced request's transmission header; its sequence number is used, which the manuals do not give (BUGS.md).</param>
        internal void IsolatedPacingResponse(ReadOnlySpan<byte> th)
        {
            Span<byte> header = stackalloc byte[3];
            header[0] = (byte)(Response | CategoryFmd | BeginChain | EndChain);
            header[1] = Pacing;
            header[2] = 0;
            Queue(th[3], th[2], BinaryPrimitives.ReadUInt16BigEndian(th.Slice(4)), false, header, default);
        }

        /// <summary>A message from the station: put segments together and pass the whole to its destination.</summary>
        /// <param name="message">Transmission header, request/response header and unit.</param>
        private void Received(ReadOnlySpan<byte> message)
        {
            if (message.Length < 6 || (message[0] & 0xF0) != Fid2)
            {
                Report("IBM 3274: a message that is not a FID2 transmission header arrived (" + message.Length + " bytes, first X'"
                    + (message.Length > 0 ? message[0].ToString("X2") : "--") + "'); the 3274 takes only FID2 (GA23-0061-2 chapter 5). It is dropped.");
                return;
            }

            byte daf = message[2];
            int slot = daf == 0 ? 0 : daf - 1;
            if (daf != 0 && (daf < 2 || slot > _units.Length))
            {
                Whole(message);
                return;
            }

            bool first = (message[0] & MappingFirst) != 0;
            bool last = (message[0] & MappingLast) != 0;
            if (first && last)
            {
                Whole(message);
                return;
            }

            // A segment: the first one holds the headers, the rest only more of the unit.
            byte[] buffer = _segments[slot];
            if (first)
            {
                _segmentLength[slot] = 0;
            }
            else if (_segmentLength[slot] == 0)
            {
                Report("IBM 3274: a middle or last segment for address " + daf + " came without a first one. The 3274's answer to a segmenting error is not built (GA23-0061-2 chapter 5, 'Segmenting Description'); it is dropped.");
                return;
            }

            ReadOnlySpan<byte> part = first ? message : message.Slice(6);
            if (_segmentLength[slot] + part.Length > buffer.Length)
            {
                Report("IBM 3274: a segmented message for address " + daf + " is longer than " + buffer.Length + " bytes; it is dropped.");
                _segmentLength[slot] = 0;
                return;
            }

            part.CopyTo(buffer.AsSpan(_segmentLength[slot]));
            _segmentLength[slot] += part.Length;
            if (!last) return;
            int length = _segmentLength[slot];
            _segmentLength[slot] = 0;
            Whole(buffer.AsSpan(0, length));
        }

        /// <summary>A whole PIU: to the PU or a logical unit.</summary>
        /// <param name="piu">Transmission header, request/response header and unit.</param>
        private void Whole(ReadOnlySpan<byte> piu)
        {
            if (piu.Length < 9)
            {
                Report("IBM 3274: a message of " + piu.Length + " bytes has no request/response header; it is dropped.");
                return;
            }

            ReadOnlySpan<byte> th = piu.Slice(0, 6);
            ReadOnlySpan<byte> rh = piu.Slice(6, 3);
            ReadOnlySpan<byte> ru = piu.Slice(9);
            byte daf = th[2];
            bool response = (rh[0] & Response) != 0;
            if (daf >= 2 && daf - 2 < _units.Length)
            {
                Ibm3274SnaUnit unit = _units[daf - 2];
                if (response)
                {
                    unit.ResponseReceived(th, rh, ru);
                }
                else if (!PhysicalUnitActive)
                {
                    // Page 5-7: after DACTPU, anything but ACTPU gets "PU not active".
                    Respond(th, rh, ru, 0x80080000, default, false);
                }
                else
                {
                    unit.RequestReceived(th, rh, ru);
                }

                return;
            }

            if (response)
            {
                Report("IBM 3274: a response for address " + daf + " arrived, which is no unit of this 3274; it is dropped.");
                return;
            }

            if (daf != 0)
            {
                // An address this 3274 does not have: X'800F', invalid address combination (GA23-0061-2 chapter 5, sense codes).
                Respond(th, rh, ru, 0x800F0000, default, false);
                return;
            }

            PhysicalUnitRequest(th, rh, ru);
        }

        /// <summary>A request to the PU (DAF' 0).</summary>
        private void PhysicalUnitRequest(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            byte code = ru.Length > 0 && (rh[0] & CategoryMask) == CategorySc ? ru[0] : (byte)0;
            if (code == ActivatePhysicalUnit && ru.Length >= 2)
            {
                // Page 5-7: "When the 3274 receives the ACTPU command, all active sessions are
                // terminated immediately (unless ACTPU ERP is specified)". Byte 1: X'01' cold,
                // X'02' ERP (GA27-3136-5, ACTPU).
                bool erp = ru[1] == 0x02;
                if (ru[1] != 0x01 && !erp)
                {
                    Respond(th, rh, ru, 0x10050000, default, false);
                    return;
                }

                if (!erp) ResetUnits();
                PhysicalUnitActive = true;
                SscpAddress = th[3];
                PowerOffSense = SensePowerOff;

                // RSP(ACTPU) format 0 (GA27-3136-5): the request code; bits 2-3 format 00, bits
                // 4-7 the type of activation selected, the same as asked; then eight bytes of
                // load module (contents) ID. What a 3274 puts there is not in GA23-0061-2: EBCDIC
                // blanks here, a chosen value (BUGS.md).
                Span<byte> reply = stackalloc byte[10];
                reply[0] = ActivatePhysicalUnit;
                reply[1] = ru[1];
                reply.Slice(2).Fill(0x40);
                Respond(th, rh, ru, 0, reply, false);
                return;
            }

            if (!PhysicalUnitActive)
            {
                Respond(th, rh, ru, 0x80080000, default, false);
                return;
            }

            if (code == DeactivatePhysicalUnit)
            {
                // Page 5-7: all LU-LU and SSCP-SLU sessions and the SSCP-PU session end.
                ResetUnits();
                PhysicalUnitActive = false;
                Respond(th, rh, ru, 0, stackalloc byte[] { DeactivatePhysicalUnit }, false);
                return;
            }

            Report("IBM 3274: a request to the physical unit (category X'" + (rh[0] & CategoryMask).ToString("X2") + "', first byte X'"
                + (ru.Length > 0 ? ru[0].ToString("X2") : "--") + "') is not built (such as REQMS or a network services request); it gets sense X'1003'.");
            Respond(th, rh, ru, 0x10030000, default, false);
        }

        /// <summary>The link was set or ended: SNRM "causes the 3274 to reset from an Activated Physical Unit to a Deactivated Physical Unit" (GA23-0061-2 chapter 5, "3274 Errors").</summary>
        private void LinkReset()
        {
            ResetUnits();
            PhysicalUnitActive = false;
            _waitingCount = 0;
            for (int i = 0; i < _segmentLength.Length; i++) _segmentLength[i] = 0;
        }

        private void ResetUnits()
        {
            for (int i = 0; i < _units.Length; i++) _units[i].Deactivate();
        }

        /// <summary>The station is polled: the units hand over what they have, then the queue goes to the station.</summary>
        private void Answering()
        {
            for (int i = 0; i < _units.Length; i++) _units[i].Pump();
            while (_waitingCount > 0)
            {
                int slot = _waitingHead;
                if (!_station.Send(_waiting[slot].AsSpan(0, _waitingLength[slot]))) return;
                _waitingHead = (_waitingHead + 1) % MaximumWaiting;
                _waitingCount--;
            }
        }
    }
}
