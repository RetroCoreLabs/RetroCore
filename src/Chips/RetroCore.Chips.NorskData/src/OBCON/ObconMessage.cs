//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

/*
 * OCTObus message encode / decode
 * -------------------------------
 * Everything in this file is DOCUMENTED behaviour, not inference. Two manuals
 * cover the frame between them, and they were reconciled against a live capture
 * off the emulated ACCP before any of it was written down:
 *
 *   ND-14001-1-EN  DOMINO Standard Hardware Description, chapter 4 + Figure 30
 *                  -> the FIELD LAYOUT of the 16-bit software frame
 *   ND-05.017.01   ND-5000 Hardware Maintenance, chapter 3 section 3.3.1
 *                  -> the SUB-FIELDS of the information byte (E K M S + code)
 *
 * A conflict between the two is resolved in favour of ND-14001: section 3.3.1's
 * own frame diagram renders the information field as 9 bits wide, which cannot
 * be right. That is an OCR misalignment in the scan; the ND-14001 layout below
 * is what the wire capture matches. The sub-field decode from 3.3.1 is
 * unaffected — it operates on the 8-bit information byte.
 *
 * Full working, including the capture this was checked against:
 *   E:\Dev\Ronny\NDInsight\SINTRAN\ND5000\OCTOBUS-OBCON-PROTOCOL-AND-ACCP-DRIVER-2026-07-27.md
 *   sections 1a (information byte) and 1b (the captured scan, decoded).
 */

using System;
using System.ComponentModel;

namespace RetroCore.Chips.NorskData.OBCON
{
    /// <summary>
    /// Sub-fields of the 8-bit OCTObus <b>information byte</b>, per ND-05.017.01
    /// section 3.3.1 "Message format".
    /// </summary>
    /// <remarks>
    /// <para>
    /// The byte splits into four flag bits and a 4-bit code:
    /// <code>
    ///  bit 7   bit 6   bit 5   bit 4   bits 3..0
    ///    E       K       M       S       code
    /// </code>
    /// The flags are only meaningful when the frame's C (control) bit is set —
    /// see <see cref="ObconFrameBits.Control"/>. With C clear the whole byte is
    /// one data byte of a multibyte message and none of these bits apply.
    /// </para>
    /// <para>
    /// Use <see cref="ObconFrame.DecodeMessageType"/> rather than testing these
    /// by hand: the encoding is a priority ladder (E wins over K wins over M),
    /// not a set of independent flags, so a naive <c>HasFlag</c> test on a
    /// lower-priority bit can misread a higher-priority message.
    /// </para>
    /// </remarks>
    [Flags]
    public enum ObconInformationBits : byte
    {
        /// <summary>No bits set — an Ident message with code 0.</summary>
        [Description("no flags set")]
        None = 0,

        /// <summary>
        /// Bit 4 (S) — START of a multibyte message. Only meaningful when
        /// <see cref="Multibyte"/> is also set; clear then means END.
        /// </summary>
        [Description("S (bit 4) — start of multibyte message; clear = end")]
        Start = 1 << 4,

        /// <summary>
        /// Bit 5 (M) — the frame delimits a MULTIBYTE message. Combined with
        /// <see cref="Start"/> it distinguishes the opening frame from the
        /// closing one. Clear (with K clear) means Ident.
        /// </summary>
        [Description("M (bit 5) — multibyte message delimiter; clear = ident")]
        Multibyte = 1 << 5,

        /// <summary>
        /// Bit 6 (K) — KICK. Activates a process in the destination station and
        /// is accepted from any station, unlike an Ident.
        /// </summary>
        /// <remarks>
        /// ND-05.017.01: <i>kick number 1 in the ND-5000 CPU starts scanning the
        /// execution queue</i>.
        /// </remarks>
        [Description("K (bit 6) — kick; activates a process, accepted from any station")]
        Kick = 1 << 6,

        /// <summary>
        /// Bit 7 (E) — EMERGENCY. Hardware-generated only: power fail, master
        /// clear, reset. Outranks every other bit.
        /// </summary>
        [Description("E (bit 7) — emergency; hardware only (power fail, master clear, reset)")]
        Emergency = 1 << 7,

