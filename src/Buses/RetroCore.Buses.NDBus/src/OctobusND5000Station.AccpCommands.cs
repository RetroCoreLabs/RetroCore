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
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // The command library of the control processor (ACCP), and its answers.
    public partial class OctobusND5000Station
    {
        /// <summary>
        /// Interpret a completed multibyte message to OMD 3 (the ACCP command
        /// library, ND-05.020.01 ch. 5.3.10-5.3.11).
        ///
        /// Message layout on the wire (Appendix 2 section 2.9, protocol v5):
        ///   byte 0   = source OMD (the sender's OMD for the reply)
        ///   byte 1   = number of bytes in the body
        ///   byte 2.. = body; body[0] is the command code (MCOMMAND high byte,
        ///              NPL idiom "CMxxx SHZ 10 =: X.MCOMMAND")
        ///
        /// CONFIRMED 2026-07-28 from two further, independent directions - three
        /// sources now agree on this same [own OMD][length][body] header, none of
        /// them derived from the others:
        ///   1. This one: Appendix 2 section 2.9 of the protocol manual (documentation).
        ///   2. The ACCP's own 68000 firmware (octo.bin), read at TWO consumers that
        ///      index the receive buffer identically - MFCRECEIVE @0x14B4 and the
        ///      "Unexpected multibyte message" printer @0x9B98. There the own-cmd
        ///      byte and the length byte land at buffer data bytes 3 and 4, with the
        ///      body from byte 5 (bytes 0-1 hold the split START frame, byte 2 is
        ///      still unidentified).
        ///   3. A live capture of the ACCP's MFbus presence scan off the emulated
        ///      wire: 6 frames per station decoding as SOMB, 05, 02, 03, station, EOMB
        ///      - i.e. own-OMD 5, length 2, two body bytes.
        /// Full working:
        ///   E:\Dev\Ronny\NDInsight\SINTRAN\ND5000\OCTOBUS-OBCON-PROTOCOL-AND-ACCP-DRIVER-2026-07-27.md
        ///   sections 1a, 1b and 4y.
        ///
        /// NOTE the two vocabularies are SEPARATE. The command table below is what
        /// the ACCP RECEIVES on OMD 3 (lowest code 015B). The 0x03 the ACCP SENDS in
        /// its scan is a body byte on OMD 5, addressed to an MFbus controller - a
        /// different direction and a different OMD, so this table does not decode it.
        /// Do not read 0x03 against these names.
        ///
        /// Implemented commands (each NPL-verified at its call site):
        /// - CMCPURES (071B): "Reset CPU" - resets the ND-5000 CPU, NOT the ACCP
        ///   (XRS5CPU, MP-P2-N500.NPL:3328-3341; manual CPURES ch. 5.3.49)
        /// - CMSYSPAR (016B): LOAD SYSTEM PARAMETERS - stores the parameter bytes
        ///   the microprogram later fetches with micro-command 1
        ///   (CON5IDENT, MP-P2-N500.NPL:3600-3634; manual LSYSPAR ch. 5.3.13)
        /// Other commands are stored in LastAccpMessage only (library not modelled).
        /// </summary>
        private void ExecuteAccpMultibyteCommand(byte[] message)
        {
            // Need at least source OMD + byte count + one body byte
            if (message.Length < 3)
                return;

            byte command = message[2];

            // Diagnostic: record the inbound command (whole body) so the harness can
            // see EVERY OMD-3 command SINTRAN's swapper/loader sends during CS-load -
            // including any CPU type/model read that gates "Wrong microprogram".
            RecordAccpExchange(outbound: false, omd: message.Length > 0 ? message[0] : 3,
                payload: message, note: "cmd=" + AccpCommandName(command));

            if (IsRefusedByAccp(command, message))
                return;

            if (command == 0x0E)
                _systemParametersGiven = true;   // firmware cell 0x1143A6

            if (command == 0x39)
            {
                ResetCpuByAccpCommand(message);
                return;
            }

            if (command == 0x0E)
            {
                StoreSystemParameters(message);
                return;
            }

            // ---- ACCP commands that read/modify state [V CARVE-ANSWER-OCTOBUS-CSLOAD-MICROSTART-2026-07-18.md] ----
            int srcOmd = message.Length > 0 ? message[0] : 3;
            switch (command)
            {
                case 0x11: // LPARP (021B): Load Parameter Pointer = 4 bytes, MS byte first
                    if (message.Length >= 7)
                    {
                        _accpParameterPointer = ((uint)message[3] << 24) | ((uint)message[4] << 16)
                            | ((uint)message[5] << 8) | message[6];
                        _accpParameterPointerSet = true;
                    }
                    SendAccpMessack(srcOmd);
                    return;

                case 0x12: // VPARP (022B): Verify Parameter Pointer - echo memory[pointer]
                    SendVparpEcho(srcOmd);
                    return;

                case 0x1F: // ALIVE (037B): Alive check - Messack if running, Messnak-7 if not
                    if (_microprogramRunning)
                        SendAccpMessack(srcOmd);
                    else
                        SendAccpMessnak(srcOmd, errorCode: 7); // 7 = Not alive (microprogram stopped)
                    return;

                case 0x31: // ENKICK (061B) "enable kicks". This is the ACCP->microprogram handoff:
                    // afterwards the hardware-affecting ACCP commands are disabled and octobus
                    // traffic flows to/from the microprogram (manual ch. 5.3.47). A real ND-5000
                    // has been running its INIT since STAMIC0 and finishes it by reporting its
                    // model/version over the octobus; the ND-100 monitor is meanwhile sitting in a
                    // busy-wait that only an inbound octobus frame can break, so if we never send
                    // that report bring-up dies with "ND-500(0) timeout". Emit it here rather than
                    // on STAMIC0 because outbound AIB->octobus forwarding is itself gated on
                    // _kicksEnabled - real hardware races these two, we take the ordered choice.
                    // (ENKICK/DISKICK previously fell through to the blind Messack, so the
                    // EnableKicks/DisableKicks state was never driven from the command path at all.)
                    EnableKicks();
                    SendAccpMessack(srcOmd);
                    // By ENKICK the full control store is loaded (128x LCS0 done) and PATCHED, so
                    // START_MESS (word 026) now holds the real mailbox window offset. Take the mailbox
                    // base from it - the ACTUAL-CORRECT-WAY, exactly what the microcode does [reg §2.1e,
                    // Q-OCT-22 resolved 2026-07-21]. This replaces the 0xFFFF->0 sniff (which latched
                    // noise) as the mailbox locator.
                    ConfigureMailboxFromControlStore();
                    // NOTE 2026-07-20: the OCB 202B model/version report was tested (run3) to NOT be the
                    // loop driver - the real blocker was the never-walked mailbox, now addressed above.
                    if (_microprogramRunning)
                        SendMicroprogramModelReport();
                    return;

                // ---- commands that RETURN DATA, bytes as measured on the real ND-324716 firmware
                //      (state matrix 2026-09-18). Before this they all got the bare canned ack. ----
                case 0x28: // RASTS (050B): ack + the 16-bit ACCP status word.
                    if (RealFirmwareReplyShape)
                    {
                        SendAccpData(srcOmd, new byte[] { 0x00, AccpStatusHigh, AccpStatusLow }, "RASTS ack + ASTS");
                        return;
                    }
                    break;

                case 0x0D: // read back the three system-parameter words CMSYSPAR stored (no manual section).
                    if (RealFirmwareReplyShape)
                    {
                        byte[] back = new byte[1 + SystemParameters.Length * 2];
                        for (int w = 0; w < SystemParameters.Length; w++)
                        {
                            back[1 + w * 2] = (byte)(SystemParameters[w] >> 8);
                            back[2 + w * 2] = (byte)(SystemParameters[w] & 0xFF);
                        }
                        SendAccpData(srcOmd, back, "0x0D ack + system parameters");
                        return;
                    }
                    break;

                case 0x3D: // Read PROM Version (075B): ack + the 12 ASCII bytes "88.12. 5 I01".
                    if (RealFirmwareReplyShape)
                    {
                        SendAccpData(srcOmd, new byte[]
                        {
                            0x00, 0x38, 0x38, 0x2E, 0x31, 0x32, 0x2E, 0x20, 0x35, 0x20, 0x49, 0x30, 0x31,
                        }, "PROM version 88.12. 5 I01");
                        return;
                    }
                    break;

                case 0x10: // undocumented arm (020B): ack + 16 words from firmware RAM 0x114550, all zero
                           // on a card that has loaded nothing.
                    if (RealFirmwareReplyShape)
                    {
                        SendAccpData(srcOmd, new byte[33], "0x10 ack + 16 zero words");
                        return;
                    }
                    break;

                case 0x30: // RTEST (060B): read selftest status.
                    // REAL FIRMWARE SHAPE (measured 2026-09-18): ack byte + the 16-bit status word,
                    // three bytes. The status VALUE of a machine that passed its selftest is not
                    // measured (the bare firmware reports 0x877F with no CPU cards behind it), so
                    // this sends 0x0000 - the value the real firmware holds after CPURES clears it.
                    if (RealFirmwareReplyShape)
                    {
                        byte[] rtest = { 0x00, 0x00, 0x00 };
                        RecordAccpExchange(outbound: true, omd: srcOmd, payload: rtest, note: "RTEST ack + status 0x0000");
                        NoteAccpReply();
                        SendMultibyteMessage(Fabric, _accpMessage.Source, srcOmd, sourceOmd: 3, rtest);
                        return;
                    }
                    SendAccpMessack(srcOmd);
                    return;

                case 0x32: // DISKICK (062B) "disable kicks" - back to test/init mode.
                    DisableKicks();
                    SendAccpMessack(srcOmd);
                    return;

                case 0x36: // STAMIC0 (066B) "Start mic-prg. directly" [manual ND-05.017.01 A.3].
                           // THIS is how SINTRAN actually starts the microprogram after a CS-load - the
                           // observed bring-up sequence is
                           //   DISKICK, STOPMIC, CPURES, DISKICK, STOPMIC, LPARPNT, VERPAP,
                           //   128 x LCS0 + 4 x DUC0,  DISKICK, STOPMIC, STAMIC0, ENKICK
                           // i.e. STOPMIC clears the alive flag and STAMIC0 sets it again. It was
                           // previously unhandled (blind Messack), so the microprogram stayed "stopped"
                           // and the monitor's alive check timed out with "ND-500(0) timeout /
                           // Microprogram has stopped" even though the CS-load itself had succeeded.
                case 0x1D: // CONTMIC (035B) - continue
                case 0x1E: // RESTMIC (036B) - restart
                    StartMicroprogram(command, message, srcOmd);
                    return;

                case 0x1C: // STOPMIC (034B) - stop the microprogram
                    _microprogramRunning = false;
                    // Park the microword tick loop so the CPU is STOPPED across the CS-load DMA that
                    // follows (STOPMIC -> CMWWC... -> STARTMIC). Without this the free-running idle
                    // loop corrupts the store mid-load. No-op on the functional path (_microcodeAdapter null).
                    _microcodeAdapter?.ParkOnIdle();
                    SendAccpMessack(srcOmd);
                    return;

                case 0x13: // CMWWC (023B): control-store WRITE-word-count DMA pulse. The real ACCP
                    // DMAs N microwords from the MPM staging block (at the LPARP pointer) into the
                    // control store at the param-block CS address, once per page (128 pulses =
                    // 16384 microwords = 256KB). We model the control store so SINTRAN's
                    // ND-100-side READ-BACK checksum (JRWCS @030-S3SM5:045771 sums the words it
                    // reads back) is self-consistent. We do NOT emulate microcode - we just
                    // round-trip the microword pages MPM->store [carve CS-load-CHECKSUM 2026-07-19].
                    ServiceControlStoreWrite();
                    SendAccpMessack(srcOmd);
                    return;

                case 0x15: // CMRWC (025B): control-store READ-word-count DMA pulse. The real ACCP
                    // DMAs N microwords from the control store back into the MPM buffer at the
                    // pointer, which JRWCS then reads and sums. Echo the stored microwords so
                    // read-back == what was written -> the ND-100 checksum matches -> CS-load
                    // succeeds and bring-up proceeds to STARTMIC + X5ACT/3START activation.
                    ServiceControlStoreReadback();
                    SendAccpMessack(srcOmd);
                    return;
            }

            // EVERY other OMD-3 ACCP command (RTEST/CMRSE 060B self-test poll, LOCSD/LOCSM
            // control-store load, ENKICK/DISKICK, ...) gets a canned Messack on its srcOMD
            // [V CARVE-ANSWER-OCTOBUS-ACCP-SELFTEST-CSLOAD-2026-07-18.md]. The hard rule:
            // never consume an OMD-3 command without replying on its srcOMD - a status-0
            // Messack passes the self-test poll ("selftest OK") and acks each CS-load
            // message. We model neither the 68000 self-test nor the CS checksum.
            // LastAccpMessage still holds the raw command for inspection.
            SendAccpMessack(srcOmd);
#if DEBUG_DETAIL
            Log($"ACCP multibyte command {Numeric.Num2Str(command)}: canned Messack on srcOMD {(message.Length > 0 ? message[0] : 0)}");
#endif
        }

        /// <summary>
        /// High byte of the ACCP status word (ASTS) as the real firmware reports it. Measured
        /// <c>10 11</c> in RASTS and in the tail of every Messnak, in all five matrix states - with
        /// no ND-5000 CPU cards behind the card. What it reads on a machine with a live CPU is
        /// NOT measured, so this is a constant and not a computed value.
        /// </summary>
        private const byte AccpStatusHigh = 0x10;

        /// <summary>Low byte of the ACCP status word. See <see cref="AccpStatusHigh"/>.</summary>
        private const byte AccpStatusLow = 0x11;

        /// <summary>
        /// Send an ACCP reply that carries data: <paramref name="payload"/> byte 0 is the ack
        /// (0x00), the rest is the returned data, exactly as it goes on the wire.
        /// </summary>
        /// <param name="replyOmd">The command's source OMD - where the real firmware answers.</param>
        /// <param name="payload">Ack byte followed by the data bytes.</param>
        /// <param name="note">Text for the ACCP exchange log.</param>
        private void SendAccpData(int replyOmd, byte[] payload, string note)
        {
            if (Fabric == null)
                return;

            RecordAccpExchange(outbound: true, omd: replyOmd, payload: payload, note: note);
            NoteAccpReply();
            SendMultibyteMessage(Fabric, _accpMessage.Source, replyOmd, sourceOmd: 3, payload);
        }

        /// <summary>
        /// Send a canned ACCP Messack (status = OK) to the ND-100 on <paramref name="replyOmd"/>.
        ///
        /// Per the carves (CARVE-ANSWER-OCTOBUS-ACCP-SELFTEST-CSLOAD-2026-07-18.md +
        /// CARVE-ANSWER-OCTOBUS-CPU-PRESENCE-2026-07-18.md) the ACCP command library
        /// answers EVERY OMD-3 command with a multibyte Messack whose leading status /
        /// ETYPE high byte = MFACK(0). The same all-zero reply satisfies:
        ///  - the CMSYSPAR presence ACK (sets CPUAVAILABLE.5ALIVE in 5OMBREAD, MP-P2-N500.NPL:3470),
        ///  - the RTEST/CMRSE 060B self-test poll ("2-byte self-test status = 0 = OK", §5.3.54),
        ///  - each LOCSD/LOCSM control-store-load message (§5.3.17/18), and
        ///  - the post-terminate CMALI 037B alive-check (§5.3.26).
        /// The wire body is [srcOMD, count, payload...]; the requester reads the status/
        /// ETYPE from the first payload word, so payload[0] (its high byte) must be
        /// MFACK = 0. The fabric stamps OUR station (70B) as the source, which SINTRAN
        /// verifies is in FN5DEST..LN5DEST.
        /// </summary>
        /// <param name="replyOmd">Reply-to OMD: the command's srcOMD (body[0]) for most
        /// commands, or the CMSYSPAR S5 field (body[4] = 5OMDNO) for the presence ACK.</param>
        private void SendAccpMessack(int replyOmd)
        {
            if (Fabric == null)
                return;

            // Messack payload: an all-zero status word (leading byte 0 = CMACK/MFACK =
            // "OK / alive / self-test passed"). We model neither the 68000 self-test nor
            // the control-store checksum - a status-0 Messack is all SINTRAN observes.
            byte[] messack = new byte[] { 0x00, 0x00 };

            // REAL FIRMWARE SHAPE (measured 2026-09-18, AccpNd500MonStartupHandshakeTests): the
            // ND-324716 firmware acks with ONE byte, 0x00. Off by default - see RealFirmwareReplyShape.
            if (RealFirmwareReplyShape)
                messack = new byte[] { 0x00 };

            // Reply to the command's sender (the ND-100). Our reply source OMD = OMDACCP(3).
            RecordAccpExchange(outbound: true, omd: replyOmd, payload: messack, note: "Messack(status 0)");
            NoteAccpReply();
            SendMultibyteMessage(Fabric, _accpMessage.Source, replyOmd, sourceOmd: 3, messack);
        }

        /// <summary>
        /// Send an ACCP Messnak (negative ack) to the ND-100 on <paramref name="replyOmd"/>.
        /// Wire body (§5.3.11) = [error code][ASTS low][ASTS high]. Used for CMALI error 7
        /// (microprogram not alive, e.g. after a terminate) and VPARP error 1 (no
        /// parameter pointer).
        /// </summary>
        private void SendAccpMessnak(int replyOmd, byte errorCode, bool shortForm = false)
        {
            // Arm 0x0D's refusal is the one nak the real firmware sends WITHOUT the two status
            // bytes: measured as exactly FF 0D (REAL-ACCP-COMMAND-STATE-MATRIX-2026-09-18).
            if (shortForm && Fabric != null)
            {
                byte[] shortNak = { 0xFF, errorCode };
                RecordAccpExchange(outbound: true, omd: replyOmd, payload: shortNak, note: "Messnak(short) err=" + errorCode);
                NoteAccpReply();
                SendMultibyteMessage(Fabric, _accpMessage.Source, replyOmd, sourceOmd: 3, shortNak);
                return;
            }

            if (Fabric == null)
                return;
            // The reply's discriminator is the status HIGH byte of the first word, read
            // the same way 5OMBREAD reads CSTS: MFACK(0x00) = ack, MFNACK(0xFF = 377B) =
            // nak. A raw error-code high byte (e.g. 0x07) is neither and reads as "no
            // answer", so put MFNACK(0xFF) in the high byte and carry the error code in
            // the low byte: [0xFF (MFNACK)][error code][ASTS].
            byte[] nak = { 0xFF, errorCode, 0x00 };

            // REAL FIRMWARE SHAPE (measured 2026-09-18, AccpNd500MonStartupHandshakeTests): the
            // ND-324716 firmware naks with FOUR bytes - 0xFF, error code, then two status bytes,
            // which read 0x10 0x11 while the microprogram is not running. Off by default.
            if (RealFirmwareReplyShape)
                nak = new byte[] { 0xFF, errorCode, AccpStatusHigh, AccpStatusLow };

            RecordAccpExchange(outbound: true, omd: replyOmd, payload: nak, note: "Messnak err=" + errorCode);
            NoteAccpReply();
            SendMultibyteMessage(Fabric, _accpMessage.Source, replyOmd, sourceOmd: 3, nak);
        }

        /// <summary>
        /// Checks a command as the real firmware does before it does anything, and sends the refusal when there is one.
        /// </summary>
        /// <param name="command">The command byte.</param>
        /// <param name="message">The whole message: the sender's OMD, the count, the command and its parameters.</param>
        /// <returns>True when the command must not be carried out.</returns>
        private bool IsRefusedByAccp(byte command, byte[] message)
        {
            // THE REAL ACCP'S GUARDS RUN FIRST (2026-09-18). Before this, every command was acked
            // whatever state the card was in. The real firmware refuses commands by state - "no
            // parameter pointer", "illegal while the microprogram is running", "illegal while kicks
            // are enabled", "microprogram not started", "no such command" - and SINTRAN's bring-up
            // reads those refusals. The rule table is measured on the real ND-324716 image; see
            // AccpCommandGuards. A refused command has NO side effect, exactly as on the card.
            // LOCSD 0x14 and DCSD 0x16 read their parameters BEFORE the guards (measured): short
            // means no reply, even in a state where the full message would be refused.
            if (RealAccpGuards && AccpCommandGuards.LengthIsCheckedBeforeGuards(command)
                && message.Length - 3 < AccpCommandGuards.MinimumParameterBytes(command))
            {
                AppendAccpDiagnostic(
                    $"ACCP command 0x{command:X2} dropped before the guards: {message.Length - 3} parameter byte(s)");
                return true;
            }

            if (RealAccpGuards)
            {
                int verdict = AccpCommandGuards.Evaluate(command, new AccpGuardState(
                    _microprogramRunning, _systemParametersGiven, _accpParameterPointerSet, _kicksEnabled));
                if (verdict != AccpCommandGuards.Accepted)
                {
                    // Keep the VPARP instrument truthful: the guard now answers before
                    // SendVparpEcho gets the chance to write this line itself.
                    if (command == 0x12)
                    {
                        LastVparpDebug = $"VPARP: refused by the ACCP guards -> Messnak {verdict}";
                        AppendAccpDiagnostic(LastVparpDebug);
                    }
                    SendAccpMessnak(message[0], unchecked((byte)verdict),
                                    shortForm: AccpCommandGuards.NakIsShortForm(verdict));
                    return true;
                }
            }

            // A TOO-SHORT MESSAGE GETS NO REPLY AND DOES NOTHING - measured on the real firmware
            // (parameter-length sweep). The guards above come first because the card tests them
            // first: a bare STARTMIC while running still naks -1. message = [srcOMD, count,
            // command, parameters...], so the parameter count is Length - 3.
            if (RealAccpGuards && message.Length - 3 < AccpCommandGuards.MinimumParameterBytes(command))
            {
                AppendAccpDiagnostic(
                    $"ACCP command 0x{command:X2} dropped: {message.Length - 3} parameter byte(s), "
                    + $"the real card needs {AccpCommandGuards.MinimumParameterBytes(command)} and sends no reply");
                return true;
            }

            return false;
        }

        /// <summary>
        /// CMCPURES (071B): resets the ND-5000 CPU, not the ACCP.
        /// </summary>
        /// <param name="message">The whole message: the sender's OMD, the count, the command and its parameters.</param>
        private void ResetCpuByAccpCommand(byte[] message)
        {
            // CMCPURES = 071 octal: reset the ND-5000 CPU (not the ACCP state)
#if DEBUG_DETAIL
            Log("ACCP multibyte CMCPURES (071B): resetting ND-5000 CPU");
#endif
            ResetCpuToIdle(); // reset AND re-park on IDLE (see ResetCpuToIdle - functional _cpu only)
            _microprogramRunning = false; // a CPU reset stops the microprogram
            // MEASURED on the real firmware (state matrix, S4): CPURES also clears the
            // kicks-enabled cell 0x1143B6, 0001 -> 0000, in the same command.
            if (RealAccpGuards)
                DisableKicks();
            // ResetCpuToIdle re-parks the FUNCTIONAL CpuND500; the microword tick loop needs its
            // own park (invariant: stopped microprogram => parked loop). No-op on the functional path.
            _microcodeAdapter?.ParkOnIdle();
            SendAccpMessack(message.Length > 0 ? message[0] : 3); // Messack the reset on its srcOMD
        }

        /// <summary>
        /// CMSYSPAR (016B): stores the three words the microprogram asks for later, and answers.
        /// </summary>
        /// <param name="message">The whole message: the sender's OMD, the count, the command and its parameters.</param>
        private void StoreSystemParameters(byte[] message)
        {
#if DEBUG_DETAIL
            Log($"ACCP multibyte CMSYSPAR (016B): loading system parameters ({message.Length - 3} byte(s))");
#endif
            // CMSYSPAR = 016 octal: the command BYTE is followed by the three
            // LSYSPAR words the microprogram fetches with micro-command 1.
            //
            // THE LIVE MESSAGE DECIDES THE LAYOUT (2026-09-09, ND5000UC run675):
            //   IN omd=8 [08 07 0E 01 08 00 00 00 00] = srcOMD 8, count 7, then
            //   0E | 01 08 | 00 00 | 00 00 = one command byte + THREE words.
            // Seven bytes cannot be "a 16-bit MCOMMAND word + three words" (that
            // needs eight), so the 2026-08 reading of CON5IDENT - MCOMMAND =
            // CMSYSPAR<<8 | N100IDENT as one word, parameters from message[4] -
            // was wrong, and it left word 1 = 0x0800 with the ident byte dropped.
            // Word 1 is N100IDENT<<8 | 5OMDNO = 0x0108 here: the ND-100's octobus
            // STATION in the high byte, its receive OMD in the low byte.
            //
            // Why it matters: GIVEINT1 (025440-025441, raw word: constant 0x3F00,
            // no scaling - the listing's "IX/8" is the MARG/SCAL bit overlap)
            // builds the answer-interrupt frame as (word1 & 0x3F00) | 0x8001, i.e.
            // C + station<<8 + IDENT code 1. With 0x0108 that is 0x8101 = station 1
            // = the ND-100, exactly the value observed on the live machine. With the
            // message[4] packing the microword CPU built 0x8801 (station 8, nobody)
            // and every microcode-answered message went unannounced, while the C#
            // path only worked because AnswerWritten compensated with a ">> 3" that
            // the microcode does not do.
            int paramByteIndex = 3;
            for (int word = 0; word < SystemParameters.Length; word++)
            {
                if (paramByteIndex >= message.Length)
                    break;

                ushort value = (ushort)(message[paramByteIndex] << 8);
                paramByteIndex++;
                if (paramByteIndex < message.Length)
                {
                    value |= message[paramByteIndex];
                    paramByteIndex++;
                }
                SystemParameters[word] = value;
            }

            // O1: capture LSYSPAR word 1 (= 5OMDNO<<8) - it addresses the
            // GIVEINT answer interrupt (see IServicerHost.AnswerWritten).
            LSysparWord1 = SystemParameters[0];

            // CPU-PRESENCE ACK [V CARVE-ANSWER-OCTOBUS-CPU-PRESENCE-2026-07-18.md]:
            // SINTRAN's "CPU present" = CPUAVAILABLE.5ALIVE, set ONLY by 5OMBREAD
            // (MP-P2-N500.NPL:3470) when the ND-100 receives a multibyte ACK from a
            // SAMSON station whose command/ETYPE word high byte = MFACK(0). @nd-500
            // runs CON5IDENT, which sends this CMSYSPAR then waits (GO I5OMBR) for
            // exactly that Ack; without it the ND-500 monitor prints
            // "No ND-500(0) CPU found". Consuming the CMSYSPAR is not enough - we
            // must answer. Reply on the S5 reply-to OMD (= 5OMDNO = body[4]), the
            // authoritative CMSYSPAR reply OMD per the presence carve.
            //
            // CORRECTED 2026-09-18 - REPLY ON THE REPLY-TO BYTE (message[0]), NOT ON S5.
            // Measured on the real ND-324716 firmware (AccpNd500MonStartupHandshakeTests): it
            // answers CMSYSPAR on the message's reply-to CMD like every other command. The two
            // only differ on the SECOND CMSYSPAR of @ND-500, which the ND-500 monitor sends
            // with reply-to OMD 9 (its own) while S5 still says 8 (5OMDNO). Answering that one
            // on OMD 8 left the monitor waiting on OMD 9 until its timer ran out, and it then
            // printed "ND-5000 timeout: ACCP was terminated; Microprogram has stopped".
            // S5 is still latched above (LSysparWord1) for the GIVEINT answer interrupt.
            SendAccpMessack(message.Length > 0 ? message[0] : 3);
        }

        /// <summary>
        /// STAMIC0, CONTMIC and RESTMIC: starts the microprogram, or lets it go on.
        /// </summary>
        /// <param name="command">Which of the three.</param>
        /// <param name="message">The whole message: the sender's OMD, the count, the command and its parameters.</param>
        /// <param name="srcOmd">The OMD the answer goes to.</param>
        private void StartMicroprogram(byte command, byte[] message, int srcOmd)
        {
            _microprogramRunning = true;
            // STARTING THE MICROPROGRAM ALSO LEAVES THE IDLE STATE (fix 2026-07-30, G10).
            // _accpIdle was previously cleared ONLY by ContinueAccp (emergency 242B) and
            // ResetStation (master clear), so it survived a restart: SINTRAN sends
            // emergency 244B TERMINATE ACCP early in NORMAL bring-up (measured: after just
            // 3 ACCP commands, ALL of them answered - it is not a timeout), then loads the
            // control store and issues STAMIC0 to start the microprogram again. The flag
            // stayed set for the rest of the run, so the HandleFrame guard
            //     if (_accpIdle) { ... return null; }   // "keep ignoring kicks"
            // silently dropped EVERY kick for the whole session - including the CLRKICK
            // that stop-system needs, which is why X5CLR was never acknowledged and
            // ST0PSYS fell into ERRFATAL.
            //
            // The contradiction that exposed it: the swapper demonstrably EXECUTES
            // microcode (it allocates 7110B pages), yet the station still reported
            // accpIdle=True at stop-system. _accpIdle means "microprogram stopped, ignore
            // kicks" and _microprogramRunning means it is running - they describe the same
            // state and must never disagree.
            //
            // Diag_SuppressAccpIdleClearOnMicroStart reproduces the PRE-FIX behaviour on
            // purpose. It exists because the fixed build emits no 244B TERMINATE at all,
            // so a clean capture cannot serve as evidence about 244B; the ACCP team asked
            // for the 244B snapshot itself, and the only honest way to produce it is to
            // put the defect back deliberately for one run rather than hand over a
            // capture that does not contain what it is cited for. Default false - NEVER
            // set this outside a diagnostic capture.
            if (!Diag_SuppressAccpIdleClearOnMicroStart)
                _accpIdle = false;
            else
                Log("DIAG: Diag_SuppressAccpIdleClearOnMicroStart set - NOT clearing "
                    + "_accpIdle on micro start (reproducing the pre-G10 defect)");
            LoadMmsPointersFromControlStore();
            // Task #16: source the 3RMICV MicroVersion / CpuParameter from the loaded control
            // store (the microcode's CPU_READ composes them at INIT), instead of the servicer
            // constructor defaults. The store is fully written by now (128x LCS0 precede
            // STAMIC0). Operator config (Task #9) still wins - the derivation checks the
            // *Explicit flags.
            DeriveCpuIdentityFromControlStore();
            // STAMIC0 (066B) STARTS the microprogram at its INIT vector - "a real ND-5000 has
            // been running its INIT since STAMIC0" (see ENKICK comment / CPU_READ). Redirect the
            // microword CPU to microword 0 (SAMSON reset, CS word 0) so INIT runs and populates
            // the SRF comm block (srf[0x40F] from START_MESS). Without this the CPU stayed at the
            // IDLE address it was parked on at attach, INIT never ran, the comm block was all-zero,
            // and the idle poll could not locate the mailbox (measured: 0 MPM writes -> 3RMICV
            // unanswered -> "ND-500(0) timeout"). CONTMIC(0x1D)/RESTMIC(0x1E) RESUME where stopped,
            // so ONLY STAMIC0 redirects. The start microaddress is message[3..4] (observed 00 00 = 0).
            if (command == 0x36 && _microcodeAdapter != null)
            {
                ushort startMic = (ushort)(message.Length > 4 ? ((message[3] << 8) | message[4]) : 0);
                _microcodeAdapter.Cpu.State.Mpc = startMic;
            }
            // RESUME A STOP-HALTED CPU (fix 2026-08-23). A microword may set the STOP bit
            // (field STOP = bit 43), which makes CpuND5000UC.Tick set State.Stopped and return
            // BEFORE sequencing, so Mpc stays parked on the STOP word. That is a NORMAL,
            // designed halt - the SEMICS diagnostics are built out of CHECKPOINT segments
            // (labels CHP_1 000105, CHP_2 000152, ... in e.g. ALU-VERIFY-B00.LABE): the test
            // runs one segment, halts on a STOP word, and the host then issues CONTMIC to run
            // the next one.
            //
            // Until now NOTHING cleared State.Stopped on this path - repo-wide it was cleared
            // only by the MON-call restart (ServiceMicrocodeOnClock, gated on
            // _microcodeBridge.RestartPending) and by Nd5000CpuProcessBridge. So CONTMIC and
            // RESTMIC set _microprogramRunning and woke the tick loop against a CPU that was
            // still flagged stopped, the tick loop broke straight back out, and the diagnostic
            // froze at its FIRST checkpoint forever. Worse, every later STAMIC0 was equally
            // powerless, so the machine could not be restarted for the next test either.
            // MEASURED before the fix: ALU-VERIFY-B00 executed exactly 2 microinstructions
            // (its START at 0o100, then the STOP word at 0o101) and never advanced again -
            // uTicks flat, stopped=1, Mpc pinned at 0o101, no test result ever produced.
            // All three commands mean "run again" to the ND-5000, so all three must clear it:
            // STAMIC0 has just re-seated Mpc above, CONTMIC/RESTMIC resume where they halted.
            if (_microcodeAdapter != null && _microcodeAdapter.Cpu.State.Stopped != 0)
                _microcodeAdapter.Cpu.State.Stopped = 0;
            // FUNCTIONAL path (no microword adapter to run the real INIT): apply the HIGH-LEVEL
            // SAMSON microcode-INIT replica, so the functional CpuND500 is left in the post-INIT
            // architectural state and flagged "microcode running" - the high-level equivalent of
            // the microcode's STARTMIC/INIT. The ACCP-OBSERVABLE identity + mailbox base are
            // already established above (DeriveCpuIdentityFromControlStore) and at ENKICK
            // (ConfigureMailboxFromControlStore); this sets the CPU-side post-INIT state. The
            // measurement behind this (what INIT does, incl. the CPU_READ ACCP handshake) is in
            // CpuND500.ApplyND5000InitState's remarks + MicrocodeStartupStateProbeTests.
            // [#56 high-level startup replica 2026-08-23]
            if (command == 0x36 && _microcodeAdapter == null && _cpu is CpuND500 funcCpu)
                funcCpu.ApplyND5000InitState();
            // Now that the microprogram is "running", release the microword tick loop that
            // was parked through the CS-load window (real HW starts executing at STARTMIC).
            // Null on the functional CpuND500 path - guarded inside WakeRunThread's owner.
            _microcodeAdapter?.WakeRunThread();
            SendAccpMessack(srcOmd);
        }
    }
}
