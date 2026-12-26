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
    /// The MFbus-controller discovery exchange, driven by
    /// <see cref="AccpMfBusControllerPeer"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The framing of this exchange is documented and the ACCP's acceptance gates are
    /// carved, but the meaning of request content byte <c>0x03</c> and the contents of
    /// a genuine reply are NOT known. These tests are therefore split in two:
    /// </para>
    /// The two kinds of test here:
    ///  - Assertions on what is established, namely the shape of what the firmware transmits. These must always pass, and a failure is a real regression.
    ///  - Diagnostics that answer the open questions by replying and reporting what the firmware does next. These pass unconditionally and exist for their output.
    /// </remarks>
    [TestFixture]
    public sealed class AccpMfBusDiscoveryTests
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

        // Matches AccpConsoleTests: the banner comes early but a lot of octobus work
        // happens first and every poll costs instructions.
        private const int Budget = 40_000_000;

        /// <summary>
        /// Runs the machine to the instruction budget, or until it stops advancing.
        /// </summary>
        /// <param name="machine">
        /// The machine to run.
        /// </param>
        /// <param name="budget">
        /// Maximum number of instructions to execute.
        /// </param>
        /// <returns>
        /// The number of instructions actually executed.
        /// </returns>
        private static long RunToBudget(AccpMachine machine, int budget = Budget)
        {
            long total = 0;
            while (total < budget)
            {
                long ran = machine.Run(256 * 1024);
                if (ran == 0) break;
                total += ran;
            }
            return total;
        }

        /// <summary>
        /// With the loopback disabled and no peer answering, the firmware must probe
        /// every station in the documented range and say so.
        /// </summary>
        /// <remarks>
        /// This is the control case for the tests below: it proves the peer's presence
        /// is what changes the outcome, not the act of disabling auto-reply.
        /// </remarks>
        [Test]
        public void Discovery_ProbesStations2Through7WhenNobodyAnswers()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.RespondToDiscovery = false;
            peer.Attach(machine);

            RunToBudget(machine);

            // Every station in the range must have been addressed exactly once with a
            // well-formed multibyte message on the discovery CMD.
            bool[] seen = new bool[64];
            int discoveryRequests = 0;
            for (int i = 0; i < peer.Requests.Count; i++)
            {
                AccpMfBusControllerPeer.DecodedRequest r = peer.Requests[i];
                if (r.Cmd != ObconReceiveBuffer.MfBusDiscoveryCmd) continue;
                discoveryRequests++;
                if (r.Station >= 0 && r.Station < 64) seen[r.Station] = true;
            }

            TestContext.Out.WriteLine($"discovery requests: {discoveryRequests}, "
                                      + $"frames transmitted: {peer.TransmittedFrameCount}");

            for (int station = 2; station <= 7; station++)
                Assert.That(seen[station], Is.True, $"station {station} was never probed");

            Assert.That(peer.OverrunCount, Is.Zero, "a message overran the reassembly cap");
        }

        /// <summary>
        /// Every discovery request must carry CMD 5, reply-to CMD 5, and exactly two
        /// content bytes whose second byte is the ACCP's own station number.
        /// </summary>
        /// <remarks>
        /// All four facts are established: CMD 5 from the decoded delimiters, the
        /// two-byte content from the firmware's own message descriptor, and the
        /// station byte by experiment - changing the value the firmware reads from
        /// <c>0x900001</c> moves this byte and nothing else.
        /// </remarks>
        [Test]
        public void Discovery_RequestShapeIsAsCarved()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.RespondToDiscovery = false;
            peer.Attach(machine);

            RunToBudget(machine);

            int checked_ = 0;
            for (int i = 0; i < peer.Requests.Count; i++)
            {
                AccpMfBusControllerPeer.DecodedRequest r = peer.Requests[i];
                if (r.Cmd != ObconReceiveBuffer.MfBusDiscoveryCmd) continue;

                Assert.That(r.OwnCmd, Is.EqualTo(ObconReceiveBuffer.MfBusDiscoveryCmd),
                            $"request to station {r.Station}: reply-to CMD should be 5");
                Assert.That(r.Content.Length, Is.EqualTo(2),
                            $"request to station {r.Station}: content should be 2 bytes");
                Assert.That(r.Content[0], Is.EqualTo(0x03),
                            $"request to station {r.Station}: content byte 0 should be 0x03");

                // The ACCP's own station must be legal. 0 and 63 are illegal
                // destinations, and a zero here means the station-config register is
                // not being modelled - the defect that made the card announce itself
                // illegally in its very first transmission.
                Assert.That(r.Content[1], Is.Not.Zero,
                            "the ACCP announced station 0, which is illegal - is 0x900001 modelled?");

                checked_++;
            }

            Assert.That(checked_, Is.GreaterThan(0), "no discovery requests were seen at all");
        }

        /// <summary>
        /// DIAGNOSTIC: answers the discovery request and reports what the firmware
        /// does next.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the experiment. The reply satisfies every gate that has been
        /// carved: it comes from the station that was probed, carries CMD 5 in both
        /// delimiters, sets the first data byte (own CMD) to 5, and its first content
        /// byte is zero as the caller's check at 0x12D4 demands.
        /// </para>
        /// <para>
        /// What is unknown is the content length and everything after that leading
        /// zero. Read the console output and the peer trace together: if the scan
        /// stops at station 2 the reply was accepted as far as MFCRECEIVE is
        /// concerned, and whatever the CPU-model line then says is evidence about the
        /// signature probe. If the scan continues to stations 3-7, a gate rejected it
        /// and the trace shows exactly what was sent.
        /// </para>
        /// <para>
        /// Asserts nothing about the outcome on purpose - it exists for its output.
        /// </para>
        /// </remarks>
        [Test]
        public void Diag_AnswerDiscoveryAndReportWhatHappens()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.RespondToDiscovery = true;
            peer.Attach(machine);

            long ran = RunToBudget(machine);

            int stationsProbed = 0;
            bool[] seen = new bool[64];
            for (int i = 0; i < peer.Requests.Count; i++)
            {
                AccpMfBusControllerPeer.DecodedRequest r = peer.Requests[i];
                if (r.Cmd != ObconReceiveBuffer.MfBusDiscoveryCmd) continue;
                if (r.Station >= 0 && r.Station < 64 && !seen[r.Station])
                {
                    seen[r.Station] = true;
                    stationsProbed++;
                }
            }

            TestContext.Out.WriteLine($"--- ran {ran:N0} instructions ---");
            TestContext.Out.WriteLine($"stations probed         : {stationsProbed}");
            TestContext.Out.WriteLine($"frames transmitted      : {peer.TransmittedFrameCount}");
            TestContext.Out.WriteLine($"reply frames injected   : {peer.RepliedFrameCount}");
            TestContext.Out.WriteLine($"reply frames dropped    : {peer.FifoFullCount}");
            TestContext.Out.WriteLine($"PC                      : 0x{machine.MC68K.State.PC:X8}");
            TestContext.Out.WriteLine();
            TestContext.Out.WriteLine("--- peer trace ---");
            TestContext.Out.WriteLine(peer.TraceText());
            TestContext.Out.WriteLine("--- ACCP console ---");
            TestContext.Out.WriteLine(machine.ConsoleText);

            // Deliberately no assertion on the outcome: what a valid reply contains is
            // not known, so any expectation here would be invented. The interesting
            // signal is whether "MFbus controller not found" still appears and what
            // the "CPU model: ND-" line reads.
            Assert.Pass();
        }

        /// <summary>
        /// Content byte 1 of the reply IS the CPU model digit: the firmware computes
        /// the model as <c>0x5000 | (byte1 &lt;&lt; 8)</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Carved from the success path at 0x12D4, which runs when buffer byte 0 is
        /// zero:
        /// </para>
        /// <code>
        /// 12E4  move.b (0x001131e7),(0x18,A6)   ; content byte 1
        /// 12EC  move.b (0x18,A6),D2b
        /// 12F0  andi.w #0xff,D2w
        /// 12F4  lsl.w  #0x8,D2w                 ; byte1 &lt;&lt; 8
        /// 12F6  or.w   #0x5000,D2w              ; | 0x5000
        /// 12FA  move.w D2w,D0w                  ; returned as the model
        /// </code>
        /// <para>
        /// So the digits map straight onto the ND-5000 family the ACCP served:
        /// 2 -> ND-5200, 4 -> ND-5400, 5 -> ND-5500, 7 -> ND-5700, 8 -> ND-5800,
        /// 9 -> ND-5900. A zero byte yields 0x5000, which is not a model - which is
        /// why an all-zero reply produces "MFbus controller has incorrect CPU model
        /// setting."
        /// </para>
        /// <para>
        /// <b>This supersedes an earlier inference.</b> The signature probe at 0x110A
        /// that looks for 0x7F55 and selects 0x5200/0x5400/0x5800 is NOT how the model
        /// is chosen on this path - it is reached when no controller answers. No
        /// assumption about what register A0 points to is needed here.
        /// </para>
        /// <para><b>The digit is cross-checked, so only some digits are accepted</b></para>
        /// <para>
        /// The firmware does not take the reported model on trust. It derives a CLASS
        /// from the signature table at 0x00114550 and then requires the reported model
        /// to belong to that class (0x11E2 - 0x11FC):
        /// </para>
        ///  - class 1 accepts 0x5200.
        ///  - class 2 accepts 0x5400, 0x5500 and 0x5700.
        ///  - class 3 accepts 0x5800 and 0x5900.
        /// <para>
        /// The signature table is all zeros in this build, so the probe always lands on
        /// <b>class 3</b> - which means digits 8 and 9 are accepted and every other
        /// digit is correctly refused with "MFbus controller has incorrect CPU model
        /// setting". That refusal is the firmware behaving properly, not a defect.
        /// </para>
        /// <para>
        /// <b>This test previously expected digits 2 and 4 to be accepted.</b> That
        /// expectation contradicts the cross-check above and was never exposed, because
        /// the test was ignored and so never ran. It now asserts the carved rule.
        /// </para>
        /// <para>
        /// Digit 9 is the load-bearing case: 0x5900 is reachable ONLY through a reply
        /// the firmware consumed, whereas 0x5800 is also the hard-coded default written
        /// at 0x11DA, so a pass on digit 8 alone would prove nothing.
        /// </para>
        /// </remarks>
        /// <param name="modelDigit">
        /// Value to place in reply content byte 1.
        /// </param>
        /// <param name="expectedModel">
        /// Model string the firmware should print for <paramref name="modelDigit"/>.
        /// </param>
        [TestCase(8, "ND-5800")]
        [TestCase(9, "ND-5900")]
        public void Discovery_ReplyByte1SelectsCpuModel(int modelDigit, string expectedModel)
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;

            // Byte 0 must be zero to take the success path; byte 1 is the model digit.
            peer.ReplyContent = new byte[] { 0x00, (byte)modelDigit };
            peer.Attach(machine);

            RunToBudget(machine);

            string console = machine.ConsoleText;
            TestContext.Out.WriteLine(peer.TraceText());
            TestContext.Out.WriteLine(console);

            Assert.That(console, Does.Contain($"CPU model: {expectedModel}"),
                        $"model digit {modelDigit} should give {expectedModel}");
            Assert.That(console, Does.Not.Contain("has incorrect CPU model setting"),
                        $"model digit {modelDigit} is in class 3 and must be accepted");
            Assert.That(console, Does.Not.Contain("not found at Octobus stations"),
                        "the peer answered, so the scan must not report a miss");
        }

        /// <summary>
        /// A model digit outside the class the signature probe selected must be
        /// refused, and the firmware must say so.
        /// </summary>
        /// <remarks>
        /// The companion to the case above, and the reason a peer cannot simply claim
        /// to be whatever it likes. With the signature table all zeros the probe
        /// selects class 3, so 0x5200 / 0x5400 / 0x5500 / 0x5700 are all out of class
        /// and must draw the complaint. If this ever starts passing silently, the
        /// cross-check has been lost.
        /// </remarks>
        /// <param name="modelDigit">
        /// Value to place in reply content byte 1.
        /// </param>
        [TestCase(2)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(7)]
        public void Discovery_ModelDigitOutsideTheProbedClassIsRefused(int modelDigit)
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, (byte)modelDigit };
            peer.Attach(machine);

            RunToBudget(machine);

            string console = machine.ConsoleText;
            TestContext.Out.WriteLine(console);

            Assert.That(machine.ReadWordBE(0x001131FA), Is.Zero,
                        $"digit {modelDigit} is outside class 3 and must not set the accept flag");
            Assert.That(console, Does.Contain("has incorrect CPU model setting"),
                        $"digit {modelDigit} is outside class 3 and must be refused out loud");
        }

        /// <summary>
        /// An all-zero reply is accepted by MFCRECEIVE but yields model 0x5000, which
        /// the firmware rejects.
        /// </summary>
        /// <remarks>
        /// This pins the boundary between the two failures. The discovery scan
        /// succeeds - "not found" does not appear - and the complaint moves on to the
        /// model. Getting these two confused is easy from console output alone.
        /// </remarks>
        [Test]
        public void Discovery_ZeroModelDigitIsRejectedButDiscoverySucceeds()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x00 };
            peer.Attach(machine);

            RunToBudget(machine);

            string console = machine.ConsoleText;

            Assert.That(console, Does.Not.Contain("not found at Octobus stations"),
                        "discovery itself must succeed - the reply satisfied every MFCRECEIVE gate");
            Assert.That(console, Does.Contain("has incorrect CPU model setting"),
                        "model 0x5000 is not a real model and must be rejected");
        }

        /// <summary>
        /// DIAGNOSTIC: dumps the CPU-model cross-check state after a run.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The model check at 0x110A does not simply believe the MFbus controller. It
        /// derives a hardware CLASS by probing a signature table for <c>0x7F55</c>,
        /// then requires the reported model to be in that class's accepted set:
        /// </para>
        /// <code>
        /// 1118  clr.w  (0x1131FA)              ; "model valid" = 0
        /// 111E  jsr    0x121C                  ; discovery -> D0 = reported model
        /// 112C  lea    (0x00114550),A0          ; THE SIGNATURE TABLE - proven, not inferred
        /// 1132  cmpi.w #0x7F55,(A0,D1) D1=6    ; then +0x0C, then +4
        ///       class 1: 0x1131F6=1, default 0x5200, accepts 0x5200
        ///       class 2: 0x1131F6=2, default 0x5400, accepts 0x5400 / 0x5500 / 0x5700
        ///       class 3: 0x1131F6=3, default 0x5800, accepts 0x5800 / 0x5900
        ///       a stray 0x7F55 clears 0x1131F6 and leaves 0x1131FA at 0
        /// 1204  tst.w (0x1131FA) ; if 0 -> ori #0x8000,(0x1131E2)   ; the error flag
        /// </code>
        /// <para>
        /// So <c>0x1131FA</c> is the accept/reject bit and <c>0x1131F6</c> says which
        /// class was chosen. Dumping both distinguishes "wrong model digit" from "no
        /// class could be established at all", which console output alone cannot.
        /// </para>
        /// </remarks>
        [Test]
        public void Diag_CpuModelCrossCheckState()
        {
            // 8 = ND-5800, the model class 3 accepts and the one the emulator should
            // land in while the ND-5000 datapath is unmodelled.
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            // Distinctive tail bytes: whichever of these shows up at 0x1131E6+ tells
            // us the real offset mapping and copy count, instead of inferring it.
            // Byte 0 must stay zero to take the success path.
            peer.ReplyContent = new byte[] { 0x00, 0x08, 0xA1, 0xA2, 0xA3, 0xA4 };
            peer.Attach(machine);

            RunToBudget(machine);

            // Read the driver's OWN receive buffer rather than inferring its layout.
            // Registration table is at 0x0011635C, indexed by CMD with a 0x0C stride,
            // and the buffer pointer sits at entry+0x06.
            uint entry = 0x0011635Cu
                         + (uint)(ObconReceiveBuffer.MfBusDiscoveryCmd * ObconReceiveBuffer.RegistrationEntrySize);
            uint bufferPtr = ((uint)machine.ReadWordBE(entry + ObconReceiveBuffer.RegistrationBufferPointerOffset) << 16)
                             | machine.ReadWordBE(entry + ObconReceiveBuffer.RegistrationBufferPointerOffset + 2);

            TestContext.Out.WriteLine($"--- registration entry for CMD 5 at 0x{entry:X8} ---");
            for (uint a = 0; a < ObconReceiveBuffer.RegistrationEntrySize; a += 2)
                TestContext.Out.WriteLine($"  +0x{a:X2} = 0x{machine.ReadWordBE(entry + a):X4}");
            TestContext.Out.WriteLine($"  buffer pointer = 0x{bufferPtr:X8}");

            if (bufferPtr >= 0x00110000u && bufferPtr < 0x00118000u)
            {
                TestContext.Out.WriteLine($"--- buffer data area at 0x{bufferPtr + ObconReceiveBuffer.DataAreaOffset:X8} ---");
                for (uint a = 0; a < 16; a += 2)
                {
                    uint addr = bufferPtr + (uint)ObconReceiveBuffer.DataAreaOffset + a;
                    TestContext.Out.WriteLine($"  byte {a,2} = 0x{machine.ReadWordBE(addr):X4}");
                }
            }
            else
            {
                TestContext.Out.WriteLine("  buffer pointer is not in RAM - nothing was registered");
            }

            TestContext.Out.WriteLine("--- reply landing area 0x001131E4..0x001131F0 ---");
            for (uint a = 0x001131E4; a <= 0x001131F0; a += 2)
                TestContext.Out.WriteLine($"  0x{a:X8} = 0x{machine.ReadWordBE(a):X4}");

            TestContext.Out.WriteLine("--- signature table at 0x00114550 ---");
            for (uint offset = 0; offset <= 0x0E; offset += 2)
            {
                ushort w = machine.ReadWordBE(0x00114550u + offset);
                string hit = w == 0x7F55 ? "   <-- 0x7F55" : string.Empty;
                TestContext.Out.WriteLine($"  +0x{offset:X2} = 0x{w:X4}{hit}");
            }

            TestContext.Out.WriteLine("--- cross-check result ---");
            TestContext.Out.WriteLine($"  0x1131F6 class      = 0x{machine.ReadWordBE(0x001131F6):X4}");
            TestContext.Out.WriteLine($"  0x1131F8 model      = 0x{machine.ReadWordBE(0x001131F8):X4}");
            TestContext.Out.WriteLine($"  0x1131FA valid flag = 0x{machine.ReadWordBE(0x001131FA):X4}");
            TestContext.Out.WriteLine($"  0x1131E2 err flags  = 0x{machine.ReadWordBE(0x001131E2):X4}");
            TestContext.Out.WriteLine("--- reply landing area ---");
            TestContext.Out.WriteLine($"  0x1131E6/E7         = 0x{machine.ReadWordBE(0x001131E6):X4}");

            Assert.Pass();
        }

        /// <summary>
        /// DIAGNOSTIC: sweeps candidate reply lengths and reports which, if any,
        /// changes the firmware's behaviour.
        /// </summary>
        /// <remarks>
        /// The content length N is one of the two genuinely unknown fields. This walks
        /// short lengths with the mandatory leading zero and everything else zero, and
        /// prints whether the failure message still appears for each. It asserts
        /// nothing - a length that changes the outcome is a finding to follow up, not
        /// a passing criterion.
        /// </remarks>
        [Test]
        public void Diag_SweepReplyLengths()
        {
            const string NotFound = "not found at Octobus stations 2-7";

            for (int length = 1; length <= 8; length++)
            {
                AccpMachine machine = new AccpMachine();
                AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
                peer.StationNumber = 2;

                // Leading byte zero is required by the check at 0x12D4. The rest stay
                // zero: no value is known, and inventing one would make the result
                // impossible to interpret.
                peer.ReplyContent = new byte[length];
                peer.Attach(machine);

                RunToBudget(machine);

                bool notFound = machine.ConsoleText.Contains(NotFound);
                int cpuModelIndex = machine.ConsoleText.IndexOf("CPU model: ND-");
                string cpuModel = cpuModelIndex >= 0
                    ? machine.ConsoleText.Substring(cpuModelIndex,
                          System.Math.Min(20, machine.ConsoleText.Length - cpuModelIndex)).Trim()
                    : "(no CPU model line)";

                TestContext.Out.WriteLine($"N={length,2}  replyFrames={peer.RepliedFrameCount,3}  "
                                          + $"notFound={notFound,-5}  {cpuModel}");
            }

            Assert.Pass();
        }

        /// <summary>
        /// Splits the "only the first content byte arrives" defect into its two
        /// possible halves: frames never reaching the guest, or frames reaching it
        /// and the driver dropping them.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Console output cannot tell these apart, and neither can the buffer dump.
        /// The discriminator is the receive FIFO's own occupancy once the run has
        /// finished:
        /// </para>
        ///  - frames left UNDRAINED means the guest stopped reading - the defect is in the delivery path (status bit, interrupt, or tick scheduling) on our side.
        ///  - FIFO empty and the buffer still short means the guest read every frame and the ACCP driver discarded them - the defect is in what we sent, i.e. framing the peer produced.
        /// <para>
        /// This test asserts nothing about which answer is correct; it exists to
        /// produce the number that decides where to look.
        /// </para>
        /// </remarks>
        [Test]
        public void Diag_AreReplyFramesDeliveredOrDropped()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x08, 0xA1, 0xA2, 0xA3, 0xA4 };
            peer.Attach(machine);

            RunToBudget(machine);

            int queued = peer.RepliedFrameCount;
            int leftInFifo = machine.Obcon.ReceiveCount;
            int drained = queued - leftInFifo;

            TestContext.Out.WriteLine("--- reply frame accounting ---");
            TestContext.Out.WriteLine($"  frames queued by peer   : {queued}");
            TestContext.Out.WriteLine($"  dropped, FIFO was full  : {peer.FifoFullCount}");
            TestContext.Out.WriteLine($"  still sitting in FIFO   : {leftInFifo}");
            TestContext.Out.WriteLine($"  drained by the guest    : {drained}");
            TestContext.Out.WriteLine($"  peer saw ACCP transmit  : {peer.TransmittedFrameCount}");
            TestContext.Out.WriteLine($"  OBCON transmitted total : {machine.Obcon.TransmittedFrameCount}");

            if (leftInFifo > 0)
            {
                TestContext.Out.WriteLine("  => VERDICT: frames were NOT delivered. The guest stopped");
                TestContext.Out.WriteLine("     draining the FIFO. Look at the delivery path, not the peer.");
            }
            else
            {
                TestContext.Out.WriteLine("  => VERDICT: every frame was read by the guest. The driver");
                TestContext.Out.WriteLine("     discarded them, so look at the framing the peer produced.");
            }

            TestContext.Out.WriteLine(peer.TraceText());
            Assert.Pass();
        }

        /// <summary>
        /// Repeats the six-byte reply with the frames released one per run-slice
        /// instead of all at once, to tell a race from a logic defect.
        /// </summary>
        /// <remarks>
        /// The peer normally answers inside the callback for the guest's own final
        /// transmit, so ten frames appear in the FIFO in a single instant - something
        /// no real controller could do. If the buffer fills correctly when the frames
        /// are spread out, the defect is a producer/consumer race. If the result is
        /// identical, timing is ruled out and the cause is logic.
        /// </remarks>
        [Test]
        public void Diag_PacedReplyVersusBurstReply()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x08, 0xA1, 0xA2, 0xA3, 0xA4 };
            peer.PaceReplyFrames = true;
            peer.Attach(machine);

            // Run in slices, releasing one held frame per slice so the guest gets a
            // chance to consume each before the next arrives.
            long total = 0;
            while (total < Budget)
            {
                long ran = machine.Run(64 * 1024);
                if (ran == 0) break;
                total += ran;
                peer.PumpOneReplyFrame();
            }

            TestContext.Out.WriteLine($"--- paced reply, {total:N0} instructions ---");
            TestContext.Out.WriteLine($"  frames released : {peer.RepliedFrameCount}");
            TestContext.Out.WriteLine($"  still waiting   : {peer.PacedFramesWaiting}");
            TestContext.Out.WriteLine($"  left in FIFO    : {machine.Obcon.ReceiveCount}");
            DumpReceiveBuffer(machine);
            TestContext.Out.WriteLine(peer.TraceText());
            Assert.Pass();
        }

        /// <summary>
        /// Records which firmware routine consumes each reply frame, by sampling the
        /// PC at the moment the guest pops it from the receive FIFO.
        /// </summary>
        /// <remarks>
        /// Frames leaving the FIFO proves delivery but not use. If every frame is
        /// popped by the same routine the receive path is coherent and the loss is
        /// downstream; if the pops are split between two addresses then two consumers
        /// are competing for one FIFO and each is seeing a fraction of the message.
        /// </remarks>
        [Test]
        public void Diag_WhichRoutineConsumesEachReplyFrame()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x08, 0xA1, 0xA2, 0xA3, 0xA4 };
            peer.Attach(machine);

            System.Collections.Generic.List<string> pops = new System.Collections.Generic.List<string>();
            int emptyReads = 0;

            machine.Obcon.OnFrameDelivered += frame =>
                pops.Add($"    popped {frame:X4} at PC 0x{machine.MC68K.State.PC:X8}  ({ObconFrame.Describe(frame)})");
            machine.Obcon.OnEmptyReceiveRead += () => emptyReads++;

            RunToBudget(machine);

            TestContext.Out.WriteLine($"--- {pops.Count} frames popped, {emptyReads} empty-FIFO reads ---");
            for (int i = 0; i < pops.Count; i++)
                TestContext.Out.WriteLine(pops[i]);

            DumpReceiveBuffer(machine);
            Assert.Pass();
        }

        /// <summary>
        /// Dumps the reassembly state the firmware keeps while collecting a multibyte
        /// message, so the append loop's pointers can be read directly.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The receive ISR at 0x0510 reads one frame per interrupt and hands multibyte
        /// frames to 0x10832. That routine keeps a per-source-station record at
        /// <c>0x0011641C + station * 0x20</c>:
        /// </para>
        ///  - +0x06 holds the CMD number of the message in progress, with bit 5 as the open flag.
        ///  - +0x07 holds the sender's own CMD, taken from the FIRST data byte, and reads 0xFF while unset.
        ///  - +0x08 is the ring WRITE pointer into the buffer's data area.
        ///  - +0x0C is the message's base offset, 0xFFFFFFFF while the length byte is still unseen.
        ///  - +0x10 is the ring END pointer.
        /// <para>
        /// Both pointers are wrapped by 0x1080E, which subtracts the ring size held in
        /// the buffer header at <c>buffer + 0x0A</c>. Reading that size alongside the
        /// pointers is what makes the append loop's exit condition checkable rather
        /// than guessable.
        /// </para>
        /// </remarks>
        [Test]
        public void Diag_MultibyteReassemblyPointers()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x08, 0xA1, 0xA2, 0xA3, 0xA4 };
            peer.Attach(machine);

            RunToBudget(machine);

            uint state = 0x0011641C + (uint)peer.StationNumber * 0x20;
            uint buffer = machine.ReadLongBE(0x00116398 + 0x06);

            TestContext.Out.WriteLine($"--- per-station reassembly state at 0x{state:X8} (station {peer.StationNumber}) ---");
            ushort w6 = machine.ReadWordBE(state + 0x06);
            ObconReassemblyFlags rflags = (ObconReassemblyFlags)(byte)(w6 >> 8);
            TestContext.Out.WriteLine($"  +0x06 cmd/flags   = 0x{(byte)rflags:X2}   "
                + $"(cmd {(int)(rflags & ObconReassemblyFlags.CmdMask)}, "
                + $"open = {rflags.HasFlag(ObconReassemblyFlags.MessageOpen)})");
            TestContext.Out.WriteLine($"  +0x07 own cmd     = 0x{(byte)(w6 & 0xFF):X2}");
            TestContext.Out.WriteLine($"  +0x08 write ptr   = 0x{machine.ReadLongBE(state + 0x08):X8}");
            TestContext.Out.WriteLine($"  +0x0C base offset = 0x{machine.ReadLongBE(state + 0x0C):X8}");
            TestContext.Out.WriteLine($"  +0x10 end ptr     = 0x{machine.ReadLongBE(state + 0x10):X8}");

            // +0x02 is the sticky ABANDON flag: 0x10A88 ORs it into every incoming
            // data frame's path and discards the frame when it is non-zero, so once
            // set, the rest of the message is silently thrown away.
            TestContext.Out.WriteLine($"  +0x00 word        = 0x{machine.ReadWordBE(state + 0x00):X4}");
            TestContext.Out.WriteLine($"  +0x02 abandon flag= 0x{machine.ReadWordBE(state + 0x02):X4}");
            TestContext.Out.WriteLine($"  +0x04 word        = 0x{machine.ReadWordBE(state + 0x04):X4}");
            TestContext.Out.WriteLine($"  full record       :");
            for (uint i = 0; i < 0x20; i += 2)
                TestContext.Out.WriteLine($"    +0x{i:X2} = 0x{machine.ReadWordBE(state + i):X4}");

            TestContext.Out.WriteLine($"--- buffer header at 0x{buffer:X8} ---");
            for (uint i = 0; i < 0x14; i += 2)
                TestContext.Out.WriteLine($"  +0x{i:X2} = 0x{machine.ReadWordBE(buffer + i):X4}");
            TestContext.Out.WriteLine($"  ring size (+0x0A) = {machine.ReadWordBE(buffer + 0x0A)}");

            DumpReceiveBuffer(machine);
            Assert.Pass();
        }

        /// <summary>
        /// Releases the reply one frame at a time and dumps the reassembly state after
        /// each, so the exact frame at which collection stops is visible.
        /// </summary>
        /// <remarks>
        /// The end-of-run state cannot show this: the firmware clears the open flag
        /// when it processes the END delimiter, so by the time a test looks, the
        /// record has already been closed and reset. Sampling per frame is the only
        /// way to see which frame the append path stopped accepting.
        /// </remarks>
        [Test]
        public void Diag_ReassemblyStatePerFrame()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x08, 0xA1, 0xA2, 0xA3, 0xA4 };
            peer.PaceReplyFrames = true;
            peer.Attach(machine);

            uint state = 0x0011641C + (uint)peer.StationNumber * 0x20;
            uint entry = 0x00116398;

            long total = 0;
            int released = 0;
            while (total < Budget)
            {
                long ran = machine.Run(64 * 1024);
                if (ran == 0) break;
                total += ran;

                if (peer.PumpOneReplyFrame())
                {
                    released++;
                    // Let the ISR actually run before sampling, or the state read is
                    // just the value from before this frame arrived.
                    machine.Run(64 * 1024);

                    ObconReassemblyFlags flags =
                        (ObconReassemblyFlags)(byte)(machine.ReadWordBE(state + 0x06) >> 8);
                    uint buffer = machine.ReadLongBE(entry + 0x06);
                    TestContext.Out.WriteLine(
                        $"  after frame {released,2}: flags=0x{(byte)flags:X2} "
                        + $"open={flags.HasFlag(ObconReassemblyFlags.MessageOpen),-5} "
                        + $"ownCmd=0x{(byte)(machine.ReadWordBE(state + 0x06) & 0xFF):X2} "
                        + $"abandon={machine.ReadWordBE(state + 0x02)} "
                        + $"wr={machine.ReadLongBE(state + 0x08)} "
                        + $"base=0x{machine.ReadLongBE(state + 0x0C):X8} "
                        + $"end={machine.ReadLongBE(state + 0x10)} "
                        + $"buf+2={machine.ReadWordBE(buffer + 0x02)}");
                }
            }

            DumpReceiveBuffer(machine);
            Assert.Pass();
        }

        /// <summary>
        /// Single-steps through the length frame's processing to catch the exact
        /// instruction that clears the reassembly record's open flag.
        /// </summary>
        /// <remarks>
        /// Nothing in the disassembly of the length branch (0x10AD8 - 0x10B80) or of
        /// the descriptor routine it calls (0x10320) writes the flags byte at
        /// state+0x06, yet the flag goes from 0x35 to 0x00 while that frame is
        /// processed. Either a routine writes it through a path not obvious from a
        /// static read, or an instruction is being executed wrongly. Stepping is the
        /// only way to tell those apart.
        /// </remarks>
        [Test]
        public void Diag_FindWhatClearsTheOpenFlag()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x08, 0xA1, 0xA2, 0xA3, 0xA4 };

            // BURST mode deliberately. Paced release puts ~64K instructions between
            // frames, but MFCRECEIVE gives up after 10000 poll iterations - so a paced
            // run always times out, and any agreement between paced and burst results
            // is coincidence rather than evidence.
            peer.Attach(machine);

            uint state = 0x0011641C + (uint)peer.StationNumber * 0x20;
            const int StepLimit = 3_000_000;

            // Run at speed until the peer has actually answered. Stepping before that
            // is worse than useless: during the RAM walk-test this record's memory is
            // full of test patterns, and a pattern like 0x64 has bit 5 set purely by
            // accident - which reads exactly like an open reassembly record.
            long total = 0;
            while (total < Budget && peer.RepliedFrameCount == 0)
            {
                long ran = machine.Run(4096);
                if (ran == 0) break;
                total += ran;
            }

            TestContext.Out.WriteLine(
                $"peer replied after {total:N0} instructions ({peer.RepliedFrameCount} frames queued)");

            // Step from the instant the record opens (START frame accepted) until the
            // flag is cleared again, so the clearing instruction is caught in context.
            while (total < Budget)
            {
                machine.Run(1);
                total++;

                byte flags = (byte)(machine.ReadWordBE(state + 0x06) >> 8);
                if (flags != 0x35) continue;

                TestContext.Out.WriteLine(
                    $"record opened with flags=0x{flags:X2} at PC 0x{machine.MC68K.State.PC:X8} "
                    + $"after {total:N0} instructions");

                for (int i = 0; i < StepLimit; i++)
                {
                    uint pc = machine.MC68K.State.PC;
                    machine.Run(1);
                    byte now = (byte)(machine.ReadWordBE(state + 0x06) >> 8);
                    if (now != flags)
                    {
                        TestContext.Out.WriteLine(
                            $"  flags 0x{flags:X2} -> 0x{now:X2} executed at PC 0x{pc:X8}"
                            + $" after {i} further steps");
                        TestContext.Out.WriteLine(
                            $"  write ptr={machine.ReadLongBE(state + 0x08)} "
                            + $"end={machine.ReadLongBE(state + 0x10)} "
                            + $"base=0x{machine.ReadLongBE(state + 0x0C):X8}");
                        DumpReceiveBuffer(machine);
                        Assert.Pass();
                        return;
                    }
                }

                TestContext.Out.WriteLine($"  flags never cleared within {StepLimit} steps");
                Assert.Pass();
                return;
            }

            TestContext.Out.WriteLine("the reassembly record never opened");
            Assert.Pass();
        }

        /// <summary>
        /// Reports the CPU-model outcome for digit 9, which the default cannot fake.
        /// </summary>
        /// <remarks>
        /// Digit 8 is a poor probe: <c>0x5800</c> is also the value the firmware falls
        /// through to when no reply is accepted, so a passing result proves nothing.
        /// Digit 9 gives <c>0x5900</c>, which is in the same accepted class but is
        /// reachable ONLY by way of a reply the firmware actually consumed.
        /// </remarks>
        [Test]
        public void Diag_ModelDigitNineProvesTheReplyWasConsumed()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            RunToBudget(machine);

            TestContext.Out.WriteLine($"  0x1131F6 class      = 0x{machine.ReadWordBE(0x001131F6):X4}");
            TestContext.Out.WriteLine($"  0x1131F8 model      = 0x{machine.ReadWordBE(0x001131F8):X4}");
            TestContext.Out.WriteLine($"  0x1131FA valid flag = 0x{machine.ReadWordBE(0x001131FA):X4}");
            TestContext.Out.WriteLine($"  0x1131E6 reply[0,1] = 0x{machine.ReadWordBE(0x001131E6):X4}");

            string console = machine.ConsoleText;
            int idx = console.IndexOf("CPU model:");
            TestContext.Out.WriteLine(idx >= 0
                ? "  console: " + console.Substring(idx, System.Math.Min(24, console.Length - idx)).Trim()
                : "  console: (no CPU model line)");
            TestContext.Out.WriteLine($"  incorrect-model complaint present: {console.Contains("incorrect CPU model setting")}");
            Assert.Pass();
        }

        /// <summary>
        /// Logs the order in which MFCRECEIVE and the multibyte reassembler run, to
        /// establish whether the firmware looks for the reply before it has arrived.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The reply demonstrably assembles into the right buffer, and MFCRECEIVE's
        /// gates all match what assembles - yet the payload is never copied to
        /// 0x001131E6. That leaves ordering as the explanation: MFCRECEIVE polls for
        /// 10000 iterations and gives up, and the reply is processed after it has
        /// already returned.
        /// </para>
        /// <para>
        /// Waypoints, all from the carve:
        /// </para>
        ///  - 0x14B4 MFCRECEIVE entry.
        ///  - 0x155A the timeout return, which yields 2.
        ///  - 0x1568 the post-loop gate that requires buffer+0x02 to be zero.
        ///  - 0x1616 the rejection path taken when that gate fails.
        ///  - 0x10804 the reassembler closing a completed message.
        /// </remarks>
        [Test]
        public void Diag_OrderOfMfcReceiveVersusMessageAssembly()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            long total = 0;
            while (total < Budget && peer.RepliedFrameCount == 0)
            {
                long ran = machine.Run(4096);
                if (ran == 0) break;
                total += ran;
            }
            TestContext.Out.WriteLine($"peer replied at instruction {total:N0}");

            // 0x1614 is the FIELD-gate failure path (source / ownCmd mismatches branch
            // there), distinct from 0x1616 which is the buffer-busy rejection. Missing
            // it out is how a "no rejection logged" result can be misread as success.
            uint[] waypoints =
            {
                0x000014B4, 0x0000155A, 0x00001568, 0x00001614, 0x00001616,
                0x00001582, 0x0000158E, 0x000015CA, 0x000015E4, 0x00010804, 0x000012D4,
                0x000011E2, 0x000011EE, 0x0000120C, 0x0000121C, 0x000011FE,
            };
            string[] names =
            {
                "MFCRECEIVE entry", "timeout return 2", "post-loop gate",
                "FIELD-gate FAILED", "buffer-busy REJECTED",
                "source gate passed", "ownCmd gate passed", "copy setup", "copy done",
                "message closed", "caller checks reply[0]",
                // 0x11FC is NOT a rejection - it is the join point both the accept
                // and reject arms fall through to. Labelling it "REJECTED" made a
                // successful store read as a failure.
                "class-3 accept test", "model ACCEPTED (valid=1, model stored)",
                "complaint bit set", "SCAN ENTRY (MfBusControllerConfigCheck)",
                "class cleared (signature matched)",
            };

            int logged = 0;
            for (int i = 0; i < 30_000_000 && logged < 200; i++)
            {
                uint pc = machine.MC68K.State.PC;
                for (int w = 0; w < waypoints.Length; w++)
                {
                    if (pc != waypoints[w]) continue;
                    TestContext.Out.WriteLine($"  +{i,9:N0}  {names[w]}  (PC 0x{pc:X8})");

                    // At the caller's check, the landing area is the whole story: byte 0
                    // must be zero and byte 1 becomes the model digit.
                    if (pc == 0x000011E2)
                    {
                        // D0 carries the model the scan reported. The class-3 rule
                        // accepts only 0x5800 or 0x5900.
                        TestContext.Out.WriteLine($"        D0 (reported model) = 0x{machine.MC68K.State.D0 & 0xFFFF:X4}");
                    }

                    if (pc == 0x000012D4)
                    {
                        TestContext.Out.WriteLine(
                            $"        reply[0]=0x{machine.ReadWordBE(0x001131E6) >> 8:X2} "
                            + $"reply[1]=0x{machine.ReadWordBE(0x001131E6) & 0xFF:X2} "
                            + $"model=0x{machine.ReadWordBE(0x001131F8):X4} "
                            + $"class=0x{machine.ReadWordBE(0x001131F6):X4} "
                            + $"valid=0x{machine.ReadWordBE(0x001131FA):X4}");
                    }

                    logged++;
                    break;
                }
                machine.Run(1);
            }

            DumpReceiveBuffer(machine);
            Assert.Pass();
        }

        /// <summary>
        /// Samples the CPU-model result across a whole run, reporting every change.
        /// </summary>
        /// <remarks>
        /// A single end-of-run reading cannot distinguish "never accepted" from
        /// "accepted and then undone". Stepping shows the model being accepted with
        /// valid=1, while the end-of-run state shows valid=0 and the complaint
        /// printed - so the value must be getting overwritten later in the boot.
        /// This samples continuously to catch that transition.
        /// </remarks>
        [Test]
        public void Diag_ModelResultOverTheWholeRun()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            ushort lastModel = 0xFFFF;
            ushort lastValid = 0xFFFF;
            ushort lastClass = 0xFFFF;
            long total = 0;

            while (total < Budget)
            {
                long ran = machine.Run(16 * 1024);
                if (ran == 0) break;
                total += ran;

                ushort model = machine.ReadWordBE(0x001131F8);
                ushort valid = machine.ReadWordBE(0x001131FA);
                ushort cls = machine.ReadWordBE(0x001131F6);
                if (model == lastModel && valid == lastValid && cls == lastClass) continue;

                TestContext.Out.WriteLine(
                    $"  at {total,12:N0}: class=0x{cls:X4} model=0x{model:X4} valid=0x{valid:X4}");
                lastModel = model;
                lastValid = valid;
                lastClass = cls;
            }

            TestContext.Out.WriteLine($"  final complaint word 0x1131E2 = 0x{machine.ReadWordBE(0x001131E2):X4}");
            string console = machine.ConsoleText;
            int idx = console.IndexOf("CPU model:");
            TestContext.Out.WriteLine(idx >= 0
                ? "  console: " + console.Substring(idx, System.Math.Min(24, console.Length - idx)).Trim()
                : "  console: (no CPU model line)");
            TestContext.Out.WriteLine($"  complaint printed: {console.Contains("incorrect CPU model setting")}");
            Assert.Pass();
        }

        /// <summary>
        /// The receive buffer's first three bytes are a header the DRIVER writes, not
        /// message data: a 16-bit source station followed by a flags byte.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Carved from the writer at 0x10402 - 0x10464, which fills the data area from
        /// the message descriptor:
        /// </para>
        ///  - bytes 0 and 1 are descriptor+4 stored as a 16-bit big-endian word, and descriptor+4 is the 6-bit source station (set at 0x10AF4). So byte 0 is the HIGH half and is always zero for a legal station, and byte 1 is the station itself.
        ///  - byte 2 is CLEARED at 0x1042E and is a FLAGS byte, not payload.
        ///  - byte 3 is the sender's own CMD, from descriptor+2.
        ///  - byte 4 is the content length, from descriptor+6.
        /// <para>
        /// The flags byte's bits, each from the instruction that sets it:
        /// </para>
        ///  - bit 7 (0x80) set by bset at 0x106CA when the message completes.
        ///  - bit 6 (0x40) set by bset at 0x10BAA when the write pointer meets the end pointer, i.e. the message overran its buffer.
        ///  - bit 5 (0x20) written conditionally at 0x106A4 - 0x106B8; the condition has NOT been carved.
        /// <para>
        /// <b>This corrects an earlier reading.</b> Byte 0 was previously documented as
        /// the START frame's information byte and byte 1 as its control/source half,
        /// with byte 2 recorded as "unknown". That was inferred from MFCRECEIVE's gates
        /// rather than read from the writer, and it is wrong: byte 0 is not the
        /// information byte, and byte 2 is a driver flags byte whose bits are now
        /// accounted for.
        /// </para>
        /// </remarks>
        [Test]
        public void ReceiveBuffer_HeaderIsSourceWordThenFlagsByte()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            RunToBudget(machine);

            uint buffer = machine.ReadLongBE(0x00116398 + 0x06);
            uint data = buffer + ObconReceiveBuffer.DataAreaOffset;

            ushort sourceWord = machine.ReadWordBE(data + 0);
            ushort flagsAndCmd = machine.ReadWordBE(data + 2);
            ObconReceiveFlags flags = (ObconReceiveFlags)(byte)(flagsAndCmd >> 8);
            byte ownCmd = (byte)(flagsAndCmd & 0xFF);
            ushort lengthAndFirst = machine.ReadWordBE(data + 4);

            TestContext.Out.WriteLine($"  source word = 0x{sourceWord:X4}");
            TestContext.Out.WriteLine($"  flags byte  = 0x{(byte)flags:X2}  ({flags})");
            TestContext.Out.WriteLine($"  own cmd     = 0x{ownCmd:X2}");
            TestContext.Out.WriteLine($"  length      = 0x{(byte)(lengthAndFirst >> 8):X2}");

            Assert.That(sourceWord, Is.EqualTo((ushort)peer.StationNumber),
                        "bytes 0-1 are the source station as a 16-bit word, so byte 0 must be zero");

            Assert.That(flags.HasFlag(ObconReceiveFlags.MessageComplete), Is.True,
                        "MessageComplete must be set - bset #7 at 0x106CA in the close path");
            Assert.That(flags.HasFlag(ObconReceiveFlags.BufferOverrun), Is.False,
                        "BufferOverrun must be clear - a 2-byte reply cannot overrun the buffer");

            Assert.That(ownCmd, Is.EqualTo((byte)ObconReceiveBuffer.MfBusDiscoveryCmd),
                        "byte 3 is the sender's own CMD");
            Assert.That((byte)(lengthAndFirst >> 8), Is.EqualTo((byte)peer.ReplyContent.Length),
                        "byte 4 is the content length");
        }

        /// <summary>
        /// Dumps every OCTObus CMD registration entry, to establish which CMDs the
        /// ACCP has connected for itself.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This bears on the last undecoded field in the discovery request. The ACCP
        /// sends content <c>{0x03, own station}</c> and the meaning of <c>0x03</c> is
        /// not documented anywhere available. One hypothesis is that it is not a
        /// command code at all but the ACCP's own <b>Access Processor CMD number</b> -
        /// ND-05.017.01 section 3.3.1 states that multibyte messages with CMD number 3
        /// are handled by the Access Processor - making the two content bytes an
        /// announcement of the form "reach me on CMD 3 at station N".
        /// </para>
        /// <para>
        /// If that were right the ACCP would have to have CMD 3 connected, since a CMD
        /// with no registration entry can never receive anything. This dump reports
        /// which entries carry a buffer, so the hypothesis can be supported or killed
        /// rather than argued about.
        /// </para>
        /// <para>
        /// The registration table is at 0x0011635C with a 12-byte stride, indexed by
        /// CMD number; +0x02 is a callback and +0x06 is the buffer pointer.
        /// </para>
        /// </remarks>
        [Test]
        public void Diag_WhichCmdsAreConnected()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            RunToBudget(machine);

            TestContext.Out.WriteLine("--- OCTObus CMD registration table at 0x0011635C ---");
            for (uint cmd = 0; cmd <= 15; cmd++)
            {
                uint entry = 0x0011635C + cmd * (uint)ObconReceiveBuffer.RegistrationEntrySize;
                uint callback = machine.ReadLongBE(entry + 0x02);
                uint buffer = machine.ReadLongBE(entry + 0x06);

                string note = string.Empty;
                if (cmd == ObconReceiveBuffer.AccessProcessorCmd) note = "  <- Access Processor CMD";
                if (cmd == ObconReceiveBuffer.MfBusDiscoveryCmd) note = "  <- MFbus discovery CMD";

                TestContext.Out.WriteLine(
                    $"  CMD {cmd,2}: callback=0x{callback:X8} buffer=0x{buffer:X8} "
                    + $"connected={buffer != 0,-5}{note}");
            }

            Assert.Pass();
        }

        /// <summary>
        /// Dumps the CMD 5 registration entry's receive buffer data area as bytes.
        /// </summary>
        /// <param name="machine">
        /// The machine whose memory to read.
        /// </param>
        private static void DumpReceiveBuffer(AccpMachine machine)
        {
            uint entry = 0x00116398;
            uint bufferPointer = machine.ReadLongBE(entry + 0x06);
            uint data = bufferPointer + ObconReceiveBuffer.DataAreaOffset;

            TestContext.Out.WriteLine($"  buffer pointer  : 0x{bufferPointer:X8}");
            // Only word reads are exposed, so read 8 words and split them big-endian.
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("  data area       :");
            for (int i = 0; i < 8; i++)
            {
                ushort word = machine.ReadWordBE(data + (uint)(i * 2));
                sb.Append(' ');
                sb.Append(((byte)(word >> 8)).ToString("X2"));
                sb.Append(' ');
                sb.Append(((byte)(word & 0xFF)).ToString("X2"));
            }
            TestContext.Out.WriteLine(sb.ToString());
        }
    }
}
