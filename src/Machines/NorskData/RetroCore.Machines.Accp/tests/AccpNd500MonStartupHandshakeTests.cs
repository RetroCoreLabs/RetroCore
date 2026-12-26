using System.Text;
using RetroCore.Chips.NorskData.OBCON;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// Replays the exact octobus messages the SINTRAN ND-500 monitor sends at <c>@ND-500</c>
    /// against the REAL ACCP firmware (68000 + original EPROM image), with NO control store
    /// loaded and the microprogram NOT started, and prints every reply byte.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The question this answers: what does the original ACCP say to the monitor when it is
    /// alive but the microcode is not loaded? The emulated station must answer the same, so the
    /// monitor learns it at once instead of waiting for "ND-5000 timeout: ACCP was terminated".
    /// </para>
    /// <para>
    /// The command bytes are NOT invented. They are copied from the ND-100 side octobus frame
    /// trace of a booted-SINTRAN run (SOMB to CMD 3, byte 0 = reply-to CMD, byte 1 = length,
    /// then the content below):
    /// <code>
    ///   @ND-500:            0E 01 08 00 00 00 00   (reply-to 8)   CMSYSPAR
    ///                       30                     (reply-to 9)   RTEST
    ///                       0E 01 08 00 00 00 00   (reply-to 9)   CMSYSPAR
    ///                       1F                     (reply-to 9)   ALIVE
    ///   next monitor step:  32 / 1C / 39 / 32 / 1C               DISKICK STOPMIC CPURES ...
    ///                       11 00 00 08 00                        LPARP
    ///                       12                                    VPARP
    /// </code>
    /// </para>
    /// <para>
    /// Diagnostic: it passes as long as every command is answered, and exists for its output.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpNd500MonStartupHandshakeTests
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

        /// <summary>"Microprogram running" flag (MRUN shadow) in ACCP RAM.</summary>
        private const uint MicroprogramRunning = 0x001143AC;

        /// <summary>"System parameters given" flag, set by CMSYSPAR.</summary>
        private const uint SysParGiven = 0x001143A6;

        /// <summary>"Control store initialised" flag.</summary>
        private const uint CsInitialised = 0x0011314A;

        /// <summary>Control-store health word (good value 0x7F55).</summary>
        private const uint CsHealth = 0x0011455C;

        /// <summary>Selftest status word (read by RTEST).</summary>
        private const uint SelftestStatus = 0x001131E2;

        /// <summary>
        /// Sends the monitor's start-up sequence to the real firmware and prints each reply.
        /// </summary>
        [Test]
        public void Diag_RealFirmwareRepliesToTheMonitorStartupSequence()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 1;                       // the ND-100 is station 1 in the trace
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            RunToPrompt(machine);

            string[] names =
            {
                "CMSYSPAR 0E (reply-to 8)", "RTEST    30", "CMSYSPAR 0E", "ALIVE    1F",
                "DISKICK  32", "STOPMIC  1C", "CPURES   39", "DISKICK  32", "STOPMIC  1C",
                "LPARP    11", "VPARP    12",
            };
            byte[][] contents =
            {
                new byte[] { 0x0E, 0x01, 0x08, 0x00, 0x00, 0x00, 0x00 },
                new byte[] { 0x30 },
                new byte[] { 0x0E, 0x01, 0x08, 0x00, 0x00, 0x00, 0x00 },
                new byte[] { 0x1F },
                new byte[] { 0x32 },
                new byte[] { 0x1C },
                new byte[] { 0x39 },
                new byte[] { 0x32 },
                new byte[] { 0x1C },
                new byte[] { 0x11, 0x00, 0x00, 0x08, 0x00 },
                new byte[] { 0x12 },
            };
            int[] replyTo = { 8, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9 };

            TestContext.Out.WriteLine("state before: " + State(machine));

            int unanswered = 0;
            for (int i = 0; i < contents.Length; i++)
            {
                int seen = peer.Requests.Count;
                bool queued = peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd,
                                               replyTo[i], contents[i]);
                machine.Run(20_000_000);

                StringBuilder line = new StringBuilder();
                line.Append($"{names[i],-26} sent [ {Hex(contents[i])}] queued={queued} -> ");
                if (peer.Requests.Count == seen)
                {
                    line.Append("NO REPLY");
                    unanswered++;
                }
                else
                {
                    for (int r = seen; r < peer.Requests.Count; r++)
                    {
                        line.Append($"reply [ {Hex(peer.Requests[r].Content)}] ");
                    }
                }

                TestContext.Out.WriteLine(line.ToString());
                TestContext.Out.WriteLine("    state: " + State(machine));
            }

            TestContext.Out.WriteLine("----- full peer trace -----");
            for (int i = 0; i < peer.Trace.Count; i++) TestContext.Out.WriteLine(peer.Trace[i]);

            Assert.That(unanswered, Is.Zero, "every monitor command must get a reply from the firmware");
        }

        /// <summary>
        /// Sends the two single-frame messages SINTRAN uses around the timeout - a kick and the
        /// 244B TERMINATE emergency frame - to the real firmware while the microprogram is NOT
        /// running, then ALIVE, and prints every frame the card transmits in answer.
        /// </summary>
        /// <remarks>
        /// Raw frames are in receive format as the ND-100 (station 1) sends them:
        /// <c>0x8141</c> = kick 1 (framed <c>0o100501</c>), <c>0x81A4</c> = emergency 244B.
        /// ND-05.020.01 says TERM is decoded by hardware, not by a firmware arm, so what this
        /// shows for 244B is what THIS machine model does with it - read it with that in mind.
        /// Diagnostic: passes unconditionally and exists for its output.
        /// </remarks>
        [Test]
        public void Diag_RealFirmwareOnKickAndTerminateWhileMicroprogramNotRunning()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 1;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);

            RunToPrompt(machine);

            peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd, 8,
                             new byte[] { 0x0E, 0x01, 0x08, 0x00, 0x00, 0x00, 0x00 });
            machine.Run(20_000_000);

            string[] names = { "KICK 1 (0x8141)", "TERMINATE 244B (0x81A4)" };
            ushort[] frames = { 0x8141, 0x81A4 };

            for (int i = 0; i < frames.Length; i++)
            {
                int traceBefore = peer.Trace.Count;
                int consoleBefore = machine.ConsoleText.Length;
                bool queued = machine.Obcon.QueueReceiveFrame(frames[i]);
                machine.Run(40_000_000);

                TestContext.Out.WriteLine($"{names[i]} queued={queued}");
                TestContext.Out.WriteLine("    state: " + State(machine));
                if (peer.Trace.Count == traceBefore)
                    TestContext.Out.WriteLine("    card transmitted NOTHING");
                for (int t = traceBefore; t < peer.Trace.Count; t++)
                    TestContext.Out.WriteLine("    " + peer.Trace[t]);
                TestContext.Out.WriteLine("    console delta: ["
                    + machine.ConsoleText.Substring(consoleBefore).Replace("\r", "\\r").Replace("\n", "\\n") + "]");
            }

            int seen = peer.Requests.Count;
            peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd, 9, new byte[] { 0x1F });
            machine.Run(20_000_000);
            TestContext.Out.WriteLine("ALIVE after TERMINATE -> "
                + (peer.Requests.Count > seen ? "reply [ " + Hex(peer.Requests[seen].Content) + "]" : "NO REPLY"));
            TestContext.Out.WriteLine("    state: " + State(machine));

            Assert.Pass();
        }

        /// <summary>Formats the ACCP state cells the command arms guard on.</summary>
        /// <param name="machine">Machine to read.</param>
        /// <returns>One line of state.</returns>
        private static string State(AccpMachine machine)
        {
            return $"running(1143AC)=0x{machine.ReadWordBE(MicroprogramRunning):X4} "
                 + $"sysParGiven(1143A6)=0x{machine.ReadWordBE(SysParGiven):X4} "
                 + $"csInit(11314A)=0x{machine.ReadWordBE(CsInitialised):X4} "
                 + $"csHealth(11455C)=0x{machine.ReadWordBE(CsHealth):X4} "
                 + $"selftest(1131E2)=0x{machine.ReadWordBE(SelftestStatus):X4}";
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

            Assert.That(machine.ConsoleText, Does.Contain("ACCP:"), "never reached the ACCP prompt");
            machine.Run(4_000_000);
        }
    }
}
