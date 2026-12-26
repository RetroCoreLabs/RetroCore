//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Chips.NorskData.OBCON;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// A minimal MFbus-controller peer for the ACCP's OCTObus, built to answer the
    /// firmware's power-up discovery scan.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is a PROBE, not a model of a real MFbus controller.</b> The framing of
    /// the exchange is fully documented (ND-14.001.1 chapter 4 for the frame,
    /// ND-05.017.01 section 3.3.1 for the information byte), and the ACCP's
    /// acceptance gates are carved from <c>MFCRECEIVE</c> @0x14B4. What is NOT known
    /// is the meaning of request content byte <c>0x03</c>, nor what a genuine reply
    /// contains. So this peer satisfies every gate we can see and then records what
    /// the firmware does next. Each rejection narrows the unknown.
    /// </para>
    /// <para>
    /// <b>The direction rewrite is done here, deliberately.</b> On transmit, frame
    /// bits 13-8 are a DESTINATION; on receive they are a SOURCE. Real hardware
    /// rewrites that field on delivery. <see cref="NDOBCON.QueueReceiveFrame(ushort)"/>
    /// injects a frame verbatim, so a reply must be composed with
    /// <see cref="StationNumber"/> — this peer's own station — in the station field,
    /// where the guest will read it as the source. Composing it with the ACCP's
    /// station instead is the easy mistake: the frames look right in a log and then
    /// fail MFCRECEIVE's source test for no visible reason.
    /// </para>
    /// <para>
    /// Attach with <see cref="Attach"/>. That also clears
    /// <see cref="NDOBCON.AutoReplyEnabled"/>, because the default loopback would
    /// otherwise answer the scan with an echo — which happens to end the scan while
    /// carrying none of the information a real controller returns, and would mask
    /// whatever this peer does.
    /// </para>
    /// </remarks>
    public sealed class AccpMfBusControllerPeer
    {
        /// <summary>
        /// Largest multibyte message this peer will reassemble, in frames.
        /// </summary>
        /// <remarks>
        /// The protocol allows 255 content bytes (259 frames). The discovery exchange
        /// uses six. This cap exists so a runaway or mis-delimited stream is reported
        /// rather than growing without bound; overruns are counted in
        /// <see cref="OverrunCount"/> instead of being silently dropped.
        /// </remarks>
        public const int MaxFramesPerMessage = 64;

        // One reassembly buffer per possible destination station (6-bit field).
        // The ACCP scans stations 2..7 in sequence, so in practice only one is ever
        // open at a time - but per-station state costs 64 small arrays and removes
        // any assumption about interleaving.
        private readonly ushort[][] _pending = new ushort[64][];
        private readonly int[] _pendingCount = new int[64];
        private readonly bool[] _open = new bool[64];

        private readonly List<DecodedRequest> _requests = new List<DecodedRequest>();
        private readonly List<string> _trace = new List<string>();

        private NDOBCON? _obcon;

        // Paced-reply holding area. Sized like a single message: pacing is only ever
        // used for one reply at a time in a diagnostic.
        private readonly ushort[] _paced = new ushort[MaxFramesPerMessage];
        private int _pacedCount;
        private int _pacedNext;

        /// <summary>
        /// One multibyte message this peer received, decoded.
        /// </summary>
        public readonly struct DecodedRequest
        {
            /// <summary>
            /// Gets the destination station the ACCP addressed.
            /// </summary>
            public int Station { get; }

            /// <summary>
            /// Gets the CMD number carried by the START and END delimiters.
            /// </summary>
            public int Cmd { get; }

            /// <summary>
            /// Gets the sender's own CMD, taken from the first data byte.
            /// </summary>
            /// <remarks>
            /// This is where a reply must be addressed.
            /// </remarks>
            public int OwnCmd { get; }

            /// <summary>
            /// Gets the content bytes, sized by the in-band length byte.
            /// </summary>
            public byte[] Content { get; }

            /// <summary>
            /// Gets a value indicating whether this peer answered the request.
            /// </summary>
            public bool Answered { get; }

            /// <summary>
            /// Initializes a new decoded request.
            /// </summary>
            /// <param name="station">
            /// Destination station the ACCP addressed.
            /// </param>
            /// <param name="cmd">
            /// CMD number carried by the delimiters.
            /// </param>
            /// <param name="ownCmd">
            /// The sender's own CMD, from the first data byte.
            /// </param>
            /// <param name="content">
            /// Content bytes, sized by the in-band length byte.
            /// </param>
            /// <param name="answered">
            /// Whether this peer answered the request.
            /// </param>
            internal DecodedRequest(int station, int cmd, int ownCmd, byte[] content, bool answered)
            {
                Station = station;
                Cmd = cmd;
                OwnCmd = ownCmd;
                Content = content;
                Answered = answered;
            }
        }

        /// <summary>
        /// This peer's own OCTObus station number. Defaults to 2, the first station
        /// the ACCP probes.
        /// </summary>
        /// <remarks>
        /// Stations 2-7 are the MFbus-controller range (they sit in the global
        /// OCTObus numbering 0-17 octal). The firmware's failure message names
        /// exactly that range.
        /// </remarks>
        public int StationNumber { get; set; } = 2;

        /// <summary>
        /// Whether to answer discovery requests at all. Set false to observe the
        /// honest dead-bus behaviour with the loopback still disabled.
        /// </summary>
        public bool RespondToDiscovery { get; set; } = true;

        /// <summary>
        /// Content bytes of the reply, after the driver-prepended own-CMD and length.
        /// </summary>
        /// <remarks>
        /// <b>Only the first byte is known.</b> The ACCP checks it at 0x12D4 and
        /// requires <b>zero</b>; a non-zero value takes an error path. Byte 1 is
        /// consumed immediately afterwards and its meaning has not been carved. The
        /// default is therefore the shortest reply that can pass the one gate we
        /// know, and everything beyond it is an experiment - vary it from a test.
        /// </remarks>
        public byte[] ReplyContent { get; set; } = new byte[] { 0x00, 0x00 };

        /// <summary>
        /// When true, reply frames are held here instead of being pushed straight
        /// into the guest's receive FIFO, and are released one at a time by
        /// <see cref="PumpOneReplyFrame"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A diagnostic knob, not a fidelity feature. The peer normally answers a
        /// request by queueing every reply frame at once, inside the callback for the
        /// guest's own final transmit - so the whole message lands in the FIFO in a
        /// single instant. A real controller cannot do that; its frames arrive spread
        /// over time.
        /// </para>
        /// <para>
        /// Pacing exists to tell a timing-dependent defect from a deterministic one.
        /// If a symptom changes when frames are released one per run-slice, the cause
        /// is a race between producer and consumer; if it does not change, the cause
        /// is logic and timing can be ruled out.
        /// </para>
        /// </remarks>
        public bool PaceReplyFrames { get; set; }

        /// <summary>
        /// Gets the number of paced reply frames still waiting to be released.
        /// </summary>
        public int PacedFramesWaiting => _pacedCount - _pacedNext;

        /// <summary>
        /// Releases one held reply frame into the guest's receive FIFO.
        /// </summary>
        /// <remarks>
        /// Only meaningful while <see cref="PaceReplyFrames"/> is true. Does nothing
        /// when no frames are waiting.
        /// </remarks>
        /// <returns>
        /// True when a frame was released, false when none was waiting or the peer is
        /// not attached.
        /// </returns>
        public bool PumpOneReplyFrame()
        {
            if (_obcon == null || _pacedNext >= _pacedCount) return false;

            ushort frame = _paced[_pacedNext];
            _pacedNext++;

            if (_obcon.QueueReceiveFrame(frame))
            {
                RepliedFrameCount++;
                _trace.Add($"   RX (paced) {ObconFrame.Describe(frame)}");
                return true;
            }

            FifoFullCount++;
            _trace.Add($"   RX DROPPED (receive FIFO full): 0x{frame:X4}");
            return false;
        }

        /// <summary>
        /// Gets the number of frames this peer has seen the guest transmit.
        /// </summary>
        public int TransmittedFrameCount { get; private set; }

        /// <summary>
        /// Gets the number of frames this peer has injected as replies.
        /// </summary>
        public int RepliedFrameCount { get; private set; }

        /// <summary>
        /// Gets the number of messages that exceeded <see cref="MaxFramesPerMessage"/> and were abandoned.
        /// </summary>
        public int OverrunCount { get; private set; }

        /// <summary>
        /// Gets the number of frames dropped because the guest's receive FIFO was full.
        /// </summary>
        public int FifoFullCount { get; private set; }

        /// <summary>
        /// Gets every multibyte message decoded, in arrival order.
        /// </summary>
        public IReadOnlyList<DecodedRequest> Requests => _requests;

        /// <summary>
        /// Human-readable trace of every frame and decision, for reading a failure
        /// directly rather than guessing at it.
        /// </summary>
        public IReadOnlyList<string> Trace => _trace;

        /// <summary>
        /// Attaches this peer to a machine's OBCON and disables the default loopback
        /// auto-reply.
        /// </summary>
        /// <param name="machine">
        /// The ACCP machine to listen to.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="machine"/> is null.
        /// </exception>
        public void Attach(AccpMachine machine)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            Attach(machine.Obcon);
        }

        /// <summary>
        /// Attaches this peer to an OBCON controller and disables the default
        /// loopback auto-reply.
        /// </summary>
        /// <param name="obcon">
        /// The controller to listen to.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="obcon"/> is null.
        /// </exception>
        public void Attach(NDOBCON obcon)
        {
            if (obcon == null) throw new ArgumentNullException(nameof(obcon));

            _obcon = obcon;

            // The loopback would answer the scan with an echo. That ends the scan
            // without carrying any real information, and it would hide this peer's
            // own behaviour completely.
            obcon.AutoReplyEnabled = false;
            obcon.ReplyBuilder = null;

            obcon.OnFrameTransmitted += OnFrameTransmitted;
        }

        /// <summary>
        /// Detaches from the controller, leaving auto-reply off.
        /// </summary>
        public void Detach()
        {
            if (_obcon == null) return;
            _obcon.OnFrameTransmitted -= OnFrameTransmitted;
            _obcon = null;
        }

        /// <summary>
        /// Renders the accumulated trace as one string, for a single
        /// <c>TestContext.Out.WriteLine</c>.
        /// </summary>
        /// <returns>
        /// The trace lines, one per line, in the order they were recorded.
        /// </returns>
        public string TraceText()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _trace.Count; i++)
                sb.AppendLine(_trace[i]);
            return sb.ToString();
        }

        // ---------------------------------------------------------------------
        // Frame handling
        // ---------------------------------------------------------------------

        /// <summary>
        /// Handles one frame transmitted by the guest.
        /// </summary>
        /// <param name="frame">
        /// The 16-bit transmit-format frame, with the destination in bits 13-8.
        /// </param>
        private void OnFrameTransmitted(ushort frame)
        {
            TransmittedFrameCount++;

            int dest = ObconFrame.DecodeDestination(frame);
            ObconMessageType type = ObconFrame.DecodeMessageType(frame);

            _trace.Add($"TX {ObconFrame.Describe(frame)}");

            switch (type)
            {
                case ObconMessageType.MultibyteStart:
                    BeginMessage(dest, frame);
                    return;

                case ObconMessageType.Data:
                    AppendFrame(dest, frame);
                    return;

                case ObconMessageType.MultibyteEnd:
                    AppendFrame(dest, frame);
                    CompleteMessage(dest);
                    return;

                default:
                    // Kick, ident and emergency frames are single-frame messages and
                    // are not part of the discovery exchange. Traced above; nothing
                    // to reassemble.
                    return;
            }
        }

        /// <summary>
        /// Starts a fresh reassembly for a station on seeing a START frame.
        /// </summary>
        /// <param name="station">
        /// Destination station the frame was addressed to.
        /// </param>
        /// <param name="frame">
        /// The START frame itself.
        /// </param>
        /// <remarks>
        /// A new START always wins: any half-collected previous message for
        /// <paramref name="station"/> is abandoned, matching the shared collector used
        /// on the ND-100 side.
        /// </remarks>
        private void BeginMessage(int station, ushort frame)
        {
            if (_pending[station] == null)
                _pending[station] = new ushort[MaxFramesPerMessage];

            // A new START always wins - a half-collected previous message is
            // abandoned, matching the shared collector used on the ND-100 side.
            _pendingCount[station] = 0;
            _open[station] = true;
            _pending[station][_pendingCount[station]++] = frame;
        }

        /// <summary>
        /// Appends one frame to a station's open reassembly.
        /// </summary>
        /// <param name="station">
        /// Destination station the frame was addressed to.
        /// </param>
        /// <param name="frame">
        /// The frame to append.
        /// </param>
        /// <remarks>
        /// Frames arriving outside a START/END pair are ignored. Exceeding
        /// <see cref="MaxFramesPerMessage"/> abandons the message and increments
        /// <see cref="OverrunCount"/> rather than growing without bound.
        /// </remarks>
        private void AppendFrame(int station, ushort frame)
        {
            if (!_open[station]) return;   // stray frame outside a START/END pair

            if (_pendingCount[station] >= MaxFramesPerMessage)
            {
                _open[station] = false;
                OverrunCount++;
                _trace.Add($"   overrun: message to station {station} exceeded {MaxFramesPerMessage} frames, abandoned");
                return;
            }

            _pending[station][_pendingCount[station]++] = frame;
        }

        /// <summary>
        /// Closes a station's reassembly on END, decodes it, and answers if it is a
        /// discovery request for this peer.
        /// </summary>
        /// <param name="station">
        /// Destination station the END frame was addressed to.
        /// </param>
        private void CompleteMessage(int station)
        {
            if (!_open[station]) return;
            _open[station] = false;

            ReadOnlySpan<ushort> frames = new ReadOnlySpan<ushort>(_pending[station], 0, _pendingCount[station]);

            if (!ObconMultibyte.TryDecode(frames, out int decodedStation, out int cmd,
                                          out int ownCmd, out ReadOnlySpan<byte> content))
            {
                _trace.Add($"   NOT a well-formed multibyte message ({_pendingCount[station]} frames to station {station})");
                return;
            }

            byte[] contentCopy = new byte[content.Length];
            for (int i = 0; i < content.Length; i++)
                contentCopy[i] = content[i];

            bool answered = false;

            _trace.Add($"   decoded: station={decodedStation} cmd={cmd} ownCmd={ownCmd} content={Hex(contentCopy)}");

            if (RespondToDiscovery
                && cmd == ObconReceiveBuffer.MfBusDiscoveryCmd
                && decodedStation == StationNumber)
            {
                answered = SendReply(ownCmd, contentCopy);
            }
            else if (cmd == ObconReceiveBuffer.MfBusDiscoveryCmd)
            {
                _trace.Add($"   not answering: this peer is station {StationNumber}, request went to {decodedStation}");
            }

            _requests.Add(new DecodedRequest(decodedStation, cmd, ownCmd, contentCopy, answered));
        }

        /// <summary>
        /// Builds and injects the reply to a discovery request.
        /// </summary>
        /// <param name="replyToCmd">
        /// CMD number to address the reply to - the sender's own CMD from the
        /// request's first data byte.
        /// </param>
        /// <param name="requestContent">
        /// The request content. Byte 1 is the ACCP's own station number, which the
        /// firmware puts there itself - so the reply's destination is read from the
        /// request rather than assumed.
        /// </param>
        /// <returns>
        /// True when every reply frame reached the guest's receive FIFO.
        /// </returns>
        private bool SendReply(int replyToCmd, byte[] requestContent)
        {
            if (_obcon == null) return false;

            // The station field of a RECEIVED frame is the source, so the reply is
            // composed with THIS peer's station number there. See the class remarks:
            // composing it with the ACCP's station is the easy mistake.
            //
            // The ACCP's own station is in the request (content byte 1) and is not
            // needed to address the reply - the frame carries no destination once it
            // is in receive format. It is traced because it is the one field of the
            // request whose meaning is proven.
            int accpStation = requestContent.Length > 1 ? requestContent[1] : -1;

            // ownCmd on the reply must be 5: MFCRECEIVE tests data-area byte 3
            // against 0x05, and that byte is the first data byte, i.e. the sender's
            // own CMD. replyToCmd is traced so a mismatch is visible rather than
            // assumed away.
            int ourCmd = ObconReceiveBuffer.MfBusDiscoveryCmd;

            int needed = ObconMultibyte.FrameCount(ReplyContent.Length);
            ushort[] reply = new ushort[needed];
            int written = ObconMultibyte.Encode(StationNumber, ourCmd, ourCmd,
                                                new ReadOnlySpan<byte>(ReplyContent), new Span<ushort>(reply));

            _trace.Add($"   replying as station {StationNumber} to cmd {replyToCmd} "
                       + $"(ACCP station from request = {accpStation}), "
                       + $"content={Hex(ReplyContent)}, {written} frames");

            // Paced mode: hold the frames and let the test release them one at a
            // time, so a timing-dependent defect can be told from a logic one.
            if (PaceReplyFrames)
            {
                _pacedCount = 0;
                _pacedNext = 0;
                for (int i = 0; i < written && i < _paced.Length; i++)
                {
                    _paced[_pacedCount] = reply[i];
                    _pacedCount++;
                }
                _trace.Add($"   held {_pacedCount} frames for paced release");
                return true;
            }

            bool allQueued = true;
            for (int i = 0; i < written; i++)
            {
                if (_obcon.QueueReceiveFrame(reply[i]))
                {
                    RepliedFrameCount++;
                    _trace.Add($"   RX {ObconFrame.Describe(reply[i])}");
                }
                else
                {
                    FifoFullCount++;
                    allQueued = false;
                    _trace.Add($"   RX DROPPED (receive FIFO full): 0x{reply[i]:X4}");
                }
            }

            return allQueued;
        }

        /// <summary>
        /// Sends an unsolicited multibyte message to the ACCP, rather than answering
        /// one.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Everything else this peer does is reactive: it waits for the discovery scan
        /// and replies. This is the other direction — a peer starting a conversation,
        /// which is what SINTRAN does when it drives the card.
        /// </para>
        /// <para>
        /// <b>The ACCP only accepts three destination CMDs.</b> The gates at 0x10934
        /// and 0x10A12 admit 0, <see cref="ObconReceiveBuffer.AccessProcessorCmd"/> (3)
        /// and <see cref="ObconReceiveBuffer.MfBusDiscoveryCmd"/> (5), and send anything
        /// else to the error path at 0x05C0. A message on an unconnected CMD is dropped
        /// on the floor, not rejected visibly, so passing a wrong value here looks like
        /// nothing happening.
        /// </para>
        /// <para>
        /// The station field of a frame in receive format is the SOURCE, so it is
        /// composed with this peer's own <see cref="StationNumber"/> — not the ACCP's.
        /// Composing it with the destination is the standard mistake and produces a
        /// message the card silently files under the wrong station.
        /// </para>
        /// </remarks>
        /// <param name="destinationCmd">
        /// CMD the ACCP should receive this on. Must be one the card has connected.
        /// </param>
        /// <param name="ownCmd">
        /// The sender's own CMD, i.e. the CMD a reply should be addressed to. Lands in
        /// data-area byte 3.
        /// </param>
        /// <param name="content">
        /// Message content. May be empty.
        /// </param>
        /// <returns>
        /// True when every frame reached the guest's receive FIFO. False when the FIFO
        /// filled, when the message is too long, or when the peer is not attached.
        /// </returns>
        public bool SendMessage(int destinationCmd, int ownCmd, byte[] content)
        {
            if (_obcon == null) return false;
            if (content == null) content = System.Array.Empty<byte>();

            int needed = ObconMultibyte.FrameCount(content.Length);
            if (needed > MaxFramesPerMessage)
            {
                _trace.Add($"   SEND REFUSED: {content.Length} bytes needs {needed} frames, "
                           + $"limit is {MaxFramesPerMessage}");
                return false;
            }

            ushort[] frames = new ushort[needed];
            int written = ObconMultibyte.Encode(StationNumber, destinationCmd, ownCmd,
                                                new ReadOnlySpan<byte>(content), new Span<ushort>(frames));

            _trace.Add($"   sending as station {StationNumber} to cmd {destinationCmd} "
                       + $"(reply-to cmd {ownCmd}), content={Hex(content)}, {written} frames");

            bool allQueued = true;
            for (int i = 0; i < written; i++)
            {
                if (_obcon.QueueReceiveFrame(frames[i]))
                {
                    RepliedFrameCount++;
                    _trace.Add($"   RX {ObconFrame.Describe(frames[i])}");
                }
                else
                {
                    FifoFullCount++;
                    allQueued = false;
                    _trace.Add($"   RX DROPPED (receive FIFO full): 0x{frames[i]:X4}");
                }
            }

            return allQueued;
        }

        /// <summary>
        /// Formats bytes as space-separated two-digit hex, for trace output.
        /// </summary>
        /// <param name="bytes">
        /// The bytes to format.
        /// </param>
        /// <returns>
        /// The formatted bytes, or the text <c>(empty)</c> when
        /// <paramref name="bytes"/> has no elements.
        /// </returns>
        private static string Hex(byte[] bytes)
        {
            if (bytes.Length == 0) return "(empty)";

            StringBuilder sb = new StringBuilder(bytes.Length * 3);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(bytes[i].ToString("X2"));
            }
            return sb.ToString();
        }
    }
}