        /// <summary>
        /// Bits 3..0 — the code field. Its meaning depends on the message type:
        /// emergency code, kick number, ident number, or CMD number.
        /// </summary>
        [Description("bits 3..0 — code field (emergency code / kick no. / ident no. / CMD no.)")]
        CodeMask = (1 << 4) - 1,
    }

    /// <summary>
    /// The six OCTObus message types, decoded from the C bit plus the information
    /// byte's E/K/M/S flags.
    /// </summary>
    public enum ObconMessageType
    {
        /// <summary>
        /// C = 0. The information byte is one data byte of a multibyte message
        /// already in progress. None of the E/K/M/S flags apply.
        /// </summary>
        [Description("data byte of a multibyte message (C = 0)")]
        Data = 0,

        /// <summary>C = 1, E = 1. Hardware only: power fail, master clear, reset.</summary>
        [Description("emergency — power fail / master clear / reset")]
        Emergency,

        /// <summary>C = 1, E = 0, K = 1. Activates a process; accepted from any station.</summary>
        [Description("kick — activates a process, accepted from any station")]
        Kick,

        /// <summary>
        /// C = 1, E = 0, K = 0, M = 0. Activates a process in the destination,
        /// which must be prepared to receive idents from that specific station.
        /// </summary>
        [Description("ident — activates a process; destination must expect this source")]
        Ident,

        /// <summary>C = 1, E = 0, K = 0, M = 1, S = 1. Opens a multibyte message on a CMD.</summary>
        [Description("start of multibyte message")]
        MultibyteStart,

        /// <summary>C = 1, E = 0, K = 0, M = 1, S = 0. Closes a multibyte message on a CMD.</summary>
        [Description("end of multibyte message")]
        MultibyteEnd,
    }

    /// <summary>
    /// Function codes of the ND-5000 OCTObus driver, from ND-05.017.01 chapter 8
    /// (the <c>OCTOBUS-DRIVER</c> test command).
    /// </summary>
    /// <remarks>
    /// These are the <b>ND-5000 side</b>. The ACCP has its own, larger request
    /// dispatcher with different numbering — do not mix the two.
    /// </remarks>
    public enum ObconDriverFunction
    {
        /// <summary>Send a multibyte message to one destination.</summary>
        [Description("send multibytes")]
        SendMultibyte = 1,

        /// <summary>Send a multibyte message to a node TYPE (B bit set).</summary>
        [Description("broadcast multibytes")]
        BroadcastMultibyte = 2,

        /// <summary>Send a kick.</summary>
        [Description("send kick")]
        SendKick = 3,

        /// <summary>Send an ident.</summary>
        [Description("send ident")]
        SendIdent = 4,

        /// <summary>Send an emergency — documented as NOT implemented.</summary>
        [Description("send emergency (not implemented)")]
        SendEmergency = 5,

        /// <summary>Read the transmit status.</summary>
        [Description("read transmit status")]
        ReadTransmitStatus = 6,

        /// <summary>Connect a kick number so kicks are delivered.</summary>
        [Description("connect kick")]
        ConnectKick = 7,

        /// <summary>Connect an ident number so idents are delivered.</summary>
        [Description("connect ident")]
        ConnectIdent = 8,

        /// <summary>
        /// Connect a CMD number. <b>Nothing addressed to a CMD is delivered until
        /// it is connected</b> — the receiver-side registration step.
        /// </summary>
        [Description("connect CMD")]
        ConnectCmd = 9,

        /// <summary>Access the OCTObus registers directly — documented as NOT implemented.</summary>
        [Description("access octobus registers (not implemented)")]
        AccessRegisters = 10,
    }

    /// <summary>
    /// Encode and decode helpers for the 16-bit OCTObus frame as software sees it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The wire frame is 32 bits (start bit, 30 payload, stop bit) carrying
    /// priority, destination, C, B, source, information, parity and acknowledge.
    /// <b>Software never sees that.</b> The driver interface is exactly 16 bits
    /// in each direction, and the hardware fills in the rest:
    /// </para>
    /// <code>
    ///  bit  15   14   13 .. 8    7 .. 0
    ///        C    B   dest/src   information
    /// </code>
    /// <para>
    /// The 6-bit field at bits 13..8 is the <b>destination</b> on transmit and the
    /// <b>source</b> on receive — the adapter substitutes it. That asymmetry is
    /// why <see cref="ComposeTransmit"/> and <see cref="DecodeSource"/> are named
    /// for their direction rather than sharing one "station" accessor.
    /// </para>
    /// <para>
    /// All members are pure integer arithmetic on value types — no allocation, so
    /// these are safe to call on an emulation hot path.
    /// </para>
    /// </remarks>
    public static class ObconFrame
    {
        /// <summary>Bit position of the destination/source field within the frame.</summary>
        public const int StationShift = 8;

