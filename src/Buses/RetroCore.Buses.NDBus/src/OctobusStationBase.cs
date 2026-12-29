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
}
