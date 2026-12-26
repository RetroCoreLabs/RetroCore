using System.Text;
using RetroCore.Chips.NorskData.OBCON;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// Measures the REAL ACCP firmware's answer to every octobus command in every state the card
    /// can be walked into without ND-5000 CPU hardware behind it. The output is the truth table
    /// the emulated ACCP state machine (<c>OctobusND5000Station</c>) has to reproduce.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One machine per state. The state is reached by a fixed prefix of real commands, then all
    /// 46 command codes are sent one by one. Commands that are known to CHANGE state (STARTMIC,
    /// ENKICK, DISKICK, STOPMIC, CPURES, CONTMIC, RESTMIC, 0x17, LPARP, CMSYSPAR) are sent LAST,
    /// so the read-only commands before them all see the state under test. The guard cells are
    /// printed after every command, so a command that moved the state is visible in the output
    /// rather than assumed.
    /// </para>
    /// <para>
    /// Parameter-taking commands are sent with the parameters the SINTRAN monitor was seen to
    /// send where that is known (CMSYSPAR, LPARP), a zero control-store address for STARTMIC and
    /// RESTMIC, and bare (no parameters) otherwise. A bare send of a parameter-taking command
    /// shows what the firmware does on a short message - also a fact the state machine needs.
    /// </para>
    /// <para>Diagnostic: passes unconditionally and exists for its output.</para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpCommandStateMatrixTests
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

        private static readonly byte[] CmSysPar = { 0x0E, 0x01, 0x08, 0x00, 0x00, 0x00, 0x00 };
        private static readonly byte[] LParP = { 0x11, 0x00, 0x00, 0x08, 0x00 };
        private static readonly byte[] StartMic = { 0x36, 0x00, 0x00 };
        private static readonly byte[] EnKick = { 0x31 };

        /// <summary>Command codes that do not change the guard cells (sent first).</summary>
        private static readonly byte[] Probes =
        {
            0x0D, 0x0F, 0x10, 0x12, 0x13, 0x14, 0x15, 0x16, 0x18, 0x1B, 0x1F,
            0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x2B, 0x2C, 0x2D,
            0x30, 0x33, 0x34, 0x35, 0x37, 0x38, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E,
            0x19, 0x2E,            // two of the four holes in the table: "no such command" shape
        };

        /// <summary>Command codes that are known or suspected to move the state (sent last).</summary>
        private static readonly byte[] Mutators =
        {
            0x0E, 0x11, 0x32, 0x31, 0x1C, 0x1D, 0x1E, 0x17, 0x36, 0x39,
        };

        /// <summary>State 0: fresh card at its prompt, nothing sent.</summary>
        [Test]
        public void Diag_State0_Fresh() => RunState("S0 fresh", new byte[0][]);

        /// <summary>State 1: system parameters given.</summary>
        [Test]
        public void Diag_State1_SysParGiven() => RunState("S1 CMSYSPAR", new[] { CmSysPar });

        /// <summary>State 2: system parameters and parameter pointer given.</summary>
        [Test]
        public void Diag_State2_ParamPointerGiven() => RunState("S2 CMSYSPAR+LPARP", new[] { CmSysPar, LParP });

        /// <summary>State 3: as state 2, then STARTMIC at control-store address 0.</summary>
        [Test]
        public void Diag_State3_MicroprogramStarted() =>
            RunState("S3 CMSYSPAR+LPARP+STARTMIC", new[] { CmSysPar, LParP, StartMic });

        /// <summary>State 4: as state 3, then ENKICK.</summary>
        [Test]
        public void Diag_State4_KicksEnabled() =>
            RunState("S4 CMSYSPAR+LPARP+STARTMIC+ENKICK", new[] { CmSysPar, LParP, StartMic, EnKick });

        /// <summary>
        /// State 5: running WITHOUT a parameter pointer (CMSYSPAR, STARTMIC, no LPARP). Settles
        /// which guard the firmware tests first for the commands that carry both - the running
        /// guard (nak -1) or the pointer guard (nak 1).
        /// </summary>
        [Test]
        public void Diag_State5_RunningWithoutParamPointer() =>
            RunState("S5 CMSYSPAR+STARTMIC (no LPARP)", new[] { CmSysPar, StartMic });

        /// <summary>
        /// For every command that gave NO REPLY when sent bare, grows the message one zero byte
        /// at a time until the real firmware answers. The first length that gets a reply is the
        /// command's parameter length as the firmware itself enforces it.
        /// </summary>
        /// <remarks>
        /// State: CMSYSPAR + LPARP given, not running, kicks off - the state in which the fewest
        /// guards fire, so a refusal does not hide the length. All parameter bytes are zero.
        /// Diagnostic: passes unconditionally and exists for its output.
        /// </remarks>
        [Test]
        public void Diag_ParameterLengthSweep()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 1;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);
            RunToPrompt(machine);
            Send(machine, peer, CmSysPar, 40_000_000L);
            Send(machine, peer, LParP, 40_000_000L);

            byte[] codes =
            {
                0x0F, 0x14, 0x16, 0x20, 0x21, 0x23, 0x26, 0x27, 0x29, 0x2A, 0x2B, 0x2C, 0x2D,
                0x33, 0x38, 0x3A, 0x0E, 0x11, 0x13, 0x15, 0x34, 0x35, 0x3C,
                0x1E, 0x36,     // LAST: these start the microprogram, and the running guard would
                                // then answer -1 for the others before any parameter is read
            };

            TestContext.Out.WriteLine("===== parameter length sweep (zero bytes), state: " + State(machine));
            for (int c = 0; c < codes.Length; c++)
            {
                string found = "no reply up to 12 parameter bytes";
                for (int k = 0; k <= 12; k++)
                {
                    byte[] msg = new byte[1 + k];
                    msg[0] = codes[c];
                    // FULL 40M WAIT, AND "NOT QUEUED" IS NOT A REPLY. The first version of this
                    // sweep waited 8M instructions and counted NOT QUEUED as an answer: the card's
                    // 16-deep receive FIFO filled during the short 0x14 messages and every later
                    // row read "first reply at 0: NOT QUEUED" - a result about the instrument.
                    string reply = Send(machine, peer, msg, 40_000_000L);
                    if (reply == "NOT QUEUED")
                    {
                        machine.Run(80_000_000);        // let the card drain, then try once more
                        reply = Send(machine, peer, msg, 40_000_000L);
                        if (reply == "NOT QUEUED")
                        {
                            found = $"RECEIVE FIFO STILL FULL at {k} parameter byte(s) - the card stopped reading";
                            break;
                        }
                    }

                    if (reply != "NO REPLY")
                    {
                        found = $"first reply at {k} parameter byte(s): {reply}";
                        break;
                    }
                }

                TestContext.Out.WriteLine($"cmd 0x{codes[c]:X2} -> {found}");
                TestContext.Out.WriteLine("    state: " + State(machine));
            }

            Assert.Pass();
        }

        /// <summary>
        /// The two lengths the main sweep could not reach: LOCSD 0x14 and LMIR 0x21. One fresh
        /// card per command, lengths 13..22 only, so at most ten unanswered messages are ever
        /// outstanding and the 16-deep receive FIFO cannot fill the way it did in the main sweep.
        /// </summary>
        /// <param name="code">Command code.</param>
        [TestCase(0x14)]
        [TestCase(0x21)]
        public void Diag_LongParameterLength(int code)
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 1;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);
            RunToPrompt(machine);
            Send(machine, peer, CmSysPar);
            Send(machine, peer, LParP);

            string found = "no reply for 13..22 parameter bytes";
            for (int k = 13; k <= 22; k++)
            {
                byte[] msg = new byte[1 + k];
                msg[0] = (byte)code;
                string reply = SendPaced(machine, peer, msg);
                if (reply == "NOT QUEUED") { found = $"RECEIVE FIFO FULL at {k}"; break; }
                if (reply != "NO REPLY") { found = $"first reply at {k} parameter byte(s): {reply}"; break; }
            }

            TestContext.Out.WriteLine($"cmd 0x{code:X2} -> {found}");
            TestContext.Out.WriteLine("    state: " + State(machine));
            Assert.Pass();
        }

        /// <summary>
        /// Do LOCSD 0x14 and DCSD 0x16 carry the "illegal while the microprogram is running"
        /// guard? The state matrix sent them bare and got no reply, which says nothing. Here they
        /// go out at their full measured length, first to a stopped card, then to a running one.
        /// </summary>
        /// <param name="code">Command code.</param>
        /// <param name="parameterBytes">The command's measured parameter length.</param>
        [TestCase(0x14, 20)]
        [TestCase(0x16, 2)]
        public void Diag_RunningGuardAtFullLength(int code, int parameterBytes)
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 1;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);
            RunToPrompt(machine);
            Send(machine, peer, CmSysPar);
            Send(machine, peer, LParP);

            byte[] msg = new byte[1 + parameterBytes];
            msg[0] = (byte)code;

            TestContext.Out.WriteLine($"cmd 0x{code:X2} STOPPED -> {SendPaced(machine, peer, msg)}");
            TestContext.Out.WriteLine("    state: " + State(machine));
            TestContext.Out.WriteLine($"STARTMIC -> {Send(machine, peer, StartMic)}");
            TestContext.Out.WriteLine("    state: " + State(machine));
            TestContext.Out.WriteLine($"cmd 0x{code:X2} RUNNING -> {SendPaced(machine, peer, msg)}");
            TestContext.Out.WriteLine("    state: " + State(machine));
            Assert.Pass();
        }

        /// <summary>
        /// Sends a message too long for the card's 16-frame receive FIFO by queueing its frames
        /// four at a time and running the card in between. (A 13-byte message is 17 frames; pushed
        /// in one go it can never be queued, which the first version of the long-length test
        /// reported as "RECEIVE FIFO FULL at 13" - a fact about the test, not the card.)
        /// </summary>
        private static string SendPaced(AccpMachine machine, AccpMfBusControllerPeer peer, byte[] content)
        {
            int seen = peer.Requests.Count;
            ushort[] frames = new ushort[ObconMultibyte.FrameCount(content.Length)];
            int written = ObconMultibyte.Encode(peer.StationNumber, ObconReceiveBuffer.AccessProcessorCmd, 9,
                                                new System.ReadOnlySpan<byte>(content), new System.Span<ushort>(frames));
            for (int i = 0; i < written; i++)
            {
                if (!machine.Obcon.QueueReceiveFrame(frames[i])) return "NOT QUEUED";
                if ((i & 3) == 3) machine.Run(400_000);
            }

            long ran = 0;
            while (ran < 40_000_000L && peer.Requests.Count == seen)
                ran += machine.Run(200_000);
            machine.Run(400_000);

            if (peer.Requests.Count == seen) return "NO REPLY";

            StringBuilder sb = new StringBuilder();
            for (int r = seen; r < peer.Requests.Count; r++)
                sb.Append($"reply [ {Hex(peer.Requests[r].Content)}] ");
            return sb.ToString();
        }

        private static void RunState(string name, byte[][] prefix)
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 1;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.Attach(machine);
            RunToPrompt(machine);

            TestContext.Out.WriteLine($"===== {name} =====");
            for (int i = 0; i < prefix.Length; i++)
                TestContext.Out.WriteLine($"prefix [ {Hex(prefix[i])}] -> {Send(machine, peer, prefix[i])}");
            TestContext.Out.WriteLine("STATE UNDER TEST: " + State(machine));

            for (int i = 0; i < Probes.Length; i++) SendAndPrint(machine, peer, WithParams(Probes[i]));
            TestContext.Out.WriteLine("--- mutators ---");
            for (int i = 0; i < Mutators.Length; i++) SendAndPrint(machine, peer, WithParams(Mutators[i]));

            Assert.Pass();
        }

        private static byte[] WithParams(byte code)
        {
            switch (code)
            {
                case 0x0E: return CmSysPar;
                case 0x11: return LParP;
                case 0x36: return StartMic;
                case 0x1E: return new byte[] { 0x1E, 0x00, 0x00, 0x00, 0x01 };
                default: return new[] { code };
            }
        }

        private static void SendAndPrint(AccpMachine machine, AccpMfBusControllerPeer peer, byte[] content)
        {
            string before = State(machine);
            string reply = Send(machine, peer, content);
            string after = State(machine);
            TestContext.Out.WriteLine(
                $"cmd 0x{content[0]:X2} [ {Hex(content)}] -> {reply}"
                + (before != after ? $"   STATE CHANGED: {after}" : string.Empty));
        }

        private static string Send(AccpMachine machine, AccpMfBusControllerPeer peer, byte[] content, long instructionCap = 40_000_000L)
        {
            int seen = peer.Requests.Count;
            if (!peer.SendMessage(ObconReceiveBuffer.AccessProcessorCmd, 9, content))
                return "NOT QUEUED";

            long ran = 0;
            while (ran < instructionCap && peer.Requests.Count == seen)
                ran += machine.Run(200_000);
            machine.Run(400_000);   // let a multi-frame reply finish

            if (peer.Requests.Count == seen) return "NO REPLY";

            StringBuilder sb = new StringBuilder();
            for (int r = seen; r < peer.Requests.Count; r++)
                sb.Append($"reply [ {Hex(peer.Requests[r].Content)}] ");
            return sb.ToString();
        }

        private static string State(AccpMachine m)
        {
            return $"run={m.ReadWordBE(0x001143AC):X4} sysPar={m.ReadWordBE(0x001143A6):X4} "
                 + $"ptrSet={m.ReadWordBE(0x001143B2):X4} ptr={m.ReadWordBE(0x001143AE):X4}{m.ReadWordBE(0x001143B0):X4} "
                 + $"kicks={m.ReadWordBE(0x001143B6):X4} csInit={m.ReadWordBE(0x0011314A):X4} "
                 + $"csHealth={m.ReadWordBE(0x0011455C):X4} loop={m.ReadWordBE(0x00113138):X4} "
                 + $"selftest={m.ReadWordBE(0x001131E2):X4}";
        }

        private static string Hex(byte[] data)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < data.Length; i++) sb.Append($"{data[i]:X2} ");
            return sb.ToString();
        }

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