        /// <summary>Width mask of the destination/source field, once shifted down.</summary>
        public const int StationMask = (1 << 6) - 1;

        /// <summary>Mask selecting the information byte.</summary>
        public const int InformationMask = (1 << 8) - 1;

        /// <summary>
        /// Lowest legal OCTObus station number. Station 0 is illegal as an
        /// address (ND-14001-1-EN chapter 4).
        /// </summary>
        public const int MinStationNumber = 1;

        /// <summary>
        /// Highest legal OCTObus station number. 77 octal (63) is illegal, so the
        /// top usable value is 76 octal.
        /// </summary>
        public const int MaxStationNumber = 62;

        /// <summary>Highest CMD / kick / ident number — the code field is 4 bits.</summary>
        public const int MaxCode = 15;

        /// <summary>
        /// Builds a frame for transmission.
        /// </summary>
        /// <param name="destination">Destination station (or node type when <paramref name="broadcast"/> is set), 0-63.</param>
        /// <param name="information">The information byte.</param>
        /// <param name="control">True to set the C bit — the information byte is a control byte.</param>
        /// <param name="broadcast">True to set the B bit — <paramref name="destination"/> names a node TYPE.</param>
        public static ushort ComposeTransmit(int destination, byte information, bool control, bool broadcast = false)
        {
            int frame = (destination & StationMask) << StationShift;
            frame |= information;
            if (control) frame |= (int)ObconFrameBits.Control;
            if (broadcast) frame |= (int)ObconFrameBits.Broadcast;
            return (ushort)frame;
        }

        /// <summary>
        /// Builds a control frame carrying an <see cref="ObconInformationBits"/>
        /// flag combination plus a code. The C bit is set for you.
        /// </summary>
        /// <param name="destination">Destination station, 0-63.</param>
        /// <param name="flags">E/K/M/S flags. The low nibble is ignored — pass the code separately.</param>
        /// <param name="code">Emergency code, kick number, ident number or CMD number, 0-15.</param>
        /// <param name="broadcast">True to set the B bit.</param>
        public static ushort ComposeControl(int destination, ObconInformationBits flags, int code, bool broadcast = false)
        {
            byte information = (byte)(((byte)flags & ~(byte)ObconInformationBits.CodeMask)
                                      | (code & (int)ObconInformationBits.CodeMask));
            return ComposeTransmit(destination, information, control: true, broadcast: broadcast);
        }

        /// <summary>Builds the START frame of a multibyte message on <paramref name="cmd"/>.</summary>
        public static ushort ComposeMultibyteStart(int destination, int cmd)
            => ComposeControl(destination, ObconInformationBits.Multibyte | ObconInformationBits.Start, cmd);

        /// <summary>Builds the END frame of a multibyte message on <paramref name="cmd"/>.</summary>
        public static ushort ComposeMultibyteEnd(int destination, int cmd)
            => ComposeControl(destination, ObconInformationBits.Multibyte, cmd);

        /// <summary>Builds one data frame — C clear, so the whole information byte is payload.</summary>
        public static ushort ComposeData(int destination, byte value)
            => ComposeTransmit(destination, value, control: false);

        /// <summary>Builds a kick frame.</summary>
        public static ushort ComposeKick(int destination, int kickNumber)
            => ComposeControl(destination, ObconInformationBits.Kick, kickNumber);

        /// <summary>Builds an ident frame.</summary>
        public static ushort ComposeIdent(int destination, int identNumber)
            => ComposeControl(destination, ObconInformationBits.None, identNumber);

        /// <summary>Extracts the destination station from a transmitted frame.</summary>
        public static int DecodeDestination(ushort frame) => (frame >> StationShift) & StationMask;

