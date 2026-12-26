//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.NorskData.OBCON;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The firmware's own octobus tracer, driven from the console command
    /// <c>TRACE-COMMUNICATION-DATA</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The ACCP can narrate its own octobus traffic to the console. The command is in
    /// the ROM's command table at 0x13357:
    /// </para>
    /// <code>
    /// TRACE-COMMUNICATION-DATA &lt;Trace Octobus communication to consol? (y/n)&gt;
    /// </code>
    /// <para>
    /// (the firmware's own spelling of "consol"). Answering YES writes 1 to the trace
    /// flag at 0x001143B4 (0x9D84), NO clears it (0x9D8E). Eleven sites read the flag,
    /// including both directions of the multibyte path — <c>Areceive</c> at 0x1095A and
    /// 0x10A3A on the way in, and <c>OctoTxTracePrint_fromACCP_A</c> / <c>_B</c> at
    /// 0x11078 and 0x110C0 on the way out.
    /// </para>
    /// <para>
    /// <b>Why this matters more than the output itself.</b> Every other window we have
    /// into the octobus path is our own instrumentation, which can only show what we
    /// already decided to model. This one is the card describing itself. When a future
    /// protocol question comes up, turning this on is the cheapest first move —
    /// so these tests exist to keep the capability working and to document how to
    /// reach it.
    /// </para>
    /// <para>
    /// The flag lives in SRAM, so it cannot be pre-seeded: the firmware's walk-test
    /// zero-fills 0x110000-0x117FFF during boot and would wipe it. It has to be set
    /// through the command, after the prompt appears.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpOctobusTraceTests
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

        /// <summary>Address of the trace flag in SRAM, written by the console command.</summary>
        private const uint TraceFlagAddress = 0x001143B4;

        /// <summary>
        /// Turning the tracer on through the console command must set the flag the
        /// receive and transmit paths test.
        /// </summary>
        /// <remarks>
        /// This is the assertion that keeps the capability honest. It does not care
        /// what the tracer prints — only that the documented command reaches the
        /// documented flag, so the eleven read sites will fire.
        /// </remarks>
        [Test]
        public void TraceCommand_SetsTheFlagTheOctobusPathReads()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            Assert.That(RunToPrompt(machine), Is.True, "never reached the ACCP prompt");

            // The flag is cleared by the boot-time zero-fill, so it must start at 0 -
            // otherwise a pass below would prove nothing.
            Assert.That(machine.ReadWordBE(TraceFlagAddress), Is.Zero,
                        "trace flag should be clear after boot");

            string answer = SendCommand(machine, "TRACE-COMMUNICATION-DATA\r");
            TestContext.Out.WriteLine("=== TRACE-COMMUNICATION-DATA ===");
            TestContext.Out.WriteLine(answer);

            string enabled = SendCommand(machine, "YES\r");
            TestContext.Out.WriteLine("=== after YES ===");
            TestContext.Out.WriteLine(enabled);

            Assert.That(answer + enabled, Does.Not.Contain("Illegal"),
                        $"TRACE-COMMUNICATION-DATA must be a legal command. Got:\n{answer}{enabled}");

            Assert.That(machine.ReadWordBE(TraceFlagAddress), Is.EqualTo(1),
                        "YES must set the trace flag at 0x001143B4 (firmware 0x9D84)");

            // And NO must clear it again - a one-way flag would be a modelling bug we
            // would rather find here than half way through a protocol investigation.
            string disabled = SendCommand(machine, "TRACE-COMMUNICATION-DATA\r");
            disabled += SendCommand(machine, "NO\r");
            TestContext.Out.WriteLine("=== after NO ===");
            TestContext.Out.WriteLine(disabled);

            Assert.That(machine.ReadWordBE(TraceFlagAddress), Is.Zero,
                        "NO must clear the trace flag (firmware 0x9D8E)");
        }

        /// <summary>
        /// Turns the tracer on and then makes octobus traffic happen, reporting
        /// whatever the card says about it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Diagnostic: passes unconditionally and exists for its output. CHECK-ALIVE is
        /// the cheapest console command that puts a message on the bus, so it is the
        /// natural thing to trace.
        /// </para>
        /// <para>
        /// The known trace fragment is the string at 0x123EA, " to ACCP", printed after
        /// the raw frame word by the receive path. If that appears, the tracer is
        /// genuinely narrating frames rather than just toggling a flag.
        /// </para>
        /// </remarks>
        [Test]
        public void Diag_TraceOutputWhileTheBusIsBusy()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            if (!RunToPrompt(machine))
            {
                TestContext.Out.WriteLine("never reached the prompt - nothing to report");
                Assert.Pass();
                return;
            }

            SendCommand(machine, "TRACE-COMMUNICATION-DATA\r");
            SendCommand(machine, "YES\r");

            bool armed = machine.ReadWordBE(TraceFlagAddress) == 1;
            TestContext.Out.WriteLine($"trace flag armed : {armed}");

            // Drive traffic INTO the card. CHECK-ALIVE is refused before the
            // microprogram is started ("Microprogram is not started"), so it produces
            // no bus traffic to trace - an unsolicited message from the peer does.
            int before = machine.ConsoleText.Length;

            bool sent3 = peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                          ObconReceiveBuffer.AccessProcessorCmd,
                                          new byte[] { 0x03, 0x02 });
            TestContext.Out.WriteLine($"sent a CMD-3 message : {sent3}");
            machine.Run(20_000_000);

            bool sent5 = peer.SendMessage(ObconReceiveBuffer.MfBusDiscoveryCmd,
                                          ObconReceiveBuffer.MfBusDiscoveryCmd,
                                          new byte[] { 0x00, 0x09 });
            TestContext.Out.WriteLine($"sent a CMD-5 message : {sent5}");
            machine.Run(20_000_000);

            string traced = machine.ConsoleText.Substring(before);
            TestContext.Out.WriteLine("=== console while tracing, after two inbound messages ===");
            TestContext.Out.WriteLine(traced);

            TestContext.Out.WriteLine($"frames the peer saw   : {peer.Requests.Count}");
            TestContext.Out.WriteLine($"frames the peer sent  : {peer.RepliedFrameCount}");
            TestContext.Out.WriteLine($"contains \" to ACCP\"   : {traced.Contains(" to ACCP")}");

            Assert.Pass();
        }

        /// <summary>
        /// An inbound message on CMD 3 is parsed as an ACCP COMMAND, and the card
        /// answers on the same CMD.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the first exercise of the CMD-3 side — SINTRAN-to-ACCP command
        /// traffic, the 319-byte buffer connected at ROM 0x0CF8. Everything before this
        /// only drove CMD 5, the MFbus discovery channel.
        /// </para>
        /// <para>
        /// <b>What the card's own tracer showed.</b> Sending content <c>03 02</c> on
        /// CMD 3 produces, on the console:
        /// </para>
        /// <code>
        /// 8233 0203 0202 0203 0202 8223   to ACCP     (the message going in)
        ///     Undefined ACCP command received:
        ///     Octal: 003B   Hexadecimal: 03H
        /// 8233 0203 0204 02FF 0206 0210 0211 8223   from ACCP   (the answer)
        /// </code>
        /// <para>
        /// So on this channel <b>content byte 0 is an ACCP command number</b>: the card
        /// echoes it back in the complaint as <c>03H</c>. The reply is a well-formed
        /// multibyte message with own-CMD 3 and content <c>FF 06 10 11</c>.
        /// </para>
        /// <para>
        /// <b>What this does NOT settle.</b> The open question about the discovery
        /// request's content byte <c>0x03</c> is about an OUTBOUND message on CMD 5.
        /// This is an INBOUND message on CMD 3. The two channels need not use the same
        /// content layout, and the evidence here says nothing about the other one.
        /// Do not let "byte 0 is a command on CMD 3" quietly become "byte 0 is a
        /// command on CMD 5" — that is exactly the inference the 0x03 investigation has
        /// been trying not to make.
        /// </para>
        /// <para>
        /// UNVERIFIED: the meaning of the reply bytes <c>FF 06 10 11</c>. <c>FF</c>
        /// being an error/undefined status is a guess and is not asserted.
        /// </para>
        /// </remarks>
        [Test]
        public void Cmd3_IsAnAccpCommandChannelAndTheCardAnswers()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            Assert.That(RunToPrompt(machine), Is.True, "never reached the ACCP prompt");

            // Arm the card's own tracer so the console carries the frames. Without it
            // the complaint still appears but the frames do not, and this test is
            // about both.
            SendCommand(machine, "TRACE-COMMUNICATION-DATA\r");
            SendCommand(machine, "YES\r");
            Assert.That(machine.ReadWordBE(TraceFlagAddress), Is.EqualTo(1),
                        "the tracer must be armed or there is nothing to observe");

            int before = machine.ConsoleText.Length;
            int framesBefore = peer.TransmittedFrameCount;

            // 0x03 is deliberately NOT a defined ACCP command - an undefined one gives
            // a visible, unambiguous answer, where a defined one might do work whose
            // side effects we cannot yet check.
            Assert.That(peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                         ObconReceiveBuffer.AccessProcessorCmd,
                                         new byte[] { 0x03, 0x02 }),
                        Is.True, "every frame of the CMD-3 message must reach the FIFO");

            machine.Run(20_000_000);
            string traced = machine.ConsoleText.Substring(before);
            TestContext.Out.WriteLine("=== console after an inbound CMD-3 message ===");
            TestContext.Out.WriteLine(traced);

            // The card parsed content byte 0 as a command, and said so.
            Assert.That(traced, Does.Contain("Undefined ACCP command received"),
                        $"CMD 3 content byte 0 must be read as a command. Got:\n{traced}");

            // And it echoed the value back, which is what proves it read OUR byte
            // rather than complaining about something incidental.
            Assert.That(traced, Does.Contain("03H"),
                        $"the complaint must name the command we sent (0x03). Got:\n{traced}");

            // The tracer must show the message arriving...
            Assert.That(traced, Does.Contain("to ACCP"),
                        "the armed tracer must narrate the inbound frames");

            // ...and the card must ANSWER, which is the part that shows CMD 3 is a
            // two-way command channel rather than a sink.
            Assert.That(traced, Does.Contain("from ACCP"),
                        $"the card must reply on CMD 3. Got:\n{traced}");

            Assert.That(peer.TransmittedFrameCount, Is.GreaterThan(framesBefore),
                        "the reply must actually reach the peer, not just the console");
        }

        /// <summary>
        /// ACCP command <c>0x3E</c> reports the CPU model, and it is the converter
        /// between the card's internal representation and the packed byte SINTRAN uses.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Carved at 0x66BA-0x6712. On the success path the card builds one byte:
        /// </para>
        /// <code>
        /// 000066ee  move.b (0x001131f6).l,D0b   ; CPU class  (a BYTE, not a word)
        /// 000066f8  lsl.w  #0x4,D0w             ; class &lt;&lt; 4
        /// 000066fa  move.w (0x001131f8).l,D1w   ; identity word, e.g. 0x5900
        /// 00006700  asr.w  #0x8,D1w             ; -&gt; 0x59
        /// 00006702  moveq  #0xf,D2
        /// 00006704  and.w  D2w,D1w              ; -&gt; 0x09, the bare model digit
        /// 00006706  or.w   D0w,D1w              ; (class &lt;&lt; 4) | digit
        /// </code>
        /// <para>
        /// <b>This reconciles the two CPU-model encodings.</b> The MFbus discovery reply
        /// carries the BARE digit (<c>0x09</c>) and the firmware widens it to an
        /// identity word with <c>0x5000 | (digit &lt;&lt; 8)</c>. SINTRAN's WRSYSINFO
        /// encoding is a PACKED byte — bits 0-3 model digit, bits 4-5 CPU type. They
        /// are not rival conventions to be reconciled by guesswork: command 0x3E is the
        /// converter, and it lives on the card.
        /// </para>
        /// <para>
        /// Note also that the class at 0x001131F6 is read with <c>move.b</c> — it is a
        /// BYTE. Reading it as a word picks up the neighbouring zero and yields
        /// 0x0300 for class 3.
        /// </para>
        /// <para>
        /// The failure arms are carved too and are asserted here only in shape, not in
        /// meaning: <c>0xFF 0x0B</c> when the model was never confirmed (0x1131FA = 0,
        /// branch at 0x66E2 -&gt; 0x6714), <c>0xFF 0x31</c> when the class is 0
        /// (0x66DA -&gt; 0x672C), and <c>0xFF 0x06</c> for an undefined command
        /// (0x6746). This test runs with a peer that answers digit 9, so it takes the
        /// success path.
        /// </para>
        /// </remarks>
        [Test]
        public void Cmd3_Command3EReportsThePackedCpuModelByte()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;

            // Digit 9 -> identity word 0x5900. Digit 9 is used rather than 8 because
            // 0x5800 is also the firmware's hard-coded default, so a pass on 8 would
            // not prove the discovery reply was consumed.
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            Assert.That(RunToPrompt(machine), Is.True, "never reached the ACCP prompt");

            // The success arm requires a confirmed model, so check the preconditions
            // rather than letting a failure arm masquerade as a pass.
            ushort identity = machine.ReadWordBE(0x001131F8);
            ushort confirmed = machine.ReadWordBE(0x001131FA);
            byte cpuClass = (byte)(machine.ReadWordBE(0x001131F6) >> 8);

            TestContext.Out.WriteLine($"identity word 0x1131F8 : 0x{identity:X4}");
            TestContext.Out.WriteLine($"confirmed     0x1131FA : {confirmed}");
            TestContext.Out.WriteLine($"class byte    0x1131F6 : {cpuClass}");

            Assert.That(identity, Is.EqualTo(0x5900),
                        "the peer answered digit 9, so the identity word must be 0x5900");
            Assert.That(confirmed, Is.EqualTo(1),
                        "the model must be confirmed or 0x3E takes the 0xFF 0x0B arm");
            Assert.That(cpuClass, Is.Not.Zero,
                        "class 0 would take the 0xFF 0x31 arm");

            // What the card WOULD emit, computed the way the firmware does it.
            int expectedPacked = (cpuClass << 4) | ((identity >> 8) & 0x0F);
            TestContext.Out.WriteLine($"packed byte 0x3E should emit : 0x{expectedPacked:X2}");

            // Class 3 + digit 9 is 0x39, which is also ASCII '9'. That collision is a
            // documented trap: every type-3 model reads as a plausible ASCII digit.
            Assert.That(expectedPacked, Is.EqualTo(0x39),
                        "class 3 with digit 9 packs to 0x39 - and that is NOT ASCII, "
                        + "even though it looks like '9'");

            SendCommand(machine, "TRACE-COMMUNICATION-DATA\r");
            SendCommand(machine, "YES\r");

            int before = machine.ConsoleText.Length;
            Assert.That(peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                         ObconReceiveBuffer.AccessProcessorCmd,
                                         new byte[] { 0x3E }),
                        Is.True, "the 0x3E command message must reach the FIFO");

            machine.Run(20_000_000);
            string traced = machine.ConsoleText.Substring(before);
            TestContext.Out.WriteLine("=== console after ACCP command 0x3E ===");
            TestContext.Out.WriteLine(traced);

            // 0x3E is a DEFINED command, so the card must not complain about it.
            Assert.That(traced, Does.Not.Contain("Undefined ACCP command"),
                        $"0x3E is a defined command (0x66BA). Got:\n{traced}");

            // And it must answer.
            Assert.That(traced, Does.Contain("from ACCP"),
                        $"0x3E must produce a reply. Got:\n{traced}");
        }

        /// <summary>
        /// The complete ACCP command set, carved by enumerating the dispatcher's
        /// compare chain.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The dispatcher is a PLANC CASE compiled to a chain of
        /// <c>cmpi.b #imm,D0</c> + <c>bne</c>, each arm's <c>bne</c> pointing at the
        /// next. It was enumerated by WALKING that chain: head at <b>0x4D50</b>,
        /// following every branch target, terminating at the default arm <b>0x6746</b>.
        /// 46 arms.
        /// </para>
        /// <para>
        /// Defined commands form three contiguous runs: <c>0D-18</c>, <c>1B-2D</c>,
        /// <c>30-3E</c>.
        /// </para>
        /// <para>
        /// <b>Two earlier mistakes are recorded here so they are not repeated.</b>
        /// First, a byte-pattern scan over a guessed window (0x4E00 upward) missed the
        /// <c>0x13</c> arm at 0x4D50 because the chain starts lower than assumed — the
        /// running card caught it, printing nothing where a refusal was expected.
        /// Second, that scan was "cross-checked" against the 46 cross-references to the
        /// common exit at 0x6878, which proves nothing: arms reach the exit indirectly
        /// (the 0x13 arm goes via 0x4ED8), so the counts can agree while the set is
        /// wrong. Walking the chain is the only enumeration that is actually sound.
        /// </para>
        /// <para>
        /// <c>0x01</c> is NOT a command. A <c>cmpi.b #0x01</c> + <c>beq</c> at 0x63DC
        /// looks like a chain node to a pattern scan but is an inner test inside another
        /// handler.
        /// </para>
        /// </remarks>
        private static readonly byte[] DefinedCommands =
        {
            0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18,
            0x1B, 0x1C, 0x1D, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24,
            0x25, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x2B, 0x2C, 0x2D,
            0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39,
            0x3A, 0x3B, 0x3C, 0x3D, 0x3E,
        };

        /// <summary>
        /// Command numbers with no arm in the dispatcher chain, in 0x00-0x3F.
        /// </summary>
        private static readonly byte[] UndefinedCommands =
        {
            0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09,
            0x0A, 0x0B, 0x0C, 0x19, 0x1A, 0x2E, 0x2F, 0x3F,
        };

        /// <summary>
        /// Every command number with no dispatcher arm must be refused, and
        /// <c>0x03</c> must be among them.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This sweeps only the UNDEFINED numbers. Sweeping the defined ones would be a
        /// bad idea on a live card: they include microprogram start/stop and control
        /// store loads, so the sweep would hang the machine partway through and every
        /// later result would be meaningless. Undefined commands are inert by
        /// definition — the card complains and carries on — so they can all be sent to
        /// one booted machine.
        /// </para>
        /// <para>
        /// <b>Why it is worth asserting.</b> <c>0x03</c> being undefined is the one
        /// piece of hard evidence bearing on the discovery-request question: if that
        /// byte were an opcode in this namespace, it would have an arm here. It does
        /// not. That is a fact about the CMD-3 namespace and it stays a fact only as
        /// long as something checks it.
        /// </para>
        /// <para>
        /// It still does not prove what the byte means on CMD 5 — see
        /// <see cref="Cmd3_IsAnAccpCommandChannelAndTheCardAnswers"/>.
        /// </para>
        /// </remarks>
        [Test]
        public void Cmd3_EveryUndefinedCommandIsRefusedIncluding0x03()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            Assert.That(RunToPrompt(machine), Is.True, "never reached the ACCP prompt");

            // The static carve and the sweep list must agree with each other, or the
            // test is checking a stale table.
            Assert.That(DefinedCommands.Length, Is.EqualTo(46),
                        "walking the chain from 0x4D50 to the default arm at 0x6746 gives 46 arms");
            Assert.That(DefinedCommands.Length + UndefinedCommands.Length, Is.EqualTo(64),
                        "the two lists must partition 0x00-0x3F exactly");

            Assert.That(UndefinedCommands, Does.Contain((byte)0x03),
                        "0x03 must be in the undefined set - that is the point of this test");
            Assert.That(DefinedCommands, Does.Not.Contain((byte)0x03),
                        "0x03 must have no dispatcher arm");

            // Collect the whole sweep BEFORE asserting. Asserting inside the loop
            // stops at the first surprise and hides the rest, which is precisely the
            // information needed when the static carve and the running card disagree.
            bool[] complained = new bool[UndefinedCommands.Length];
            string[] replies = new string[UndefinedCommands.Length];

            for (int i = 0; i < UndefinedCommands.Length; i++)
            {
                byte cmd = UndefinedCommands[i];

                int before = machine.ConsoleText.Length;
                bool queued = peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                               ObconReceiveBuffer.AccessProcessorCmd,
                                               new byte[] { cmd });
                Assert.That(queued, Is.True, $"command 0x{cmd:X2} did not reach the FIFO");

                machine.Run(6_000_000);
                replies[i] = machine.ConsoleText.Substring(before);
                complained[i] = replies[i].Contains("Undefined ACCP command");
            }

            TestContext.Out.WriteLine("=== sweep of the undefined command numbers ===");
            for (int i = 0; i < UndefinedCommands.Length; i++)
            {
                string shown = replies[i].Replace("\r", "").Replace("\n", " | ").Trim();
                TestContext.Out.WriteLine($"cmd 0x{UndefinedCommands[i]:X2} refused={complained[i],-5} : {shown}");
            }

            for (int i = 0; i < UndefinedCommands.Length; i++)
            {
                Assert.That(complained[i], Is.True,
                            $"command 0x{UndefinedCommands[i]:X2} has no dispatcher arm, so the "
                            + $"card must refuse it. Got:\n{replies[i]}");
            }
        }

        /// <summary>
        /// Reports the actual reply bytes for a few defined commands, to settle whether
        /// the ACCP command numbers share the console command table's numbering.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Diagnostic: passes unconditionally, exists for its output.
        /// </para>
        /// <para>
        /// <b>The question.</b> The console command table (entries around 0x130FE, each
        /// a leading word plus a PLANC string descriptor) carries codes 0x03-0x46, and
        /// almost every code in 0x1F-0x3E also has an arm in the CMD-3 dispatcher. The
        /// console-only ones are exactly the interactive commands — HELP, VALUE,
        /// MAIN-FORMAT, SHOW-REGISTERS, LOOP-ON-NEXT-COMMAND, RESET-CPU — which is what
        /// a shared namespace would look like.
        /// </para>
        /// <para>
        /// <b>The conflict.</b> Console code 0x3E is <c>TEST-BUFFERS</c>, but the CMD-3
        /// arm for 0x3E (0x66B6, handler falling through at 0x66BE) reads the CPU class
        /// at 0x1131F6 and the identity word at 0x1131F8 and packs them. Those are not
        /// the same operation. Either the numbering is NOT shared, or the leading word
        /// of a console table entry is not a dispatch code at all.
        /// </para>
        /// <para>
        /// Reading the reply content decides it: a packed model byte for 0x3E means the
        /// carve is right and the console numbering is a different namespace.
        /// </para>
        /// </remarks>
        [Test]
        public void Diag_WhatDefinedCommandsActuallyReply()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            if (!RunToPrompt(machine))
            {
                TestContext.Out.WriteLine("never reached the prompt - nothing to report");
                Assert.Pass();
                return;
            }

            TestContext.Out.WriteLine($"identity word : 0x{machine.ReadWordBE(0x001131F8):X4}");
            TestContext.Out.WriteLine($"class byte    : {(byte)(machine.ReadWordBE(0x001131F6) >> 8)}");
            TestContext.Out.WriteLine("expected packed model byte if the 0x3E carve is right: 0x39");
            TestContext.Out.WriteLine("");

            // Read-only / inert commands only. Anything that starts, stops or loads the
            // microprogram would change the card's state and make later probes
            // meaningless - and would be a poor thing to do inside a test suite.
            // 0x3C is the decisive one. In the CONSOLE table 0x3C is
            // TRACE-COMMUNICATION-DATA, whose only observable effect is the flag at
            // 0x001143B4. If sending 0x3C over CMD 3 moves that flag, the two command
            // namespaces really are one shared enum; if it does not, they are separate
            // enums that merely overlap. Nothing else distinguishes the two readings
            // as cleanly, because the flag is a single bit we can read directly.
            ushort flagBefore = machine.ReadWordBE(TraceFlagAddress);
            TestContext.Out.WriteLine($"trace flag before 0x3C probe : {flagBefore}");

            byte[] probe = { 0x3E, 0x30, 0x1F, 0x3C };

            for (int i = 0; i < probe.Length; i++)
            {
                int seen = peer.Requests.Count;
                peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                 ObconReceiveBuffer.AccessProcessorCmd,
                                 new byte[] { probe[i] });
                machine.Run(12_000_000);

                TestContext.Out.WriteLine($"--- ACCP command 0x{probe[i]:X2} ---");
                bool any = false;
                for (int r = seen; r < peer.Requests.Count; r++)
                {
                    AccpMfBusControllerPeer.DecodedRequest got = peer.Requests[r];
                    System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    for (int b = 0; b < got.Content.Length; b++) sb.Append($"{got.Content[b]:X2} ");
                    TestContext.Out.WriteLine($"   reply cmd={got.Cmd} ownCmd={got.OwnCmd} "
                                              + $"content=[ {sb}]");
                    any = true;
                }
                if (!any) TestContext.Out.WriteLine("   (no reply decoded)");
            }

            ushort flagAfter = machine.ReadWordBE(TraceFlagAddress);
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"trace flag after 0x3C probe  : {flagAfter}");
            TestContext.Out.WriteLine(flagAfter != flagBefore
                ? "=> 0x3C MOVED the console trace flag: the console and CMD-3 command "
                  + "numbers are ONE shared enum."
                : "=> 0x3C did NOT move the console trace flag: the console and CMD-3 "
                  + "command numbers are SEPARATE enums that merely overlap.");

            Assert.Pass();
        }

        /// <summary>Runs until the ACCP command prompt appears, or the budget runs out.</summary>
        /// <param name="machine">Machine to run.</param>
        /// <param name="budget">Instruction budget.</param>
        /// <returns><see langword="true"/> when the prompt was seen.</returns>
        private static bool RunToPrompt(AccpMachine machine, long budget = 200_000_000L)
        {
            long total = 0;
            while (total < budget)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
                if (machine.ConsoleText.Contains("ACCP:")) break;
            }

            if (machine.ConsoleText.Contains("ACCP:")) machine.Run(4_000_000);
            return machine.ConsoleText.Contains("ACCP:");
        }

        /// <summary>Types a line at the console and returns everything printed after it.</summary>
        /// <param name="machine">Machine to drive.</param>
        /// <param name="line">Line to type, including the terminating CR.</param>
        /// <param name="settle">Instruction budget to let the reply finish.</param>
        /// <returns>Console text produced since the line was typed.</returns>
        private static string SendCommand(AccpMachine machine, string line, int settle = 40_000_000)
        {
            int before = machine.ConsoleText.Length;
            for (int i = 0; i < line.Length; i++)
            {
                machine.PrimaryConsole.TryWriteByte((byte)line[i]);
                machine.Run(600_000);
            }

            long spent = 0;
            int lastLen = machine.ConsoleText.Length;
            long quietSince = 0;
            while (spent < settle)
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
                    break;   // output finished
                }
            }
            return machine.ConsoleText.Substring(before);
        }
    }
}
