//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using RetroCore.Buses.Econet;
using RetroCore.Buses.Econet.Aun;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The ultimate Econet end-to-end: a REAL BBC Model B running the genuine DNFS ROM logs in to a
    /// REAL AUN file server (RetroFS). The DNFS ROM drives its own four-way handshake on the MC6854
    /// ADLC; our gateway collapses it to AUN and bridges it over UDP to the server. [Explicit] +
    /// [Live] — needs the OS/BASIC/DNFS ROMs and a running server on 127.0.0.1:32768 (SYST/mypassword).
    /// </summary>
    /// <remarks>
    /// The server derives the client station from the source IP's last octet (127.0.0.1 → station 1),
    /// so the BBC's STATID, its bus station, and the gateway's local station are all set to 1 to line
    /// up. Override the target/credentials via ECONET_FS_HOST / ECONET_FS_PORT / ECONET_USER / ECONET_PASS.
    /// </remarks>
    [TestFixture]
    [Explicit("Requires the BBC OS/BASIC/DNFS ROMs and a live RetroFS on 127.0.0.1:32768 (SYST/mypassword).")]
    [Category("Live")]
    public class BbcEconetFileServerTests
    {
        private const int LocalStation = 1;     // must match the FS's IP-derived station for 127.0.0.1
        private const int FileServerStation = 254;

        [Test]
        [Timeout(60_000)]
        public void RealBbc_DnfsIAm_ReachesTheRealFileServer()
        {
            string host = Env("ECONET_FS_HOST", "127.0.0.1");
            int port = int.TryParse(Environment.GetEnvironmentVariable("ECONET_FS_PORT"), out int pp) ? pp : 32768;
            string user = Env("ECONET_USER", "SYST");
            string pass = Environment.GetEnvironmentVariable("ECONET_PASS") ?? "mypassword";

            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }

            bool nfsPresent = false;
            for (int i = 0; i < m.RomReport.Count; i++)
            {
                if (string.Equals(m.RomReport[i].Slot, "nfs", StringComparison.OrdinalIgnoreCase) && m.RomReport[i].IsSatisfied)
                {
                    nfsPresent = true;
                    break;
                }
            }
            if (!nfsPresent) { Assert.Ignore("DNFS/NFS ROM not present in ROMs/"); return; }

            // This BBC is station 1 (so the FS, deriving station from 127.0.0.1, agrees).
            m.EconetStation.StationNumber = LocalStation;
            m.Sheila.EconetStationId = (byte)LocalStation;

            // Bridge the BBC's Econet seat to the real server over AUN/UDP.
            EconetBus bus = new EconetBus();
            bus.AddDevice(m.EconetStation);
            using UdpAunChannel channel = new UdpAunChannel(0);
            EconetAunGateway gateway = new EconetAunGateway(bus, channel, LocalStation, EconetWireFormat.Aun);
            gateway.MapStation(FileServerStation, new AunEndpoint(host, port));

            int udpFromServer = 0;
            // Capture the file server's login RETURN CODE. The FS command response is an AUN Unicast
            // (type 0x02) whose Econet payload (after the 8-byte AUN header) is [command_code,
            // return_code, ...]: a successful login = [0x05, 0x00, urd, csd, lib, bootopt], a failure
            // (e.g. wrong password) = [0x00, 0xBC, ...]. return_code (payload[1] = datagram[9]) is the
            // verdict — 0x00 means the real DNFS ROM actually LOGGED IN, not merely "server replied".
            int loginReturnCode = -1;
            byte loginCommandCode = 0;
            channel.OnDatagram += (_, dg) =>
            {
                udpFromServer++;
                // type 0x02 = AUN DATA (Unicast); the FS command reply carries the result here.
                if (dg.Length >= 10 && dg[0] == 0x02)
                {
                    loginCommandCode = dg[8];
                    loginReturnCode = dg[9];
                }
            };

            int framesToFs = 0;            // frames the ROM transmitted toward the file server
            int framesFromFs = 0;          // frames the gateway injected back to the BBC (src = FS)
            bus.OnFrameRouted += (src, dst, frame) =>
            {
                if (dst == FileServerStation || dst == EconetStation.Broadcast) framesToFs++;
                if (frame.Length >= 3 && frame[2] == FileServerStation) framesFromFs++;
            };

            // Boot to the BASIC prompt.
            m.Reset();
            RunFrames(m, channel, 150);
            TestContext.Out.WriteLine("post-boot screen:\n" + ReadTeletext(m));

            // Select the Network Filing System first, then log in. The ROM does the rest on the ADLC.
            IMatrixKeyboardMachine kb = m;
            TypeLine(kb, "*NET");
            RunFrames(m, channel, 150);
            TestContext.Out.WriteLine("after *NET:\n" + ReadTeletext(m));

            string command = "*I AM " + user + " " + pass;
            TestContext.Out.WriteLine("typing: " + command);
            TypeLine(kb, command);

            // Let the four-way + the server round trip play out (poll the UDP link every frame).
            RunFrames(m, channel, 600);

            string screen = ReadTeletext(m);
            TestContext.Out.WriteLine("frames ROM->FS=" + framesToFs + "  frames FS->ROM=" + framesFromFs + "  UDP datagrams from server=" + udpFromServer);
            TestContext.Out.WriteLine("screen:\n" + screen);

            // The real DNFS ROM drives the full MC6854 four-way handshake — line-claim (it spins on the
            // CTS status bit, which the ADLC asserts while RTS is de-asserted and the line is up),
            // inactive-idle poll, scout / scout-ack / data / data-ack — and our gateway collapses it to
            // AUN and bridges it to the real file server over UDP.
            Assert.That(framesToFs, Is.GreaterThan(0), "the DNFS ROM never transmitted an Econet frame toward the file server");
            Assert.That(udpFromServer, Is.GreaterThan(0),
                "the real file server never replied over UDP — the BBC ROM did not complete a round trip through the gateway");

            // THE decisive check: the FS must have actually GRANTED the login. The data half of the
            // four-way is NMI-driven on the MC6854 — TDRA must re-edge per byte (the _txBytePending
            // trickle) or the DATA frame never goes out and the server only ever sees the 6-byte scout
            // (80 99) → "Wrong"/"Unsupported". A return code of 0x00 here proves the whole "I AM SYST
            // <pass>" command transmitted byte-by-byte and the server accepted it. This is the primary
            // gate — it is the authoritative login result, independent of any transient screen text.
            // Accept 0x00 (logged in) OR 0xFE (already logged in). A live test cannot control the
            // server's session state — a previous successful run leaves SYST logged in, so a re-run
            // legitimately gets 0xFE. BOTH prove the same thing this test exists to verify: the real
            // DNFS ROM's full "I AM SYST <pass>" command reached the real FS and was correctly parsed
            // (the data half transmitted byte-by-byte through the TX-NMI path). Only a genuine failure —
            // 0xBC wrong password, 0xBF "who are you?", or -1 (no reply = the data frame never went
            // out, the old 80-99 scout-as-data bug) — fails the test.
            TestContext.Out.WriteLine("FS login reply: command=0x" + loginCommandCode.ToString("X2") + " return=0x" + loginReturnCode.ToString("X2"));
            Assert.That(loginReturnCode, Is.AnyOf(0x00, 0xFE),
                "the FS did not accept the I AM command (return code 0x" + (loginReturnCode < 0 ? "??" : loginReturnCode.ToString("X2")) +
                ") — 0x00 = logged in, 0xFE = already logged in (both pass); 0xBC = wrong password, 0xBF = who-are-you, -1 = no reply (data frame never transmitted)");

            // "Line Jammed" can appear TRANSIENTLY: DNFS may jam one line-claim attempt (its CTS /
            // inactive-idle poll racing our 128-cycle line poll) and then retry successfully — the
            // return code above is 0x00 in that case, so the login DID complete. We therefore only WARN
            // on it rather than fail (the authoritative result is the FS return code, already asserted).
            if (screen.Contains("Line Jammed"))
                TestContext.Out.WriteLine("NOTE: a transient 'Line Jammed' appeared on screen but the login still returned 0x00 (DNFS retried).");
            Assert.That(screen, Does.Not.Contain("Not listening"),
                "the BBC reported 'Not listening' — the four-way handshake to the server did not complete");
        }

        // ── helpers ──────────────────────────────────────────────────────────────────

        private static void TypeLine(IMatrixKeyboardMachine kb, string line)
        {
            for (int i = 0; i < line.Length; i++) kb.QueueChar(line[i]);
            kb.QueueChar('\r');
        }

        private static void RunFrames(BBCMicroMachine m, UdpAunChannel channel, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                m.Run(40_000);
                channel.Poll();   // deliver any inbound AUN datagrams to the gateway on this thread
            }
        }

        /// <summary>Reads the MODE 7 teletext screen ($7C00-$7FFF) as text.</summary>
        private static string ReadTeletext(BBCMicroMachine m)
        {
            StringBuilder sb = new StringBuilder();
            for (uint row = 0; row < 25; row++)
            {
                for (uint col = 0; col < 40; col++)
                {
                    byte ch = (byte)(m.Bus.ReadMemory(0x7C00 + row * 40 + col) & 0x7F);
                    sb.Append(ch >= 0x20 ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static string Env(string name, string fallback)
        {
            string? v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(v) ? fallback : v;
        }
    }
}