        /// <summary>Extracts the source station from a received frame.</summary>
        public static int DecodeSource(ushort frame) => (frame >> StationShift) & StationMask;

        /// <summary>Extracts the information byte.</summary>
        public static byte DecodeInformation(ushort frame) => (byte)(frame & InformationMask);

        /// <summary>True if the C bit is set — the information byte is a control byte.</summary>
        public static bool IsControl(ushort frame) => (frame & (ushort)ObconFrameBits.Control) != 0;

        /// <summary>True if the B bit is set — the destination field names a node type.</summary>
        public static bool IsBroadcast(ushort frame) => (frame & (ushort)ObconFrameBits.Broadcast) != 0;

        /// <summary>
        /// Extracts the 4-bit code field — emergency code, kick number, ident
        /// number or CMD number depending on the message type.
        /// </summary>
        /// <remarks>
        /// Meaningless on a <see cref="ObconMessageType.Data"/> frame, where the
        /// whole byte is payload.
        /// </remarks>
        public static int DecodeCode(ushort frame) => frame & (int)ObconInformationBits.CodeMask;

        /// <summary>
        /// Classifies a frame into one of the six message types.
        /// </summary>
        /// <remarks>
        /// The encoding is a <b>priority ladder</b>, not independent flags: E
        /// outranks K, which outranks M, and S is only read once M is known set.
        /// Testing the bits in any other order misclassifies frames.
        /// </remarks>
        public static ObconMessageType DecodeMessageType(ushort frame)
        {
            if (!IsControl(frame)) return ObconMessageType.Data;

            ObconInformationBits info = (ObconInformationBits)DecodeInformation(frame);

            if ((info & ObconInformationBits.Emergency) != 0) return ObconMessageType.Emergency;
            if ((info & ObconInformationBits.Kick) != 0) return ObconMessageType.Kick;
            if ((info & ObconInformationBits.Multibyte) == 0) return ObconMessageType.Ident;

            return (info & ObconInformationBits.Start) != 0
                ? ObconMessageType.MultibyteStart
                : ObconMessageType.MultibyteEnd;
        }

        /// <summary>
        /// True if <paramref name="station"/> is a legal OCTObus address.
        /// </summary>
        /// <remarks>
        /// 0 and 77 octal are both illegal. A station number of 0 is the classic
        /// stub-returns-zero bug — the card then announces an invalid identity in
        /// its very first transmission.
        /// </remarks>
        public static bool IsLegalStation(int station)
            => station >= MinStationNumber && station <= MaxStationNumber;

        /// <summary>
        /// Renders a frame for a log or a test failure message, e.g.
        /// <c>"8235 -> st.2 MultibyteStart cmd=5"</c>.
        /// </summary>
        /// <remarks>
        /// Diagnostic only — this allocates, so keep it off the hot path.
        /// </remarks>
        public static string Describe(ushort frame)
        {
            ObconMessageType type = DecodeMessageType(frame);
            int station = DecodeDestination(frame);

            if (type == ObconMessageType.Data)
                return string.Concat(frame.ToString("X4"), " -> st.", station.ToString(), " Data ", DecodeInformation(frame).ToString("X2"));

            string suffix = IsBroadcast(frame) ? " (broadcast)" : string.Empty;
            return string.Concat(frame.ToString("X4"), " -> st.", station.ToString(), " ",
                                 type.ToString(), " code=", DecodeCode(frame).ToString(), suffix);
        }
    }

    /// <summary>
    /// Builds and parses the ACCP's multibyte message body — the layer above
    /// <see cref="ObconFrame"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A multibyte message on the wire is a START frame, a run of data frames,
    /// and an END frame, all on the same CMD. The <b>data frames are not raw
    /// payload</b>: the driver prepends two header bytes of its own, so the byte
    /// stream between the delimiters is
    /// </para>
    /// <code>
    ///   [own cmd] [length N] [content byte 0] .. [content byte N-1]
    /// </code>
    /// <para>
    /// Own-cmd is the sender's own CMD number, which is what lets the receiver
    /// address a reply; length is what lets it size one, since the frame carries
    /// no length field. Both are required by the <c>OCTOBUS-DRIVER</c> parameter
    /// list and the <c>LIST-SUBPROC-TABLE</c> display in ND-05.017.01 chapter 8,
    /// and both are visible in the ACCP wire capture.
    /// </para>
    /// </remarks>
    public static class ObconMultibyte
    {
        /// <summary>Number of driver-prepended header bytes before the content (own-cmd, length).</summary>
        public const int HeaderByteCount = 2;

