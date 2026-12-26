//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Chips.NorskData.OBCON;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The real SINTRAN-to-ACCP commands, driven onto CMD 3 with the byte sequences
    /// carved from the ND-100 side.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything before this fixture sent commands this side had invented — <c>0x03</c>
    /// to get a refusal, <c>0x3E</c> because its handler had been carved. These are the
    /// messages <b>SINTRAN actually sends</b>, with the bodies captured from a real
    /// octobus trace on the ND-100 side and cross-referenced against the
    /// <c>N500-SYMBOLS.SYMB</c> command symbols and ND-05.020.01 §5.3.
    /// </para>
    /// <para><b>The wire format.</b></para>
    /// <code>
    /// SOMB   C-frame, info = 0x30 | OMD        (0x8133 -> OMD 3)
    /// srcOMD data byte — the OMD to reply to
    /// count  data byte — body length in bytes
    /// body   count bytes; body[0] is the COMMAND CODE, then parameters, MS byte first
    /// EOMB   C-frame, info = 0x20 | OMD        (0x8123 -> OMD 3)
    /// </code>
    /// <para>
    /// The peer helper builds the framing, so the arrays below are the <i>body</i> only.
    /// </para>
    /// <para><b>An independent cross-check that the command carve was right.</b></para>
    /// <para>
    /// The 46-command set in <see cref="AccpOctobusTraceTests"/> was enumerated by
    /// walking the dispatcher's compare chain in the 68000 ROM — one source, one method.
    /// The ND-100 carve reaches the same numbers from a completely different direction:
    /// SINTRAN's own symbol table and the printed manual. Every command it names —
    /// <c>0x0E</c>, <c>0x11</c>, <c>0x12</c>, <c>0x1B</c>, <c>0x1C</c>, <c>0x1D</c>,
    /// <c>0x1E</c>, <c>0x1F</c>, <c>0x2A</c>, <c>0x30</c>, <c>0x31</c>, <c>0x32</c>,
    /// <c>0x39</c> — falls inside one of the three runs the chain walk produced
    /// (<c>0D-18</c>, <c>1B-2D</c>, <c>30-3E</c>), and none falls in a gap. Two
    /// independent methods agreeing is worth more than either one alone, so
    /// <see cref="CarvedCommandNumbersAgreeWithTheDispatcherChain"/> asserts it rather
    /// than leaving it as a remark.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpCommandChannelTests
    {
        /// <summary>
        /// The machine holds no firmware bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the EPROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(AccpMachine));
        }

        /// <summary>
        /// <c>CMSYSPAR</c> / <c>LSYSPAR</c> — 016B. Sent by <c>CON5IDENT</c>, the alive
        /// handshake. Body captured from the ND-100 trace: command, then six parameter
        /// bytes (N100IDENT = 1, 5OMDNO = 3, then the error/host station-OMD pairs).
        /// </summary>
        private static readonly byte[] Con5IdentBody =
            { 0x0E, 0x01, 0x03, 0x00, 0x00, 0x00, 0x00 };

        /// <summary><c>CPURES</c> — 071B. Sent by <c>XRS5CPU</c>. No parameters.</summary>
        /// <remarks>
        /// This resets the <b>ND-5000 CPU</b>, not the ACCP. With no ND-5000 attached
        /// there is nothing behind it to reset, so this test asserts only that the card
        /// accepts and answers the command — see the remark in the test body.
        /// </remarks>
        private static readonly byte[] CpuResetBody = { 0x39 };

        /// <summary><c>ALIVE</c> / <c>CMALI</c> — 037B. Ack means the microprogram is running.</summary>
        private static readonly byte[] AliveBody = { 0x1F };

        /// <summary><c>RTEST</c> / <c>CMRSE</c> — 060B. Ack plus a 2-byte selftest status.</summary>
        private static readonly byte[] ReadSelftestBody = { 0x30 };

        /// <summary>
        /// The command numbers the ND-100 carve names must all be commands the
        /// dispatcher chain walk found.
        /// </summary>
        /// <remarks>
        /// A pure cross-check between two independent carves — it runs no machine and
        /// costs nothing. If it ever fails, one of the two carves has drifted and the
        /// command table is not trustworthy until that is resolved.
        /// </remarks>
        [Test]
        public void CarvedCommandNumbersAgreeWithTheDispatcherChain()
        {
            // Command codes come from N500-SYMBOLS.SYMB (the CM* constants, in octal).
            // ND-05.020.01 §5.3 names the commands but prints NO numeric codes at all, so it
            // cannot be the source of a code-to-name mapping - see the reference document.
            //
            // TWO NAMES HERE WERE WRONG UNTIL 2026-08-03 and are corrected below. Both came from
            // an earlier carve and both were disproved against the manual's parameter lists:
            //   0x1B was recorded as STARTMIC. It reads NO parameters, so it cannot be - STARTMIC
            //        takes a control store address (5.3.23). It runs the selftest body and returns
            //        the status word 0x001131E2, i.e. it is RUNTST (5.3.53). STARTMIC is 0x36.
            //   0x2A was recorded as LOCSM. It loads ONE 16-bit word into the ACON decoder, which
            //        is LCON (5.3.40) - and SINTRAN's own alias for 0x2A is CMLDC, "load decoder".
            //        LOCSM is 0x13.
            byte[] namedByTheNd100Carve =
            {
                0x0E,   // LSYSPAR / CMSYSPAR   016B
                0x0F,   // CMTEC                017B   <- carved 2026-08-09: communication echo/loopback test
                0x10,   // CMREA                020B   <- carved 2026-08-09: read 16-word result block @0x114550
                0x11,   // LPARP                021B
                0x12,   // VPARP                022B
                0x13,   // LOCSM                023B   <- was thought to be 0x2A
                0x14,   // CMDWW                024B   <- carved 2026-08-09: checksummed 8-halfword word write
                0x16,   // CMDRW                026B   <- carved 2026-08-09: control-store word read-back
                0x1B,   // RUNTST               033B   <- was recorded as STARTMIC
                0x1C,   // STOPMIC              034B
                0x1D,   // CONTMIC              035B
                0x1E,   // RESTMIC              036B
                0x1F,   // ALIVE / CMALI        037B
                0x20,   // CMLMA / LMAR         040B   <- carved 2026-08-09: load one word into HW port 0x550000 (ND-05.020.01 5.3.27)
                0x21,   // CMLMI / LMIR         041B   <- promoted 2026-08-09: Load MIR (5.3.28); 8-word block write. Collision {CMMAC,CMLMI,CMTMO} resolved by the 5.3.27-.42 section-order run (only CMLMI abbreviates a command in the run)
                0x22,   // CMRMI / RMIR         042B   <- promoted 2026-08-09: Read MIR (5.3.29); 8-word block read. Collision {CMACO,CMRMI} resolved by section-order run + CMLMI/CMRMI L/R pair
                0x23,   // CMBUS / TBUS         043B   <- promoted 2026-08-09: Test Bus (5.3.31). Collision {CMAST,CMBUS} resolved: TBUF(5.3.30) is CMBUF at 0x33, leaving TBUS for 0o43
                0x24,   // CMR16 / RAIB16       044B   <- carved 2026-08-09: read 16-bit result (5.3.32; collision w/CMATE, resolved by behavior + CMR32 twin)
                0x25,   // CMR32                045B   <- carved 2026-08-09: read 32-bit result (sole CM*=045)
                0x26,   // CML16                046B   <- carved 2026-08-09: load/write 16-bit (write twin of CMR16, sole CM*=046)
                0x27,   // CML32                047B   <- carved 2026-08-09: load/write 32-bit (write twin of CMR32, sole CM*=047)
                0x28,   // CMRAS / RASTS        050B   <- carved 2026-08-09: read one word from HW (0x7852). Expansion CONFIRMED = Read ASTS (5.3.38); read-status behavior agrees
                0x29,   // CMLDM / LMODE        051B   <- carved 2026-08-09: word split to two byte ports. Expansion CONFIRMED = Load MODE (5.3.39)
                0x2A,   // CMLDC / LCON         052B   <- Load CON (5.3.40); was recorded as LOCSM
                0x2B,   // CMWMP / WMPM         053B   <- carved 2026-08-09: MFbus-write via 0x70AA. Expansion CONFIRMED = Write Multiport (5.3.41); write twin of CMRMP
                0x2C,   // CMRMP / RMPM         054B   <- carved 2026-08-09: read long, return long. Expansion CONFIRMED = Read Multiport (5.3.42); read twin of CMWMP
                0x2D,   // CMSET / SETTRAC      055B   <- carved 2026-08-09: read 3-word block into descriptor. Expansion CONFIRMED = Set Trace Selector (5.3.44)
                0x30,   // RTEST                060B
                0x31,   // ENKICK               061B
                0x32,   // DISKICK              062B
                0x33,   // CMBUF / TBUF         063B   <- promoted 2026-08-09: Test Buffer (5.3.30). Sole CM*=063; the write-read-verify buffer transaction is consistent with a buffer test
                0x36,   // STARTMIC             066B   <- the real STARTMIC
                0x37,   // CMLOO / LOOP         067B   <- carved 2026-08-09: sets busy flag 0x113138, ACK. Expansion CONFIRMED = LOOP (5.3.45)
                0x38,   // CMSPE                070B   <- carved 2026-08-09: byte-param status-gated action (sole CM*=070). CAVEAT: no 5.3.x command begins "SPE" - name is SINTRAN's, manual mnemonic unmatched
                0x39,   // CPURES               071B
                0x3A,   // CMTES / TESTMPM      072B   <- carved 2026-08-09: memory write-verify sweep. Expansion CONFIRMED = TESTMPM (5.3.43)
                0x3B,   // CMCCD / DCCD         073B   <- carved 2026-08-09: guarded 8-word block read+checksum. Expansion CONFIRMED = DCCD (5.3.21)
                0x3D,   // CMRPR                075B   <- carved 2026-08-09: identify/version report (8-byte ID @0x13BF4 + " I01") (sole CM*=075). CAVEAT: no 5.3.x command begins "RPR" - name is SINTRAN's, manual mnemonic unmatched
            };

            for (int i = 0; i < namedByTheNd100Carve.Length; i++)
            {
                byte cmd = namedByTheNd100Carve[i];

                // The three runs the chain walk from 0x4D50 produced.
                bool defined = (cmd >= 0x0D && cmd <= 0x18)
                            || (cmd >= 0x1B && cmd <= 0x2D)
                            || (cmd >= 0x30 && cmd <= 0x3E);

                Assert.That(defined, Is.True,
                            $"command 0x{cmd:X2} is named by the ND-100 carve but falls in a "
                            + "gap of the 68000 dispatcher chain - the two carves disagree");
            }
        }

        /// <summary>
        /// <c>CON5IDENT</c>'s system-parameter message must be accepted as a command.
        /// </summary>
        /// <remarks>
        /// The card must not print its undefined-command complaint, and it must answer.
        /// What the parameters mean to a card with no ND-5000 behind it is a separate
        /// question this does not touch.
        /// </remarks>
        [Test]
        public void Con5Ident_SystemParameterMessageIsAccepted()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = Attach(machine);
            ArmTracer(machine);

            string traced = SendAndTrace(machine, peer, Con5IdentBody);

            Assert.That(traced, Does.Not.Contain("Undefined ACCP command"),
                        $"0x0E (CMSYSPAR) is a defined command. Got:\n{traced}");
            Assert.That(traced, Does.Contain("from ACCP"),
                        $"the card must answer CMSYSPAR. Got:\n{traced}");
        }

        /// <summary>
        /// <c>XRS5CPU</c>'s CPU-reset command must be accepted and answered.
        /// </summary>
        /// <remarks>
        /// <b>What this deliberately does NOT assert.</b> There is no ND-5000 attached,
        /// so nothing is actually reset. Asserting an observable reset effect would mean
        /// inventing one. The honest claim is the one made here: the command reaches the
        /// dispatcher, is not refused, and produces a reply.
        /// </remarks>
        [Test]
        public void XrsCpu_ResetCommandIsAccepted()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = Attach(machine);
            ArmTracer(machine);

            string traced = SendAndTrace(machine, peer, CpuResetBody);

            Assert.That(traced, Does.Not.Contain("Undefined ACCP command"),
                        $"0x39 (CPURES) is a defined command. Got:\n{traced}");
            Assert.That(traced, Does.Contain("from ACCP"),
                        $"the card must answer CPURES. Got:\n{traced}");
        }

        /// <summary>
        /// <c>ALIVE</c> must answer with nak code <b>7</b> — "not alive" — because the
        /// microprogram is not running on a card with no ND-5000 behind it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>This is the strongest single result on this channel so far.</b> ND-05.020.01
        /// §5.3.26 documents exactly one Messnak code for ALIVE: <c>7 = NOT alive
        /// (stopped)</c>. The card, running its own firmware with no knowledge of that
        /// manual, answers <c>FF 07 10 11</c>.
        /// </para>
        /// <para>
        /// It settles two things that were previously flagged UNVERIFIED in
        /// <see cref="AccpOctobusTraceTests"/>:
        /// </para>
        /// <list type="bullet">
        ///   <item><description><c>0xFF</c> in byte 0 really is the error/nak marker — it
        ///   was a guess, explicitly not asserted, until now.</description></item>
        ///   <item><description>byte 1 is the <b>Messnak code</b> from the manual's tables.
        ///   An undefined command answers <c>FF 06</c>; ALIVE with a stopped microprogram
        ///   answers <c>FF 07</c>. Those are different documented codes, and the card picks
        ///   the right one for each.</description></item>
        /// </list>
        /// <para>
        /// <c>10 11</c> is the constant trailer seen on every nak reply.
        /// </para>
        /// </remarks>
        [Test]
        public void Alive_AnswersNakCode7BecauseTheMicroprogramIsNotRunning()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = Attach(machine);

            byte[] reply = SendAndDecode(machine, peer, AliveBody);

            Assert.That(reply, Is.Not.Null, "ALIVE must produce a decodable reply");
            Assert.That(reply!.Length, Is.GreaterThanOrEqualTo(2),
                        $"a nak reply carries at least [marker][code]. Got [ {Hex(reply)}]");

            Assert.That(reply[0], Is.EqualTo(0xFF),
                        $"byte 0 must be the nak marker. Got [ {Hex(reply)}]");
            Assert.That(reply[1], Is.EqualTo(0x07),
                        "ND-05.020.01 §5.3.26 defines Messnak 7 = NOT alive, and the "
                        + $"microprogram is not running here. Got [ {Hex(reply)}]");
        }

        /// <summary>
        /// The two commands SINTRAN sends during boot must both acknowledge with a
        /// single zero status byte.
        /// </summary>
        /// <remarks>
        /// The manual lists both as "ack, none" — an acknowledgement carrying no data.
        /// The card answers <c>00</c> to each, which is that acknowledgement: status
        /// zero, nothing following. Contrast the nak shape <c>FF &lt;code&gt; 10 11</c>.
        /// </remarks>
        [Test]
        public void Con5IdentAndCpuReset_AcknowledgeWithStatusZero()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = Attach(machine);

            byte[][] bodies = { Con5IdentBody, CpuResetBody };
            string[] names = { "CMSYSPAR (CON5IDENT)", "CPURES (XRS5CPU)" };

            for (int i = 0; i < bodies.Length; i++)
            {
                byte[] reply = SendAndDecode(machine, peer, bodies[i]);

                Assert.That(reply, Is.Not.Null, $"{names[i]} must produce a reply");
                Assert.That(reply!.Length, Is.EqualTo(1),
                            $"{names[i]} is documented as \"ack, none\". Got [ {Hex(reply)}]");
                Assert.That(reply[0], Is.EqualTo(0x00),
                            $"{names[i]} must acknowledge with status 0. Got [ {Hex(reply)}]");
            }
        }

        /// <summary>
        /// A message with no body at all drives the card into its own communication-error
        /// recovery, which performs a software reset and reboots.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The card prints, in order:
        /// </para>
        /// <code>
        /// Communication error at address     6FE4H
        /// ACCP Software Reset performed
        /// CPU model: ND-5900
        /// Communication ACCP-ND100 started. Version: December 5, 1988
        /// ACCP:
        /// </code>
        /// <para>
        /// So an empty body is not ignored and does not merely draw a complaint — the
        /// firmware treats it as a protocol error serious enough to restart itself. That
        /// is worth locking down: it is a real, reproducible behaviour of the real
        /// firmware, and it is the kind of thing a later change to the receive path could
        /// silently break.
        /// </para>
        /// <para>
        /// It also recovers cleanly — the banner and prompt come back, and the CPU model
        /// is re-derived from the peer — so this is a controlled restart, not a crash.
        /// </para>
        /// </remarks>
        [Test]
        public void EmptyBody_MakesTheCardResetItselfAndRecover()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = Attach(machine);
            ArmTracer(machine);

            int before = machine.ConsoleText.Length;
            peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                             ObconReceiveBuffer.AccessProcessorCmd,
                             System.Array.Empty<byte>());
            machine.Run(60_000_000);

            string traced = machine.ConsoleText.Substring(before);
            TestContext.Out.WriteLine("=== console after an empty-body message ===");
            TestContext.Out.WriteLine(traced);

            Assert.That(traced, Does.Contain("Communication error"),
                        $"an empty body must raise the firmware's communication error. Got:\n{traced}");
            Assert.That(traced, Does.Contain("ACCP Software Reset performed"),
                        $"the firmware recovers by resetting itself. Got:\n{traced}");

            // And it must come back, or "reset" would really mean "died".
            Assert.That(traced, Does.Contain("Communication ACCP-ND100 started"),
                        $"the card must reboot after the reset. Got:\n{traced}");
            Assert.That(traced, Does.Contain("ACCP:"),
                        $"and reach its prompt again. Got:\n{traced}");
        }

        /// <summary>
        /// Reports what the four real SINTRAN commands actually reply.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Diagnostic: passes unconditionally, exists for its output.
        /// </para>
        /// <para>
        /// <c>RTEST</c> is the interesting one, and <b>it did not come out as expected —
        /// that result is left standing rather than explained away.</b>
        /// </para>
        /// <para>
        /// Measured 2026-08-02: the reply is <c>00 00 00</c>, i.e. an ack followed by a
        /// 2-byte status of <c>0x0000</c> — the manual's "0 = OK". The SHAPE matches
        /// ND-05.020.01 §5.3.54 exactly (ack + 2-byte selftest status). But the same card
        /// prints <c>Selftest failed. Selftest status: 077FH</c> on its own console during
        /// boot, and the MFbus discovery complaint word carries the same <c>0x077F</c>.
        /// </para>
        /// <para>
        /// <b>RESOLVED — and the fault was in this diagnostic, not the card.</b> See
        /// <see cref="AccpSelftestStatusTests"/>. Both the RTEST arm (ROM 0x6632) and the
        /// console summary (ROM 0xF1A4) read the SAME word, <c>0x001131E2</c>. Sent as
        /// the first command after boot, RTEST answers <c>00 07 7F</c> — exact agreement
        /// with the console.
        /// </para>
        /// <para>
        /// The <c>0x0000</c> seen here is an artifact of this test's own ordering:
        /// <b>CMSYSPAR and CPURES both clear the status word</b>, and both run before
        /// RTEST in the loop below. ALIVE does not. So this diagnostic measures a card
        /// whose status it has already wiped.
        /// </para>
        /// <para>
        /// It is left in that order deliberately, because the sequence is still a useful
        /// record of the four replies — but nothing here should be read as RTEST's true
        /// answer. That lives in <see cref="AccpSelftestStatusTests"/>, on a machine
        /// where nothing has run first.
        /// </para>
        /// </remarks>
        [Test]
        public void Diag_WhatTheRealSintranCommandsReply()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = Attach(machine);

            TestContext.Out.WriteLine("=== console selftest line, for comparison with RTEST ===");
            string console = machine.ConsoleText;
            int at = console.IndexOf("Selftest ");
            TestContext.Out.WriteLine(at >= 0
                ? console.Substring(at, System.Math.Min(60, console.Length - at)).Split('\n')[0]
                : "(no selftest line found)");
            TestContext.Out.WriteLine("");

            byte[][] bodies = { Con5IdentBody, CpuResetBody, AliveBody, ReadSelftestBody };
            string[] names = { "CMSYSPAR (CON5IDENT)", "CPURES (XRS5CPU)", "ALIVE", "RTEST" };

            for (int i = 0; i < bodies.Length; i++)
            {
                int seen = peer.Requests.Count;
                peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                 ObconReceiveBuffer.AccessProcessorCmd,
                                 bodies[i]);
                machine.Run(12_000_000);

                TestContext.Out.WriteLine($"--- {names[i]}  body=[ {Hex(bodies[i])}] ---");
                bool any = false;
                for (int r = seen; r < peer.Requests.Count; r++)
                {
                    AccpMfBusControllerPeer.DecodedRequest got = peer.Requests[r];
                    TestContext.Out.WriteLine($"   reply cmd={got.Cmd} ownCmd={got.OwnCmd} "
                                              + $"content=[ {Hex(got.Content)}]");
                    any = true;
                }
                if (!any) TestContext.Out.WriteLine("   (no reply decoded)");
            }

            Assert.Pass();
        }

        /// <summary>
        /// Reports how the card handles an empty body and an over-long one.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Diagnostic: passes unconditionally, exists for its output.
        /// </para>
        /// <para>
        /// The CMD-3 receive buffer is 319 bytes (ROM 0x0CF8). What the firmware does
        /// with a body longer than that is <b>not carved</b>, so this reports the
        /// behaviour instead of asserting an invented one.
        /// </para>
        /// <para>
        /// <b>Measured 2026-08-02, and the long cases did NOT reach the card.</b> Both the
        /// 319-byte and the 320-byte body report <c>every frame queued : False</c> — the
        /// <b>test peer's</b> transmit FIFO fills long before the message is complete, so
        /// the card never sees a whole message and the console stays silent. That is a
        /// limitation of <see cref="AccpMfBusControllerPeer"/>, <b>not</b> a refusal by
        /// the firmware, and it must not be read as one. Testing the real buffer boundary
        /// needs a peer that drains its FIFO while sending; until then the 319/320 rows
        /// below carry no information about the card.
        /// </para>
        /// <para>
        /// The empty-body case DID reach the card, and its behaviour is now locked in by
        /// <see cref="EmptyBody_MakesTheCardResetItselfAndRecover"/>.
        /// </para>
        /// </remarks>
        [Test]
        public void Diag_CommandBufferBoundaries()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = Attach(machine);
            ArmTracer(machine);

            // An empty body has no command byte at all.
            Report(machine, peer, "empty body", System.Array.Empty<byte>());

            // A body that exactly fills the buffer, and one byte more. Command byte is
            // a defined, inert one so any complaint is about the LENGTH, not the code.
            Report(machine, peer, "319-byte body", Filled(319));
            Report(machine, peer, "320-byte body", Filled(320));

            // And a normal one afterwards, to show whether the card is still healthy.
            Report(machine, peer, "normal ALIVE after the boundary probes", AliveBody);

            Assert.Pass();
        }

        /// <summary>Builds a body of <paramref name="length"/> bytes starting with ALIVE.</summary>
        /// <param name="length">Total body length in bytes.</param>
        /// <returns>The body.</returns>
        private static byte[] Filled(int length)
        {
            byte[] body = new byte[length];
            body[0] = 0x1F;                                  // ALIVE - defined and inert
            for (int i = 1; i < length; i++) body[i] = 0x00;
            return body;
        }

        /// <summary>Sends a body and prints everything observable about the outcome.</summary>
        /// <param name="machine">Machine under test.</param>
        /// <param name="peer">Attached controller peer.</param>
        /// <param name="label">Label for the report.</param>
        /// <param name="body">Message body.</param>
        private static void Report(AccpMachine machine, AccpMfBusControllerPeer peer,
                                   string label, byte[] body)
        {
            int before = machine.ConsoleText.Length;
            int seen = peer.Requests.Count;

            bool queued = peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                           ObconReceiveBuffer.AccessProcessorCmd,
                                           body);
            machine.Run(12_000_000);

            string traced = machine.ConsoleText.Substring(before)
                                   .Replace("\r", "").Replace("\n", " | ").Trim();

            TestContext.Out.WriteLine($"--- {label} ({body.Length} bytes) ---");
            TestContext.Out.WriteLine($"   every frame queued : {queued}");
            TestContext.Out.WriteLine($"   replies decoded    : {peer.Requests.Count - seen}");
            TestContext.Out.WriteLine($"   console            : {traced}");
        }

        /// <summary>Sends a body and returns the content of the first reply decoded.</summary>
        /// <param name="machine">Machine under test.</param>
        /// <param name="peer">Attached controller peer.</param>
        /// <param name="body">Message body.</param>
        /// <returns>The reply content, or <see langword="null"/> when nothing was decoded.</returns>
        private static byte[] SendAndDecode(AccpMachine machine, AccpMfBusControllerPeer peer,
                                            byte[] body)
        {
            int seen = peer.Requests.Count;

            Assert.That(peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                         ObconReceiveBuffer.AccessProcessorCmd,
                                         body),
                        Is.True, "every frame of the message must reach the FIFO");

            machine.Run(20_000_000);

            if (peer.Requests.Count > seen)
            {
                AccpMfBusControllerPeer.DecodedRequest got = peer.Requests[seen];
                TestContext.Out.WriteLine($"body [ {Hex(body)}] -> cmd={got.Cmd} "
                                          + $"ownCmd={got.OwnCmd} content=[ {Hex(got.Content)}]");
                return got.Content;
            }

            TestContext.Out.WriteLine($"body [ {Hex(body)}] -> (no reply decoded)");
            return null!;
        }

        /// <summary>Formats bytes as space-separated hex.</summary>
        /// <param name="data">Bytes to format.</param>
        /// <returns>The formatted string.</returns>
        private static string Hex(byte[] data)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < data.Length; i++) sb.Append($"{data[i]:X2} ");
            return sb.ToString();
        }

        /// <summary>Boots a machine with a controller peer answering CPU-model digit 9.</summary>
        /// <param name="machine">Machine to boot.</param>
        /// <returns>The attached peer.</returns>
        private static AccpMfBusControllerPeer Attach(AccpMachine machine)
        {
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            long total = 0;
            while (total < 200_000_000L)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
                if (machine.ConsoleText.Contains("ACCP:")) break;
            }

            Assert.That(machine.ConsoleText, Does.Contain("ACCP:"),
                        "never reached the ACCP prompt - nothing below can be trusted");
            machine.Run(4_000_000);
            return peer;
        }

        /// <summary>Arms the card's own octobus tracer so the console carries the frames.</summary>
        /// <param name="machine">Machine to drive.</param>
        private static void ArmTracer(AccpMachine machine)
        {
            Type(machine, "TRACE-COMMUNICATION-DATA\r");
            Type(machine, "YES\r");
            Assert.That(machine.ReadWordBE(0x001143B4), Is.EqualTo(1),
                        "the tracer must be armed or there is nothing to observe");
        }

        /// <summary>Sends a body with the tracer armed and returns the console text it produced.</summary>
        /// <param name="machine">Machine under test.</param>
        /// <param name="peer">Attached controller peer.</param>
        /// <param name="body">Message body.</param>
        /// <returns>Console text produced by the exchange.</returns>
        private static string SendAndTrace(AccpMachine machine, AccpMfBusControllerPeer peer,
                                           byte[] body)
        {
            int before = machine.ConsoleText.Length;

            Assert.That(peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                         ObconReceiveBuffer.AccessProcessorCmd,
                                         body),
                        Is.True, "every frame of the message must reach the FIFO");

            machine.Run(20_000_000);
            string traced = machine.ConsoleText.Substring(before);
            TestContext.Out.WriteLine($"=== body [ {Hex(body)}] ===");
            TestContext.Out.WriteLine(traced);
            return traced;
        }

        /// <summary>Types a line at the console and lets the reply settle.</summary>
        /// <param name="machine">Machine to drive.</param>
        /// <param name="line">Line to type, including the terminating CR.</param>
        private static void Type(AccpMachine machine, string line)
        {
            for (int i = 0; i < line.Length; i++)
            {
                machine.PrimaryConsole.TryWriteByte((byte)line[i]);
                machine.Run(600_000);
            }

            long spent = 0;
            int lastLen = machine.ConsoleText.Length;
            long quietSince = 0;
            while (spent < 40_000_000L)
            {
                long ran = machine.Run(512 * 1024);
                if (ran == 0) break;
                spent += ran;
                if (machine.ConsoleText.Length != lastLen)
                {
                    lastLen = machine.ConsoleText.Length;
                    quietSince = spent;
                }
                else if (spent - quietSince > 8_000_000L)
                {
                    break;
                }
            }
        }
    }
}
