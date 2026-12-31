//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Buses.Econet.Aun;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Boots a BBC via the MACHINE-OWNED Econet path — i.e. exactly what <c>start-bbc.bat</c> does
    /// through <see cref="IConfigurableMachine.ConfigureFromArgs"/> (the link built as a device,
    /// polled in the machine's own Run loop) — and asserts the boot banner still renders. Guards the
    /// host launch path, which the manually-wired <c>BbcEconetFileServerTests</c> does not cover.
    /// </summary>
    [TestFixture]
    public class BbcEconetBootDiag
    {
        [Test]
        [Timeout(60_000)]
        public void Boot_WithMachineOwnedEconet_RendersBanner()
        {
            BBCMicroMachine m = new BBCMicroMachine();   // parameterless ctor (host path)
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }

            // Exactly what start-bbc.bat passes.
            ((IConfigurableMachine)m).ConfigureFromArgs(new[]
            {
                "--econet-host=127.0.0.1",
                "--econet-port=32768",
                "--econet-server=254",
                "--econet-station=auto",
                "--econet-format=aun",
            });

            m.Reset();
            for (int i = 0; i < 200; i++) m.Run(40_000);

            string screen = ReadTeletext(m);
            TestContext.Out.WriteLine("screen after boot:\n" + screen);
            Assert.That(screen.Contains("BBC Computer"), Is.True, "the boot banner did not render (black screen?)");

            ((IConfigurableMachine)m).ConfigureFromArgs(new[] { "--econet-host=" });   // tear down link
        }

        [Test]
        [Timeout(60_000)]
        [Explicit("Needs a live RetroFS on 127.0.0.1:32768 (SYST/mypassword).")]
        [Category("Live")]
        public void IAm_ViaMachineOwnedLink_DoesNotStormOrHang()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }
            bool nfs = false;
            for (int i = 0; i < m.RomReport.Count; i++)
                if (string.Equals(m.RomReport[i].Slot, "nfs", System.StringComparison.OrdinalIgnoreCase) && m.RomReport[i].IsSatisfied) nfs = true;
            if (!nfs) { Assert.Ignore("DNFS ROM not present"); return; }

            // Exactly the host (start-bbc.bat) path: machine-owned Econet link + per-frame Poll
            // inside the machine's own Run loop. NOTHING is driven manually here.
            ((IConfigurableMachine)m).ConfigureFromArgs(new[]
            {
                "--econet-host=127.0.0.1", "--econet-port=32768",
                "--econet-server=254", "--econet-station=auto", "--econet-format=aun",
            });

            // Count Econet IRQ assertions across the WHOLE session — a storm (the classic NMI-flood
            // hang) shows up as tens of thousands of edges where a healthy login is a few hundred.
            int irqAsserts = 0;
            m.Adlc.OnIRQ += a => { if (a) irqAsserts++; };

            m.Reset();
            for (int i = 0; i < 150; i++) m.Run(40_000);      // boot

            IMatrixKeyboardMachine kb = m;
            for (int i = 0; i < 4; i++) { kb.QueueChar("*NET"[i]); }
            kb.QueueChar('\r');
            for (int i = 0; i < 150; i++) m.Run(40_000);

            int irqBeforeIAm = irqAsserts;
            string cmd = "*I AM SYST mypassword";
            for (int i = 0; i < cmd.Length; i++) kb.QueueChar(cmd[i]);
            kb.QueueChar('\r');
            for (int i = 0; i < 600; i++) m.Run(40_000);      // let the four-way + login play out

            int irqDuringIAm = irqAsserts - irqBeforeIAm;

            // LIVENESS: after a VALID login the machine must return to the prompt and execute a
            // command — proves the four-way actually COMPLETED, not just exchanged a few frames.
            string probe = "PRINT \"ALIVE\"";
            for (int i = 0; i < probe.Length; i++) kb.QueueChar(probe[i]);
            kb.QueueChar('\r');
            for (int i = 0; i < 120; i++) m.Run(40_000);

            string screen = ReadTeletext(m);
            TestContext.Out.WriteLine("Econet IRQ asserts during *I AM = " + irqDuringIAm);
            TestContext.Out.WriteLine("screen:\n" + screen);

            ((IConfigurableMachine)m).ConfigureFromArgs(new[] { "--econet-host=" });

            Assert.That(irqDuringIAm, Is.LessThan(5000),
                "Econet IRQ stormed during *I AM (" + irqDuringIAm + " edges) — this is the live-host hang");
            Assert.That(screen.Contains("ALIVE"), Is.True,
                "the machine did not execute a command after a VALID login — the four-way did not complete (hung)");
        }

        [Test]
        // The deadline that judges is the 1200 runs below, in the BBC's own time. The ROM needs 506 of them,
        // about 20 million instructions, before it gives up. This one only ends a test whose host hangs, so
        // it has to be longer than the 1200 runs take.
        [Timeout(240_000)]
        public void IAm_WithNoServerResponse_StaysAlive_DoesNotHang()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }
            bool nfs = false;
            for (int i = 0; i < m.RomReport.Count; i++)
                if (string.Equals(m.RomReport[i].Slot, "nfs", System.StringComparison.OrdinalIgnoreCase) && m.RomReport[i].IsSatisfied) nfs = true;
            if (!nfs) { Assert.Ignore("DNFS ROM not present"); return; }

            // Point Econet at a port where NOTHING is listening — the file server never replies.
            // This is the user's "server didn't respond" case; the real BBC times out, so the
            // emulated one must stay ALIVE (not freeze in an NMI storm / infinite four-way wait).
            ((IConfigurableMachine)m).ConfigureFromArgs(new[]
            {
                "--econet-host=127.0.0.1", "--econet-port=1",
                "--econet-server=254", "--econet-station=auto", "--econet-format=aun",
            });

            int irqAsserts = 0;
            m.Adlc.OnIRQ += a => { if (a) irqAsserts++; };

            // Ring of the last register accesses, to reveal the loop the ROM is stuck in.
            // Kept as numbers and written out once at the end: the ROM polls the chip all the time it waits.
            (bool Write, int Offset, byte Value, byte Sr1, byte Sr2)[] ring = new (bool, int, byte, byte, byte)[64];
            int ringPos = 0; bool capture = false;
            string[] offName = { "SR1/CR1", "SR2/CR2", "FIFO", "FIFOl" };
            m.Adlc.OnRegisterAccess += (write, offset, value, sr1, sr2) =>
            {
                if (!capture) return;
                ring[ringPos % ring.Length] = (write, (int)offset, value, sr1, sr2);
                ringPos++;
            };

            m.Reset();
            BbcTestHarness.RunUntilQuiet(m, 150);
            IMatrixKeyboardMachine kb = m;
            for (int i = 0; i < 4; i++) kb.QueueChar("*NET"[i]);
            kb.QueueChar('\r');
            BbcTestHarness.RunUntilQuiet(m, 150);

            string cmd = "*I AM SYST mypassword";
            for (int i = 0; i < cmd.Length; i++) kb.QueueChar(cmd[i]);
            kb.QueueChar('\r');
            int irqBefore = irqAsserts;
            capture = true;
            // Wait for the ROM to give up: it prints "Net Error" when the file server never
            // answers. Polled on the screen with a deadline of 1200 runs, not a
            // fixed wait, so the test spends only the guest time the timeout really takes.
            int runsToError = -1;
            long cyclesBefore = m.Cpu.TotalCycles;
            for (int i = 0; i < 1200 && runsToError < 0; i++)
            {
                m.Run(40_000);
                if (ReadTeletext(m).Contains("Net Error")) runsToError = i + 1;
            }
            capture = false;
            TestContext.Out.WriteLine("runs of 40 000 instructions until Net Error = " + runsToError
                + ", " + ((m.Cpu.TotalCycles - cyclesBefore) / 2_000_000.0) + " s of BBC time");
            int irqDuring = irqAsserts - irqBefore;

            System.Text.StringBuilder rb = new System.Text.StringBuilder("stuck loop (last accesses):\n");
            for (int i = 0; i < ring.Length; i++)
            {
                if (ringPos < ring.Length && i >= ringPos) break;
                int at = ringPos < ring.Length ? i : (ringPos + i) % ring.Length;
                (bool write, int offset, byte value, byte sr1, byte sr2) = ring[at];
                rb.AppendLine($"{(write ? "W" : "R")} {offName[offset & 3]} v={value:X2} sr1={sr1:X2} sr2={sr2:X2}");
            }
            TestContext.Out.WriteLine(rb.ToString());

            // LIVENESS PROBE: after the (failed) login, the machine must still execute a command.
            // Type a BASIC line and check it echoes — a hung machine never processes it.
            string probe = "PRINT \"ALIVE\"";
            for (int i = 0; i < probe.Length; i++) kb.QueueChar(probe[i]);
            kb.QueueChar('\r');
            // The answer is a screen row that is exactly ALIVE (the typed line also holds the word).
            bool answered = false;
            for (int i = 0; i < 120 && !answered; i++)
            {
                m.Run(40_000);
                answered = HasRow(m, "ALIVE");
            }

            string screen = ReadTeletext(m);
            TestContext.Out.WriteLine("IRQ asserts during *I AM (no server) = " + irqDuring);
            TestContext.Out.WriteLine("screen:\n" + screen);
            ((IConfigurableMachine)m).ConfigureFromArgs(new[] { "--econet-host=" });

            Assert.That(irqDuring, Is.LessThan(20000), "Econet IRQ stormed with no server (" + irqDuring + ") — the hang");
            Assert.That(runsToError, Is.GreaterThan(0), "the ROM never reported Net Error: the login did not time out");
            Assert.That(answered, Is.True,
                "the machine did not execute a command after the failed login — it is hung, not timed out");
        }

        [Test]
        [Timeout(60_000)]
        [Explicit("Needs a live RetroFS on 127.0.0.1:32768 (SYST/mypassword).")]
        [Category("Live")]
        public void Trace_IAm_UdpAndFrames()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("ROMs absent"); return; }

            RetroCore.Buses.Econet.EconetBus bus = new RetroCore.Buses.Econet.EconetBus();
            bus.AddDevice(m.EconetStation);
            m.EconetStation.StationNumber = 1; m.Sheila.EconetStationId = 1;
            using UdpAunChannel channel = new UdpAunChannel(0);
            EconetAunGateway gateway = new EconetAunGateway(bus, channel, 1, EconetWireFormat.Aun);
            gateway.MapStation(254, new AunEndpoint("127.0.0.1", 32768));

            System.Text.StringBuilder log = new System.Text.StringBuilder();
            channel.OnDatagram += (from, dg) =>
            {
                System.Text.StringBuilder h = new System.Text.StringBuilder("  UDP<-FS: ");
                for (int i = 0; i < dg.Length && i < 24; i++) h.Append(dg[i].ToString("X2") + " ");
                if (log.Length < 8000) log.AppendLine(h.ToString());
            };
            // OUTBOUND AUN: this is where "80 99" (a scout forwarded as data) shows up. Log the
            // packet type, port/control, payload length, the stage that produced it, and the first
            // two payload bytes — so a live run names the exact gateway branch sending the bad frame.
            gateway.OnAunSend += (type, port, ctrl, plen, stage, b0, b1) =>
            {
                string body = plen == 0 ? "(empty)"
                    : (b0 & 0xFF).ToString("X2") + " " + (b1 == 0xFFFF ? ".." : (b1 & 0xFF).ToString("X2"));
                if (log.Length < 8000)
                    log.AppendLine($"  UDP->FS: type={type} port={port:X2} ctrl={ctrl:X2} len={plen} stage={stage} data[0..1]={body}");
            };
            bus.OnFrameRouted += (src, dst, frame) =>
            {
                System.Text.StringBuilder h = new System.Text.StringBuilder($"  BUS src={src} dst={dst}: ");
                for (int i = 0; i < frame.Length && i < 24; i++) h.Append(frame[i].ToString("X2") + " ");
                if (log.Length < 8000) log.AppendLine(h.ToString());
            };
            // Ring of the last ADLC register accesses — to see how DNFS reads the scout-ack.
            string[] ring = new string[80]; int rp = 0;
            string[] offN = { "SR1", "SR2", "FIFO", "FIFOl" };
            m.Adlc.OnRegisterAccess += (w, off, v, s1, s2) =>
            { ring[rp % ring.Length] = $"{(w ? "W" : "R")} {offN[off & 3]} v={v:X2} s1={s1:X2} s2={s2:X2}"; rp++; };

            m.Reset();
            for (int i = 0; i < 150; i++) { m.Run(40_000); channel.Poll(); }
            IMatrixKeyboardMachine kb = m;
            for (int i = 0; i < 4; i++) kb.QueueChar("*NET"[i]); kb.QueueChar('\r');
            for (int i = 0; i < 120; i++) { m.Run(40_000); channel.Poll(); }
            log.AppendLine("=== *I AM ===");
            string cmd = "*I AM SYST mypassword";
            for (int i = 0; i < cmd.Length; i++) kb.QueueChar(cmd[i]); kb.QueueChar('\r');
            for (int i = 0; i < 600; i++) { m.Run(40_000); channel.Poll(); }

            TestContext.Out.WriteLine(log.ToString());
            System.Text.StringBuilder rb = new System.Text.StringBuilder("last ADLC accesses:\n");
            for (int i = 0; i < ring.Length; i++) { string? e = ring[(rp + i) % ring.Length]; if (e != null) rb.AppendLine(e); }
            TestContext.Out.WriteLine(rb.ToString());
            TestContext.Out.WriteLine("screen:\n" + ReadTeletext(m));
        }

        /// <summary>
        /// Full-decode trace of *I AM (login) FOLLOWED BY *CAT (a second transaction) against a live
        /// RetroFS — to see exactly why the line-claim for the SECOND transaction jams after the first
        /// one succeeds. Logs every bus frame, every UDP datagram both directions (with the gateway's
        /// four-way stage), and every ADLC register access with SR1/SR2/CR bits decoded by name.
        /// </summary>
        [Test]
        [Timeout(90_000)]
        [Explicit("Needs a live RetroFS on 127.0.0.1:32768 (SYST/MYPASSWORD).")]
        [Category("Live")]
        public void Trace_IAm_Then_Cat_SecondTransaction()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("ROMs absent"); return; }

            RetroCore.Buses.Econet.EconetBus bus = new RetroCore.Buses.Econet.EconetBus();
            bus.AddDevice(m.EconetStation);
            m.EconetStation.StationNumber = 1; m.Sheila.EconetStationId = 1;
            using UdpAunChannel channel = new UdpAunChannel(0);
            EconetAunGateway gateway = new EconetAunGateway(bus, channel, 1, EconetWireFormat.Aun);
            gateway.MapStation(254, new AunEndpoint("127.0.0.1", 32768));

            System.Text.StringBuilder log = new System.Text.StringBuilder();
            string phase = "boot";
            // All logging is gated on this so the heavy per-frame string building does NOT slow the
            // login four-way past the server's reply window (it does — the login then "Net Error"s
            // while the lightweight RealBbc test logs in fine). On only for the *CAT phase.
            bool capture = false;

            // Decode an SR1 read value into bit names (the line-claim polls SR1 + SR2).
            string Sr1(byte v)
            {
                System.Text.StringBuilder s = new System.Text.StringBuilder();
                if ((v & 0x01) != 0) s.Append("RDA ");
                if ((v & 0x02) != 0) s.Append("S2RQ ");
                if ((v & 0x04) != 0) s.Append("LOOP ");
                if ((v & 0x08) != 0) s.Append("FD ");       // flag-detected
                if ((v & 0x10) != 0) s.Append("CTS ");
                if ((v & 0x20) != 0) s.Append("TxU ");
                if ((v & 0x40) != 0) s.Append("TDRA ");
                if ((v & 0x80) != 0) s.Append("IRQ ");
                return s.ToString().TrimEnd();
            }
            string Sr2(byte v)
            {
                System.Text.StringBuilder s = new System.Text.StringBuilder();
                if ((v & 0x01) != 0) s.Append("AP ");
                if ((v & 0x02) != 0) s.Append("FV ");
                if ((v & 0x04) != 0) s.Append("IDLE ");
                if ((v & 0x08) != 0) s.Append("ABRT ");
                if ((v & 0x10) != 0) s.Append("ERR ");
                if ((v & 0x20) != 0) s.Append("DCD ");
                if ((v & 0x40) != 0) s.Append("OVRN ");
                if ((v & 0x80) != 0) s.Append("RDA2 ");
                return s.ToString().TrimEnd();
            }

            channel.OnDatagram += (from, dg) =>
            {
                if (!capture) return;
                System.Text.StringBuilder h = new System.Text.StringBuilder("  [" + phase + "] UDP<-FS: ");
                for (int i = 0; i < dg.Length && i < 28; i++) h.Append(dg[i].ToString("X2") + " ");
                if (log.Length < 60000) log.AppendLine(h.ToString());
            };
            gateway.OnAunSend += (type, port, ctrl, plen, stage, b0, b1) =>
            {
                if (!capture) return;
                string body = plen == 0 ? "(empty)"
                    : (b0 & 0xFF).ToString("X2") + " " + (b1 == 0xFFFF ? ".." : (b1 & 0xFF).ToString("X2"));
                if (log.Length < 60000)
                    log.AppendLine($"  [{phase}] UDP->FS: type={type} port={port:X2} ctrl={ctrl:X2} len={plen} stage={stage} data0..1={body}");
            };
            bus.OnFrameRouted += (src, dst, frame) =>
            {
                if (!capture) return;
                System.Text.StringBuilder h = new System.Text.StringBuilder($"  [{phase}] BUS src={src} dst={dst} len={frame.Length}: ");
                for (int i = 0; i < frame.Length && i < 28; i++) h.Append(frame[i].ToString("X2") + " ");
                if (log.Length < 60000) log.AppendLine(h.ToString());
            };

            // Full ADLC access log, gated on `capture` (declared above) — on only for *CAT. Coalesces
            // identical consecutive reads into a "xN" repeat count so a poll loop is one line.
            string lastLine = ""; int repeat = 0;
            string[] offN = { "SR1", "SR2", "FIFO", "FIFOl" };
            string[] offWN = { "CR1", "CR2", "FIFO", "FIFOl" };
            void Flush() { if (repeat > 0) { log.AppendLine("  [" + phase + "] " + lastLine + (repeat > 1 ? "  x" + repeat : "")); repeat = 0; } }
            m.Adlc.OnRegisterAccess += (w, off, v, s1, s2) =>
            {
                if (!capture || log.Length > 60000) return;
                string reg = w ? offWN[off & 3] : offN[off & 3];
                string line = (w ? "W " : "R ") + reg + " v=" + v.ToString("X2")
                    + " | SR1=" + s1.ToString("X2") + "[" + Sr1(s1) + "] SR2=" + s2.ToString("X2") + "[" + Sr2(s2) + "]"
                    + " rxRem=" + m.Adlc.DebugRxRemaining + " fvLatch=" + (m.Adlc.DebugFvLatch ? 1 : 0);
                if (line == lastLine) { repeat++; return; }
                Flush(); lastLine = line; repeat = 1;
            };

            m.Reset();
            for (int i = 0; i < 150; i++) { m.Run(40_000); channel.Poll(); }
            IMatrixKeyboardMachine kb = m;
            phase = "*NET";
            for (int i = 0; i < 4; i++) kb.QueueChar("*NET"[i]); kb.QueueChar('\r');
            for (int i = 0; i < 120; i++) { m.Run(40_000); channel.Poll(); }

            phase = "*I AM";
            log.AppendLine("=== *I AM (login) — capture OFF (per-access logging slows the four-way past the reply window) ===");
            string cmd = "*I AM SYST MYPASSWORD";
            for (int i = 0; i < cmd.Length; i++) kb.QueueChar(cmd[i]); kb.QueueChar('\r');
            for (int i = 0; i < 600; i++) { m.Run(40_000); channel.Poll(); }
            log.AppendLine("  login screen row: " + ScreenRow(m, 1) + " | " + ScreenRow(m, 2));

            // SECOND transaction — full ADLC capture ON so we see the line-claim that jams.
            phase = "*CAT";
            log.AppendLine("=== *CAT (second transaction) — full ADLC capture ON ===");
            capture = true;
            string cat = "*CAT";
            for (int i = 0; i < cat.Length; i++) kb.QueueChar(cat[i]); kb.QueueChar('\r');
            for (int i = 0; i < 500; i++) { m.Run(40_000); channel.Poll(); }
            Flush();
            capture = false;

            TestContext.Out.WriteLine(log.ToString());
            TestContext.Out.WriteLine("final screen:\n" + ReadTeletext(m));
        }

        // True when one MODE 7 row reads exactly this text.
        private static bool HasRow(BBCMicroMachine m, string text)
        {
            for (uint row = 0; row < 25; row++)
            {
                if (ScreenRow(m, row) == text) return true;
            }
            return false;
        }

        private static string ScreenRow(BBCMicroMachine m, uint row)
        {
            StringBuilder sb = new StringBuilder();
            for (uint col = 0; col < 40; col++)
            {
                byte ch = (byte)(m.Bus.ReadMemory(0x7C00 + row * 40 + col) & 0x7F);
                sb.Append(ch >= 0x20 ? (char)ch : ' ');
            }
            return sb.ToString().TrimEnd();
        }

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
    }
}