        /// <summary>Number of frames a message costs on top of its data bytes (START and END).</summary>
        public const int DelimiterFrameCount = 2;

        /// <summary>
        /// Number of frames <see cref="Encode"/> will produce for a message of
        /// <paramref name="contentLength"/> content bytes.
        /// </summary>
        public static int FrameCount(int contentLength)
            => DelimiterFrameCount + HeaderByteCount + contentLength;

        /// <summary>
        /// Encodes a complete multibyte message into <paramref name="destinationFrames"/>.
        /// </summary>
        /// <param name="destination">Destination station.</param>
        /// <param name="destinationCmd">CMD number at the destination — carried in the START/END frames.</param>
        /// <param name="ownCmd">The sender's own CMD, so the receiver can reply. First data byte.</param>
        /// <param name="content">Content bytes. Length is emitted as the second data byte.</param>
        /// <param name="destinationFrames">
        /// Receives the frames. Must hold at least <see cref="FrameCount"/> entries.
        /// </param>
        /// <returns>The number of frames written.</returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="content"/> is longer than 255 bytes (the length byte cannot
        /// express it), or <paramref name="destinationFrames"/> is too small.
        /// </exception>
        public static int Encode(int destination, int destinationCmd, int ownCmd,
                                 ReadOnlySpan<byte> content, Span<ushort> destinationFrames)
        {
            if (content.Length > byte.MaxValue)
                throw new ArgumentException(
                    "OCTObus multibyte content is limited to 255 bytes — the in-band length byte cannot express more.",
                    nameof(content));

            int needed = FrameCount(content.Length);
            if (destinationFrames.Length < needed)
                throw new ArgumentException(
                    $"destinationFrames needs {needed} entries for {content.Length} content bytes, got {destinationFrames.Length}.",
                    nameof(destinationFrames));

            int n = 0;
            destinationFrames[n++] = ObconFrame.ComposeMultibyteStart(destination, destinationCmd);
            destinationFrames[n++] = ObconFrame.ComposeData(destination, (byte)ownCmd);
            destinationFrames[n++] = ObconFrame.ComposeData(destination, (byte)content.Length);

            // Deliberately an indexed for-loop, not foreach — this runs per byte on
            // the bus path and must not allocate an enumerator.
            for (int i = 0; i < content.Length; i++)
                destinationFrames[n++] = ObconFrame.ComposeData(destination, content[i]);

            destinationFrames[n++] = ObconFrame.ComposeMultibyteEnd(destination, destinationCmd);
            return n;
        }

        /// <summary>
        /// Parses a run of frames previously produced by <see cref="Encode"/> (or
        /// captured off the bus).
        /// </summary>
        /// <param name="frames">The frames, START through END inclusive.</param>
        /// <param name="station">Receives the destination/source station of the START frame.</param>
        /// <param name="cmd">Receives the CMD number carried by the delimiters.</param>
        /// <param name="ownCmd">Receives the sender's own CMD (first data byte).</param>
        /// <param name="content">Receives the content bytes, sized by the in-band length byte.</param>
        /// <returns>
        /// True if the run is a well-formed multibyte message. False if it is
        /// mis-delimited, the CMD numbers disagree, or the length byte does not
        /// match the number of data frames present.
        /// </returns>
        public static bool TryDecode(ReadOnlySpan<ushort> frames, out int station, out int cmd,
                                     out int ownCmd, out ReadOnlySpan<byte> content)
        {
            station = 0;
            cmd = 0;
            ownCmd = 0;
            content = default;

            if (frames.Length < FrameCount(0)) return false;

            ushort start = frames[0];
            ushort end = frames[frames.Length - 1];

            if (ObconFrame.DecodeMessageType(start) != ObconMessageType.MultibyteStart) return false;
            if (ObconFrame.DecodeMessageType(end) != ObconMessageType.MultibyteEnd) return false;

            cmd = ObconFrame.DecodeCode(start);
            if (ObconFrame.DecodeCode(end) != cmd) return false;

            station = ObconFrame.DecodeSource(start);

            int dataCount = frames.Length - DelimiterFrameCount;
            byte[] bytes = new byte[dataCount];
            for (int i = 0; i < dataCount; i++)
            {
                ushort f = frames[i + 1];
                if (ObconFrame.DecodeMessageType(f) != ObconMessageType.Data) return false;
                bytes[i] = ObconFrame.DecodeInformation(f);
            }

            ownCmd = bytes[0];
            int length = bytes[1];
            if (length != dataCount - HeaderByteCount) return false;

            content = new ReadOnlySpan<byte>(bytes, HeaderByteCount, length);
            return true;
        }
    }

