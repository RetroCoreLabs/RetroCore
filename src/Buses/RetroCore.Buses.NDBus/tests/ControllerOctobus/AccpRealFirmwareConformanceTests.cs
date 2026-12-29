using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// Replays real SINTRAN message sequences against the EMULATED ACCP and requires every reply
    /// - the OMD it goes out on and every byte - to equal what the REAL ACCP firmware sent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The expected bytes are not designed, they are copied from the real ND-324716 firmware's
    /// output: <c>AccpNd500MonStartupHandshakeTests</c> and <c>AccpCommandStateMatrixTests</c> in
    /// the Accp machine test project, raw output kept in the ND5000UC repo
    /// (<c>docs/REAL-ACCP-ND500-MON-STARTUP-HANDSHAKE-2026-09-18.md</c> and
    /// <c>docs/REAL-ACCP-COMMAND-STATE-MATRIX-2026-09-18.md</c>). The sent bytes are SINTRAN's
    /// own, copied from the ND-100 side octobus frame trace of a booted run.
    /// </para>
    /// <para>
    /// Why this test exists: the emulated ACCP answered the ND-500 monitor's second CMSYSPAR on
    /// OMD 8 where the real card answers on OMD 9, and that one byte made every <c>@ND-500</c>
    /// wait for a timer and print "ND-5000 timeout: ACCP was terminated; Microprogram has
    /// stopped". Nothing compared the two ACCPs, so nothing caught it.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpRealFirmwareConformanceTests
    {
        private const ushort C = 0x8000, M = 0x0020, S = 0x0010;
        private const uint MpmStart = 0x420000, MpmSize = 0x400000;

        /// <summary>
        /// The <c>@ND-500</c> start-up exchange and the step after it, with no microcode loaded.
        /// </summary>
        [Test]
        public void MonitorStartup_NoMicrocodeLoaded_RepliesEqualTheRealFirmware()
        {
            OctobusND5000Station st = NewStation();

            // kernel CON5IDENT: CMSYSPAR, reply-to OMD 8
            Expect(st, 8, new byte[] { 0x0E, 0x01, 0x08, 0x00, 0x00, 0x00, 0x00 }, "OUT omd=8 [00]");
            // monitor: RTEST on its own OMD 9. Status value: the bare real card reports 87 7F
            // (selftest failed, no CPU cards); the emulated machine reports a passed selftest.
            Expect(st, 9, new byte[] { 0x30 }, "OUT omd=9 [00 00 00]");
            // monitor: CMSYSPAR with reply-to 9 while the parameter word still says OMD 8.
            // THE ROW THAT CAUSED THE TIMEOUT: the reply must go to 9.
            Expect(st, 9, new byte[] { 0x0E, 0x01, 0x08, 0x00, 0x00, 0x00, 0x00 }, "OUT omd=9 [00]");
            // ALIVE with no microprogram: nak 7 + the two status bytes
            Expect(st, 9, new byte[] { 0x1F }, "OUT omd=9 [FF 07 10 11]");

            // next monitor step (start of the control-store load)
            Expect(st, 9, new byte[] { 0x32 }, "OUT omd=9 [00]");               // DISKICK
            Expect(st, 9, new byte[] { 0x1C }, "OUT omd=9 [FF 00 10 11]");     // STOPMIC: not started
            Expect(st, 9, new byte[] { 0x39 }, "OUT omd=9 [00]");               // CPURES
            Expect(st, 9, new byte[] { 0x32 }, "OUT omd=9 [00]");               // DISKICK
            Expect(st, 9, new byte[] { 0x1C }, "OUT omd=9 [FF 00 10 11]");     // STOPMIC
            Expect(st, 9, new byte[] { 0x11, 0x00, 0x00, 0x08, 0x00 }, "OUT omd=9 [00]"); // LPARP
        }

        /// <summary>Fresh card: the state-matrix S0 rows that need no hardware behind the ACCP.</summary>
        [Test]
        public void FreshCard_RepliesEqualTheRealFirmware()
        {
            OctobusND5000Station st = NewStation();

            Expect(st, 9, new byte[] { 0x0D }, "OUT omd=9 [FF 0D]");             // short nak 13
            Expect(st, 9, new byte[] { 0x12 }, "OUT omd=9 [FF 01 10 11]");       // VPARP: no pointer
            Expect(st, 9, new byte[] { 0x13 }, "OUT omd=9 [FF 01 10 11]");       // LOCSM: no pointer
            Expect(st, 9, new byte[] { 0x15 }, "OUT omd=9 [FF 01 10 11]");       // DUCS: no pointer
            Expect(st, 9, new byte[] { 0x28 }, "OUT omd=9 [00 10 11]");          // RASTS
            Expect(st, 9, new byte[] { 0x19 }, "OUT omd=9 [FF 06 10 11]");       // no such command
            Expect(st, 9, new byte[] { 0x2E }, "OUT omd=9 [FF 06 10 11]");       // no such command
            Expect(st, 9, new byte[] { 0x3D },
                   "OUT omd=9 [00 38 38 2E 31 32 2E 20 35 20 49 30 31]");        // PROM version
        }

        /// <summary>After CMSYSPAR the read-back returns the three words; while running, -1.</summary>
        [Test]
        public void StateDependentReplies_EqualTheRealFirmware()
        {
            OctobusND5000Station st = NewStation();

            Expect(st, 8, new byte[] { 0x0E, 0x01, 0x08, 0x00, 0x00, 0x00, 0x00 }, "OUT omd=8 [00]");
            Expect(st, 9, new byte[] { 0x0D }, "OUT omd=9 [00 01 08 00 00 00 00]");
            Expect(st, 9, new byte[] { 0x11, 0x00, 0x00, 0x08, 0x00 }, "OUT omd=9 [00]");
            Expect(st, 9, new byte[] { 0x36, 0x00, 0x00 }, "OUT omd=9 [00]");    // STARTMIC accepted
            Expect(st, 9, new byte[] { 0x12 }, "OUT omd=9 [FF FF 10 11]");       // VPARP: running
            Expect(st, 9, new byte[] { 0x36, 0x00, 0x00 }, "OUT omd=9 [FF FF 10 11]"); // STARTMIC: running
            Expect(st, 9, new byte[] { 0x31 }, "OUT omd=9 [00]");                // ENKICK
            Expect(st, 9, new byte[] { 0x25 }, "OUT omd=9 [FF FE 10 11]");       // RAIB32D: kicks enabled
            Expect(st, 9, new byte[] { 0x1C }, "OUT omd=9 [00]");                // STOPMIC now accepted
        }

        /// <summary>
        /// A message shorter than the command's parameter length gets no reply and has no effect;
        /// the same command at full length is answered. Lengths from the real-firmware sweep.
        /// </summary>
        [Test]
        public void TooShortMessage_GetsNoReply_AndChangesNothing()
        {
            OctobusND5000Station st = NewStation();

            Expect(st, 9, new byte[] { 0x0E, 0x01, 0x08 }, "(no reply)");          // CMSYSPAR needs 6
            Expect(st, 9, new byte[] { 0x0D }, "OUT omd=9 [FF 0D]");               // so still "not given"
            Expect(st, 9, new byte[] { 0x11, 0x00, 0x00 }, "(no reply)");          // LPARP needs 4
            Expect(st, 9, new byte[] { 0x12 }, "OUT omd=9 [FF 01 10 11]");         // so still no pointer
            Expect(st, 9, new byte[] { 0x36 }, "(no reply)");                      // STARTMIC needs 2
            Expect(st, 9, new byte[] { 0x1C }, "OUT omd=9 [FF 00 10 11]");         // so still not started
            Expect(st, 9, new byte[] { 0x2B, 0, 0, 0, 0, 0, 0, 0 }, "(no reply)"); // WMPM needs 8
            Expect(st, 9, new byte[] { 0x2B, 0, 0, 0, 0, 0, 0, 0, 0 }, "OUT omd=9 [00]");
        }

        /// <summary>
        /// DCSD 0x16 on a running card: the full message naks -1, a short one gets no reply at all
        /// (the card reads the parameters before it tests the guard); a bare STARTMIC still naks -1.
        /// </summary>
        [Test]
        public void RunningCard_DcsdReadsParametersBeforeTheGuard_StartMicDoesNot()
        {
            OctobusND5000Station st = NewStation();

            Expect(st, 8, new byte[] { 0x0E, 0x01, 0x08, 0x00, 0x00, 0x00, 0x00 }, "OUT omd=8 [00]");
            Expect(st, 9, new byte[] { 0x11, 0x00, 0x00, 0x08, 0x00 }, "OUT omd=9 [00]");
            Expect(st, 9, new byte[] { 0x36, 0x00, 0x00 }, "OUT omd=9 [00]");            // now running
            Expect(st, 9, new byte[] { 0x16, 0x00, 0x00 }, "OUT omd=9 [FF FF 10 11]");   // full DCSD: -1
            Expect(st, 9, new byte[] { 0x16 }, "(no reply)");                            // short DCSD: nothing
            Expect(st, 9, new byte[] { 0x36 }, "OUT omd=9 [FF FF 10 11]");               // bare STARTMIC: -1
        }

        /// <summary>
        /// The two compare-against-the-old-behaviour switches are Config keys (not environment
        /// variables), default on, and <c>off</c> really brings the old behaviour back.
        /// </summary>
        [Test]
        public void ConfigKeys_DefaultOn_AndOffBringsTheOldBehaviourBack()
        {
            OctobusND5000Station st = NewStation();

            Assert.That(st.GetConfigValue("accp_real_guards"), Is.EqualTo("on"));
            Assert.That(st.GetConfigValue("accp_real_reply_shape"), Is.EqualTo("on"));
            Assert.That(st.SetConfigValue("accp_real_guards", "maybe"), Is.False);

            Assert.That(st.SetConfigValue("accp_real_guards", "off"), Is.True);
            Assert.That(st.SetConfigValue("accp_real_reply_shape", "off"), Is.True);
            Assert.That(st.GetConfigValue("accp_real_guards"), Is.EqualTo("off"));
            Assert.That(st.GetConfigValue("accp_real_reply_shape"), Is.EqualTo("off"));

            // old behaviour: STOPMIC on a card that never started is acked, with the 2-byte ack
            Expect(st, 9, new byte[] { 0x1C }, "OUT omd=9 [00 00]");
        }

        private static void Expect(OctobusND5000Station st, byte srcOmd, byte[] body, string expected)
        {
            int before = st.SnapshotAccpExchangeLog().Length;
            st.HandleFrame(Frame((ushort)(C | M | S), 1, 3), 1);
            st.HandleFrame(Frame(0, 1, srcOmd), 1);
            st.HandleFrame(Frame(0, 1, (byte)body.Length), 1);
            for (int i = 0; i < body.Length; i++)
                st.HandleFrame(Frame(0, 1, body[i]), 1);
            st.HandleFrame(Frame((ushort)(C | M), 1, 3), 1);

            string[] log = st.SnapshotAccpExchangeLog();
            string got = "(no reply)";
            for (int i = before; i < log.Length; i++)
            {
                if (log[i].StartsWith("OUT "))
                {
                    // keep "OUT omd=N [bytes]" and drop the free-text note after it
                    int close = log[i].IndexOf(']');
                    got = close > 0 ? log[i].Substring(0, close + 1) : log[i];
                    break;
                }
            }

            Assert.That(got, Is.EqualTo(expected),
                $"command 0x{body[0]:X2} from OMD {srcOmd}: the emulated ACCP must answer as the real firmware did");
        }

        private static ushort Frame(ushort flags, int station, byte info)
        {
            return (ushort)(flags | ((station & 0x3F) << 8) | info);
        }

        private static OctobusND5000Station NewStation()
        {
            var octobus = new NDBusOctobus(thumbwheel: 0);
            octobus.AttachCpu(new ConformanceMockCpu());
            OctobusND5000Station station = octobus.ND5000Station!;
            station.AttachSharedMemory(new RAM(MpmStart, MpmSize, "mpm-accp-conformance"), MpmStart, MpmSize);
            return station;
        }
    }
}
