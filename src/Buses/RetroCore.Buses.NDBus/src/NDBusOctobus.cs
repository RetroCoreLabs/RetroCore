//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    #region Octobus Station Types and Interfaces

    /// <summary>
    /// Octobus station types as defined in the protocol specification.
    /// Each type corresponds to a range of station numbers.
    ///
    /// IMPORTANT: All station numbers in the ND documentation are OCTAL
    /// (station table in ND-05.020.01 page 329, range 1-76B = 1-62 decimal).
    /// The enum values below are the DECIMAL equivalents so they fit the 6-bit
    /// station field on the wire (max 63). Earlier versions of this file used
    /// the octal digits as decimal literals (e.g. ND5000_CPU = 70), which does
    /// not fit in 6 bits - that was a bug.
    /// </summary>
    public enum OctobusStationType
    {
        /// <summary>Unknown or unspecified station type</summary>
        Unknown = 0,

        /// <summary>ND-120 CPU (Station 1 octal = 1 decimal)</summary>
        ND120_CPU = 1,

        /// <summary>MFbus controllers (Stations 2-7 octal = 2-7 decimal)</summary>
        MFbus = 2,

        /// <summary>SCSI controllers for disk (Stations 10-13 octal = 8-11 decimal)</summary>
        SCSI = 8,

        /// <summary>Matra VME (Stations 14-15 octal = 12-13 decimal)</summary>
        MatraVME = 12,

        /// <summary>Multifunction communication (Stations 16-17 octal = 14-15 decimal)</summary>
        MultifunctionComm = 14,

        /// <summary>Hyperchannel (Station 20 octal = 16 decimal)</summary>
        Hyperchannel = 16,

        /// <summary>FDDI/Fibernet (Stations 21-23 octal = 17-19 decimal)</summary>
        FDDI = 17,

        /// <summary>FPS-5000 (Stations 24-27 octal = 20-23 decimal)</summary>
        FPS5000 = 20,

        /// <summary>Graphic controller (Stations 30-33 octal = 24-27 decimal)</summary>
        GraphicController = 24,

        /// <summary>ND-5000 CPU (Stations 70-76 octal = 56-62 decimal)</summary>
        ND5000_CPU = 56
    }

    /// <summary>
    /// Octobus frame bit definitions based on protocol version 5.
    ///
    /// Frame format (16-bit word as seen by software):
    /// <code>
    /// 15 14 | 13 ..... 08 | 07 06 05 04 | 03 02 01 00
    /// +--+--+-------------+----+----+----+----+-------------+
    /// | C| B| DEST/SOURCE |  E |  K |  M |  S | Data/Number |
    /// +--+--+-------------+----+----+----+----+-------------+
    /// </code>
    /// </summary>
    [Flags]
    public enum OctobusFrameBits : ushort
    {
        None = 0,

        // Control bits (bits 4-7)
        /// <summary>Bit 4 - S: Start/Stop indicator (1=Start, 0=Stop/End)</summary>
        S_StartStop = 1 << 4,

        /// <summary>Bit 5 - M: Multibyte message indicator</summary>
        M_Multibyte = 1 << 5,

        /// <summary>Bit 6 - K: Kick message indicator</summary>
        K_Kick = 1 << 6,

        /// <summary>Bit 7 - E: Emergency message indicator</summary>
        E_Emergency = 1 << 7,

        // Header bits (bits 14-15)
        /// <summary>Bit 14 - B: Broadcast to station type (vs unicast to station number)</summary>
        B_Broadcast = 1 << 14,

        /// <summary>Bit 15 - C: Control message (vs Data message)</summary>
        C_Control = 1 << 15,

        // Masks for field extraction
        /// <summary>Bits 13-8: 6-bit station number (source when receiving, destination when sending)</summary>
        StationMask = ((1 << 6) - 1) << 8,

        /// <summary>Bits 7-0: Data byte or message-type-dependent field</summary>
        DataMask = (1 << 8) - 1,

        /// <summary>Bits 4-0: Ident/OMD/Kick number (5 bits)</summary>
        /// <remarks>
        /// <b>Prefer <see cref="CodeMask"/> for OMD/CMD numbers.</b> This 5-bit mask
        /// overlaps the S bit, so it is only safe on message types where S is not
        /// meaningful. It is kept because kick and ident numbering is genuinely
        /// ambiguous - see <see cref="CodeMask"/>.
        /// </remarks>
        NumberMask = (1 << 5) - 1,

        /// <summary>Bits 3-0: Lower 4 bits for some message types</summary>
        LowerNibbleMask = (1 << 4) - 1,

        /// <summary>
        /// Bits 3-0: the CODE field - emergency code, kick number, ident number or
        /// OMD/CMD number, depending on message type.
        /// </summary>
        /// <remarks>
        /// <para>
        /// ND-05.017.01 section 3.3.1 splits the information byte as
        /// <c>E K M S | code(3..0)</c> and states that <b>CMD numbers run 0 to 15</b>,
        /// which pins the code field at 4 bits. So for multibyte SOMB/EOMB frames
        /// this - not <see cref="NumberMask"/> - is the correct mask, and it is what
        /// the ND-5000 station uses to route OMD 0/3.
        /// </para>
        /// <para>
        /// <b>Deliberately NOT applied to kick/ident numbers.</b> The same table
        /// marks M and S as don't-care for kicks and idents, which leaves it genuinely
        /// open whether their numbering is 4 bits or reaches up into those bits. The
        /// existing kick decode uses a 6-bit mask; that is preserved rather than
        /// "corrected", because nothing available settles it and a real kick has M=S=0
        /// so both readings agree in practice.
        /// </para>
        /// </remarks>
        CodeMask = (1 << 4) - 1
    }

    /// <summary>
    /// Interface for Octobus stations that can respond to messages.
    /// Implement this to create device emulators that respond on the Octobus.
    /// </summary>
    public interface IOctobusStation
    {
        /// <summary>Station number on the Octobus (1-76 octal)</summary>
        byte StationNumber { get; }

        /// <summary>Station type for broadcast message matching</summary>
        OctobusStationType StationType { get; }

        /// <summary>
        /// Handle incoming Octobus frame addressed to this station.
        /// Called when a frame is sent to this station's number or broadcast to its type.
        /// </summary>
        /// <param name="frame">The 16-bit frame received</param>
        /// <param name="sourceStation">Station number of the sender</param>
        /// <returns>Response frame(s) to send back, or null/empty for no response (timeout)</returns>
        ushort[]? HandleFrame(ushort frame, byte sourceStation);

        /// <summary>
        /// Handle Ident request - return station identity response.
        /// Called when an Ident message (C=1, E=0, K=0, M=0) is received.
        /// </summary>
        /// <param name="identNumber">The ident number from the request</param>
        /// <param name="sourceStation">Station number of the requester</param>
        /// <returns>Response frame with this station as source</returns>
        ushort HandleIdentRequest(byte identNumber, byte sourceStation);
    }

    /// <summary>
    /// Base class for Octobus station implementations.
    /// Provides common functionality for building response frames.
    /// </summary>
    public abstract class OctobusStationBase : IOctobusStation
    {
        /// <inheritdoc/>
        public byte StationNumber { get; }

        /// <inheritdoc/>
        public OctobusStationType StationType { get; }

        /// <summary>
        /// Create an Octobus station with the specified number and type.
        /// </summary>
        /// <param name="stationNumber">Station number (1-76 octal, decimal 1-62)</param>
        /// <param name="stationType">Type of station for broadcast matching</param>
        protected OctobusStationBase(byte stationNumber, OctobusStationType stationType)
        {
            StationNumber = stationNumber;
            StationType = stationType;
        }

        /// <summary>
        /// Build a response frame with this station as the source.
        /// </summary>
        /// <param name="control">True for control message (C=1), false for data (C=0)</param>
        /// <param name="data">Data byte (bits 7-0)</param>
        /// <returns>16-bit response frame</returns>
        protected ushort BuildResponseFrame(bool control, byte data)
        {
            ushort frame = (ushort)(StationNumber << 8);  // Source station in bits 13-8
            if (control)
                frame |= (ushort)OctobusFrameBits.C_Control;
            frame |= data;
            return frame;
        }

        /// <summary>
        /// Build a response frame with specific flags.
        /// </summary>
        protected ushort BuildResponseFrame(OctobusFrameBits flags, byte data)
        {
            ushort frame = (ushort)(StationNumber << 8);  // Source station in bits 13-8
            frame |= (ushort)flags;
            frame |= data;
            return frame;
        }

        /// <summary>
        /// Send a complete multibyte message onto the bus, one frame at a time.
        ///
        /// Envelope byte-verified from the TPE OCTOBUS B00 sender
        /// octobus_send_multibyte_message @ ram:d16a (SOMB built at ram:d1ae
        /// "SAA 30B ; ORA OMD", EOMB at ram:d1f1 "SAA 20B ; ORA OMD") and from
        /// live TPE traffic - see
        /// NDInsight SINTRAN\ND5000\OCTOBUS-TEST-PROTOCOL-RE.md section 1/3.1:
        ///
        ///   SOMB  frame: C=1, dest, low byte = M|S|OMD  (0x30 | OMD)
        ///   data  frame: C=0, dest, low byte = source OMD (reply-to OMD)
        ///   data  frame: C=0, dest, low byte = payload byte count N
        ///   data  frame x N: C=0, dest, low byte = payload byte
        ///   EOMB  frame: C=1, dest, low byte = M|OMD    (0x20 | OMD)
        ///
        /// The fabric rewrites bits 13-8 (dest -> source) on delivery, so the
        /// receiver sees every frame with OUR station number in bits 13-8 -
        /// exactly what TPE's octobus_decode_frame_word @ ram:d3ae expects
        /// (mask 0x3F00 byte-verified at ram:d3cb).
        ///
        /// EMULATOR LIMITATION: frames are delivered synchronously; if the
        /// receiver's 16-word FIFO fills mid-message the excess frames are
        /// dropped by the receiver ("Part of the response message is lost" in
        /// TPE terms). Flow control (Ack=10 busy + hardware retry) is not
        /// modelled on this path yet.
        /// </summary>
        /// <param name="fabric">The bus to send on</param>
        /// <param name="destStation">Destination station (1-76 octal)</param>
        /// <param name="destOmd">OMD number at the destination (0-15) the message is addressed to</param>
        /// <param name="sourceOmd">Our OMD number - the receiver replies to this OMD</param>
        /// <param name="payload">Payload bytes (byte count goes on the wire, max 255)</param>
        protected void SendMultibyteMessage(IOctobusFabric fabric, byte destStation, int destOmd, int sourceOmd, byte[] payload)
        {
            ushort destBits = (ushort)((destStation & 0x3F) << 8);

            // SOMB: start of multibyte message
            ushort somb = (ushort)((ushort)OctobusFrameBits.C_Control | destBits
                | (ushort)OctobusFrameBits.M_Multibyte | (ushort)OctobusFrameBits.S_StartStop
                | (destOmd & 0x0F));
            fabric.SendFrame(StationNumber, somb);

            // Body: source OMD, byte count, payload bytes - all plain data frames (C=0)
            fabric.SendFrame(StationNumber, (ushort)(destBits | (byte)sourceOmd));
            fabric.SendFrame(StationNumber, (ushort)(destBits | (byte)payload.Length));
            for (int i = 0; i < payload.Length; i++)
            {
                fabric.SendFrame(StationNumber, (ushort)(destBits | payload[i]));
            }

            // EOMB: end of multibyte message (S=0)
            ushort eomb = (ushort)((ushort)OctobusFrameBits.C_Control | destBits
                | (ushort)OctobusFrameBits.M_Multibyte | (destOmd & 0x0F));
            fabric.SendFrame(StationNumber, eomb);
        }

        /// <summary>
        /// Send a plain octobus kick (C=1, K=1, kick number in bits 5-0) to a
        /// destination station. The fabric rewrites bits 13-8 (dest -> source) on
        /// delivery, so the receiver sees THIS station as the source - the same
        /// envelope convention as <see cref="SendMultibyteMessage"/>. Kick 1 is the
        /// NUCLEUS doorbell in both directions [S0 CONKI carve].
        /// </summary>
        /// <param name="fabric">The bus to send on.</param>
        /// <param name="destStation">Destination station (1-76 octal).</param>
        /// <param name="kickNumber">Kick number (0-63); 1 = NUCLEUS doorbell.</param>
        protected void SendKick(IOctobusFabric fabric, byte destStation, int kickNumber)
        {
            ushort frame = (ushort)((ushort)OctobusFrameBits.C_Control
                | ((destStation & 0x3F) << 8)
                | (ushort)OctobusFrameBits.K_Kick
                | (kickNumber & 0x3F));
            fabric.SendFrame(StationNumber, frame);
        }

        /// <inheritdoc/>
        public abstract ushort[]? HandleFrame(ushort frame, byte sourceStation);

        /// <inheritdoc/>
        public virtual ushort HandleIdentRequest(byte identNumber, byte sourceStation)
        {
            // Default: respond with our station number in the data field
            // This identifies us to the requester
            return BuildResponseFrame(true, StationNumber);
        }

        #region Octobus fabric attachment

        // The bus this station sends outbound (asynchronous) frames through.
        // NDBusOctobus.RegisterStation attaches its fabric automatically.
        private IOctobusFabric? _fabric;

        /// <summary>The octobus fabric this station replies through, or null before attachment.</summary>
        protected IOctobusFabric? Fabric => _fabric;

        /// <summary>
        /// Attach the octobus fabric this station sends outbound frames through.
        /// Called by NDBusOctobus.RegisterStation / AttachCpu, or directly in tests.
        /// </summary>
        public void AttachFabric(IOctobusFabric fabric)
        {
            _fabric = fabric;
        }

        #endregion

        #region OMD-0 Octobus Test Protocol responder (shared by ALL stations)

        // The OMD-0 Test Protocol responder lives in the BASE class because TPE
        // OCTOBUS B00 test 4 interrogates EVERY station that acknowledges frames
        // on the bus (identify + get-present-stations) and tests 5/6 echo against
        // them - a station that acks presence but stays protocol-mute produces
        // "No answer from Octobus station number: NN" (live run 2026-07-17,
        // station 10). On real hardware every station's firmware serves OMD 0.

        /// <summary>
        /// Device-level trace log for the test-protocol responder
        /// (enable with DEBUGTRACE 2 &lt;dest&gt;).
        /// </summary>
        private void TpLog(string message)
        {
            Logger.Log($"Octobus station {Numeric.Num2Str(StationNumber)}: {message}", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Answer a completed multibyte message addressed to OMD 0 - the
        /// Octobus Test Protocol, served by every station's firmware (for the
        /// ND-5000 that is the ACCP itself, ND-05.020.01 ~3930; the
        /// microprogram never sees OMD-0 traffic).
        ///
        /// Wire layout of the collected message (Appendix 2 section 2.9):
        ///   byte 0   = sender's OMD number (the reply goes to this OMD)
        ///   byte 1   = payload byte count
        ///   byte 2.. = payload: magic word 0x71C7, then a 16-bit command word,
        ///              then command parameters (big-endian words)
        ///
        /// Protocol recovered from the TPE OCTOBUS B00 disassembly - full spec:
        /// NDInsight SINTRAN\ND5000\OCTOBUS-TEST-PROTOCOL-RE.md sections 1 + 3.
        /// This is a GENERIC responder: it parses the request and COMPUTES the
        /// reply (identity, fabric registry, echoed patterns) - no canned frames.
        /// </summary>
        protected void AnswerTestProtocolMessage(byte[] message, byte requester)
        {
            if (_fabric == null)
            {
#if DEBUG_DETAIL
                TpLog("OMD-0 test protocol message but no fabric attached - cannot reply");
#endif
                return;
            }

            // Need srcOMD + count + at least magic(2) + command(2)
            if (message.Length < 6)
            {
#if DEBUG_DETAIL
                TpLog($"OMD-0 message too short ({message.Length} byte(s)) - ignored");
#endif
                return;
            }

            byte replyOmd = message[0];

            // Payload must start with the test-protocol magic word 0x71C7
            // (TPE checks the same on OUR replies, octobus_parse_received_frame
            // @ ram:d080). A non-magic message is not a Test Protocol message.
            if (message[2] != 0x71 || message[3] != 0xC7)
            {
#if DEBUG_DETAIL
                TpLog($"OMD-0 message without 0x71C7 magic ({Numeric.Num2Str(message[2])} {Numeric.Num2Str(message[3])}) - ignored");
#endif
                return;
            }

            ushort command = (ushort)((message[4] << 8) | message[5]);

#if DEBUG_DETAIL
            TpLog($"Test Protocol command {Numeric.Num2Str(command)} from station {Numeric.Num2Str(requester)} (reply OMD {replyOmd})");
#endif

            byte[]? reply = BuildTestProtocolReply(command, message);
            if (reply == null)
            {
#if DEBUG_DETAIL
                TpLog($"Test Protocol command {Numeric.Num2Str(command)}: no reply built (malformed request)");
#endif
                return;
            }

            // Reply is a normal multibyte message back to the asker's OMD;
            // our source OMD is 0 (we answer as the test-protocol module).
            SendMultibyteMessage(_fabric, requester, replyOmd, 0, reply);
        }

        /// <summary>
        /// Compute the reply payload for one Test Protocol command, or null when
        /// the request is malformed (we then stay silent, which the asker sees
        /// as a receive timeout).
        ///
        /// Reply layout BYTE-VERIFIED from the TPE OCTOBUS B00 disassembly
        /// (OCTOBUS-TEST-PROTOCOL-RE.md sections 3.4 + 3.6, 2026-07-16).
        /// Every reply payload starts with a fixed 4-word header:
        ///   word 0 = 0x71C7 magic
        ///   word 1 = request command + 1
        ///   word 2 = our station number
        ///   word 3 = status: 0=Ok, 1=Illegal Octobus register function,
        ///            2=Illegal Test Protocol command code
        /// then command-specific words. All words big-endian on the wire.
        /// </summary>
        private byte[]? BuildTestProtocolReply(ushort command, byte[] message)
        {
            switch (command)
            {
                case 0x0000:
                    // Identify yourself: header only (8 bytes). TPE test 4 reads
                    // nothing past the header and requires EXACTLY ONE reply.
                    return BuildTestProtocolHeader(command, TpStatusOk, 0);

                case 0x000A:
                {
                    // Get present stations: one word per station j = 1..62 at
                    // reply word 3+j, value EXACTLY 1 = present (132 bytes).
                    // COMPUTED from the live fabric registry - TPE test 4 XORs
                    // each word against its own hardware presence bitmap.
                    byte[] reply = BuildTestProtocolHeader(command, TpStatusOk, 62);
                    if (_fabric != null)
                    {
                        for (int j = 1; j <= 62; j++)
                        {
                            PutReplyWord(reply, 3 + j, _fabric.HasStation((byte)j) ? (ushort)1 : (ushort)0);
                        }
                    }
                    return reply;
                }

                case 0x000C:
                {
                    // Echo single word: reply words 4,5 = request words 2,3
                    // (pattern number, pattern) - TPE compares both (12 bytes).
                    if (!TryGetRequestWord(message, 2, out ushort patternNumber)
                        || !TryGetRequestWord(message, 3, out ushort pattern))
                        return null;

                    byte[] reply = BuildTestProtocolHeader(command, TpStatusOk, 2);
                    PutReplyWord(reply, 4, patternNumber);
                    PutReplyWord(reply, 5, pattern);
                    return reply;
                }

                case 0x000E:
                {
                    // Echo multi word: request words 2=string number, 3=word
                    // count N, 4..3+N = string. Reply echoes all of it at words
                    // 4, 5, 6..5+N (12 + 2N bytes). TPE compares every word.
                    if (!TryGetRequestWord(message, 2, out ushort stringNumber)
                        || !TryGetRequestWord(message, 3, out ushort wordCount))
                        return null;

                    // TPE caps the request at 250 payload bytes ([cfcc]), so a
                    // conforming N is at most 121; reject anything the request
                    // does not actually carry.
                    if (wordCount > 121)
                        return null;

                    byte[] reply = BuildTestProtocolHeader(command, TpStatusOk, 2 + wordCount);
                    PutReplyWord(reply, 4, stringNumber);
                    PutReplyWord(reply, 5, wordCount);
                    for (int k = 0; k < wordCount; k++)
                    {
                        if (!TryGetRequestWord(message, 4 + k, out ushort stringWord))
                            return null;
                        PutReplyWord(reply, 6 + k, stringWord);
                    }
                    return reply;
                }

                case 0x0010:
                {
                    // Read Octobus register: request word 2 = register function
                    // (TPE prompts "Register function (0,2,6)."). Reply word 4 =
                    // register content (10 bytes). The station-side meaning of
                    // the function codes is [UNCERTAIN] (RE doc 3.6 item 2) -
                    // we serve a plain register file and reject other codes
                    // with status 1, the protocol's own reject answer.
                    if (!TryGetRequestWord(message, 2, out ushort readFunction))
                        return null;

                    bool legalRead = readFunction == 0 || readFunction == 2 || readFunction == 6;
                    byte[] reply = BuildTestProtocolHeader(command,
                        legalRead ? TpStatusOk : TpStatusIllegalRegisterFunction, 1);
                    PutReplyWord(reply, 4, legalRead ? _testProtocolRegisters[readFunction] : (ushort)0);
                    return reply;
                }

                case 0x0012:
                {
                    // Write Octobus register: request word 2 = register function
                    // ("(3,5,7)."), word 3 = content. Reply = header-only ack
                    // (8 bytes). Same [UNCERTAIN] function semantics as read.
                    if (!TryGetRequestWord(message, 2, out ushort writeFunction)
                        || !TryGetRequestWord(message, 3, out ushort writeContent))
                        return null;

                    bool legalWrite = writeFunction == 3 || writeFunction == 5 || writeFunction == 7;
                    if (legalWrite)
                        _testProtocolRegisters[writeFunction] = writeContent;
                    return BuildTestProtocolHeader(command,
                        legalWrite ? TpStatusOk : TpStatusIllegalRegisterFunction, 0);
                }

                case 0x0016:
                {
                    // Get Domino Information (36 bytes): words 4..5 = processor
                    // type as a 32-bit number, 6..7 = OPCOM version (4 ASCII
                    // chars), 8..17 = compile time (19 ASCII chars + pad).
                    byte[] reply = BuildTestProtocolHeader(command, TpStatusOk, 14);
                    PutReplyWord(reply, 4, (ushort)(DominoProcessorType >> 16));
                    PutReplyWord(reply, 5, (ushort)DominoProcessorType);
                    PutReplyAscii(reply, 6, DominoOpcomVersion, 4);
                    PutReplyAscii(reply, 8, DominoCompileTime, 20);
                    return reply;
                }

                case 0x0018:
                {
                    // Get test version: word 4 = version number (10 bytes)
                    byte[] reply = BuildTestProtocolHeader(command, TpStatusOk, 1);
                    PutReplyWord(reply, 4, OctobusTestVersion);
                    return reply;
                }

                case 0x001A:
                {
                    // Get module type: word 4 = 1 "Domino controller",
                    // 2 "MFBus controller", 3 "ACCP" (10 bytes).
                    byte[] reply = BuildTestProtocolHeader(command, TpStatusOk, 1);
                    PutReplyWord(reply, 4, ModuleTypeCode);
                    return reply;
                }

                default:
                    // Unknown command: header-only reply with status 2 =
                    // "Illegal Test Protocol command code" - the protocol's
                    // own answer for any message we do not understand.
                    return BuildTestProtocolHeader(command, TpStatusIllegalCommandCode, 0);
            }
        }

        // Test-protocol status codes (reply word 3), decoded by TPE @ ram:8f50
        private const ushort TpStatusOk = 0;
        private const ushort TpStatusIllegalRegisterFunction = 1;
        private const ushort TpStatusIllegalCommandCode = 2;

        // Register file served by the read/write-octobus-register commands.
        // The REAL station-side register mapping of function codes 0/2/6 (read)
        // and 3/5/7 (write) is [UNCERTAIN] - this is plain emulator storage so
        // the interactive TPE commands get protocol-correct, stateful answers.
        private readonly ushort[] _testProtocolRegisters = new ushort[8];

        /// <summary>
        /// "Type of processor" in the Get Domino Information reply, displayed
        /// by TPE as a 32-bit decimal number. Default 68000 = MC68000 station
        /// firmware. [UNCERTAIN] what value a real station returns (RE doc 3.6
        /// item 3) - update from a live capture when available.
        /// </summary>
        public uint DominoProcessorType { get; set; } = 68000;

        /// <summary>OPCOM version string in the Get Domino Information reply (4 ASCII chars). Emulator placeholder - real value unknown.</summary>
        public string DominoOpcomVersion { get; set; } = "EMU0";

        /// <summary>Compile-time string in the Get Domino Information reply (19 ASCII chars shown). Emulator placeholder - real value unknown.</summary>
        public string DominoCompileTime { get; set; } = "RetroCore emulated ";

        /// <summary>"Octobus test version" in the Get test version reply. Emulator placeholder - real value unknown.</summary>
        public ushort OctobusTestVersion { get; set; } = 1;

        /// <summary>
        /// Module type code in the Get module type reply: 1=Domino controller,
        /// 2=MFBus controller, 3=ACCP. Base default 1 is [UNCERTAIN] for generic
        /// stations (what a SCSI/disk station really reports is unknown);
        /// OctobusND5000Station sets 3 - it IS the ACCP baby card.
        /// </summary>
        public ushort ModuleTypeCode { get; set; } = 1;

        /// <summary>
        /// Allocate a reply buffer of (4 + extraWords) words and fill in the
        /// verified 4-word header: magic, command+1, our station, status.
        /// </summary>
        private byte[] BuildTestProtocolHeader(ushort command, ushort status, int extraWords)
        {
            byte[] reply = new byte[(4 + extraWords) * 2];
            PutReplyWord(reply, 0, 0x71C7);
            PutReplyWord(reply, 1, (ushort)(command + 1));
            PutReplyWord(reply, 2, StationNumber);
            PutReplyWord(reply, 3, status);
            return reply;
        }

        /// <summary>Store one 16-bit word big-endian at the given payload word index (TPE stores reply bytes high-byte-first, ram:d35d-d36a).</summary>
        private static void PutReplyWord(byte[] buffer, int wordIndex, ushort value)
        {
            buffer[wordIndex * 2] = (byte)(value >> 8);
            buffer[wordIndex * 2 + 1] = (byte)value;
        }

        /// <summary>Store an ASCII string at the given payload word index, space-padded / truncated to byteLength bytes.</summary>
        private static void PutReplyAscii(byte[] buffer, int wordIndex, string text, int byteLength)
        {
            int offset = wordIndex * 2;
            for (int i = 0; i < byteLength; i++)
            {
                buffer[offset + i] = i < text.Length ? (byte)text[i] : (byte)' ';
            }
        }

        /// <summary>
        /// Read request payload word <paramref name="wordIndex"/> from a
        /// collected OMD-0 message (message = srcOMD, count, payload bytes;
        /// payload words are big-endian). Returns false when the message is
        /// too short to carry that word.
        /// </summary>
        private static bool TryGetRequestWord(byte[] message, int wordIndex, out ushort value)
        {
            int offset = 2 + wordIndex * 2;
            if (offset + 1 >= message.Length)
            {
                value = 0;
                return false;
            }
            value = (ushort)((message[offset] << 8) | message[offset + 1]);
            return true;
        }

        #endregion
    }

    /// <summary>
    /// Simple Octobus station that responds to Ident requests and serves the
    /// OMD-0 Octobus Test Protocol (via the shared responder in the base class).
    /// Used for testing station discovery and basic protocol verification.
    /// </summary>
    public class OctobusSimpleStation : OctobusStationBase
    {
        // OMD-0 multibyte message collection. TPE OCTOBUS B00 test 4 sends
        // identify/get-present-stations to EVERY station that acks presence;
        // a present-but-mute station produces "No answer from Octobus station
        // number: NN" (live run 2026-07-17, station 10). The SOMB/EOMB
        // reassembly itself is the shared OctobusMultibyteCollector.
        private readonly OctobusMultibyteCollector _testMessage = new OctobusMultibyteCollector();

        /// <summary>
        /// Create a simple station that responds to Ident requests.
        /// </summary>
        /// <param name="stationNumber">Station number (e.g., 10 for SCSI controller)</param>
        /// <param name="stationType">Type of station</param>
        public OctobusSimpleStation(byte stationNumber, OctobusStationType stationType)
            : base(stationNumber, stationType)
        {
        }

        /// <inheritdoc/>
        public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
        {
            bool isControl = (frame & (ushort)OctobusFrameBits.C_Control) != 0;
            bool isEmergency = (frame & (ushort)OctobusFrameBits.E_Emergency) != 0;
            bool isKick = (frame & (ushort)OctobusFrameBits.K_Kick) != 0;
            bool isMultibyte = (frame & (ushort)OctobusFrameBits.M_Multibyte) != 0;

            if (isControl && !isEmergency && !isKick && !isMultibyte)
            {
                // This is an Ident message (C=1, E=0, K=0, M=0) - respond with our identity
                byte identNumber = (byte)(frame & (ushort)OctobusFrameBits.NumberMask);
                return new ushort[] { HandleIdentRequest(identNumber, sourceStation) };
            }

            if (isControl && isEmergency)
            {
                // Emergency message - acknowledge but no data response
                // Hardware typically handles these
                return null;
            }

            if (isControl && isKick)
            {
                // Kick message - acknowledge receipt
                // The kick number is in bits 5-0
                return null;
            }

            if (isControl && isMultibyte)
            {
                // SOMB (S=1) or EOMB (S=0), OMD number in bits 3-0. Only OMD 0
                // (the Octobus Test Protocol) is served here; other OMDs are
                // acked and dropped (a simple station has no message consumers).
                bool isStart = (frame & (ushort)OctobusFrameBits.S_StartStop) != 0;
                int omd = frame & 0x0F;

                if (omd == 0)
                {
                    if (isStart)
                    {
                        _testMessage.Begin(sourceStation);
                    }
                    else if (_testMessage.IsOpen)
                    {
                        // EOMB: message complete - answer via the shared responder
                        byte[] message = _testMessage.Complete();
                        AnswerTestProtocolMessage(message, _testMessage.Source);
                    }
                }
                return null;
            }

            // C=0: data byte - body of the OMD-0 message in progress, if any
            _testMessage.AddByte((byte)(frame & 0xFF));
            return null;
        }
    }

    #endregion

    /// <summary>
    /// ND-100 Bus Octobus Interface Device
    /// PCB 3109  - N-100 Octobus/MPM Line Driver http://sintran.com/hardware/nd-100/nd-324118.html
    /// PCB 3096  - N-100 Octobus/MPM Line Driver http://sintran.com/hardware/nd-100/nd-324133.html
    ///
    /// Both uses the ND-OBCON chip
    ///
    ///
    /// OCTOBUS INTERFACE to the ND-5000 (SAMSON) Multi-Processor System
    ///
    /// Octobus is a high-speed serial command bus for system-internal signal/command transfer.
    /// It manages and synchronizes processors in multi-processor ND-5000 (SAMSON) configurations.
    ///
    /// ═══════════════════════════════════════════════════════════════════════════════
    /// OCTOBUS PROTOCOL OVERVIEW
    /// ═══════════════════════════════════════════════════════════════════════════════
    ///
    /// Wire Format (32 bits on the bus):
    /// ┌────────┬─────────────┬───┬───┬────────┬─────────────┬────────┬─────┐
    /// │Priority│ Destination │ C │ B │ Source │ Information │ Parity │ Ack │
    /// │ 4 bits │   6 bits    │ 1 │ 1 │ 6 bits │   8 bits    │ 2 bits │ 2b  │
    /// └────────┴─────────────┴───┴───┴────────┴─────────────┴────────┴─────┘
    ///   = 1 start bit + 30 data bits + 1 stop bit = 32 bits total
    ///
    /// Priority (4 bits) - Lost Access Counter:
    ///   Managed entirely by hardware for bus arbitration.
    ///   When multiple stations request the bus simultaneously (XREQ), they all
    ///   start transmitting. A station transmitting '0' that receives '1' loses
    ///   arbitration and stops. Its priority counter increments automatically.
    ///   Higher priority values increase chances of winning next arbitration.
    ///   This prevents starvation - stations that keep losing eventually get
    ///   highest priority and guaranteed bus access.
    ///
    /// Destination (6 bits):
    ///   When B=0: Station number (1-76 octal = 1-62 decimal)
    ///             Station 0 and 63 are illegal/reserved
    ///   When B=1: Broadcast type (one of six node types)
    ///             Configured via 3-bit BT register during initialization
    ///             All nodes of the specified type accept the message
    ///             NOTE: DOMINO manual references "OCTObus Protocol Specification"
    ///                   for type definitions, but no such document found.
    ///             Likely categories based on station number ranges:
    ///               - CPUs (ND-120 station 1, ND-5000 stations 70-76)
    ///               - MFbus controllers (stations 2-7)
    ///               - Disk/SCSI controllers (stations 10-13)
    ///               - Communication controllers (stations 14-17)
    ///               - Network (Hyperchannel 20, FDDI 21-23)
    ///               - Graphics (stations 30-33)
    ///
    /// Source (6 bits):
    ///   Station number of transmitting device (set by hardware from STANO register)
    ///
    /// Parity (2 bits):
    ///   Two LSBs of count of '1' bits in frame (computed by hardware)
    ///
    /// Ack (2 bits):
    ///   00 = Timeout (15 retries)
    ///   01 = Successfully received
    ///   10 = Destination busy (255 retries)
    ///   11 = Parity error (B=0) or Ambiguous response (B=1)
    ///
    /// Software Format (16 bits in I/O registers):
    /// ┌───┬───┬─────────────┬───┬───┬───┬───┬──────────────┐
    /// │ C │ B │ DEST/SOURCE │ E │ K │ M │ S │ Data/Number  │
    /// │b15│b14│  bits 13-8  │b7 │b6 │b5 │b4 │   bits 3-0   │
    /// └───┴───┴─────────────┴───┴───┴───┴───┴──────────────┘
    ///   Hardware handles: Priority, Parity, Ack, Source (not visible to software)
    ///
    /// Node Architecture:
    /// - Each device connected to the OCTObus is called a node
    /// - Up to 62 nodes can be connected to one OCTObus
    /// - An OCTObus can be bridged to another OCTObus if 62 nodes isn't sufficient
    ///
    /// Bus Arbitration:
    /// - One node must be set up as MASTER
    /// - The MASTER node supplies the OCTObus clock (XCLK)
    /// - Any node can be set up as MASTER - the MASTER node is not special
    /// - All nodes can take control of the bus by issuing a request (XREQ)
    /// - The MASTER intercepts XREQ and grants bus access
    ///
    /// Reliability:
    /// - Power failures are tolerated by all nodes
    /// - Retries are handled by hardware
    /// - Data rates: 0.125 - 1.0 Mbits/s depending on cable length
    ///
    /// ═══════════════════════════════════════════════════════════════════════════════
    ///
    /// Each interface has TWO controllers with separate ident codes:
    /// - Input Controller (ident 40): Receives messages from SAMSON CPUs
    /// - Output Controller (ident 41): Sends messages to SAMSON CPUs
    ///
    /// ═══════════════════════════════════════════════════════════════════════════════
    /// OCTOBUS TEST PROGRAM (TPE) - 6 Test Scenarios
    /// ═══════════════════════════════════════════════════════════════════════════════
    ///
    /// Test 1: Check transmit - receive loop     (Stand-alone)
    ///         Verifies basic loopback functionality - data written to output
    ///         appears at input. Tests interface detection via IDENT codes.
    ///
    /// Test 2: Loop all possible patterns        (Stand-alone)
    ///         Exhaustive pattern test through loopback to verify data integrity
    ///         across all bit combinations.
    ///
    /// Test 3: Check receive FIFO length         (Stand-alone)
    ///         Verifies the receive FIFO can hold exactly 16 words.
    ///         Writes until FifoNotFull clears, counts words written.
    ///
    /// Test 4: Check Octobus configuration       (Stand-alone)
    ///         Station discovery - sends "Identify yourself" messages to stations
    ///         and verifies responses. Tests station registry and routing.
    ///
    /// Test 5: Echo single word message          (Stand-alone)
    ///         Tests single-word message exchange with attached stations.
    ///
    /// Test 6: Echo multi word message           (Stand-alone)
    ///         Tests multi-byte message protocol (SOMB, data frames, EOMB)
    ///         with attached stations.
    ///
    /// ═══════════════════════════════════════════════════════════════════════════════
    ///
    /// References:
    /// - ndwiki.org/wiki/OCTOBUS
    /// - PH-P2-OPPSTART.NPL lines 3893-3943 (CH5CPUPRESENT)
    /// - PH-P2-OPPSTART.NPL lines 4030-4086 (OCSTART)
    /// - MP-P2-N500.NPL (XKICK500, XRS5CPU, 5OMBREAD)
    /// </summary>
    public class NDBusOctobus : NDBusDeviceBase
    {
        /*
		 * Device Address Table (from NEC-01 ND-500 Course):
		 *
		 *                                    FIRST   LAST  IDENT  INT.LEVEL   SINTRAN-III
		 * HARDWARE DEVICE NAME               DEVNO  DEVNO  -CODE 10 11 12 13  LOG. DEVNO
		 *
		 * OCTOBUS INTERFACE        1        100400 100407  40,41           X
		 * OCTOBUS INTERFACE        2        100410 100417  42,43           X
		 * OCTOBUS INTERFACE        3        100420 100427  44,45           X
		 * OCTOBUS INTERFACE        4        100430 100437  46,47           X
		 *
		 * Each interface has Input Controller (even ident) and Output Controller (odd ident).
		 * Ident formula: Ident = ((DevAddr - 100200) / 4) + 20
		 *
		 * DEBUNK (2026-07-15, byte-level carve of the L-VSX-500 resident image):
		 * the IDENT codes in this course table are WRONG for the L07 build.
		 * ITB13+37B/+40B contain the IOCT0/OOCT0 datafield addresses (123511/
		 * 123537, appearing nowhere else in the segment), i.e. interface 0 uses
		 * idents 37B (input) and 40B (output) on level 13. The formula above
		 * yields 60B and is also wrong. See the constructor comment and
		 * E:\Dev\Ronny\NDInsight\SINTRAN\ND5000\OCTOBUS-ND100-ND5000-REFERENCE.md.
		 */

        /*
		 * ╔══════════════════════════════════════════════════════════════════════════════╗
		 * ║                    OCTOBUS TRANSMIT WORD FORMAT (NPL-VERIFIED)               ║
		 * ╠══════════════════════════════════════════════════════════════════════════════╣
		 * ║                                                                              ║
		 * ║  Written to OutputWriteCommand register (+5 / 100405 octal).                 ║
		 * ║  The word is a 16-bit SOFTWARE-FORMAT OCTOBUS FRAME - the same layout        ║
		 * ║  documented in ND-05.020.01 Appendix 2 section 2.5 and seen by the           ║
		 * ║  ND-5000 microprogram in AOB/AIB:                                            ║
		 * ║                                                                              ║
		 * ║  | 15 | 14 |    13 - 8    |  7  |  6  |  5  |  4  |     3 - 0     |          ║
		 * ║  |  C |  B | DEST station |  E  |  K  |  M  |  S  | number/data   |          ║
		 * ║                                                                              ║
		 * ║  NPL EVIDENCE (PH-P2-OPPSTART.NPL:3929-3932, CH5CPUPRESENT):                 ║
		 * ║    ASTATION\/COMD=:5STATION                                                  ║
		 * ║    A SH 10 BONE CBIT BONE EBIT=:X   % SH 10 octal = shift left 8:            ║
		 * ║                                     %   station into bits 13-8               ║
		 * ║                                     % CBIT = bit 15, EBIT = bit 7            ║
		 * ║    T:=100405; A\/CMMACLE; *IOXT     % masterclear Samson (CMMAC = 041B)      ║
		 * ║    A:=X\/CMACONT; *IOXT             % continue accp     (CMACO = 042B)       ║
		 * ║                                                                              ║
		 * ║  Cross-check with the hardware manual: EBIT | CMMAC = 200B | 041B = 241B     ║
		 * ║  = exactly the "master clear" emergency code in ND-05.020.01 ch. 5.3.9,      ║
		 * ║  and EBIT | 044B = 244B = "terminate ACCP". The E bit in the frame IS        ║
		 * ║  the emergency bit; the manual quotes the whole info byte in octal.          ║
		 * ║                                                                              ║
		 * ╠══════════════════════════════════════════════════════════════════════════════╣
		 * ║  DEBUNK - the old "TRANSMIT-ON-OCTOBUS trace" table:                         ║
		 * ║                                                                              ║
		 * ║  An earlier version of this file documented a conflicting header layout      ║
		 * ║  (C=bit 9, B=bit 8, dest=bits 7-2) with these "trace-verified" octal         ║
		 * ║  values: 1404, 1424, 0450, 0074. Those values are simply the correct         ║
		 * ║  frames with their two trailing OCTAL ZEROS DROPPED:                         ║
		 * ║                                                                              ║
		 * ║  | Dest | Ctrl | Bcast | "trace" | real    | real frame decode  |            ║
		 * ║  |   1  |  1   |   1   | 1404    | 140400B | 0xC100 C,B,dest=1  |            ║
		 * ║  |   5  |  1   |   1   | 1424    | 142400B | 0xC500 C,B,dest=5  |            ║
		 * ║  |  10  |  0   |   1   | 0450    | 045000B | 0x4A00 B,dest=10   |            ║
		 * ║  |  15  |  0   |   0   | 0074    | 007400B | 0x0F00 dest=15     |            ║
		 * ║                                                                              ║
		 * ║  (C<<9)|(B<<8)|(dest<<2) is exactly the true frame shifted right 6 bits,     ║
		 * ║  so the NPL and the trace AGREE on the frame layout above. The old bit       ║
		 * ║  positions were an artifact of the truncated octal values - do not           ║
		 * ║  reintroduce them.                                                           ║
		 * ║                                                                              ║
		 * ╚══════════════════════════════════════════════════════════════════════════════╝
		 */

        #region Register Definitions

        /// <summary>
        /// Octobus interface register map (100400-100407 for interface 0)
        ///
        /// Structure verified from NPL source (s3vs-4.symb lines 12971-12994):
        ///   Input Controller (IOCT0):  IOX 100400, driver SOCTO, interrupt IOCTO, ident 60
        ///   Output Controller (OOCT0): IOX 100400+4, driver SOCTW, interrupt SOCTW, ident 61
        ///
        /// Register convention: Even addresses = Read, Odd addresses = Write
        ///
        /// INPUT CONTROLLER REGISTERS (+0 to +3, ident 60):
        ///   +0 (100400): Read data
        ///   +1 (100401): Write data
        ///   +2 (100402): Read status - interface presence detection (OCSTART: T:=HDEV+2)
        ///   +3 (100403): Write control - DCONT=3, value 20 octal clears interface
        ///
        /// OUTPUT CONTROLLER REGISTERS (+4 to +7, ident 61):
        ///   Base address is 100404 (HDEV+4), so these are +0 to +3 relative to output base:
        ///   +4 (100404): Read data        (+0 relative to output base)
        ///   +5 (100405): Write command    (+1 relative to output base) - data/commands
        ///   +6 (100406): Read status      (+2 relative to output base) - bit 3 = data ready
        ///   +7 (100407): Write control    (+3 relative to output base) - DCONT for output
        ///
        /// Source references:
        ///   PH-P2-OPPSTART.NPL:4049 - T:=HDEV+2; *IOXT (check interface present)
        ///   PH-P2-OPPSTART.NPL:4054 - T:=HDEV+DCONT; 20; *IOXT (clear input interface)
        ///   PH-P2-OPPSTART.NPL:4055 - T+4; *IOXT (clear output interface, T now at +7)
        ///   PH-P2-OPPSTART.NPL:3923 - T:=100406; *IOXT (read status for SAMSON detection)
        ///   PH-P2-OPPSTART.NPL:3931 - T:=100405; A\/CMMACLE; *IOXT (send master clear)
        ///   s3vs-4.symb:12992 - 100400+4; SOCTW; SOCTW (output base is HDEV+4)
        /// </summary>
        internal enum Register
        {
            // ============================================
            // INPUT CONTROLLER REGISTERS (+0 to +3)
            // Base: 100400 for interface 0
            // Ident code: 60 (interface 0)
            // Datafield: IOCT0, driver SOCTO, interrupt IOCTO
            // ============================================

            /// <summary>
            /// Read data from input controller
            /// IOX +0 (100400) - READ (even address)
            /// </summary>
            InputReadData = 0,

            /// <summary>
            /// Write data to input controller
            /// IOX +1 (100401) - WRITE (odd address)
            /// </summary>
            InputWriteData = 1,

            /// <summary>
            /// Read input status register
            /// Used by OCSTART: T:=HDEV+2; *IOXT (check interface present)
            /// A=7 means IOX error (interface not present)
            /// IOX +2 (100402) - READ (even address)
            /// </summary>
            InputReadStatus = 2,

            /// <summary>
            /// Write input control register (DCONT)
            /// Used by OCSTART: T:=HDEV+DCONT; 20; *IOXT (clear interface)
            /// DCONT = 000003 octal (from SYMBOL-1-LIST.SYMB.TXT)
            /// Value 20 octal = clear interface
            /// IOX +3 (100403) - WRITE (odd address)
            /// </summary>
            InputWriteControl = 3,

            // ============================================
            // OUTPUT CONTROLLER REGISTERS (+4 to +7)
            // Base: 100404 for interface 0
            // Ident code: 61 (interface 0)
            // Datafield: OOCT0, driver SOCTW, interrupt SOCTW
            // ============================================

            /// <summary>
            /// Read data from output controller
            /// IOX +4 (100404) - READ (even address)
            /// </summary>
            OutputReadData = 4,

            /// <summary>
            /// Write command to output controller
            /// Used by CH5CPUPRESENT: T:=100405; A\/CMMACLE; *IOXT
            /// Commands: CMMACLE (master clear Samson), CMACONT (continue ACCP)
            /// IOX +5 (100405) - WRITE (odd address)
            /// </summary>
            OutputWriteCommand = 5,

            /// <summary>
            /// Read output status register
            /// Used by CH5CPUPRESENT: T:=100406; *IOXT; WHILE A NBIT 3
            /// Bit 3 = Data ready (wait for this before sending commands)
            /// A=0 after IOX means interface present
            /// IOX +6 (100406) - READ (even address)
            /// </summary>
            OutputReadStatus = 6,

            /// <summary>
            /// Write control to output controller (DCONT for output)
            /// Used by OCSTART: T+4; *IOXT (T was at +3, so T+4 = +7)
            /// This is +3 relative to output controller base (100404)
            /// Same function as InputWriteControl (+3) but for output controller
            /// IOX +7 (100407) - WRITE (odd address)
            /// </summary>
            OutputWriteControl = 7
        }

        #endregion

        #region Control Word Bits

        /// <summary>
        /// Control register bit definitions
        /// </summary>
        [Flags]
        public enum ControlWordBits : ushort
        {
            None = 0,

            /// <summary>
            /// Bit 0 - Enable interrupt
            /// </summary>
            InterruptEnable = 1 << 0,

            /// <summary>
            /// Bit 1 - Reserved
            /// </summary>
            Reserved1 = 1 << 1,

            /// <summary>
            /// Bit 2 - Enable transmit
            /// </summary>
            TransmitEnable = 1 << 2,

            /// <summary>
            /// Bit 3 - Enable receive
            /// </summary>
            ReceiveEnable = 1 << 3,

            /// <summary>
            /// Bit 4 - Master clear (CMMACLE)
            /// Used during SAMSON initialization to reset the system
            /// Source: PH-P2-OPPSTART.NPL line 3931
            /// </summary>
            MasterClear = 1 << 4,

            /// <summary>
            /// Bit 5 - Continue ACCP (CMACONT)
            /// Resume ACCP processor after stop
            /// Source: PH-P2-OPPSTART.NPL line 3932
            /// </summary>
            ContinueACCP = 1 << 5,

            /// <summary>
            /// Bit 6 - Reset interface
            /// </summary>
            Reset = 1 << 6,

            /// <summary>
            /// Bit 7 - Test mode
            /// </summary>
            TestMode = 1 << 7
        }

        #endregion

        #region Status Register Bits

        /// <summary>
        /// Transmit status register bit definitions (Output controller +6)
        /// Source: Hardware decode with value 0377 octal
        /// </summary>
        [Flags]
        public enum TransmitStatusBits : ushort
        {
            None = 0,

            /// <summary>
            /// Bit 0 - Interrupt enabled
            /// </summary>
            InterruptEnable = 1 << 0,

            /// <summary>
            /// Bit 1 - Not used
            /// </summary>
            NotUsed1 = 1 << 1,

            /// <summary>
            /// Bit 2 - Request on
            /// </summary>
            RequestOn = 1 << 2,

            /// <summary>
            /// Bit 3 - Ready for transfer
            /// CRITICAL: Used by CH5CPUPRESENT to detect SAMSON
            /// Source: PH-P2-OPPSTART.NPL line 3928 "WHILE A NBIT 3"
            /// </summary>
            ReadyForTransfer = 1 << 3,

            /// <summary>
            /// Bit 4 - Error
            /// </summary>
            Error = 1 << 4,

            /// <summary>
            /// Bit 5 - Retry counter 0
            /// </summary>
            RetryCounter0 = 1 << 5,

            /// <summary>
            /// Bit 6 - Not present
            /// </summary>
            NotPresent = 1 << 6,

            /// <summary>
            /// Bit 7 - Busy
            /// </summary>
            Busy = 1 << 7,

            /// <summary>
            /// Bit 8 - Parity error
            /// </summary>
            ParityError = 1 << 8,

            //Bit 9-14 not ised


            /// <summary>
            /// Bit 15 - Master
            /// </summary>
            Master = 1 << 15
        }

        /// <summary>
        /// Receive status register bit definitions (Input controller +2)
        /// Source: Hardware test program decode
        /// Note: This is a 16-bit register (bits 8-13 contain station number)
        /// </summary>
        [Flags]
        public enum ReceiveStatusBits : ushort
        {
            None = 0,

            /// <summary>
            /// Bit 0 - Interrupt enable
            /// </summary>
            InterruptEnable = 1 << 0,

            /// <summary>
            /// Bit 1 - Not used
            /// </summary>
            NotUsed1 = 1 << 1,

            /// <summary>
            /// Bit 2 - FIFO Not Full (has space available)
            ///
            /// IMPORTANT: This bit has INVERTED logic compared to what the name might suggest.
            /// - SET (1) = FIFO has space available, can accept more data
            /// - CLEAR (0) = FIFO is full, cannot accept more data
            ///
            /// Hardware behavior:
            /// - After Reset/MasterClear: Bit is SET (FIFO is empty, has maximum space)
            /// - During fill loop: Bit remains SET while FIFO has space
            /// - When FIFO reaches capacity (16 words): Bit is CLEARED
            ///
            /// The test program "Check receive fifo length" uses this bit to count
            /// how many words can be written: while(bit2==1) { write; count++ }
            /// </summary>
            FifoNotFull = 1 << 2,

            /// <summary>
            /// Bit 3 - Ready for transfer (RFT)
            /// Source: Test program "Not ready for transfer on receive"
            /// Note: Overlaps with Speed field bit 0, but RFT is the primary meaning
            /// </summary>
            ReadyForTransfer = 1 << 3,

            /// <summary>
            /// Bits 4-5 - Speed field upper bits (bit 3 is RFT, so speed is really bits 4-5)
            /// </summary>
            SpeedBit1 = 1 << 4,
            SpeedBit2 = 1 << 5,

            /// <summary>
            /// Mask for Speed field (bits 4-5) in receive status
            /// </summary>
            ReceiveSpeedMask = SpeedBit1 | SpeedBit2,

            /// <summary>
            /// Bit 6 - Not used
            /// </summary>
            NotUsed6 = 1 << 6,

            /// <summary>
            /// Bit 7 - Not used
            /// </summary>
            NotUsed7 = 1 << 7,

            // Bits 8-13 - Station number (6-bit value)
            // Use StationMask to extract: (status &amp; StationMask) >> 8
            StationBit0 = 1 << 8,
            StationBit1 = 1 << 9,
            StationBit2 = 1 << 10,
            StationBit3 = 1 << 11,
            StationBit4 = 1 << 12,
            StationBit5 = 1 << 13,

            /// <summary>
            /// Mask for Station number field (bits 8-13) in receive status
            /// </summary>
            ReceiveStationMask = StationBit0 | StationBit1 | StationBit2 | StationBit3 | StationBit4 | StationBit5
        }


        #endregion

        #region Octobus Commands

        /// <summary>
        /// Octobus CM* command codes - the LOW BYTE of a control frame
        /// (C bit set, station in bits 13-8; add EBIT = 0x80 for emergency codes).
        ///
        /// Values are the NPL-verified CM* symbols from
        /// N5000-SYMBOLS.SYMB.TXT / SYMBOL-1-LIST.SYMB.TXT (all octal in source;
        /// note the 5-character symbol truncation: CMMACLE appears as CMMAC,
        /// CMACONT as CMACO, CMCPURES as CMCPU).
        ///
        /// DEBUNK: an earlier version of this enum used invented power-of-two
        /// values (MasterClear=0x0010, ContinueACCP=0x0020, ...). 0x0010 = 020
        /// octal was conflated with the DCONT "clear interface" value written to
        /// control registers +3/+7 (OCSTART) - a completely different mechanism.
        /// The decode was also dead code (value &amp; 0xFF00 could never match the
        /// low-byte codes). Removed; do not reintroduce.
        ///
        /// Cross-check with ND-05.020.01 chapter 5.3.9: EBIT|CMMAC = 241B =
        /// "master clear" emergency, EBIT|044B = 244B = "terminate ACCP".
        /// </summary>
        public enum OctobusCommandCode : byte
        {
            /// <summary>CMACK = 000B - Acknowledge</summary>
            Acknowledge = 0x00,

            /// <summary>CMSYS(PAR) = 016B - System parameter (sent as multibyte MCOMMAND high byte)</summary>
            SystemParameter = 0x0E,

            /// <summary>CMREA = 020B - Read address</summary>
            ReadAddress = 0x10,

            /// <summary>CMDWW = 024B - Direct write word</summary>
            DirectWriteWord = 0x14,

            /// <summary>CMDRW = 026B - Direct read word</summary>
            DirectReadWord = 0x16,

            /// <summary>CMRUN = 033B - Run</summary>
            Run = 0x1B,

            /// <summary>CMSTO = 034B - Stop</summary>
            Stop = 0x1C,

            /// <summary>CMCON = 035B - Continue</summary>
            Continue = 0x1D,

            /// <summary>CMRES = 036B - Reset</summary>
            Reset = 0x1E,

            /// <summary>CMMAC(LE) = 041B - Master Clear. With EBIT: 241B emergency (PH-P2-OPPSTART.NPL:3931)</summary>
            MasterClear = 0x21,

            /// <summary>CMACO(NT) = 042B - Continue ACCP. With EBIT: 242B emergency (PH-P2-OPPSTART.NPL:3932)</summary>
            ContinueAccp = 0x22,

            /// <summary>044B - Terminate ACCP. With EBIT: 244B emergency (ND-05.020.01 ch. 5.3.9)</summary>
            TerminateAccp = 0x24,

            /// <summary>CMENK = 061B - Enable kick</summary>
            EnableKick = 0x31,

            /// <summary>CMMIC = 066B - Microcode command</summary>
            Microcode = 0x36,

            /// <summary>CMCPU(RES) = 071B - CPU reset. Sent as MULTIBYTE message to OMD 3 (ACCP), not a raw frame (MP-P2-N500.NPL:3328-3341 XRS5CPU)</summary>
            CpuReset = 0x39,

            /// <summary>CMTES = 072B - Test command</summary>
            Test = 0x3A
        }

        /// <summary>
        /// Kick numbers used on the octobus (frame low bits, C=1 K=1 messages).
        /// Triple-verified: NPL symbols (N100KICK=1, CLRKICK=3, IDLEKICK=6),
        /// the kick table in ND-05.020.01 page 336 (1-2 activate ND-5000 process,
        /// 3 clear flag/continue, 4 update internal clock, 5 NUCLEUS kick,
        /// 6 save context/go IDLE), and the ND-5800 microcode kick dispatch
        /// OCB_DEC_K (kicks 1,2 -> ACTIVATE, 3 -> OCB_KICK03 resume,
        /// 4/5 -> OCB_KICK05, 6 -> OCB_KICK06 save context + idle).
        /// </summary>
        public enum OctobusKickNumber : byte
        {
            /// <summary>N100KICK = 1 - activate ND-5000 process (kick from ND-100)</summary>
            N100Kick = 1,

            /// <summary>Kick 2 - activate ND-5000 process (second activation kick)</summary>
            Activate2 = 2,

            /// <summary>CLRKICK = 3 - clear flag, continue process</summary>
            ClearKick = 3,

            /// <summary>Kick 4 - update internal clock</summary>
            UpdateClock = 4,

            /// <summary>Kick 5 - NUCLEUS kick</summary>
            NucleusKick = 5,

            /// <summary>IDLEKICK = 6 - save context, go IDLE</summary>
            IdleKick = 6
        }

        #endregion

        #region Octobus Message Structure

        /// <summary>
        /// 32-bit Octobus message structure
        /// </summary>
        public struct OctobusMessage
        {
            /// <summary>
            /// Destination station number (0-62)
            /// </summary>
            public byte DestinationStation;

            /// <summary>
            /// Source station number (0-62)
            /// </summary>
            public byte SourceStation;

            /// <summary>
            /// Message type/command
            /// </summary>
            public byte MessageType;

            /// <summary>
            /// Message data byte
            /// </summary>
            public byte Data;

            /// <summary>
            /// Extended data word (for longer messages)
            /// </summary>
            public ushort ExtendedData;

            /// <summary>
            /// Pack message into 32-bit word (big-endian)
            /// </summary>
            public uint ToUInt32()
            {
                return (uint)((DestinationStation << 24) |
                              (SourceStation << 16) |
                              (MessageType << 8) |
                              Data);
            }

            /// <summary>
            /// Unpack 32-bit word into message structure
            /// </summary>
            public static OctobusMessage FromUInt32(uint value)
            {
                return new OctobusMessage
                {
                    DestinationStation = (byte)((value >> 24) & 0xFF),
                    SourceStation = (byte)((value >> 16) & 0xFF),
                    MessageType = (byte)((value >> 8) & 0xFF),
                    Data = (byte)(value & 0xFF)
                };
            }
        }

        #endregion

        #region Private Fields

        // Interface configuration
        private readonly byte _thumbwheel;

        // CPU references
        private NDSharedMemory? _sharedMemory;
        private IND500Cpu _nd500Cpu;
        // A microword CpuND5000UC does NOT implement the transport IND500Cpu, so it is never
        // stored in _nd500Cpu; this flag records "a microword CPU station is attached" so the
        // card is not treated as CPU-less (which forces loopback). Set by AttachMicrocodeStation.
        private bool _microcodeCpuAttached;
        private RAM _deviceRam;

        // Input controller state (Receive)
        private ReceiveStatusBits _inputStatus;
        private ControlWordBits _inputControl;
        private uint _inputDataRegister;


        // Output controller state (Transmit)
        private TransmitStatusBits _outputStatus;
        private ControlWordBits _outputControl;
        private uint _outputDataRegister;

        // Interrupt request flip-flops - EVENT-latched, cleared by IDENT.
        //
        // TPE OCTOBUS B00 evidence (live run 2026-07-15, file-trace.txt): with the
        // old LEVEL-triggered logic (RFT AND InterruptEnable), enabling the output
        // interrupt while RFT was already set (idle = ready) fired a spurious
        // interrupt BEFORE the transmit; IDENT consumed it (and cleared the enable
        // bit), so the real transfer-complete event later never interrupted.
        // TPE tests 1/2/4 then failed with "Mismatch between RFT, interrupt
        // enabled and detected ... No Octobus interrupt detected".
        //
        // Real-hardware model: the flip-flop is SET by the EVENT (input: a word
        // arrived; output: a transfer completed), the enable bit only GATES the
        // interrupt line (line = FF AND enable), and IDENT clears the FF - not
        // the enable bit. Enabling with RFT already set does NOT fire, because
        // idle-ready is a state, not an event.
        private bool _inputIrqPending;

        /// <summary>
        /// Number of input events that latched the request flip-flop (every call to
        /// <c>RaiseInputEvent</c>).
        /// </summary>
        /// <remarks>
        /// Diagnostic only; never read by emulation logic. Paired deliberately with
        /// <see cref="InputIrqDelivered"/> and <see cref="InputIrqRaisedWhileDisabled"/> because a
        /// single count cannot be checked against anything - see standoff section 157. The three
        /// together answer one question: does an answer written by the ND-5000 actually reach the
        /// ND-100 as an interrupt, or does it latch and stay latched.
        /// </remarks>
        public long InputIrqRaises;

        /// <summary>
        /// Number of times IDENT actually acknowledged the INPUT controller, i.e. the interrupt was
        /// really delivered to the ND-100.
        /// </summary>
        public long InputIrqDelivered;

        /// <summary>
        /// Number of input events that latched the request flip-flop while the interrupt ENABLE was
        /// clear, so the line could not fire.
        /// </summary>
        /// <remarks>
        /// This is the discriminator. IDENT is a ONE-SHOT acknowledge - it clears the request
        /// flip-flop AND the enable bit, so the driver must re-arm the enable before another
        /// interrupt can be delivered. If this counter climbs while
        /// <see cref="InputIrqDelivered"/> stays near zero, events are arriving and being latched
        /// with nothing ever fetching them, which is indistinguishable from silence on the ND-100
        /// side and would leave it spinning in a delay loop.
        /// </remarks>
        public long InputIrqRaisedWhileDisabled;
        private bool _outputIrqPending;


        // Station address (set during detection)
        private ushort _stationAddress;

        // Message queues
        private Queue<OctobusMessage> _receiveQueue;
        private Queue<OctobusMessage> _transmitQueue;

        // Receive FIFO for data words (separate from message queue)
        // The FIFO holds raw 16-bit data words received via loopback or from ND-500
        private Queue<ushort> _receiveFifo;
        private const int ReceiveFifoMaxSize = 16;  // Maximum FIFO depth

        // Frames that arrived from the octobus while the 16-word receive FIFO
        // was full. On the real bus the receiver answers Ack=10 (destination
        // busy) and the SENDER's hardware retries the frame until it is
        // accepted. The emulator delivers frames synchronously, so the retry
        // is modelled receiver-side: busy frames wait here (in arrival order)
        // and are moved into the FIFO as the software drains it. Needed for
        // multibyte replies longer than 16 frames (e.g. the 132-byte OMD-0
        // "Get present stations" reply, OCTOBUS-TEST-PROTOCOL-RE.md 3.6).
        private readonly Queue<ushort> _busyRetryQueue = new Queue<ushort>();

        // ── Inbound-frame LATENCY model (2026-07-18 octobus bring-up) ──
        // A station's reply reaches this card over the serial octobus AFTER the
        // ND-100 finished transmitting its request - the ACCP has to receive,
        // process and re-transmit, which takes real time. The fabric, however,
        // delivers a station's reply frames SYNCHRONOUSLY, nested inside the
        // ND-100's own OutputWriteCommand (+5) IOX that sent the request's EOMB.
        // That made the reply's level-13 input interrupt fire in the MIDDLE of
        // TPE's send routine, so TPE's handler consumed the frames in the wrong
        // context and its later receive loop found nothing - "No answer from
        // Octobus station number: 10D" (TPE OCTOBUS B00 test 4/5, reproduced by
        // OctobusTpeBootHarnessTests). Root cause: zero-latency reply delivery.
        //
        // Fix: inbound fabric frames are QUEUED here (in strict arrival order)
        // and released into the receive FIFO one per Clock() tick, starting a
        // few ticks after arrival - i.e. AFTER the sending IOX has completed and
        // TPE is in its receive loop. This models the bus/ACCP round-trip
        // latency and makes every reply frame raise its own input interrupt, as
        // the real hardware does (one frame per interrupt is exactly what TPE's
        // receive handler expects). Loopback traffic (dest 0, tests 1-3) never
        // comes through here - it echoes via ProcessTransmitQueue - so the
        // stand-alone loopback tests are unaffected.
        private struct InboundFrame { public ushort Frame; public byte Source; }
        private readonly Queue<InboundFrame> _inboundDelay = new Queue<InboundFrame>();
        private int _inboundTicksToNext;

        // Initial latency before the FIRST queued reply frame lands (ticks =
        // CPU clock cycles), then one frame every INBOUND_INTERVAL ticks. Small
        // but non-zero: the only hard requirement is that the first frame lands
        // AFTER the sending IOX returns; the spacing then gives TPE one input
        // interrupt per frame. Values are emulator timing, not datasheet-exact.
        // Small: the only hard requirement is that the FIRST reply frame lands a
        // few instructions AFTER the request's sending IOX returns (so the input
        // interrupt does not fire mid-send). Multi-frame draining does NOT depend
        // on this spacing - the level-sensitive re-assert in Read(InputReadData)
        // re-fires the interrupt while the FIFO holds data, so TPE drains the whole
        // reply however the frames are spaced (timing-robust; the earlier large
        // fixed spacing was flaky against the wall-clock-paced RTC).
        private const int INBOUND_LATENCY = 8;
        private const int INBOUND_INTERVAL = 2;

        // MUDOM flag indicator (multi-domain capability)
        private bool _mudomDetected;

        // Loopback mode: when enabled, data written to output is echoed to input
        // Used by test programs to verify interface functionality
        private bool _loopbackMode;

        // The octobus itself: station registry + frame routing (see OctobusFabric.cs).
        // The ND-100 side of this card is itself a station on the fabric (station 1,
        // the ND-120 CPU per the station table) via the ND100StationAdapter below.
        private readonly OctobusFabric _fabric;

        // The ND-5000 (SAMSON) access-module station, created by AttachCpu
        private OctobusND5000Station _nd5000Station;

        /// <summary>
        /// EVERY ND-5000 station on this card, one per CPU (stations 70B-73B). The single
        /// <see cref="_nd5000Station"/> field is the one attached LAST and is kept for the code
        /// that was written for one CPU; everything that must reach each CPU - the X5ACT write
        /// notification, the clock-driven poll, CONTINUE ACCP - walks this list.
        /// </summary>
        private readonly System.Collections.Generic.List<OctobusND5000Station> _nd5000Stations =
            new System.Collections.Generic.List<OctobusND5000Station>();

        /// <summary>The ND-5000 stations on this card, in the order they were attached.</summary>
        public System.Collections.Generic.IReadOnlyList<OctobusND5000Station> ND5000Stations => _nd5000Stations;

        /// <summary>Take a station off the fabric and out of the list, if it is there.</summary>
        private void RemoveNd5000StationAt(byte stationNumber)
        {
            for (int i = _nd5000Stations.Count - 1; i >= 0; i--)
            {
                if (_nd5000Stations[i].StationNumber == stationNumber)
                {
                    _fabric.UnregisterStation(stationNumber);
                    _nd5000Stations.RemoveAt(i);
                }
            }
        }

        #endregion

        #region Public Properties

        /// <summary>
        /// Second ident code for Output Controller
        /// Input Controller uses base IdentCode, Output uses IdentCode2
        /// </summary>
        public ushort IdentCode2 { get; }

        /// <summary>
        /// Output controller base offset (+4 from input base)
        /// Source: s3vs-4.symb line 12979: OOCT0 at 100400+4
        /// </summary>
        public const int OutputControllerOffset = 4;

        /// <summary>
        /// Station address on Octobus
        /// </summary>
        public ushort StationAddress => _stationAddress;

        /// <summary>
        /// True if SAMSON CPU detected (MUDOM flag)
        /// </summary>
        public bool HasND5000Cpu => _mudomDetected;

        /// <summary>
        /// Data ready flag from status register
        /// </summary>
        public bool IsDataReady => (_inputStatus & ReceiveStatusBits.ReadyForTransfer) != 0;

        /// <summary>
        /// The octobus fabric this interface is connected to.
        /// Register additional device stations here (or via RegisterStation).
        /// </summary>
        public IOctobusFabric Fabric => _fabric;

        /// <summary>
        /// The ND-5000 access-module station created by AttachCpu, or null when
        /// no SAMSON CPU is attached. Gives access to the AIB/AOB handshake state.
        /// </summary>
        public OctobusND5000Station? ND5000Station => _nd5000Station;

        // ---- DIAGNOSTIC: trace ND-100 writes to candidate 5MPM / parameter-area addresses,
        //      so the boot harness can locate where SINTRAN actually writes the VPARP test
        //      word (the architect's Bug-B: ND-500 addresses can resolve BELOW the window). ----
        private readonly object _mpmWriteLock = new object();
        // Combined ND-100 <-> shared-MPM access trace as a RING BUFFER (addr, 16-bit value,
        // IsWrite). Reads AND writes in issue order. A ring (not a capped List) is essential:
        // the interesting event (the CS-load VPARP self-consistency check) happens LATE, long
        // after early boot would fill a forward-capped list - the ring always keeps the most
        // recent MPM_RING_LEN accesses, so the failure region is captured. Ronny: use
        // ringbuffers where appropriate.
        private const int MPM_RING_LEN = 262144; // ~2 MB of tuples; covers CS-load comfortably
        private readonly (uint Addr, ushort Val, bool IsWrite)[] _mpmAccessRing
            = new (uint, ushort, bool)[MPM_RING_LEN];
        private int _mpmAccessHead;   // index where the NEXT access is written
        private long _mpmAccessTotal; // total accesses appended ever (for wrap detection)

        /// <summary>DIAGNOSTIC: when set, RecordMpmWrite/RecordMpmRead capture ND-100 accesses in the watch range.</summary>
        public bool TraceMpmWrites { get; set; }

        // Dedicated UNBOUNDED log of the low param region only (base .. base+0x1000). This is
        // where the VPARP self-consistency test word lives; it is small and written rarely,
        // so an unbounded list never evicts it (unlike the big ring, which the CS-image +
        // swapper traffic wraps many times over). Captures reads AND writes in order.
        private const uint PARAM_REGION_BASE = NDBusND500IF.DEFAULT_SHARED_MEMORY_START; // 0x420000
        private const uint PARAM_REGION_LEN = 0x1000;
        private readonly System.Collections.Generic.List<(uint Addr, ushort Val, bool IsWrite)> _paramLog
            = new System.Collections.Generic.List<(uint, ushort, bool)>();

        /// <summary>DIAGNOSTIC: snapshot the low param-region access log (never-evicted).</summary>
        public System.Collections.Generic.List<(uint Addr, ushort Val, bool IsWrite)> SnapshotParamLog()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<(uint, ushort, bool)>(_paramLog);
        }

        // Dedicated UNBOUNDED log of ALL window WRITES (no address filter). The steady state on
        // the octobus path is READ polling (X5ACT / mailbox spin), so writes are RARE - the big
        // read+write ring wraps many times over during CS-load and evicts the early mailbox-init
        // writes long before the dump. A writes-only unbounded list keeps EVERY write (X5BEX,
        // N5STA, queue-node body, X5ACT clears) for the whole run so we can prove whether SINTRAN
        // ever actually posts a real ND-500-bound message (N5STA:=MSGN500(1)) or only inits the
        // free-list head. Capped generously to bound worst-case memory. [diag 2026-07-21]
        // 2026-08-29: each entry now carries the ND-100 CALLER CONTEXT alongside the value.
        // Without it the log can prove a page frame was rewritten 24 times and still not name a
        // single writer - which is exactly where the 0x45A000 investigation stopped. Ctx packs the
        // ND-100 program counter in the low half and the interrupt level in the high half, the same
        // shape NDBusND500IF.Nd100TraceContext uses for the 3022's TracingRam (commit 94c81a4c7).
        // The PIL matters as much as the PC: SINTRAN runs its disc driver and its swapper on
        // DIFFERENT levels, so the level separates "the program did this" from "a driver did this"
        // even when both land in shared code.
        private readonly System.Collections.Generic.List<(uint Addr, ushort Val, uint Ctx, ushort Lret)> _writeLog
            = new System.Collections.Generic.List<(uint, ushort, uint, ushort)>();

        /// <summary>
        /// The ND-100 context to stamp on a logged 5MPM write: program counter in the low half,
        /// interrupt level in the high half.
        /// </summary>
        /// <remarks>
        /// Both values are plain statics updated by the ND-100 instruction loop, so a read from
        /// another thread can be torn or one instruction stale. That is acceptable for a diagnostic
        /// answering "which routine is doing this", and it must NOT be relied on for exact
        /// instruction attribution.
        /// </remarks>
        private static uint Nd100WriteContext()
        {
            return (uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPC
                 | ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL << 16);
        }

        /// <summary>
        /// The managed thread id of whoever is performing this write, truncated to 8 bits.
        /// </summary>
        /// <remarks>
        /// The PC alone is NOT enough to name a writer, and reading it as though it were
        /// produces a confident wrong answer. Measured 2026-08-29: the top entry in the PC
        /// histogram was ST0PSYS+0o50, which is a poll loop executing LDATX - a READ - yet it
        /// stood at the head of a WRITE log with 166,430 writes against it. Either the static
        /// PC was read from a thread that is not the ND-100 instruction loop, or the writes
        /// come from somewhere else entirely while the ND-100 happens to sit in that loop.
        ///
        /// The thread id settles which, and only the PAIR can: a thread id proves two
        /// different writers touched a frame but cannot name either; a PC names a routine but
        /// cannot say the write came from it. Commit 94c81a4c7 makes exactly this point about
        /// the 3022's trace, having had a frame rewritten by a non-CPU thread and no way to
        /// say by what.
        ///
        /// Truncated to 8 bits because it is a DISCRIMINATOR, not an identifier - the question
        /// is only "same writer or different writer", and 8 bits answers that in the space the
        /// packed context word has left.
        /// </remarks>
        private static uint WritingThreadTag()
        {
            return (uint)(System.Threading.Thread.CurrentThread.ManagedThreadId & 0xFF) << 20;
        }

        /// <summary>DIAGNOSTIC: master enable for the never-evicted writes-only log. Independent of
        /// the big read+write ring (TraceMpmWrites) so a test can log writes without the read noise,
        /// or turn write-logging off entirely. Default OFF. [diag 2026-07-21]</summary>
        public bool WriteLogEnabled { get; set; }

        /// <summary>DIAGNOSTIC: inclusive-low byte address of the writes-only capture window.
        /// Default = the mailbox neighbourhood base (window start). Set to 0 to capture the whole
        /// 8 MB window (risks 1M-cap saturation from CS-image / buffer fills).</summary>
        public uint WriteLogFilterLo { get; set; } = 0x00420000;

        /// <summary>DIAGNOSTIC: exclusive-high byte address of the writes-only capture window.
        /// Default excludes the bulk CS-image / buffer fills at high offsets so the log never
        /// saturates and the LATE mailbox-message writes always survive.</summary>
        public uint WriteLogFilterHi { get; set; } = 0x0042E000;

        /// <summary>DIAGNOSTIC: hard cap on writes-only-log entries (0 = use the built-in 1M cap).</summary>
        /// <remarks>
        /// MEASURED 2026-08-29, and it is why this knob now gets used rather than left at its
        /// default: at the 1M cap two runs against DIFFERENT PACKS - one bailing at
        /// define-swap-file, one running through to a place-domain stall - produced write logs
        /// whose first 575,205 lines were IDENTICAL and whose PC histograms matched to the
        /// digit. A budget that a run's common prefix eats before the run diverges cannot say
        /// anything about what made the runs differ. Raise it past the point of divergence.
        /// </remarks>
        public int WriteLogCap { get; set; }

        /// <summary>DIAGNOSTIC: snapshot the never-evicted writes-only log (every in-window write in order).</summary>
        public System.Collections.Generic.List<(uint Addr, ushort Val, uint Ctx, ushort Lret)> SnapshotWriteLog()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<(uint, ushort, uint, ushort)>(_writeLog);
        }

        // ── Targeted Port-A (ND-100 side) WRITE capture ──────────────────────────────
        // Independent of TraceMpmWrites: called ONLY from ND100Memory's write path, so it
        // NEVER pays the read-trace cost. The octobus steady state is millions of mailbox
        // READ-polls; routing writes-only through here lets a probe watch exactly what
        // SINTRAN / ND-500-MON WRITES into a narrow region of the shared 5MPM (e.g. the
        // swapper page tables + code) without the full-boot slowdown that TraceMpmWrites
        // brings by hooking every read. Ordered, capped, address-filtered. [diag 2026-08-18
        // swapper leaf-table-vs-code 0x96-page skew hunt]
        /// <summary>DIAGNOSTIC: enable the targeted write-only Port-A capture. Default OFF.</summary>
        public bool PortAWriteCaptureEnabled { get; set; }
        /// <summary>DIAGNOSTIC: inclusive-low byte address of the Port-A capture window.</summary>
        public uint PortACaptureLo { get; set; }
        /// <summary>DIAGNOSTIC: exclusive-high byte address of the Port-A capture window.</summary>
        public uint PortACaptureHi { get; set; }
        /// <summary>DIAGNOSTIC: when true, skip val==0 writes so a page-zeroing pass does not consume the
        /// capture budget - only the REAL content writes (page-table PFN fills, code) are kept.</summary>
        public bool PortACaptureNonZeroOnly { get; set; }
        private readonly System.Collections.Generic.List<(uint Addr, ushort Val)> _portAWrites
            = new System.Collections.Generic.List<(uint, ushort)>();

        /// <summary>
        /// DIAGNOSTIC: byte address whose writers should be captured with a managed stack trace.
        /// Zero (the default) disables the capture entirely.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a managed stack and not a guest PC</b></para>
        /// The writes log records <c>CpuND100.DiagCurrentPC</c>, and the comment on
        /// <c>Nd100WriteContext</c> explains why that cannot name a writer - a previous session
        /// measured a READ instruction standing at the head of a write log with 166,430 writes
        /// against it. The thread id does not settle it either: OUR OWN C# runs on the ND-100
        /// thread inside IOX handlers, device callbacks and the octobus station's mailbox work, so
        /// a guest instruction and the emulator servicing a device are indistinguishable by thread.
        /// A managed stack names the writer outright, and says which of the two it is.
        ///
        /// <para><b>What it is for</b></para>
        /// The swapper stall (standoff 218) turns on one cell: ND-100 physical <c>0x428DB8</c> is
        /// written <c>00 00 8E 30</c> by SINTRAN and then zeroed, all four bytes, twice, each time
        /// immediately before <c>LNEWSWAP</c>'s first gate reads zero and parks the swapper.
        /// Whoever performs that zero write is the defect.
        ///
        /// <para><b>Cost</b></para>
        /// One integer comparison per MPM write when disabled. When enabled it keeps at most
        /// <c>WriterStackCaptureMax</c> traces, so a page-clearing sweep cannot fill memory.
        /// </remarks>
        public uint WriterStackCaptureAddr { get; set; }

        /// <summary>DIAGNOSTIC: how many stack traces to keep for <see cref="WriterStackCaptureAddr"/>.</summary>
        public int WriterStackCaptureMax { get; set; } = 12;

        private readonly System.Collections.Generic.List<string> _writerStacks
            = new System.Collections.Generic.List<string>();

        /// <summary>DIAGNOSTIC: the captured writer stacks, oldest first.</summary>
        public System.Collections.Generic.List<string> SnapshotWriterStacks()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<string>(_writerStacks);
        }

        /// <summary>
        /// DIAGNOSTIC: byte address to probe on EVERY MPM access, read and write alike. Zero disables.
        /// </summary>
        /// <remarks>
        /// <para><b>Why both directions, and why object identity</b></para>
        /// The swapper stall reduces to one cell: a store puts <c>0x8E30</c> at
        /// <c>0x428DBA</c> and a later load reads <c>0</c> from it, with no intervening write
        /// (standoff 222). The existing "writes-only" log cannot help decide why - it records reads
        /// too and prints every one with a <c>W</c>, which is what made 219-220 wrong.
        ///
        /// This records the DIRECTION explicitly and the identity of the memory object that served
        /// the access, so "the read and the write touched different storage" stops being a
        /// hypothesis and becomes a comparison of two numbers.
        /// </remarks>
        public uint CellProbeAddr { get; set; }

        /// <summary>
        /// DIAGNOSTIC: how many accesses to <see cref="CellProbeAddr"/> to keep. Keep-the-first,
        /// so this must be large enough to reach the phase being investigated.
        /// </summary>
        public int CellProbeMax { get; set; } = 400;

        private readonly System.Collections.Generic.List<string> _cellProbe
            = new System.Collections.Generic.List<string>();

        /// <summary>DIAGNOSTIC: the probe records, oldest first.</summary>
        public System.Collections.Generic.List<string> SnapshotCellProbe()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<string>(_cellProbe);
        }

        /// <summary>
        /// DIAGNOSTIC: record what the memory object holds IMMEDIATELY AFTER a store to
        /// <see cref="CellProbeAddr"/>, so "the write was issued" and "the write landed" stop
        /// being the same observation.
        /// </summary>
        /// <param name="addr">Byte address that was just written.</param>
        /// <param name="stored">Byte read straight back out of the same memory object.</param>
        /// <param name="bankId">Identity of that memory object.</param>
        /// <remarks>
        /// The cell probe sits where the write is ISSUED - before the byte/halfword split and the
        /// X5ACT activation hook - so it proves intent, not effect. Standoff 223 measured a write
        /// of 0x8E followed by a read of 0x0000 from the same bank with nothing in between; this
        /// closes the only unmeasured gap in that chain.
        /// </remarks>
        public void RecordCellReadback(uint addr, byte stored, int bankId)
        {
            if (CellProbeAddr == 0 || addr != CellProbeAddr) return;
            lock (_mpmWriteLock)
            {
                if (_cellProbe.Count >= 40) return;
                _cellProbe.Add($"RB 0x{addr:X8}->0x{stored:X2} bank=#{bankId} "
                               + $"pc={RetroCore.CPU.ND100.CpuND100.DiagCurrentPC:X4}");
            }
        }

        /// <summary>DIAGNOSTIC: record one access to <see cref="CellProbeAddr"/>.</summary>
        /// <param name="addr">Byte address of the access.</param>
        /// <param name="val">Value written, or value returned by the read.</param>
        /// <param name="isWrite">True for a write, false for a read.</param>
        /// <param name="bankId">Identity of the memory object that served it.</param>
        public void RecordCellProbe(uint addr, ushort val, bool isWrite, int bankId)
        {
            if (CellProbeAddr == 0 || addr != CellProbeAddr) return;
            lock (_mpmWriteLock)
            {
                // KEEP-THE-FIRST-40 WAS A TRAP, not a budget. 2026-09-06: pointed at the ND-500
                // domain message's MCNO word to find who reads it, the list filled during BOOT
                // and every access during `run` - the only ones the question was about - fell off
                // the end. A cap that truncates the END of a run puts the interesting event out
                // of reach by construction; this is the same shape as the trap-log cap noted in
                // the friction-lessons memory. Settable, and much larger by default.
                if (_cellProbe.Count >= CellProbeMax) return;
                _cellProbe.Add($"{(isWrite ? "W" : "R")} 0x{addr:X8}=0x{val:X4} bank=#{bankId} "
                               + $"pc={RetroCore.CPU.ND100.CpuND100.DiagCurrentPC:X4} "
                               + $"pil={RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL}");
            }
        }

        private void CaptureWriterStack(uint addr, ushort val)
        {
            if (WriterStackCaptureAddr == 0 || addr != WriterStackCaptureAddr) return;
            lock (_mpmWriteLock)
            {
                if (_writerStacks.Count >= WriterStackCaptureMax) return;
                _writerStacks.Add($"write 0x{addr:X8}=0x{val:X4} pc={RetroCore.CPU.ND100.CpuND100.DiagCurrentPC:X4} "
                                  + $"pil={RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL}\n"
                                  + System.Environment.StackTrace);
            }
        }

        /// <summary>DIAGNOSTIC: record one ND-100 (Port-A) 16-bit write, if enabled and in-window.
        /// Called from ND100Memory's write path only (reads are never routed here).</summary>
        public void RecordPortAWrite(uint addr, ushort val)
        {
            // BEFORE the enable gate on purpose: the stack capture has its own address key and
            // must work without turning on the Port-A window (which filters zeros out, and zeros
            // are exactly what is being hunted here).
            CaptureWriterStack(addr, val);
            if (!PortAWriteCaptureEnabled) return;
            if (addr < PortACaptureLo || addr >= PortACaptureHi) return;
            if (PortACaptureNonZeroOnly && val == 0) return;
            lock (_mpmWriteLock)
                if (_portAWrites.Count < 500000)
                    _portAWrites.Add((addr, val));
        }

        /// <summary>DIAGNOSTIC: snapshot the targeted Port-A write capture (in issue order).</summary>
        public System.Collections.Generic.List<(uint Addr, ushort Val)> SnapshotPortAWrites()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<(uint, ushort)>(_portAWrites);
        }

        // One ring append under the lock (shared by read + write records).
        private void AppendMpmAccess(uint addr, ushort val, bool isWrite)
        {
            lock (_mpmWriteLock)
            {
                _mpmAccessRing[_mpmAccessHead] = (addr, val, isWrite);
                _mpmAccessHead = (_mpmAccessHead + 1) % MPM_RING_LEN;
                _mpmAccessTotal++;
                // Param-region: unbounded (cap generously to bound worst-case memory).
                if (addr >= PARAM_REGION_BASE && addr < PARAM_REGION_BASE + PARAM_REGION_LEN
                    && _paramLog.Count < 200000)
                    _paramLog.Add((addr, val, isWrite));
                // Writes-only, gated to a CONFIGURABLE window [WriteLogFilterLo..WriteLogFilterHi).
                // Default window = the mailbox neighbourhood [0x420000..0x42E000): covers BOTH the
                // carved mailbox (header @window-base 0x420000, ext-block 0x420100, X5ACT 0x42010A)
                // AND the self-discovered candidate (header 0x428800, ext-block 0x428900) AND the
                // queue nodes (0x42BExx/0x42C1xx), while EXCLUDING the bulk CS-image / buffer fills
                // at high offsets (0x4FDxxx, 0x50Dxxx, 0xC1Fxxx) that saturated the earlier
                // whole-window log at 1M and evicted the LATE mailbox-message writes. Set the filter
                // to [0, uint.Max) to capture the whole window. [diag 2026-07-21]
                if (WriteLogEnabled && addr >= WriteLogFilterLo && addr < WriteLogFilterHi
                    && _writeLog.Count < (WriteLogCap > 0 ? WriteLogCap : 1000000))
                    _writeLog.Add((addr, val, Nd100WriteContext() | WritingThreadTag(),
                        RetroCore.CPU.ND100.CpuND100.DiagCurrentL));
            }
        }

        /// <summary>DIAGNOSTIC: record one ND-100 16-bit WRITE (called from ND100Memory's write path).</summary>
        public void RecordMpmWrite(uint addr, ushort val)
        {
            if (!TraceMpmWrites)
                return;
            AppendMpmAccess(addr, val, true);
        }

        /// <summary>FUNCTIONAL (ungated): give the ND-5000 station a chance to OVERRIDE this
        /// MPM-window read. During a DUCS/CMRWC read-back the station supplies the control-store
        /// microwords and the trailing checksum addend that JRWCS expects, modelling the ACCP's
        /// DMA into the parameter field. Returns true and updates <paramref name="value"/> when
        /// the station intercepts; false otherwise.</summary>
        public bool TryOverrideMpmRead(uint addr, bool isByte, ref ushort value)
        {
            for (int i = 0; i < _nd5000Stations.Count; i++)
            {
                if (_nd5000Stations[i].TryOverrideMpmRead(addr, isByte, ref value))
                    return true;
            }
            return false;
        }

        /// <summary>DIAGNOSTIC: record one ND-100 16-bit READ (called from ND100Memory's read path).</summary>
        public void RecordMpmRead(uint addr, ushort val)
        {
            // Targeted CS-load read-back capture: the station arms a short read-capture
            // window after a CMRWC(0x15) so we can see the MPM addresses JRWCS reads the
            // control-store dump from (region 25 data + region 23 addend) - runtime addresses
            // not statically determinable [carve CMRWC/DUCS 2026-07-19]. Cheap no-op otherwise.
            for (int i = 0; i < _nd5000Stations.Count; i++)
                _nd5000Stations[i].NoteMpmRead(addr, val);
            if (!TraceMpmWrites)
                return;
            AppendMpmAccess(addr, val, false);
        }

        /// <summary>DIAGNOSTIC: snapshot the ring in oldest-&gt;newest order (address, 16-bit value, IsWrite).</summary>
        public System.Collections.Generic.List<(uint Addr, ushort Val, bool IsWrite)> SnapshotMpmAccess()
        {
            lock (_mpmWriteLock)
            {
                int n = (int)System.Math.Min(_mpmAccessTotal, (long)MPM_RING_LEN);
                var result = new System.Collections.Generic.List<(uint, ushort, bool)>(n);
                // If wrapped, the oldest live entry sits at _mpmAccessHead; else at 0.
                int start = _mpmAccessTotal <= MPM_RING_LEN ? 0 : _mpmAccessHead;
                for (int i = 0; i < n; i++)
                    result.Add(_mpmAccessRing[(start + i) % MPM_RING_LEN]);
                return result;
            }
        }

        /// <summary>DIAGNOSTIC: snapshot only the WRITES (back-compat with the write-only harness view).</summary>
        public System.Collections.Generic.List<(uint Addr, ushort Val)> SnapshotMpmWrites()
        {
            var all = SnapshotMpmAccess();
            var result = new System.Collections.Generic.List<(uint, ushort)>();
            // Explicit index loop (no LINQ per project rules).
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].IsWrite)
                    result.Add((all[i].Addr, all[i].Val));
            }
            return result;
        }

        /// <summary>
        /// ND-5000 mailbox activation notification from the ND-100 memory write path: a
        /// halfword in the MPM window just went to 0. Forward to the station, which owns the
        /// per-CPU ext-block geometry and decides whether this is the real X5ACT (0xFFFF-&gt;0),
        /// self-discovers the mailbox base, and wakes the shared servicer. No-op if no station.
        /// </summary>
        public void NotifyMpmZeroWrite(uint addr, bool wasMinusOne)
        {
            for (int i = 0; i < _nd5000Stations.Count; i++)
                _nd5000Stations[i].OnMpmActivationWrite(addr, wasMinusOne);
        }

        // ---- DIAGNOSTIC: trace frames delivered station -> ND-100 (what SINTRAN reads) ----
        private readonly System.Collections.Generic.List<(ushort Frame, byte Src)> _inboundFrameTrace
            = new System.Collections.Generic.List<(ushort, byte)>();

        /// <summary>DIAGNOSTIC: when set, capture every station->ND-100 frame in OnFrameFromOctobus.</summary>
        public bool TraceInboundFrames { get; set; }

        /// <summary>DIAGNOSTIC: snapshot the captured station->ND-100 frames.</summary>
        public System.Collections.Generic.List<(ushort Frame, byte Src)> SnapshotInboundFrames()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<(ushort, byte)>(_inboundFrameTrace);
        }

        #endregion

        #region Constructor

        /// <summary>
        /// Create Octobus interface
        /// </summary>
        /// <param name="thumbwheel">Interface number (0-3)</param>
        /// <param name="name">Device name</param>
        /// <param name="maxunits">Maximum number of units</param>
        public NDBusOctobus(byte thumbwheel, string name = "Octobus", byte maxunits = 4) : base(name, maxunits)
        {
            _thumbwheel = thumbwheel;

            /*
			 * Device address mapping:
			 *
			 * Each interface has 8 registers total:
			 *   - Input controller at +0 to +3
			 *   - Output controller at +4 to +7
			 * Address spacing: 010 octal (8 registers per interface).
			 * Output base 100404 is BYTE-VERIFIED: the resident commoncode
			 * E-frame sender at 063247 IOXTs literal constants 100405 (write
			 * data) and 100406 (read status); input base 100400 follows from
			 * the +4 controller spacing (s3vs-4.symb: OOCT0 at 100400+4).
			 *
			 * IDENT codes - LIVE-VERIFIED by TPE OCTOBUS B00 (run 2026-07-15):
			 * the LIST-OCTOBUS-DEVICES command prints the hardware's expected
			 * table verbatim:
			 *
			 *   OCTOBUS       HARDWARE   IDENT CODES LVL 13
			 *   CONTROLLER    DEV.NO.    Receive - Transmit
			 *       1         100400        40        41
			 *       2         100410        42        43
			 *       3         100420        44        45
			 *       4         100430        46        47
			 *
			 * Receive = input controller, Transmit = output controller, all on
			 * level 13. This matches the NEC-01 course catalogue table and covers
			 * ALL FOUR interfaces (unlike SINTRAN, whose OCSTART only handles
			 * interface 0). With the earlier provisional codes 37B/40B, TPE got
			 * the level-13 interrupt but did not attribute the returned ident to
			 * the octobus controller -> "No Octobus interrupt detected".
			 *
			 * OPEN QUESTION (do not delete): the L-VSX-500 L07 byte evidence
			 * ITB13=154075, MEM[ITB13+37B]=123511=IOCT0, MEM[ITB13+40B]=123537=
			 * OOCT0 seemed to say idents 37B/40B. Since the hardware idents are
			 * 40B/41B (TPE), the ITB13 slot index is evidently NOT the ident code
			 * itself - the table interpretation (base/offset) needs a re-read.
			 * The "60B/61B" ident-formula claim remains refuted.
			 */
            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = Numeric.ParseIntValue("100400");
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o40");
                    IdentCode2 = (ushort)Numeric.ParseIntValue("o41");
                    break;

                case 1:
                    base.NDBusAddressBase = Numeric.ParseIntValue("100410");
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o42");
                    IdentCode2 = (ushort)Numeric.ParseIntValue("o43");
                    break;

                case 2:
                    base.NDBusAddressBase = Numeric.ParseIntValue("100420");
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o44");
                    IdentCode2 = (ushort)Numeric.ParseIntValue("o45");
                    break;

                case 3:
                    base.NDBusAddressBase = Numeric.ParseIntValue("100430");
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o46");
                    IdentCode2 = (ushort)Numeric.ParseIntValue("o47");
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(thumbwheel), "Thumbwheel must be 0-3");
            }

            base.SetMemoryName($"Octobus-{Numeric.Num2Str(thumbwheel, trim: true)}");

            // Connected to interrupt level 13
            base.InterruptLevel = 13;

            // 8 registers total (+0 to +7)
            // Source: s3vs-4.symb shows IOCT0 at 100400, OOCT0 at 100400+4
            base.NDBusAddressLength = 8;

            // Initialize message queues
            _receiveQueue = new Queue<OctobusMessage>();
            _transmitQueue = new Queue<OctobusMessage>();
            _receiveFifo = new Queue<ushort>();

            // Initialize shared memory
            // (2 x 128 MB, and nothing reads it from this card: it is made the first time the
            // SharedMemory property is read, not for every card. The 5MPM below is the card's real one.)

            // The MPM-5 (5MPM) is HARDWARE on the octobus/MPM card (PCB 3109 = octobus +
            // MPM), present whenever the card is - independent of whether an ND-5000 CPU
            // is attached. Create it here (as the ND500 3022 NDBusND500IF does in its
            // constructor) so the 5MPM shows up as shared (KMPM5) memory in the ND-100
            // memory map / SINTRAN's LOCAL-vs-MPM5 probe even for a bare card. Same
            // window as the 3022 (0x420000, 8 MB). AttachNd5000Cpu's InitializeSharedMemory
            // is guarded (DeviceRAM==null), so it reuses this same window.
            InitializeSharedMemory(NDBusND500IF.DEFAULT_SHARED_MEMORY_START,
                                   NDBusND500IF.DEFAULT_SHARED_MEMORY_SIZE);

            // Set interface ready
            // Input (Receive): FifoNotFull bit SET after initialization (FIFO is empty, has space)
            _inputStatus = ReceiveStatusBits.FifoNotFull;
            // Output (Transmit): ReadyForTransfer (bit 3) indicates ready to send
            // NotPresent (bit 6) is CLEAR when interface exists
            _outputStatus = TransmitStatusBits.ReadyForTransfer;

            // Enable loopback by default (no CPU attached at construction time)
            // This allows test programs to verify interface functionality
            _loopbackMode = true;

            // Initialize interrupt state (ensures InterruptBits is in sync with status)
            UpdateInterruptState();

            // Create the octobus fabric and hook this ND-100 interface onto it
            // as station 1 (the ND-120 CPU per the station table in ND-05.020.01
            // page 329). Frames sent by other stations to station 1 land in this
            // card's receive FIFO and raise the input interrupt - that is the
            // ND-5000 -> ND-100 talk-back path.
            _fabric = new OctobusFabric();
            _stationAddress = ND100StationNumber;
            _fabric.RegisterStation(new ND100StationAdapter(this, ND100StationNumber));

            // Register default station 10 (SCSI controller) for test compatibility.
            // Wire station 10 decimal = 12 octal, which is a valid SCSI slot
            // (SCSI range is 10-13 octal = 8-11 decimal... 12B = 10 decimal falls
            // inside 10B..13B). The CONFIG trace queried this exact wire number.
            RegisterStation(new OctobusSimpleStation(10, OctobusStationType.SCSI));