    /// <summary>
    /// Bits of the driver's flags byte, at
    /// <see cref="ObconReceiveBuffer.FlagsOffset"/> in the receive buffer's data
    /// area.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The byte is cleared at 0x1042E when the message header is written, then set
    /// bit by bit as the message progresses. It belongs to the RECEIVING driver — a
    /// peer never writes it.
    /// </para>
    /// <para>
    /// A completed message that did not overrun reads
    /// <see cref="MessageComplete"/> alone.
    /// </para>
    /// </remarks>
    [Flags]
    public enum ObconReceiveFlags : byte
    {
        /// <summary>No flags set — the header has been written but nothing has happened since.</summary>
        [Description("no flags set")]
        None = 0,

        /// <summary>
        /// Bit 5 — the message arrived as a BROADCAST.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Carved 2026-07-30. The close path at 0x106A4-0x106B8 clears the bit and then
        /// sets it again from a word held in the per-station record at offset +0x00:
        /// </para>
        /// <code>
        /// 0001068e  move.w (A2),D5w              ; A2 = per-station record
        /// 00010690  move.w D5w,(0x50,A6)
        /// 000106a4  lea    (0x14,A1,D0*0x1),A0   ; A1 = buffer base, 0x14 = data area
        /// 000106a8  move.b (A0),D1b
        /// 000106aa  bclr.l #0x5,D1
        /// 000106ae  tst.w  (0x50,A6)
        /// 000106b2  beq.b  0x000106b8
        /// 000106b4  bset.l #0x5,D1
        /// 000106b8  move.b D1b,(A0)
        /// </code>
        /// <para>
        /// Record +0x00 is written once, by the START-of-message handler at
        /// 0x10986-0x1099A, straight from bit 14 of the START frame:
        /// </para>
        /// <code>
        /// 00010986  move.b (A0),D1b              ; A0 = frame, byte 0 = high byte
        /// 0001098c  moveq  #0x0,D2
        /// 0001098e  btst.l #0x6,D1               ; bit 6 of the HIGH byte = frame bit 14
        /// 00010992  beq.b  0x00010996
        /// 00010994  moveq  #0x1,D2
        /// 00010996  movea.l (0x50,A6),A1
        /// 0001099a  move.w D2w,(A1)              ; record+0x00 := broadcast
        /// </code>
        /// <para>
        /// Frame bit 14 is the B (broadcast) bit — see
        /// <see cref="ObconFrame.ComposeTransmit"/>. So the driver latches the START
        /// frame's broadcast bit into the station record and stamps it onto the
        /// completed message's flags byte.
        /// </para>
        /// <para>
        /// Independently corroborated on the SINTRAN side: every octobus message builder
        /// in <c>MP-P2-N500.NPL</c> fills a dedicated <c>X.MBROADCAST</c> header field,
        /// written <c>0</c> with the comment "Not broadcast" in XRS5CPU, MFPREPARE and
        /// CON5IDENT. Both ends model broadcast as a first-class per-message property.
        /// </para>
        /// </remarks>
        [Description("bit 5 — message arrived as a broadcast (frame bit 14 of the START frame)")]
        Broadcast = 1 << 5,

        /// <summary>
        /// Bit 6 — the message overran its buffer: the ring write pointer met the end
        /// pointer before the END delimiter arrived.
        /// </summary>
        [Description("bit 6 — buffer overrun (bset at 0x10BAA)")]
        BufferOverrun = 1 << 6,

