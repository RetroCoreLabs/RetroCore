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
    /// Where the card's selftest status lives, and why the console and the
    /// <c>RTEST</c> octobus reply appeared to disagree about it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The apparent contradiction.</b> During boot the card prints
    /// <c>Selftest failed. Selftest status: 077FH</c>. Ask the same card for the same
    /// thing over the octobus with <c>RTEST</c> (<c>0x30</c>, 060B) and it answers
    /// <c>00 00 00</c> — an ack plus a status of <c>0x0000</c>, the manual's "0 = OK".
    /// Two of the card's own outputs saying opposite things is exactly the kind of result
    /// that must not be smoothed over.
    /// </para>
    /// <para><b>It is one word, not two — carved from the ROM</b></para>
    /// <para>
    /// The <c>RTEST</c> dispatcher arm is at <c>0x6616</c>:
    /// </para>
    /// <code>
    /// 00006616  cmpi.b  #0x30,D0
    /// 0000661a  bne.b   0x6644                  ; next arm in the chain (0x3D)
    /// 0000661c  clr.w   (0x001144ec).l          ; RTEST CLEARS these two first
    /// 00006622  clr.w   (0x001144ea).l
    /// 00006628  moveq   #0x0,D0
    /// 0000662a  jsr     0x6986                  ; emit the ack byte 0x00
    /// 00006632  move.w  (0x001131e2).l,D0w      ; <-- the status word
    /// 00006638  jsr     0x69d0                  ; emit it as a word
    /// 00006640  bra.w   0x6878                  ; common exit
    /// </code>
    /// <para>
    /// And the console's selftest summary at <c>0xF1A4</c> reads <b>the same address</b>:
    /// </para>
    /// <code>
    /// 0000f1a4  move.w  (0x001131e2).l,D0w
    /// 0000f1aa  andi.l  #0xffff,D0
    /// 0000f1b0  tst.l   D0
    /// 0000f1b2  bne.b   0xf1d0                  ; non-zero -> print "failed" + the value
    /// 0000f1b4  lea     (0x11ae8).l,A0          ; zero     -> print the OK string
    /// </code>
    /// <para>
    /// So there is <b>one</b> selftest status word and both paths report it. The earlier
    /// framing — "RTEST might read a different word, or the ND-5000's status rather than
    /// the ACCP's" — is <b>wrong and is withdrawn</b>. The remaining question is not
    /// <i>which word</i> but <i>when</i>: something changes <c>0x001131E2</c> between the
    /// boot print and the query.
    /// </para>
    /// <para>
    /// These tests pin down when, using the machine's own memory reads rather than
    /// inference.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpSelftestStatusTests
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

        /// <summary>The single selftest status word, read by both the console and RTEST.</summary>
        private const uint SelftestStatusWord = 0x001131E2;

        /// <summary>
        /// At the prompt, before anything is sent, the status word must still hold what
        /// the console printed.
        /// </summary>
        /// <remarks>
        /// This separates "late boot cleared it" from "one of the commands cleared it".
        /// The console line is parsed out of the card's own output rather than being
        /// hard-coded, so the test compares the card against itself and cannot drift if
        /// the selftest outcome ever changes.
        /// </remarks>
        [Test]
        public void AtThePrompt_TheStatusWordMatchesWhatTheConsolePrinted()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            RunToPrompt(machine);

            ushort live = machine.ReadWordBE(SelftestStatusWord);
            ushort printed = PrintedSelftestStatus(machine.ConsoleText);

            TestContext.Out.WriteLine($"console printed : 0x{printed:X4}");
            TestContext.Out.WriteLine($"0x001131E2 now  : 0x{live:X4}");

            Assert.That(printed, Is.Not.Zero,
                        "this card's selftest genuinely fails with no ND-5000 attached, so a "
                        + "zero here means the console line was not parsed");

            Assert.That(live, Is.EqualTo(printed),
                        "at the prompt, nothing has run that would change the status word, so "
                        + "it must still equal what the console reported");
        }

        /// <summary>
        /// Sending <c>RTEST</c> as the very first command must return exactly what the
        /// console printed.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the test that settles the discrepancy. The earlier measurement sent
        /// CMSYSPAR, CPURES and ALIVE <b>before</b> RTEST, so it could not tell whether
        /// RTEST reads a different value or whether one of those three had already
        /// changed the word.
        /// </para>
        /// <para>
        /// Sent first, with nothing else in between, RTEST's answer and the console's
        /// print are two independent readings of the same state — and they must agree.
        /// </para>
        /// </remarks>
        [Test]
        public void RtestSentFirst_ReportsTheSameStatusTheConsolePrinted()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            RunToPrompt(machine);

            ushort printed = PrintedSelftestStatus(machine.ConsoleText);
            ushort before = machine.ReadWordBE(SelftestStatusWord);

            int seen = peer.Requests.Count;
            Assert.That(peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                         ObconReceiveBuffer.AccessProcessorCmd,
                                         new byte[] { 0x30 }),
                        Is.True, "the RTEST message must reach the FIFO");
            machine.Run(20_000_000);

            Assert.That(peer.Requests.Count, Is.GreaterThan(seen), "RTEST must answer");
            byte[] reply = peer.Requests[seen].Content;

            TestContext.Out.WriteLine($"console printed  : 0x{printed:X4}");
            TestContext.Out.WriteLine($"0x001131E2 before: 0x{before:X4}");
            TestContext.Out.WriteLine($"RTEST reply      : [ {Hex(reply)}]");

            // Shape first: ND-05.020.01 §5.3.54 says ack plus a 2-byte status.
            Assert.That(reply.Length, Is.EqualTo(3),
                        $"RTEST answers ack + 2-byte status. Got [ {Hex(reply)}]");
            Assert.That(reply[0], Is.EqualTo(0x00),
                        $"byte 0 is the ack. Got [ {Hex(reply)}]");

            ushort reported = (ushort)((reply[1] << 8) | reply[2]);
            TestContext.Out.WriteLine($"RTEST status     : 0x{reported:X4}");

            Assert.That(reported, Is.EqualTo(printed),
                        "the RTEST reply and the console print read the same word at "
                        + $"0x001131E2 (ROM 0x6632 and 0xF1A4), so they must agree. "
                        + $"console=0x{printed:X4} rtest=0x{reported:X4}");
        }

        /// <summary>
        /// Identifies which command clears the selftest status word.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The original measurement sent CMSYSPAR, CPURES and ALIVE before RTEST and got
        /// <c>0x0000</c> back. Sent first, RTEST returns <c>0x077F</c>. So one of those
        /// three clears <c>0x001131E2</c> — this finds out which, on a fresh machine per
        /// candidate so they cannot mask each other.
        /// </para>
        /// <para>
        /// Worth knowing rather than shrugging at: a command with an undocumented side
        /// effect on a status word is exactly the kind of thing that makes a later
        /// measurement lie, which is precisely what it already did here.
        /// </para>
        /// </remarks>
        [Test]
        public void Diag_WhichCommandClearsTheSelftestStatus()
        {
            byte[] candidates = { 0x0E, 0x39, 0x1F };
            string[] names = { "CMSYSPAR 0x0E", "CPURES 0x39", "ALIVE 0x1F" };

            for (int i = 0; i < candidates.Length; i++)
            {
                AccpMachine machine = new AccpMachine();
                AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
                peer.StationNumber = 2;
                peer.ReplyContent = new byte[] { 0x00, 0x09 };
                peer.Attach(machine);

                RunToPrompt(machine);

                ushort before = machine.ReadWordBE(SelftestStatusWord);

                peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                 ObconReceiveBuffer.AccessProcessorCmd,
                                 new byte[] { candidates[i] });
                machine.Run(20_000_000);

                ushort after = machine.ReadWordBE(SelftestStatusWord);

                TestContext.Out.WriteLine(
                    $"{names[i],-16} : 0x{before:X4} -> 0x{after:X4}"
                    + (before != after ? "   *** CLEARED IT ***" : ""));
            }

            Assert.Pass();
        }

        /// <summary>
        /// Extracts the status value from the card's own <c>Selftest status: NNNNH</c> line.
        /// </summary>
        /// <param name="console">Full console text.</param>
        /// <returns>The parsed value, or 0 when the line is absent.</returns>
        /// <remarks>
        /// Takes the LAST occurrence. The card prints per-test status lines during the
        /// suite and a final summary; the summary is the one the console's
        /// <c>Selftest failed</c> verdict is based on.
        /// </remarks>
        private static ushort PrintedSelftestStatus(string console)
        {
            const string marker = "Selftest  failed. Selftest status: ";
            int at = console.LastIndexOf(marker);
            if (at < 0) return 0;

            int start = at + marker.Length;
            int value = 0;
            for (int i = start; i < console.Length; i++)
            {
                char c = console[i];
                if (c == 'H') break;

                int digit;
                if (c >= '0' && c <= '9') digit = c - '0';
                else if (c >= 'A' && c <= 'F') digit = c - 'A' + 10;
                else if (c == ' ') continue;
                else break;

                value = (value << 4) | digit;
            }

            return (ushort)value;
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

        /// <summary>Runs until the ACCP prompt appears.</summary>
        /// <param name="machine">Machine to run.</param>
        private static void RunToPrompt(AccpMachine machine)
        {
            long total = 0;
            while (total < 200_000_000L)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
                if (machine.ConsoleText.Contains("ACCP:")) break;
            }

            Assert.That(machine.ConsoleText, Does.Contain("ACCP:"),
                        "never reached the ACCP prompt");
            machine.Run(4_000_000);
        }
    }
}