#if DEBUG_DETAIL
            Log($"Octobus interface {thumbwheel} created: Input base={Numeric.Num2Str(NDBusAddressBase)}, " +
                $"Ident={Numeric.Num2Str(IdentCode)}/{Numeric.Num2Str(IdentCode2)}");
#endif
        }

        #endregion

        #region CPU Attachment

        /// <summary>
        /// The station number this ND-100 interface occupies on the octobus.
        /// Station 1 = ND-120 CPU per the station table (ND-05.020.01 page 329).
        /// </summary>
        public const byte ND100StationNumber = 1;

        /// <summary>
        /// Attach ND-5000 (SAMSON) CPU at the default CPU station 70 octal (56 decimal).
        /// </summary>
        public void AttachCpu(IND500Cpu cpu)
        {
            AttachCpu(cpu, OctobusND5000Station.DefaultStationNumber);
        }

        /// <summary>
        /// Attach ND-5000 (SAMSON) CPU to this Octobus interface.
        ///
        /// Mirrors the NDBusND500IF.AttachCpu pattern for the 3022/5015 generation:
        /// creates the ND-5000 access-module station (OctobusND5000Station), wires
        /// it onto the fabric at the given station number (ND-5000 CPUs occupy
        /// stations 70-76 octal = 56-62 decimal), and subscribes the station to
        /// the CPU's TagWritten event for the microcode -> AIB direction.
        ///
        /// After this, SINTRAN-style traffic works end to end:
        /// - ND-100 emergency frames (CMMACLE 241B) reset the CPU
        /// - kicks reach the station's KickReceived event / AOB with ATRAP+OMESS
        /// - microcode AIB writes (with kicks enabled) arrive back at this card's
        ///   receive FIFO as station-1 frames and raise the input interrupt
        /// </summary>
        /// <param name="cpu">ND-500/5000 CPU implementation (CpuND500 or SimulatedND500)</param>
        /// <param name="stationNumber">Octobus station for this CPU (56-62 decimal = 70-76 octal)</param>
        public void AttachCpu(IND500Cpu cpu, byte stationNumber)
        {
            _nd500Cpu = cpu;
            _mudomDetected = true;

            // Real CPU attached: frames now route via the fabric, not loopback
            // (Reset() recomputes this the same way)
            _loopbackMode = false;

            // Replace a previous station AT THIS NUMBER only: a CPU attached at another
            // station number is another CPU and stays.
            RemoveNd5000StationAt(stationNumber);

            _nd5000Station = new OctobusND5000Station(stationNumber);
            _nd5000Station.AttachFabric(_fabric);
            _nd5000Station.AttachCpu(cpu);
            _fabric.RegisterStation(_nd5000Station);
            _nd5000Stations.Add(_nd5000Station);

#if DEBUG_DETAIL
            Log($"SAMSON CPU attached: {cpu.GetType().Name} at station {stationNumber} (decimal)");
#endif
        }

        /// <summary>
        /// Create and fabric-register an <see cref="OctobusND5000Station"/> for a MICROWORD
        /// <c>CpuND5000UC</c>, WITHOUT wiring a transport <see cref="IND500Cpu"/>. Returns the
        /// station so the caller can complete the attach with
        /// <c>station.AttachMicrocodeCpu(cpu, cpu.Memory)</c>.
        /// </summary>
        /// <param name="stationNumber">Octobus station for this CPU (56-62 decimal = 70-76 octal).</param>
        /// <returns>The created, fabric-registered station.</returns>
        /// <remarks>
        /// <para>
        /// This is the microword-CPU counterpart of <see cref="AttachCpu(IND500Cpu, byte)"/>. It
        /// does the SAME station creation and fabric registration, but omits the transport wiring
        /// <c>_nd500Cpu = cpu</c> / <c>station.AttachCpu(cpu)</c> - the microword CPU does not
        /// implement <see cref="IND500Cpu"/> and reaches memory through its own
        /// <c>IMicroMemory</c>. Sharing that memory with this station's MPM window is the caller's
        /// job (see <c>MpmBackedMicroMemory</c>).
        /// </para>
        /// <para>
        /// It sets <see cref="_microcodeCpuAttached"/> so the card is NOT treated as CPU-less
        /// (which would force loopback in <see cref="ProcessTransmitQueue"/> and on
        /// <see cref="Reset"/>), and flips the card out of loopback exactly as the functional path
        /// does.
        /// </para>
        /// </remarks>
        public OctobusND5000Station AttachMicrocodeStation(byte stationNumber)
        {
            _microcodeCpuAttached = true;
            _mudomDetected = true;

            // Microword CPU attached: frames route via the fabric, not loopback
            // (Reset() recomputes this the same way, now honouring _microcodeCpuAttached).
            _loopbackMode = false;

            // Replace a previous station AT THIS NUMBER only.
            RemoveNd5000StationAt(stationNumber);

            _nd5000Station = new OctobusND5000Station(stationNumber);
            _nd5000Stations.Add(_nd5000Station);
            _nd5000Station.AttachFabric(_fabric);
            // NOTE: deliberately NO _nd5000Station.AttachCpu(cpu) - that is the transport Port-B /
            // TagWritten wiring for an IND500Cpu, which AttachMicrocodeCpu also omits by design.
            _fabric.RegisterStation(_nd5000Station);

#if DEBUG_DETAIL
            Log($"SAMSON microword CPU station created at station {stationNumber} (decimal)");
#endif
            return _nd5000Station;
        }

        #endregion

        #region Real ACCP card (opt-in)

        // The real ND-324716 card, when one has been attached. Null in every existing setup:
        // the emulated command layer in OctobusND5000Station stays the default, and this
        // sits BESIDE it rather than replacing it. Ronny's call, 2026-08-04.
        private AccpOctobusStation? _accpStation;

        /// <summary>
        /// The real ACCP card on this bus, or null when only the emulated station is present.
        /// </summary>
        public AccpOctobusStation? AccpStation => _accpStation;

        /// <summary>
        /// MC68000 instructions to advance the real ACCP on each card tick.
        /// </summary>
        /// <remarks>
        /// Instructions, not clock cycles - that is what the ACCP machine's Run budget counts.
        /// Zero means the card does not advance at all. That is deliberately the default for a
        /// card attached without a budget: a stuck-looking card is easier to spot than a card
        /// silently eating host time. <see cref="AttachAccpCard"/> sets a real value.
        /// </remarks>
        public int AccpInstructionsPerClock { get; set; }

        /// <summary>
        /// Put a real ACCP on this bus and have <see cref="Clock"/> advance it.
        /// </summary>
        /// <param name="machine">
        /// The MC68000 machine running the real firmware.
        /// </param>
        /// <param name="stationNumber">
        /// The card's octobus station number.
        /// </param>
        /// <param name="instructionsPerClock">
        /// How far to advance the card on each tick.
        /// </param>
        /// <returns>
        /// The registered station.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="machine"/> is null.
        /// </exception>
        /// <remarks>
        /// <para><b>This does NOT displace the emulated station</b></para>
        /// The two occupy different station numbers and both stay registered. Nothing that
        /// relies on the emulated ACCP command layer changes behaviour by attaching this.
        /// <para><b>The card only lives while it is being run</b></para>
        /// Its firmware answers by transmitting some instructions after a frame arrives, so a
        /// card that is never advanced is indistinguishable from one that ignores commands.
        /// That is what <paramref name="instructionsPerClock"/> is for, and why
        /// <see cref="AccpOctobusStation.FramesDropped"/> is worth reading before blaming a
        /// protocol.
        /// </remarks>
        public AccpOctobusStation AttachAccpCard(
            RetroCore.Machines.Accp.AccpMachine machine,
            byte stationNumber,
            int instructionsPerClock)
        {
            if (machine == null)
            {
                throw new ArgumentNullException(nameof(machine));
            }

            if (_accpStation != null)
            {
                _fabric.UnregisterStation(_accpStation.StationNumber);
            }

            _accpStation = new AccpOctobusStation(machine, stationNumber);
            RegisterStation(_accpStation);   // also attaches the fabric
            AccpInstructionsPerClock = instructionsPerClock;

            return _accpStation;
        }

        #endregion

        #region Station Management

        /// <summary>
        /// Register a station on the octobus fabric.
        /// The station will receive frames addressed to its station number.
        /// </summary>
        /// <param name="station">Station implementation to register</param>
        public void RegisterStation(IOctobusStation station)
        {
            // Stations built on OctobusStationBase reply asynchronously through
            // the fabric (e.g. the OMD-0 Test Protocol responder) - attach it
            // here so a plain RegisterStation gives a fully talking station.
            if (station is OctobusStationBase stationBase)
                stationBase.AttachFabric(_fabric);

            _fabric.RegisterStation(station);
#if DEBUG_DETAIL
            Log($"Station {station.StationNumber} ({station.StationType}) registered on Octobus");
#endif
        }

        /// <summary>
        /// Unregister a station from the octobus fabric.
        /// </summary>
        /// <param name="stationNumber">Station number to unregister</param>
        /// <returns>True if station was found and removed</returns>
        public bool UnregisterStation(byte stationNumber)
        {
            bool removed = _fabric.UnregisterStation(stationNumber);
#if DEBUG_DETAIL
            if (removed)
                Log($"Station {stationNumber} unregistered from Octobus");
#endif
            return removed;
        }

        /// <summary>
        /// Check if a station is registered at the given number.
        /// </summary>
        public bool HasStation(byte stationNumber)
        {
            return _fabric.HasStation(stationNumber);
        }

        /// <summary>
        /// Get all registered station numbers.
        /// </summary>
        public IEnumerable<byte> GetRegisteredStations()
        {
            return _fabric.GetRegisteredStations();
        }

        /// <summary>
        /// Get the number of registered stations (including this card's own
        /// station-1 adapter).
        /// </summary>
        public int StationCount => _fabric.StationCount;

        /// <summary>
        /// Debug: Get station for testing.
        /// </summary>
        public IOctobusStation? GetStation(byte stationNumber)
        {
            return _fabric.GetStation(stationNumber);
        }

        /// <summary>
        /// Debug: Get parsed command info for testing.
        ///
        /// The word written to +5 (100405) is a 16-bit software-format octobus
        /// frame - the SAME layout the ND-5000 side sees in AOB/AIB:
        ///   Bit 15   = C (Control flag, NPL symbol CBIT)
        ///   Bit 14   = B (Broadcast flag)
        ///   Bits 13-8 = Destination station (6 bits)
        ///   Bit 7    = E (Emergency, NPL symbol EBIT)
        ///   Bits 6-0 = Command code / data
        ///
        /// NPL-VERIFIED (PH-P2-OPPSTART.NPL:3930-3932, via
        /// E:\Dev\Ronny\NDInsight\SINTRAN\Devices\Octobus\OCTOBUS-PROTOCOL-REFERENCE.md):
        ///   A SH 10 BONE CBIT BONE EBIT =: X    % 10 octal = shift left 8: station into bits 13-8
        ///   T:=100405; A \/ CMMACLE; *IOXT      % frame = C | E | station&lt;&lt;8 | CM-code
        ///
        /// NOTE ON THE OLD "TRACE-VERIFIED" TABLE: an earlier version of this file
        /// documented a conflicting layout (C=bit 9, B=bit 8, dest=bits 7-2) from a
        /// CONFIG trace. Those trace values were simply missing their two trailing
        /// octal zeros: 1404B is really 140400B = 0xC100 (C=1,B=1,dest=1),
        /// 1424B = 142400B (dest=5), 0450B = 045000B (B=1,dest=10), 0074B =
        /// 007400B (dest=15) - all exactly this format. The two sources agree.
        /// </summary>
        public (int destination, bool controlFlag, bool broadcastFlag, byte dataByte) ParseCommand(ushort value)
        {
            bool controlFlag = (value & (1 << 15)) != 0;
            bool broadcastFlag = (value & (1 << 14)) != 0;
            int destination = (value >> 8) & 0x3F;
            byte dataByte = (byte)(value & 0xFF);
            return (destination, controlFlag, broadcastFlag, dataByte);
        }

        /// <summary>
        /// Debug: Get loopback mode state.
        /// </summary>
        public bool IsLoopbackEnabled => _loopbackMode;

        #endregion

        #region Interrupt Handling

        /// <summary>
        /// Override IDENT to return the appropriate controller ident code.
        /// The Octobus has two ident codes: input controller (base IdentCode)
        /// and output controller (IdentCode2). Input controller has priority.
        ///
        /// IDENT is a ONE-SHOT acknowledge: it clears BOTH the interrupt request
        /// flip-flop AND the InterruptEnable bit of the acknowledged controller;
        /// software must re-enable to get the next interrupt. TPE OCTOBUS B00
        /// test 2 proved this (run 3, 2026-07-16): with the enable kept, pattern
        /// iterations after the first interrupted again and TPE reported
        /// "Not enabled for Octobus interrupt / Octobus interrupt detected" -
        /// TPE expects the controller to be self-disarmed after its IDENT and
        /// polls the remaining patterns. (Same ack semantics as NDBusEthernetII.)
        /// Combined with the EVENT-latched FFs (run 2 evidence: enable with idle
        /// RFT must not fire), this is the full verified interrupt model.
        /// </summary>
        internal override ushort IDENT(ushort level)
        {
            ushort activeIdent = 0;

            // Return if interrupt bit is not set
            if ((InterruptBits & 1 << level) == 0) return 0;

            // Which controller is requesting? (FF latched by event, gated by enable)
            bool inputInterruptPending = _inputIrqPending && (_inputStatus & ReceiveStatusBits.InterruptEnable) != 0;
            bool outputInterruptPending = _outputIrqPending && (_outputStatus & TransmitStatusBits.InterruptEnable) != 0;

            // Input controller has priority
            if (inputInterruptPending)
            {
                // One-shot acknowledge: clear request FF AND enable (re-arm required)
                _inputIrqPending = false;
                _inputStatus &= ~ReceiveStatusBits.InterruptEnable;
                InputIrqDelivered++;       // diagnostic only - standoff section 157
                activeIdent = IdentCode;   // 40 for interface 0
#if DEBUG_DETAIL
                Log($"IDENT on level {level} - {Numeric.Num2Str(activeIdent)} (Input request FF + enable cleared, one-shot)");
#endif
            }
            else if (outputInterruptPending)
            {
                // One-shot acknowledge: clear request FF AND enable (re-arm required)
                _outputIrqPending = false;
                _outputStatus &= ~TransmitStatusBits.InterruptEnable;
                activeIdent = IdentCode2;  // 41 for interface 0
#if DEBUG_DETAIL
                Log($"IDENT on level {level} - {Numeric.Num2Str(activeIdent)} (Output request FF + enable cleared, one-shot)");
#endif
            }

            // Update interrupt line after clearing the request flip-flop
            UpdateInterruptState();

            return activeIdent;
        }

        /// <summary>
        /// Recompute the interrupt line.
        ///
        /// EVENT-TRIGGERED LOGIC: line = request-FF AND InterruptEnable (per
        /// controller). The FFs are set by RaiseInputEvent/RaiseOutputEvent at
        /// the moment a word arrives / a transfer completes, and cleared by
        /// IDENT. RFT is a STATUS bit, deliberately NOT part of the line logic -
        /// idle-ready must not interrupt (TPE tests 1/2/4).
        /// </summary>
        private void UpdateInterruptState()
        {
            // Input (Receive) interrupt: event FF AND InterruptEnabled
            bool inputActive = _inputIrqPending &&
                               ((_inputStatus & ReceiveStatusBits.InterruptEnable) != 0);

            // Output (Transmit) interrupt: event FF AND InterruptEnabled
            bool outputActive = _outputIrqPending &&
                                ((_outputStatus & TransmitStatusBits.InterruptEnable) != 0) &&
                                ((_outputStatus & TransmitStatusBits.Busy) == 0);


            bool shouldInterrupt = inputActive || outputActive;

            SetInterruptBit(shouldInterrupt);

#if DEBUG_DETAIL
            if (shouldInterrupt)
            {
                string source = "";
                if (inputActive) source += "[Input]";
                if (outputActive) source += (source.Length > 0 ? " " : "") + "[Output]";
                Log($"Interrupt active on level 13, source {source}");
            }
#endif
        }

        /// <summary>
        /// EVENT: a word arrived at the input controller (FIFO enqueue, message
        /// from the ND-5000, or external signal). Latches the input request FF;
        /// the line fires if the input interrupt is enabled.
        /// </summary>
        private void RaiseInputEvent()
        {
            // Diagnostic counters only - no effect on emulation. See standoff section 157.
            InputIrqRaises++;
            if ((_inputStatus & ReceiveStatusBits.InterruptEnable) == 0)
            {
                InputIrqRaisedWhileDisabled++;
            }

            _inputIrqPending = true;
            UpdateInterruptState();
        }

        /// <summary>
        /// EVENT: the output controller completed a transfer (frame sent on the
        /// bus / command processed). Latches the output request FF; the line
        /// fires if the output interrupt is enabled.
        /// </summary>
        private void RaiseOutputEvent()
        {
            _outputIrqPending = true;
            UpdateInterruptState();
        }

        /// <summary>
        /// Update receive FIFO status bits based on FIFO state
        /// - FifoNotFull (bit 2): SET when FIFO has space, CLEAR when full
        /// - ReadyForTransfer (bit 3): Set when FIFO has data available
        ///
        /// Also releases output back-pressure when FIFO has space again (loopback mode).
        /// </summary>
        private void UpdateReceiveFifoStatus()
        {
            // Update FifoNotFull based on FIFO count
            // Bit 2 has INVERTED logic: SET = has space, CLEAR = full
            if (_receiveFifo.Count >= ReceiveFifoMaxSize)
            {
                // FIFO is full - CLEAR the bit (no space available)
                _inputStatus &= ~ReceiveStatusBits.FifoNotFull;
            }
            else
            {
                // FIFO has space - SET the bit
                _inputStatus |= ReceiveStatusBits.FifoNotFull;

                // In loopback mode, release output back-pressure when FIFO has space
                // Back-pressure sets Busy and clears ReadyForTransfer to block output
                if (_loopbackMode && (_outputStatus & TransmitStatusBits.Busy) != 0)
                {
                    _outputStatus &= ~TransmitStatusBits.Busy;
                    _outputStatus |= TransmitStatusBits.ReadyForTransfer;

                    // The blocked transfer has now completed - that is an EVENT
                    _outputIrqPending = true;
                }
            }

            // Update ReadyForTransfer based on whether FIFO has data
            if (_receiveFifo.Count > 0)
            {
                _inputStatus |= ReceiveStatusBits.ReadyForTransfer;
            }
            else
            {
                _inputStatus &= ~ReceiveStatusBits.ReadyForTransfer;
            }

            // Update interrupt state based on new status
            UpdateInterruptState();
        }

        #endregion

        #region IOX Read

        /// <summary>
        /// Read from Octobus interface register
        /// </summary>
        /// <param name="address">Register offset (0-7)</param>
        /// <returns>Register value</returns>
        public override ushort Read(int address)
        {
            if (address < 0 || address > 7)
            {
#if DEBUG_DETAIL
                Log($"Read: Invalid register offset {address}");
#endif
                return 0;
            }

            Register reg = (Register)address;
            ushort value = 0;
            bool isOutputController = address >= OutputControllerOffset;
            string strRegisterDescription = "";

            switch (reg)
            {
                // INPUT CONTROLLER READ REGISTERS (even addresses)
                case Register.InputReadData:
                    // +0 (100400) - Read received data from FIFO
                    // Reading pops data from the receive FIFO
                    if (_receiveFifo.Count > 0)
                    {
                        value = _receiveFifo.Dequeue();
                        _inputDataRegister = value;

                        // Update FIFO status bits after read
                        UpdateReceiveFifoStatus();

                        // The freed FIFO slot lets a busy-retried frame land
                        // (models the sender's hardware retry after Ack=10)
                        PumpBusyRetryQueue();

                        // LEVEL-SENSITIVE input interrupt: as long as the receive
                        // FIFO still holds unread data, the input controller keeps
                        // requesting the level-13 interrupt. Re-latch the request FF
                        // here so a driver that reads ONE frame per interrupt (TPE's
                        // octobus receive ISR) is re-entered for the next frame and
                        // drains the whole multibyte reply. Without this, a burst of
                        // reply frames that all arrive before the CPU services the
                        // interrupt collapses onto the single latched FF (IDENT
                        // clears it once), so only the first frame is ever read and
                        // the reply is lost -> "No answer from Octobus station 10"
                        // (TPE OCTOBUS B00 test 4/5). This is timing-robust: it does
                        // not depend on how the frame arrivals are spaced in time.
                        if (_receiveFifo.Count > 0)
                            RaiseInputEvent();
                    }
                    else
                    {
                        // FIFO empty - return last value read (or 0)
                        value = (ushort)(_inputDataRegister & 0xFFFF);
                    }
                    break;

                case Register.InputReadStatus:
                    // +2 (100402) - Read input status
                    // CRITICAL: Used by OCSTART for presence detection (T:=HDEV+2)
                    // If interface present, IOX succeeds (A=0)
                    value = (ushort)_inputStatus;

                    // Bits 13:8 are the card's OWN station number - a STATIC hardware
                    // thumbwheel readback (PCB 3096 TH3/TH4), NOT the source of a
                    // received frame. Byte-verified from the TPE OCTOBUS B00 carve
                    // [CARVE-ANSWER-OCTOBUS-STATION-NUMBER-2026-07-18 Q1/Q3, ram:d704
                    // = read +2, AND 0x3F00, SHR 8]: TPE reads its own station here
                    // (stored to ctx[6], printed as LIST-HARDWARE-CONFIGURATION
                    // "STATION NO."), requires the field correct right after an input
                    // master-clear with the FIFO EMPTY (the Clear-Device check
                    // demands +2 == station<<8 | speed<<4 | 0x04), and cross-checks
                    // it against the SOURCE station of a self-loopback frame (which
                    // lives in +0's bits 13:8, not here). So force the own station
                    // statically, frame-independent. The per-frame source lives in
                    // the +0 data word.
                    value = (ushort)((value & ~0x3F00) | ((_stationAddress & 0x3F) << 8));

                    strRegisterDescription = ((ReceiveStatusBits)value).ToString();
                    break;

                // OUTPUT CONTROLLER READ REGISTERS (even addresses)
                case Register.OutputReadData:
                    // +4 (100404) - Read output data
                    value = (ushort)(_outputDataRegister & 0xFFFF);
                    break;

                case Register.OutputReadStatus:
                    // +6 (100406) - Read output status
                    // CRITICAL: Used by CH5CPUPRESENT for SAMSON detection
                    // Bit 3 = ReadyForTransfer (wait in loop: WHILE A NBIT 3)
                    // A read is just a read - does not change state
                    value = (ushort)_outputStatus;
                    strRegisterDescription = _outputStatus.ToString();
                    break;
            }

#if DEBUG_DETAIL
            string controller = isOutputController ? "Output" : "Input";
            Log($"Read [{reg}] ({controller}) = {Numeric.Num2Str(value)} {strRegisterDescription}");
#endif

            return value;
        }

        #endregion

        #region IOX Write

        /// <summary>
        /// Write to Octobus interface register
        /// </summary>
        /// <param name="address">Register offset (0-7)</param>
        /// <param name="value">Value to write</param>
        public override void Write(int address, ushort value)
        {
            if (address < 0 || address > 7)
            {
#if DEBUG_DETAIL
                Log($"Write: Invalid register offset {address}");
#endif
                return;
            }

            Register reg = (Register)address;
            bool isOutputController = address >= OutputControllerOffset;
            string writeTxt;
            string writeDetail = "";

#if DEBUG_DETAIL
            string controller = isOutputController ? "Output" : "Input";
            writeTxt = $"Write [{reg}] ({controller}) = {Numeric.Num2Str(value)}";
#endif

            switch (reg)
            {
                // INPUT CONTROLLER WRITE REGISTERS (odd addresses)
                case Register.InputWriteData:
                    // +1 (100401) - Write data to input controller
                    _inputDataRegister = (_inputDataRegister & 0xFFFF0000) | value;
                    break;

                case Register.InputWriteControl:
                    // +3 (100403) - Write control register (DCONT)
                    // OCSTART: T:=HDEV+DCONT; 20; *IOXT (clear interface with value 020 octal)
                    _inputControl = (ControlWordBits)value;
                    writeDetail = _inputControl.ToString();

                    ProcessControlChange(_inputControl, isInput: true);
                    break;

                // OUTPUT CONTROLLER WRITE REGISTERS (odd addresses)
                case Register.OutputWriteCommand:
                    // +5 (100405) - Write command (CMMACLE, CMACONT)
                    // CH5CPUPRESENT: T:=100405; A\/CMMACLE; *IOXT
                    ProcessCommand(value, isInput: false);
                    break;

                case Register.OutputWriteControl:
                    // +7 (100407) - Write control register for output controller
                    // This is DCONT (+3) relative to output controller base (100404)
                    // Same as InputWriteControl but for output side
                    // Handles: InterruptEnable, Reset, MasterClear, etc.
                    // Does NOT trigger data transmission - that's done via +5 (OutputWriteCommand)
                    _outputControl = (ControlWordBits)value;
                    writeDetail = _outputControl.ToString();

                    // Process control bits (interrupt enable, reset, etc.) for OUTPUT
                    ProcessControlChange(_outputControl, isInput: false);
                    break;
            }

#if DEBUG_DETAIL
            Log($"{writeTxt} {writeDetail}");
#endif
        }

        #endregion

        #region Command Processing

        /// <summary>
        /// Process control register change
        /// </summary>
        private void ProcessControlChange(ControlWordBits control, bool isInput)
        {
            // Handle reset
            if ((control & ControlWordBits.Reset) != 0)
            {
                if (isInput)
                {
                    _inputStatus = ReceiveStatusBits.FifoNotFull;  // Bit 2 SET after reset (hardware behavior)
                    _inputDataRegister = 0;
                    _receiveQueue.Clear();
                    _receiveFifo.Clear();
                    _busyRetryQueue.Clear();    // parked retry frames die with the reset
                    _inboundDelay.Clear(); _inboundTicksToNext = 0; // latency-queued frames too
                    _inputIrqPending = false;   // reset drops any latched request
                }
                else
                {
                    _outputStatus = TransmitStatusBits.ReadyForTransfer;
                    _outputDataRegister = 0;
                    _transmitQueue.Clear();
                    _outputIrqPending = false;  // reset drops any latched request
                }

                UpdateInterruptState(); // Clear any pending interrupt in this channel

#if DEBUG_DETAIL
                Log($"{(isInput ? "Input" : "Output")} controller reset");
#endif
            }

            // Handle test mode - enable loopback
            if ((control & ControlWordBits.TestMode) != 0)
            {
                _loopbackMode = true;
#if DEBUG_DETAIL
                Log("Test mode enabled - loopback active");
#endif
            }

            // Handle interrupt enable
            // Writing with bit 0 SET enables interrupts.
            // Writing with bit 0 CLEAR disables interrupts.
            if ((control & ControlWordBits.InterruptEnable) != 0)
            {
                if (isInput)
                {
                    _inputStatus |= ReceiveStatusBits.InterruptEnable;
                }
                else
                {
                    _outputStatus |= TransmitStatusBits.InterruptEnable;
                }
#if DEBUG_DETAIL
                Log($"{(isInput ? "Input" : "Output")} interrupt enabled");
#endif
            }
            else
            {
                // Clear interrupt enable when bit 0 is not set
                if (isInput)
                {
                    _inputStatus &= ~ReceiveStatusBits.InterruptEnable;
                }
                else
                {
                    _outputStatus &= ~TransmitStatusBits.InterruptEnable;
                }
            }
            // Always update interrupt state after control change
            UpdateInterruptState();

            // Handle master clear (CMMACLE) - clears the specific controller, not both
            // OCSTART writes 20 (octal) to BOTH +3 and +7 to clear each controller
            // The ND-500 CPU reset is done via command at +5, not control registers
            if ((control & ControlWordBits.MasterClear) != 0)
            {
                if (isInput)
                {
                    _inputStatus = ReceiveStatusBits.FifoNotFull;  // Bit 2 SET after MasterClear (hardware behavior)
                    _inputDataRegister = 0;
                    _receiveQueue.Clear();
                    _receiveFifo.Clear();
                    _busyRetryQueue.Clear();    // parked retry frames die with the master clear
                    _inboundDelay.Clear(); _inboundTicksToNext = 0; // latency-queued frames too
                    _inputIrqPending = false;   // master clear drops any latched request
#if DEBUG_DETAIL
                    Log("Input controller cleared (MasterClear)");
#endif
                }
                else
                {
                    _outputStatus = TransmitStatusBits.ReadyForTransfer;
                    _outputDataRegister = 0;
                    _transmitQueue.Clear();
                    _outputIrqPending = false;  // master clear drops any latched request
#if DEBUG_DETAIL
                    Log("Output controller cleared (MasterClear)");
#endif
                }
                UpdateInterruptState();
            }

            // Handle continue ACCP (control-register bit 5).
            // NOTE: the NPL-verified CMACONT is an octobus FRAME sent via +5
            // (emergency code 242B), not a control-register bit. This bit is kept
            // for backward compatibility but its hardware existence is UNVERIFIED.
            if ((control & ControlWordBits.ContinueACCP) != 0)
            {
                _mudomDetected = true;
                // Leaving the idle loop = "continue ACCP"
                for (int i = 0; i < _nd5000Stations.Count; i++)
                    _nd5000Stations[i].ContinueAccp();
            }
        }

        /// <summary>
        /// Process a word written to OutputWriteCommand (+5 / 100405).
        ///
        /// The word IS a complete 16-bit software-format octobus frame
        /// (NPL-verified, PH-P2-OPPSTART.NPL:3929-3932 - see the transmit word
        /// format block at the top of this class):
        ///   Bit 15    = C (Control)           Bit 7 = E (Emergency)
        ///   Bit 14    = B (Broadcast)         Bit 6 = K (Kick)
        ///   Bits 13-8 = Destination station   Bit 5 = M (Multibyte) / Bit 4 = S
        ///   Bits 6-0 / 3-0 = CM* command code, kick/ident/OMD number, or data
        ///
        /// There are NO separate "register-level command codes" at +5: SINTRAN's
        /// CMMACLE/CMACONT are ordinary emergency frames (C=1, E=1, code 041B/042B)
        /// addressed to the SAMSON station. The old OctobusCommand switch that
        /// matched value &amp; 0xFF00 against invented power-of-two codes was dead
        /// code (the mask could never match low-byte CM* codes) and has been
        /// removed - see the DEBUNK note on OctobusCommandCode.
        /// </summary>
        private void ProcessCommand(ushort value, bool isInput)
        {
            // CRITICAL: Store the raw value FIRST before any parsing
            // This ensures loopback echoes the exact data written (for test programs)
            _outputDataRegister = (_outputDataRegister & 0xFFFF0000) | value;

#if DEBUG_DETAIL
            var (dbgDest, dbgC, dbgB, dbgData) = ParseCommand(value);
            Log($"Processing frame: value={Numeric.Num2Str(value)}, dest={dbgDest}, C={dbgC}, B={dbgB}, info=0x{dbgData:X2}");
#endif

            // Route the frame onto the octobus (registered station via the fabric,
            // or loopback echo when no station answers)
            ProcessTransmitFrame(value);

            // Signal command completion. Input RFT is NOT forced here: RFT is
            // FIFO status only (data available), verified by the TPE OCTOBUS
            // B00 interrupt-model runs. The earlier unconditional
            // "_inputStatus |= ReadyForTransfer" (CONFIG-era hack) made
            // receivers read stale input data after a transmit that produced
            // no reply - sync RFT to the actual FIFO state instead.
            UpdateReceiveFifoStatus();

            // Set source station in receive status register bits 8-13 (our own station)
            // Only set if not already set by a registered station response
            if ((((int)_inputStatus >> 8) & 0x3F) == 0)
            {
                _inputStatus &= ~ReceiveStatusBits.ReceiveStationMask;
                _inputStatus |= (ReceiveStatusBits)((_stationAddress & 0x3F) << 8);
            }

            // Echo command value as response data (only if not set by station response)
            if (_inputDataRegister == 0)
            {
                _inputDataRegister = value;
            }

            // Output controller: command sent OK, ReadyForTransfer (bit 3 required by CONFIG)
            // Source: PH-P2-OPPSTART.NPL line 90 - "WHILE A NBIT 3" waits for bit 3 at 100406
            //
            // EVENT-triggered interrupts: completing the transfer is the output
            // event (RaiseOutputEvent latches the request FF; the line fires if
            // the output interrupt is enabled). Guard on Busy: if the loopback
            // path applied FIFO-full back-pressure, the transfer has NOT
            // completed yet - the event fires later when the FIFO drains.
            if ((_outputStatus & TransmitStatusBits.Busy) == 0)
            {
                _outputStatus |= TransmitStatusBits.ReadyForTransfer;
                RaiseOutputEvent();
            }

#if DEBUG_DETAIL
            Log($"Command complete - ReadyForTransfer set, data={Numeric.Num2Str(value)}");
#endif
        }

        /// <summary>
        /// Route one outbound 16-bit octobus frame from the ND-100 onto the bus.
        ///
        /// The frame goes to the octobus fabric unmodified - the fabric rewrites
        /// the station field from destination to source on delivery, exactly like
        /// the real bus. When no station is registered at the destination, the
        /// legacy loopback path echoes the raw written value back to the input
        /// controller (used by the TPE/CONFIG test programs).
        ///
        /// NOTE: the old version of this method rebuilt the frame from
        /// separately-parsed header fields and dropped the E/K/M/S bits of
        /// control frames in the process (a side effect of the debunked
        /// "header word" format). The raw value IS the frame; nothing to rebuild.
        /// </summary>
        /// <returns>True if a registered station handled the frame (response already set)</returns>

        /// <summary>Total frames the ND-100 has transmitted through this card. Diagnostic observable.</summary>
        public int TxFrameCount;

        /// <summary>How many of those were KICK frames (C=1, K=1). Diagnostic observable.</summary>
        public int TxKickCount;

        /// <summary>The last kick frame transmitted, raw. 0 = none seen.</summary>
        public ushort TxLastKickFrame;

        /// <summary>Destination station of the last kick frame transmitted. -1 = none seen.</summary>
        public int TxLastKickDest = -1;

        /// <summary>
        /// Which routing branch the last transmitted kick took: "selfloop" (dest 0 or our own
        /// station), "fabric" (a station IS registered at the destination), or
        /// "NO-STATION-loopback" (nothing registered there, so the frame is only echoed back
        /// to our own input controller and the intended station never sees it).
        /// </summary>
        public string TxLastKickRoute = "(none)";

        private bool ProcessTransmitFrame(ushort txFrame)
        {
            int destination = (txFrame >> 8) & 0x3F;

            // DIAGNOSTIC TALLY of every frame the ND-100 transmits, split by whether it
            // is a kick and where it is aimed. Added 2026-07-30: the ND-5000 station
            // reported ZERO kicks received across a whole live SINTRAN boot (not just
            // kick 3 - kick 1 too), while ACCP multibyte traffic on the same station
            // worked. That leaves two possibilities - SINTRAN never emits a kick frame,
            // or it emits one aimed somewhere we do not deliver - and a Log() cannot
            // tell them apart from a test. These counters can.
            TxFrameCount++;
            if ((txFrame & (ushort)OctobusFrameBits.C_Control) != 0
                && (txFrame & (ushort)OctobusFrameBits.K_Kick) != 0)
            {
                TxKickCount++;
                TxLastKickFrame = txFrame;
                TxLastKickDest = destination;
                // Which routing branch does the kick take? The three outcomes below are
                // mutually exclusive and between them they explain any lost kick.
                TxLastKickRoute =
                    (destination == 0 || destination == _stationAddress) ? "selfloop"
                    : _fabric.GetStation((byte)destination) != null ? "fabric"
                    : "NO-STATION-loopback";
            }

#if DEBUG_DETAIL
            Log($"Transmit frame: 0x{txFrame:X4} dest={destination}");
#endif

            // Each transmit starts with a clean acknowledge state: the Error and
            // NotPresent bits report the ACK RESULT of the LAST transfer only.
            // [INFERENCE] TPE test 4 / LIST-HARDWARE-CONFIGURATION probe every
            // station 1-62 with unicast emergency frames and must be able to
            // read the timeout (Ack=00) result from the output status - exact
            // bit assignment (Error bit 4 / NotPresent bit 6) is inferred from
            // the TransmitStatusBits decode, not documented; TPE is the judge.
            _outputStatus &= ~(TransmitStatusBits.Error | TransmitStatusBits.NotPresent);

            // A frame addressed to dest 0 (the self-test loop) or to the card's OWN
            // station is a LOCAL hardware loopback: the sender's own input side
            // receives it (RFT in +2, frame in +0 with our station stamped as the
            // source). TPE's LIST-HARDWARE-CONFIGURATION self-send cross-check uses
            // dest 0; TPE test 1 uses dest = own station (carve Q4, ram:c1f2 /
            // ram:c1a3). Both are polled with a ~100-iteration window, so immediate
            // delivery is the simplest valid model. This MUST precede the fabric
            // lookup - our own adapter is registered on the fabric at _stationAddress,
            // and routing a self-send through the latency-delayed fabric would arrive
            // during the output-interrupt service instead of consistently.
            if (destination == 0 || destination == _stationAddress)
            {
                OctobusMessage selfMsg = new OctobusMessage
                {
                    DestinationStation = (byte)destination,
                    SourceStation = (byte)_stationAddress,
                    MessageType = (byte)((txFrame >> 8) & 0xC0),
                    Data = (byte)(txFrame & 0xFF)
                };
                _transmitQueue.Enqueue(selfMsg);
                ProcessTransmitQueue(); // immediate echo, source station stamped into +0
                return false;
            }

            // Send through the octobus fabric. The fabric handles unicast routing,
            // broadcast delivery and the dest -> source field rewrite.
            IOctobusStation? station = _fabric.GetStation((byte)destination);
            if (station != null)
            {
                ushort[]? responses = _fabric.SendFrame((byte)_stationAddress, txFrame);

                if (responses != null && responses.Length > 0)
                {
                    // Queue response frames to receive FIFO
                    // FIFO stores the data portion; source station goes to the status register
                    for (int i = 0; i < responses.Length; i++)
                    {
                        if (_receiveFifo.Count < ReceiveFifoMaxSize)
                        {
                            // Store just the data portion (bits 7-0) in FIFO
                            // The source station is available in the status register
                            _receiveFifo.Enqueue((ushort)(responses[i] & 0xFF));
                        }
                    }

                    // Update input data register with data portion of first response
                    // The response frame format is:
                    //   Bit 15 = C, Bit 14 = B, Bits 13-8 = Source, Bits 7-0 = Data
                    // We extract only the data field (bits 7-0)
                    _inputDataRegister = (ushort)(responses[0] & 0xFF);

                    // Set source station in status from the responding station
                    // We can also extract it from the frame: (responses[0] >> 8) & 0x3F
                    // But using station.StationNumber is more direct
                    _inputStatus &= ~ReceiveStatusBits.ReceiveStationMask;
                    _inputStatus |= (ReceiveStatusBits)((station.StationNumber & 0x3F) << 8);

#if DEBUG_DETAIL
                    Log($"Station {station.StationNumber} responded with {responses.Length} frame(s), first=0x{responses[0]:X4}");
#endif

                    UpdateReceiveFifoStatus();

                    // EVENT: response word(s) arrived at the input controller
                    RaiseInputEvent();
                }
                else
                {
#if DEBUG_DETAIL
                    Log($"Station {destination} acknowledged but no response data");
#endif
                }

                // Station handled the message - don't let caller overwrite response
                return true;
            }
            else
            {
#if DEBUG_DETAIL
                Log($"No station registered at {destination} - timeout (Ack=00), no echo, NotPresent+Error set");
#endif
                // No station = no response (Ack=00 timeout after 15 hardware
                // retries). The transfer attempt itself still completes (output
                // RFT/event via ProcessCommand), but nothing arrives at the
                // input controller, and the output status reports the failed
                // acknowledge so discovery can tell absent stations apart.
                _outputStatus |= TransmitStatusBits.Error | TransmitStatusBits.NotPresent;
                return false;
            }
        }

        #endregion

        #region Message Handling

        /// <summary>
        /// Queue message for transmission to SAMSON CPU
        /// When data is written to OutputWriteCommand (+5), ReadyForTransfer (bit 3) should CLEAR
        /// and Busy (bit 7) should SET to indicate transmission in progress.
        ///
        /// In loopback mode (test mode or no CPU attached), data is echoed to input controller.
        /// </summary>
        private void QueueTransmitMessage()
        {
            // Set Busy and clear ReadyForTransfer during transmission
            _outputStatus |= TransmitStatusBits.Busy;
            _outputStatus &= ~TransmitStatusBits.ReadyForTransfer;

#if DEBUG_DETAIL
            Log($"Transmit data: 0x{_outputDataRegister:X4}");
#endif

            // In a real system, the message would be sent on the Octobus
            // For emulation, we process it immediately (loopback or forward to CPU)
            ProcessTransmitQueue();
        }

        /// <summary>
        /// Process transmit queue (send messages to SAMSON)
        /// After transmission, Busy is cleared but ReadyForTransfer is NOT set here -
        /// it will be set on next status read.
        /// This simulates the hardware timing where transmission takes time.
        ///
        /// LOOPBACK MODE: When no CPU is attached or loopback is enabled,
        /// transmitted data is echoed to the input controller for test programs.
        ///
        /// EVENT-BASED INTERRUPTS:
        /// - TRANSMIT interrupt fires when transmission completes (if OUTPUT interrupt enabled)
        /// - RECEIVE interrupt fires when data arrives at input (if INPUT interrupt enabled)
        /// </summary>
        private void ProcessTransmitQueue()
        {
            // Loopback mode: echo data to input when no CPU attached or loopback enabled
            // This is used by test programs to verify the interface. A microword CpuND5000UC
            // (attached via AttachMicrocodeStation) counts as a CPU even though it is not in
            // _nd500Cpu, so it must NOT fall into loopback.
            if (_loopbackMode || (_nd500Cpu == null && !_microcodeCpuAttached))
            {
                // For loopback, the source station is our own station (the sender)
                // Set source station in receive status register bits 8-13
                // Clear existing station bits and set new value
                _inputStatus &= ~(ReceiveStatusBits.ReceiveStationMask);
                _inputStatus |= (ReceiveStatusBits)((_stationAddress & 0x3F) << 8);

                // The RECEIVED (looped-back) frame carries the SOURCE station in
                // bits 13:8 - hardware stamps the sender's own station number onto
                // every received frame (manual ch.3.2; carve Q2 step 10 decodes +0
                // bits 13:8 as the source and compares it to the +2 own-station
                // field). For a self-loopback the source is THIS card =
                // _stationAddress. Insert it into bits 13:8; keep C/B (15,14) and the
                // information byte (7:0) so TPE's pattern echo (test 2) still sees
                // its data. TPE's self-send cross-check requires this +0 source to
                // equal the static +2 own-station field (both = _stationAddress).
                ushort rawValue = (ushort)(_outputDataRegister & 0xFFFF);
                ushort dataValue = (ushort)((rawValue & 0xC0FF) | ((_stationAddress & 0x3F) << 8));
                if (_receiveFifo.Count < ReceiveFifoMaxSize)
                {
                    _receiveFifo.Enqueue(dataValue);
                    _inputDataRegister = dataValue;  // Also update register for compatibility
                }
                else
                {
                    // FIFO full - back-pressure: keep output BUSY, don't complete transfer
                    // This signals to the test that the FIFO is full
                    // The output ReadyForTransfer will NOT be set below
                    _outputStatus |= TransmitStatusBits.Busy;
                    _outputStatus &= ~TransmitStatusBits.ReadyForTransfer;
#if DEBUG_DETAIL
                    Log($"LOOPBACK: FIFO FULL - back-pressure, output blocked");
#endif
                    UpdateReceiveFifoStatus();
                    UpdateInterruptState();
                    return; // Don't complete the transfer
                }

                // Update FIFO status bits
                UpdateReceiveFifoStatus();

                // EVENT: the echoed word arrived at the input controller
                RaiseInputEvent();

#if DEBUG_DETAIL
                Log($"LOOPBACK: Data 0x{_outputDataRegister:X4} echoed to input FIFO, count={_receiveFifo.Count}, station={_stationAddress}");
#endif
            }
            else if (_nd500Cpu != null)
            {
                // Process queued messages for attached SAMSON CPU
                while (_transmitQueue.Count > 0)
                {
                    OctobusMessage msg = _transmitQueue.Dequeue();
                    // Send to attached SAMSON CPU - actual CPU communication
                }
            }

            // Clear transmit queue
            _transmitQueue.Clear();

            // Clear Busy and set ReadyForTransfer - transmission complete
            _outputStatus &= ~TransmitStatusBits.Busy;
            _outputStatus |= TransmitStatusBits.ReadyForTransfer;

            // EVENT: the transfer completed
            RaiseOutputEvent();
        }

        /// <summary>
        /// Receive message from SAMSON CPU
        /// Called when SAMSON sends a message to ND-100
        /// </summary>
        public void ReceiveMessage(OctobusMessage msg)
        {
            _receiveQueue.Enqueue(msg);

            // Set ReadyForTransfer to indicate data available
            _inputStatus |= ReceiveStatusBits.ReadyForTransfer;

#if DEBUG_DETAIL
            Log($"Message received: Src={msg.SourceStation}, Type={msg.MessageType}");
#endif

            // EVENT: a message arrived at the input controller
            RaiseInputEvent();
        }

        /// <summary>
        /// Signal that a message has been received (sets RFT, may trigger interrupt)
        /// External interface for SAMSON CPU emulator to notify message arrival
        /// </summary>
        public void SignalMessageReceived()
        {
            _inputStatus |= ReceiveStatusBits.ReadyForTransfer;
            RaiseInputEvent();
        }

        /// <summary>
        /// Signal that output buffer is ready (sets RFT, may trigger interrupt)
        /// </summary>
        public void SignalOutputReady()
        {
            _outputStatus |= TransmitStatusBits.ReadyForTransfer;
            RaiseOutputEvent();
        }

        #endregion

        #region Reset

        /// <summary>
        /// Reset the Octobus interface to initial state
        /// </summary>
        public override void Reset()
        {
            // Reset input controller (Receive)
            _inputStatus = ReceiveStatusBits.FifoNotFull;  // Bit 2 SET after reset (hardware behavior)
            _inputControl = ControlWordBits.None;
            _inputDataRegister = 0;

            // Reset output controller (Transmit)
            // ReadyForTransfer (bit 3) SET, Busy (bit 7) CLEAR, NotPresent (bit 6) CLEAR
            _outputStatus = TransmitStatusBits.ReadyForTransfer;
            _outputControl = ControlWordBits.None;
            _outputDataRegister = 0;

            // Enable loopback mode by default for test programs when no CPU attached. A microword
            // CpuND5000UC attached via AttachMicrocodeStation is a CPU too (it is not in _nd500Cpu),
            // so keep the card OUT of loopback when one is present.
            _loopbackMode = (_nd500Cpu == null && !_microcodeCpuAttached);

            // Clear queues
            _receiveQueue.Clear();
            _transmitQueue.Clear();
            _receiveFifo.Clear();
            _busyRetryQueue.Clear();
            _inboundDelay.Clear(); _inboundTicksToNext = 0; // latency-queued frames too

            // Clear latched interrupt requests
            _inputIrqPending = false;
            _outputIrqPending = false;

            // Reset station address to our fixed octobus station (1 = ND-120 CPU).
            // Station registrations on the fabric survive a controller reset -
            // the bus does not forget its stations when one card clears itself.
            _stationAddress = ND100StationNumber;

            // Clear interrupt
            SetInterruptBit(false);

#if DEBUG_DETAIL
            Log("RESET");
#endif
        }

        #endregion

        #region Shared Memory

        /// <summary>
        /// Get shared memory interface for 5MPM access
        /// </summary>
        public NDSharedMemory SharedMemory => _sharedMemory ??= new NDSharedMemory();

        /// <summary>
        /// Initialize device RAM for shared memory region
        /// </summary>
        /// <param name="startAddress">Physical start address</param>
        /// <param name="size">Size in bytes</param>
        public void InitializeSharedMemory(uint startAddress, uint size)
        {
            _deviceRam = new RAM(startAddress, size, $"Octobus_SharedRAM_{MemoryName}");

            // Classify this window as MPM-5 (KMPM5 = 0x04), exactly as the ND500 3022
            // (NDBusND500IF) does for its DeviceRAM. GetMemoryTypeCode returns this RAM's
            // MemoryType, which SINTRAN's LOCAL-vs-MPM5 probe (OPPSTART/MPM4MAP) and the
            // TPE hardware-config memory map use to recognise the octobus 5MPM as shared
            // (multiport) memory rather than local RAM. Without this the ND-5000 5MPM does
            // not show up as shared memory in the configuration.
            _deviceRam.MemoryType = 0x04; // KMPM5 - MPM5 memory (octobus / ND-5000)
            base.DeviceRAM = _deviceRam;

#if DEBUG_DETAIL
            Log($"Shared memory initialized: Start=0x{startAddress:X8}, Size={size / 1024}KB (KMPM5)");
#endif
        }

        #endregion

        #region Octobus Protocol Documentation

        /*
		
		 *
		 * IMPLEMENTATION NOTES FOR EMULATOR:
		 * ==================================
		 *
		 * Test 4 "Check Octobus configuration" sends query messages to discover stations on the bus.
		 * When sending to station X (e.g., station 10 = SCSI controller), the system expects:
		 *
		 * 1. If station X exists: Station X responds with "Identify yourself" response containing
		 *    its station number. The response source station should match the queried destination.
		 *
		 * 2. If station X does not exist: No response is received (timeout).
		 *
		 * In the current emulator:
		 * - Loopback mode echoes our own transmissions back (for basic interface testing)
		 * - For proper station discovery, we need to either:
		 *   a) Attach actual device emulators at specific station numbers
		 *   b) Simulate station responses based on configured station map
		 *
		 * The test failure "Station number - response message: 11, receive data register: 10"
		 * indicates that when querying station 10, we're not properly simulating station 10's response.
		 * The loopback is echoing data but not formatting it as a proper station 10 response.
		 *
		 */

        #endregion

        #region ND-100 Station Adapter (talk-back path)

        /// <summary>
        /// Called when a frame arrives from the octobus fabric addressed to this
        /// ND-100 interface (station 1). This is the ND-5000 -> ND-100 talk-back
        /// path: the frame lands in the receive FIFO with the source station in
        /// the status register, and the input interrupt fires (SINTRAN's octobus
        /// input ident dispatches to the XN500 driver which then drains the
        /// shared-memory FIFO - data itself never travels over the octobus).
        /// </summary>
        /// <summary>
        /// Move frames parked by the busy-retry model into the receive FIFO
        /// while space is available. Each landed frame updates the input data
        /// register / source-station status bits and latches an input event,
        /// exactly as if the sender's hardware retry had just succeeded.
        /// </summary>
        private void PumpBusyRetryQueue()
        {
            while (_busyRetryQueue.Count > 0 && _receiveFifo.Count < ReceiveFifoMaxSize)
            {
                ushort frame = _busyRetryQueue.Dequeue();
                _receiveFifo.Enqueue(frame);

                _inputDataRegister = frame;

                // Receive-format frames carry the source station in bits 13-8
                _inputStatus &= ~ReceiveStatusBits.ReceiveStationMask;
                _inputStatus |= (ReceiveStatusBits)(frame & (ushort)ReceiveStatusBits.ReceiveStationMask);

                UpdateReceiveFifoStatus();

                // EVENT: the retried frame has now arrived
                RaiseInputEvent();

#if DEBUG_DETAIL
                Log($"Busy-retry frame 0x{frame:X4} landed in FIFO ({_busyRetryQueue.Count} still waiting, FIFO={_receiveFifo.Count})");
#endif
            }
        }

        /// <summary>
        /// A frame arrived from the octobus fabric (the ND-5000/station talk-back
        /// path). It is NOT delivered to the receive FIFO immediately: it is queued
        /// and released one-per-Clock()-tick after a short latency, so a station's
        /// reply lands AFTER the ND-100's sending IOX has returned (see the
        /// _inboundDelay field comment). This is the fix for the synchronous-reply
        /// interrupt-timing bug that produced "No answer from Octobus station 10".
        /// </summary>
        /// <param name="frame">Receive-format frame (source station in bits 13-8)</param>
        /// <param name="sourceStation">Station number of the sender</param>
        internal void OnFrameFromOctobus(ushort frame, byte sourceStation)
        {
            // DIAGNOSTIC: capture every frame the octobus fabric delivers TO the ND-100
            // (station -> SINTRAN, what 5OMBREAD reads) so the harness can find which of
            // our replies SINTRAN decodes as the "Wrong microprogram" OCB fault.
            if (TraceInboundFrames)
            {
                lock (_mpmWriteLock)
                {
                    if (_inboundFrameTrace.Count < 16384)
                        _inboundFrameTrace.Add((frame, sourceStation));
                }
            }

            // First frame of a fresh burst arms the initial latency; subsequent
            // frames keep their strict arrival order behind it.
            if (_inboundDelay.Count == 0 && _inboundTicksToNext <= 0)
                _inboundTicksToNext = INBOUND_LATENCY;

            InboundFrame entry;
            entry.Frame = frame;
            entry.Source = sourceStation;
            _inboundDelay.Enqueue(entry);
#if DEBUG_DETAIL
            Log($"Frame from octobus queued (latency): 0x{frame:X4} from station {sourceStation}, {_inboundDelay.Count} pending");
#endif
        }

        /// <summary>
        /// Tick: release at most one latency-queued inbound frame into the receive
        /// FIFO. base.Clock() drives the shared QueueIODelay machinery first.
        /// </summary>
        public override void Clock()
        {
            base.Clock();

            // Model the ND-5000 microcode IDLE poll loop when the SAMSON CPU run thread is parked
            // (diagnostic harness, Task #12). The microcode continuously reads X5ACT and, on X5ACT==0,
            // walks the ex-queue + answers; here the card's tick stands in for that loop. Off the
            // memory-write path, so the servicer's window writes defer safely (no re-entrancy). With a
            // live run thread ServiceMailboxOnClock stays false and the CPU thread does the poll. [reg §2.1e]
            for (int i = 0; i < _nd5000Stations.Count; i++)
            {
                if (_nd5000Stations[i].ServiceMailboxOnClock)
                    _nd5000Stations[i].DrainDoorbells();
            }

            // CLOCK-DRIVEN microword CPU: tick the real SAMSON microcode a bounded number of microwords
            // per ND-100 clock, on THIS single thread (mirrors the ACCP's AccpInstructionsPerClock below).
            // This is the deterministic replacement for the microword CPU's old free-running run thread:
            // one clock drives everything, so the microcode can never be "off doing other work" and there
            // is no race with the ND-100. Self-gates on MicrowordInstructionsPerClock and _microprogramRunning.
            for (int i = 0; i < _nd5000Stations.Count; i++)
                _nd5000Stations[i].ServiceMicrocodeOnClock();

            // Advance the real ACCP, if one is attached. Null in every setup that has not
            // opted in, so this costs one null test on the normal path. Without it the card
            // takes frames into its 16-deep FIFO and never answers - which reads exactly like
            // a powered but hung card, hence AccpOctobusStation.FramesDropped.
            if (_accpStation != null && AccpInstructionsPerClock > 0)
                _accpStation.Run(AccpInstructionsPerClock);

            if (_inboundDelay.Count == 0)
                return;

            if (_inboundTicksToNext > 0)
                _inboundTicksToNext--;

            if (_inboundTicksToNext <= 0)
            {
                InboundFrame entry = _inboundDelay.Dequeue();
                DeliverInboundFrame(entry.Frame, entry.Source);
                // Space out remaining frames; when the burst is fully drained,
                // reset to 0 so the NEXT burst re-arms the full initial latency.
                _inboundTicksToNext = _inboundDelay.Count > 0 ? INBOUND_INTERVAL : 0;
            }
        }

        /// <summary>
        /// Actually place an inbound frame into the receive FIFO (or the busy-retry
        /// queue when the FIFO is full) and latch the input event/interrupt. Called
        /// only from Clock() via the latency queue - never synchronously from the
        /// fabric delivery path.
        /// </summary>
        /// <param name="frame">Receive-format frame (source station in bits 13-8)</param>
        /// <param name="sourceStation">Station number of the sender</param>
        private void DeliverInboundFrame(ushort frame, byte sourceStation)
        {
            // FIFO full (or older frames already waiting): the real receiver
            // answers Ack=10 (destination busy) and the sender's hardware
            // retries. Model: park the frame in arrival order; it is delivered
            // when the software drains the FIFO (see PumpBusyRetryQueue).
            // No event and no register update yet - the frame has NOT landed.
            if (_busyRetryQueue.Count > 0 || _receiveFifo.Count >= ReceiveFifoMaxSize)
            {
                _busyRetryQueue.Enqueue(frame);
#if DEBUG_DETAIL
                Log($"Frame from octobus: 0x{frame:X4} from station {sourceStation} - FIFO busy, parked for retry ({_busyRetryQueue.Count} waiting)");
#endif
                return;
            }

            // Store the full 16-bit receive-format frame in the FIFO. SINTRAN
            // reads the whole frame from InputReadData and decodes C/B/E/K/M/S.
            _receiveFifo.Enqueue(frame);

            _inputDataRegister = frame;

            // Source station into receive status bits 8-13
            _inputStatus &= ~ReceiveStatusBits.ReceiveStationMask;
            _inputStatus |= (ReceiveStatusBits)((sourceStation & 0x3F) << 8);

            // Data available: RFT + interrupt evaluation
            UpdateReceiveFifoStatus();

            // EVENT: a frame arrived from the octobus at the input controller
            RaiseInputEvent();

#if DEBUG_DETAIL
            Log($"Frame from octobus: 0x{frame:X4} from station {sourceStation}, FIFO={_receiveFifo.Count}");
#endif
        }

        /// <summary>
        /// Fabric adapter that makes this ND-100 interface card a station on the
        /// octobus (station 1 = ND-120 CPU). All frames the fabric delivers to
        /// station 1 are forwarded to OnFrameFromOctobus.
        /// </summary>
        private sealed class ND100StationAdapter : OctobusStationBase
        {
            private readonly NDBusOctobus _owner;

            public ND100StationAdapter(NDBusOctobus owner, byte stationNumber)
                : base(stationNumber, OctobusStationType.ND120_CPU)
            {
                _owner = owner;
            }

            /// <inheritdoc/>
            public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
            {
                _owner.OnFrameFromOctobus(frame, sourceStation);

                // The ND-100 driver answers asynchronously (via SINTRAN), never
                // with an immediate bus-level response frame
                return null;
            }
        }

        #endregion
    }
}