        /// <summary>
        /// Bit 7 — the message completed and the buffer holds a whole message.
        /// </summary>
        [Description("bit 7 — message complete (bset at 0x106CA)")]
        MessageComplete = 1 << 7,
    }

    /// <summary>
    /// Bits of the byte at <c>+0x06</c> in the driver's per-station reassembly
    /// record, which holds the START frame's information byte while a multibyte
    /// message is being collected.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The record lives at <c>0x0011641C + station * 0x20</c>. Because the byte IS
    /// the START frame's information byte, its bits are the same E/K/M/S encoding as
    /// <see cref="ObconInformationBits"/> — the driver simply reuses the M bit as its
    /// message-open flag, since a multibyte START frame always has M set.
    /// </para>
    /// <para>
    /// This matters to anyone reading the record live: the low nibble is the CMD
    /// number of the message in progress, and the record is wiped when the message
    /// closes (0x10804) and again when the driver re-initialises (0xF4E6).
    /// </para>
    /// </remarks>
    [Flags]
    public enum ObconReassemblyFlags : byte
    {
        /// <summary>No message in progress for this station.</summary>
        [Description("no message open")]
        None = 0,

        /// <summary>
        /// Bit 5 — a message is OPEN for this station. Tested by the data-frame path
        /// at 0x109FC; a data frame arriving while this is clear is discarded.
        /// </summary>
        /// <remarks>
        /// Same bit as <see cref="ObconInformationBits.Multibyte"/>, because the byte
        /// stored here is the START frame's information byte verbatim.
        /// </remarks>
        [Description("bit 5 — message open (tested at 0x109FC)")]
        MessageOpen = 1 << 5,

        /// <summary>Bits 3..0 — the CMD number of the message in progress.</summary>
        [Description("bits 3..0 — CMD number of the message in progress")]
        CmdMask = (1 << 4) - 1,
    }

    /// <summary>
    /// Byte offsets within the ACCP driver's multibyte <b>receive buffer</b>, as
    /// read from the firmware.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A peer that wants to be recognised must produce frames that land correctly
    /// here, so the layout is part of the protocol contract even though it is a
    /// driver-private structure. It was read from <b>two independent consumers</b>
    /// that index it identically: <c>MFCRECEIVE</c> @0x14B4, which gates the MFbus
    /// discovery reply, and the "Unexpected multibyte message" printer @0x9B98,
    /// which is reached from a different registration entry for a different
    /// purpose. They agree without having been made to.
    /// </para>
    /// <para>
    /// All offsets below are relative to <c>buffer + 0x14</c>, the start of the
    /// data area.
    /// </para>
    /// <para>
    /// <b>Frames are not stored verbatim.</b> The START frame is split and stored
    /// <i>information byte first</i>, which is the whole reason the source station
    /// lands at byte 1 rather than byte 0. Data frames contribute only their
    /// information byte — the C=0 control halves are discarded.
    /// </para>
    /// </remarks>
    public static class ObconReceiveBuffer
    {
        /// <summary>Offset from the buffer pointer to the start of the data area.</summary>
        public const int DataAreaOffset = 0x14;

        /// <summary>
        /// Bytes 0-1 — the source station as a 16-bit big-endian word.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Written by the driver at 0x10410 / 0x1041E from the message descriptor's
        /// +0x04 field, which is set at 0x10AF4 from the already-masked 6-bit source
        /// station. Byte 0 is therefore the high half and is always zero for a legal
        /// station; <see cref="SourceStationOffset"/> is simply the low half.
        /// </para>
        /// <para>
        /// <b>The START frame's information byte is NOT stored here.</b> An earlier
        /// version of this file declared a <c>StartFrameInformationOffset</c> of 0 on
        /// the theory that the driver split the START frame and stored it
        /// information-byte-first. That was inferred from MFCRECEIVE's gates rather
        /// than read from the writer, and it is wrong — measured live, byte 0 is 0x00
        /// and not the transmitted 0x35. The information byte goes into the driver's
        /// per-station reassembly record at <c>0x0011641C + station * 0x20 + 0x06</c>,
        /// where bit 5 serves as the message-open flag; it never reaches the buffer.
        /// </para>
        /// </remarks>
        public const int SourceStationWordOffset = 0;

        /// <summary>
        /// Byte 1 — the low half of the source-station word, i.e. the source station.
        /// Mask with <see cref="SourceStationMask"/>.
        /// </summary>
        public const int SourceStationOffset = 1;

        /// <summary>
        /// Byte 2 — the driver's FLAGS byte. Not payload.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Cleared at 0x1042E when the header is written, then set bit by bit:
        /// </para>
        ///  - bit 7 (0x80) message complete, set by bset at 0x106CA in the close path.
        ///  - bit 6 (0x40) the message overran its buffer, set by bset at 0x10BAA when the write pointer meets the end pointer.
        ///  - bit 5 (0x20) written conditionally at 0x106A4-0x106B8; the condition is NOT carved.
        /// <para>
        /// A completed, non-overrunning message reads 0x80. A responder does not write
        /// this byte — the receiving driver owns it.
        /// </para>
        /// </remarks>
        public const int FlagsOffset = 2;

        /// <summary>Byte 3 — first data byte: the sender's own CMD number.</summary>
        public const int OwnCmdOffset = 3;

        /// <summary>Byte 4 — second data byte: the content length N.</summary>
        public const int LengthOffset = 4;

        /// <summary>Byte 5 — first content byte. N bytes run from here.</summary>
        public const int ContentOffset = 5;

        /// <summary>Mask applied to <see cref="SourceStationOffset"/> to recover the 6-bit source.</summary>
        public const int SourceStationMask = (1 << 6) - 1;

        /// <summary>
        /// Size in bytes of one entry in the driver's process registration table.
        /// </summary>
        /// <remarks>
        /// Derived, not assumed: entry 3 is at <c>+0x24</c> and entry 5 at
        /// <c>+0x3C</c>, so the stride is <c>0x18 / 2 = 0x0C</c>. The table is
        /// indexed by CMD number directly.
        /// </remarks>
        public const int RegistrationEntrySize = 0x0C;

        /// <summary>Offset of the buffer pointer within a registration-table entry.</summary>
        public const int RegistrationBufferPointerOffset = 0x06;

        /// <summary>
        /// CMD number the ND-5000 reserves for the Access Processor
        /// (ND-05.017.01 section 3.3.1). The ACCP's unexpected-message logger
        /// watches this entry.
        /// </summary>
        public const int AccessProcessorCmd = 3;

        /// <summary>
        /// CMD number the ACCP uses for the MFbus discovery exchange. A peer must
        /// have this CMD connected or nothing is ever delivered.
        /// </summary>
        public const int MfBusDiscoveryCmd = 5;

        /// <summary>
        /// Size of one per-station reassembly record, at
        /// <c>0x0011641C + station * RecordSize</c> in the ACCP's RAM.
        /// </summary>
        /// <remarks>
        /// The station index is the frame's 6-bit source masked with
        /// <see cref="SourceStationMask"/>, then scaled by this size — carved from
        /// <c>moveq #0x3f,D0 / move.b (A2),D1b / and.b D0b,D1b / asl.l #0x5,D1</c> at
        /// 0x10902-0x10914.
        /// </remarks>
        public const int StationRecordSize = 0x20;

        /// <summary>
        /// Offset within a per-station record of the latched broadcast flag: a word,
        /// non-zero when the START frame carried frame bit 14.
        /// </summary>
        /// <remarks>
        /// Written once by the START handler at 0x1099A and read back at 0x1068E to
        /// stamp <see cref="ObconReceiveFlags.Broadcast"/> onto the finished message.
        /// </remarks>
        public const int StationRecordBroadcastOffset = 0x00;

        /// <summary>
        /// Offset within a per-station record of the information byte copied from the
        /// START frame. Its low nibble is the destination CMD.
        /// </summary>
        public const int StationRecordInformationOffset = 0x06;

        /// <summary>
        /// Offset within a per-station record of the sender's own CMD number. The START
        /// handler initialises it to 0xFF (not zero) at 0x109AE, so 0xFF means
        /// "not yet received", and zero is a legitimate value.
        /// </summary>
        public const int StationRecordOwnCmdOffset = 0x07;

        /// <summary>
        /// Offset within a per-station record of the ring write pointer, cleared to 0
        /// by the START handler at 0x109A2.
        /// </summary>
        public const int StationRecordWritePointerOffset = 0x08;
    }
}
