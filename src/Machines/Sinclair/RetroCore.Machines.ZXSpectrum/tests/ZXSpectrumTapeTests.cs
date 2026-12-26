//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.ZXSpectrum.Rom;
using RetroCore.Machines.ZXSpectrum.Tape;
using NUnit.Framework;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    [TestFixture]
    public class ZXSpectrumTapeTests
    {
        // ── TapImage (.tap parser / builder) ────────────────────────────────

        [Test]
        public void BuildBlock_AddsFlagAndXorParity()
        {
            byte[] tap = TapImage.BuildBlock(0xFF, new byte[] { 0x01, 0x02, 0x04 });
            // length prefix = flag + 3 payload + parity = 5 bytes.
            Assert.That(tap[0], Is.EqualTo(5), "length low byte");
            Assert.That(tap[1], Is.EqualTo(0), "length high byte");
            Assert.That(tap[2], Is.EqualTo(0xFF), "flag");
            // parity = FF ^ 01 ^ 02 ^ 04 = F8.
            Assert.That(tap[2 + 5 - 1], Is.EqualTo(0xF8), "XOR parity");
        }

        [Test]
        public void Parse_RoundTripsBuiltBlocks()
        {
            byte[] a = TapImage.BuildBlock(0x00, new byte[] { 0xAA });
            byte[] b = TapImage.BuildBlock(0xFF, new byte[] { 0x10, 0x20 });
            byte[] file = new byte[a.Length + b.Length];
            System.Array.Copy(a, 0, file, 0, a.Length);
            System.Array.Copy(b, 0, file, a.Length, b.Length);

            byte[][] blocks = TapImage.Parse(file);
            Assert.That(blocks.Length, Is.EqualTo(2));
            Assert.That(blocks[0][0], Is.EqualTo(0x00), "block 0 flag");
            Assert.That(blocks[1][0], Is.EqualTo(0xFF), "block 1 flag");
            Assert.That(blocks[1].Length, Is.EqualTo(4), "flag + 2 payload + parity");
        }

        [Test]
        public void Parse_IgnoresTruncatedTrailingBlock()
        {
            // A valid block followed by a length that overruns the file.
            byte[] good = TapImage.BuildBlock(0xFF, new byte[] { 0x55 });
            byte[] file = new byte[good.Length + 2];
            System.Array.Copy(good, 0, file, 0, good.Length);
            file[good.Length] = 0x10;   // claims 16 more bytes that aren't there
            file[good.Length + 1] = 0x00;

            byte[][] blocks = TapImage.Parse(file);
            Assert.That(blocks.Length, Is.EqualTo(1), "the truncated trailing block is dropped");
        }

        // ── TapePlayer (pulse generation) ───────────────────────────────────

        [Test]
        public void Player_PilotPulsesAreStandardLengthAndAlternate()
        {
            // One data block (flag >= 0x80 -> 3223-pulse pilot).
            byte[][] blocks = { new byte[] { 0xFF, 0xA5, 0x5A } };
            TapePlayer player = new TapePlayer(blocks);
            player.Play();

            bool prev = player.EarLevel;
            for (int p = 0; p < 12; p++)
            {
                player.Tick(2168);   // exactly one pilot pulse
                Assert.That(player.EarLevel, Is.EqualTo(!prev),
                    $"pilot pulse {p} must flip the EAR level at 2168 T-states");
                prev = player.EarLevel;
            }
            Assert.That(player.IsPlaying, Is.True, "still in the (long) pilot tone");
        }

        [Test]
        public void Player_RunsToCompletionAndStops()
        {
            byte[][] blocks = { new byte[] { 0xFF, 0x12, 0x34, 0x56 } };
            TapePlayer player = new TapePlayer(blocks);
            player.Play();

            // Drive well past pilot (3223*2168) + sync + data + the 1 s pause.
            long t = 0;
            while (player.IsPlaying && t < 20_000_000)
            {
                player.Tick(1000);
                t += 1000;
            }
            Assert.That(player.IsPlaying, Is.False, "the tape must finish");
        }

        [Test]
        public void Player_DoesNotAdvanceWhileStopped()
        {
            byte[][] blocks = { new byte[] { 0xFF, 0x00 } };
            TapePlayer player = new TapePlayer(blocks);   // Rewind leaves it paused
            bool level = player.EarLevel;
            player.Tick(1_000_000);
            Assert.That(player.EarLevel, Is.EqualTo(level), "a stopped tape holds its level");
            Assert.That(player.IsPlaying, Is.False);
        }

        // REGRESSION: the very last data bit of a block must keep BOTH of its pulses at
        // full length AND be followed by a trailing edge before the long inter-block
        // pause. The original bug collapsed the last bit's second half-pulse into the
        // 3.5M-T pause, so the ROM loader's final LD-EDGE-2 (reading the parity byte)
        // never got its terminating edge — every byte decoded perfectly, then the block
        // failed its checksum and the load aborted.
        //
        // Mechanism check (no ROM): with a 2-block tape, the inter-block pause shows up
        // as one huge inter-edge gap. The edge that STARTS that pause (the trailing edge)
        // must be a normal-length data pulse away from the previous edge — i.e. the last
        // data pulse was NOT swallowed by the pause.
        [Test]
        public void TapePlayer_LastBitEmitsTrailingEdge_NotCollapsedIntoPause()
        {
            // Two data blocks so the inter-block pause is bracketed by edges on both
            // sides (the second block's pilot supplies the post-pause edge).
            byte[] b0 = TapImage.BuildBlock(0xFF, new byte[] { 0x55 });   // parity AA, bit0 = 0 (855)
            byte[] b1 = TapImage.BuildBlock(0xFF, new byte[] { 0x12 });
            byte[] file = new byte[b0.Length + b1.Length];
            System.Array.Copy(b0, 0, file, 0, b0.Length);
            System.Array.Copy(b1, 0, file, b0.Length, b1.Length);

            byte[][] blocks = TapImage.Parse(file);
            TapePlayer player = new TapePlayer(blocks);
            player.Play();

            // Record every inter-edge gap (T-states) while the tape plays.
            List<long> gaps = new List<long>();
            bool prev = player.EarLevel;
            long t = 0, lastEdge = 0;
            for (int i = 0; i < 60_000_000 && player.IsPlaying; i++)
            {
                player.Tick(1);
                t++;
                if (player.EarLevel != prev) { gaps.Add(t - lastEdge); lastEdge = t; prev = player.EarLevel; }
            }

            // Find the inter-block pause: the single huge gap (~PauseTStates).
            int pauseIdx = -1;
            for (int i = 1; i < gaps.Count; i++)
            {
                if (gaps[i] > 1_000_000) { pauseIdx = i; break; }
            }
            Assert.That(pauseIdx, Is.GreaterThan(0), "the inter-block pause gap must be present");

            // The edge that opened the pause (gaps[pauseIdx-1]) is block 0's trailing
            // edge: its gap must be a full standard data pulse (855 '0' or 1710 '1'),
            // proving the last data bit's second pulse kept its length. Before the fix
            // this slot held the collapsed pulse and the trailing edge was missing.
            long trailing = gaps[pauseIdx - 1];
            Assert.That(trailing == 855 || trailing == 1710, Is.True,
                $"block 0's last data pulse must be a full bit pulse, was {trailing} T");
            // And the pause itself must be the standard ~1 s gap, not a stray short pulse.
            Assert.That(gaps[pauseIdx], Is.GreaterThanOrEqualTo(3_000_000), "inter-block pause is ~1 s");
        }

        // ── Streaming codec (tape fed byte-by-byte from a character device) ──

        [Test]
        public void StreamingPlayer_FedFullTap_ProducesIdenticalEdgesToBlockArray()
        {
            byte[] header = new byte[17];
            header[0] = 0x00; for (int i = 1; i <= 10; i++) header[i] = (byte)' ';
            header[11] = 4; header[14] = 0x80; header[15] = 4;
            byte[] hb = TapImage.BuildBlock(0x00, header);
            byte[] db = TapImage.BuildBlock(0xFF, new byte[] { 0x12, 0x34, 0x56, 0x78 });
            byte[] tap = new byte[hb.Length + db.Length];
            System.Array.Copy(hb, 0, tap, 0, hb.Length);
            System.Array.Copy(db, 0, tap, hb.Length, db.Length);

            // Reference: the complete-block-array codec (the proven path).
            List<long> refGaps = RecordEdgeGaps(new TapePlayer(TapImage.Parse(tap)));

            // Streaming: empty codec, fed the whole .tap, then marked complete.
            TapePlayer stream = new TapePlayer();
            stream.Feed(tap);
            stream.MarkSourceComplete();
            List<long> streamGaps = RecordEdgeGaps(stream);

            Assert.That(stream.BlockCount, Is.EqualTo(2), "both blocks parsed out of the byte stream");
            // The streaming codec has exactly ONE extra leading edge: the array codec primes
            // block 0's first pilot edge in its ctor (recorded as the initial level), whereas
            // the streaming codec flips it after Play() (recorded as an edge). Every subsequent
            // edge — the whole pilot/sync/data/trailing decode — must be byte-for-byte identical.
            Assert.That(streamGaps.Count, Is.EqualTo(refGaps.Count + 1), "one extra start-up edge");
            for (int i = 0; i < refGaps.Count; i++)
                Assert.That(streamGaps[i + 1], Is.EqualTo(refGaps[i]), $"edge {i} timing differs");
        }

        [Test]
        public void StreamingPlayer_IdlesUntilNextBlockArrives_ThenFinishes()
        {
            byte[] hb = TapImage.BuildBlock(0x00, new byte[16]);
            byte[] db = TapImage.BuildBlock(0xFF, new byte[] { 0xAA, 0x55 });

            TapePlayer p = new TapePlayer();
            p.Feed(hb);     // only the header block; the source is NOT complete yet
            p.Play();

            // Play past the header; the codec must NOT finish — it idles waiting for more.
            for (long t = 0; t < 40_000_000 && p.IsPlaying; t += 1000) p.Tick(1000);
            Assert.That(p.IsPlaying, Is.True, "a streaming codec holds the line when the next block hasn't arrived");
            Assert.That(p.BlockCount, Is.EqualTo(1));

            // Deliver the rest + mark complete → it resumes, plays block 1, and finishes.
            p.Feed(db);
            p.MarkSourceComplete();
            Assert.That(p.BlockCount, Is.EqualTo(2));
            for (long t = 0; t < 40_000_000 && p.IsPlaying; t += 1000) p.Tick(1000);
            Assert.That(p.IsPlaying, Is.False, "after the final block + source-complete the tape finishes");
        }

        // Tick a player to completion, returning the gap (in T-states) before each EAR edge.
        private static List<long> RecordEdgeGaps(TapePlayer player)
        {
            player.Play();
            List<long> gaps = new List<long>();
            bool prev = player.EarLevel;
            long t = 0, lastEdge = 0;
            for (int i = 0; i < 40_000_000 && player.IsPlaying; i++)
            {
                player.Tick(1);
                t++;
                if (player.EarLevel != prev) { gaps.Add(t - lastEdge); lastEdge = t; prev = player.EarLevel; }
            }
            return gaps;
        }

        // ── Machine wiring ──────────────────────────────────────────────────

        [Test]
        public void Machine_InsertTape_FeedsEarLevelWhileRunning()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            m.Reset();

            // A long all-pilot-ish tape so the EAR pin is guaranteed to toggle.
            byte[] tap = TapImage.BuildBlock(0xFF, new byte[64]);
            Assert.That(m.InsertTape(tap, autoPlay: true), Is.True, "tape inserted");
            Assert.That(m.Tape, Is.Not.Null);

            // Sample the tape's EAR level across a run; it must change (pilot tone).
            bool first = m.Tape!.EarLevel;
            bool changed = false;
            for (int i = 0; i < 40 && !changed; i++)
            {
                m.Run(50_000);
                if (m.Tape!.EarLevel != first) changed = true;
            }
            Assert.That(changed, Is.True, "the running machine must clock the tape (EAR level toggles)");
        }

        // ── Cassette as a CHARACTER device (a transport streams .tap bytes -> pump -> codec) ──

        [Test]
        public void TapeCharacterDevice_IsRegistered()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            IMachineConsole? tape = m.CharacterDevices.FindDevice("tape");
            Assert.That(tape, Is.Not.Null, "the cassette must be exposed as a 'tape' character device (not a block-storage slot)");
        }

        [Test]
        public void TapeCharacterDevice_StreamedBytes_DriveTheCodec()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            IMachineConsole tape = m.CharacterDevices.FindDevice("tape")!;

            // Simulate a host transport streaming a .tap into the device (what FileTransport does).
            byte[] image = TapImage.BuildBlock(0x00, new byte[16]);   // one standard header block
            Assert.That(tape.TryWriteBytes(image), Is.True);
            Assert.That(m.Tape, Is.Null, "no codec exists until the machine pumps the device");

            // Running the machine drains the device into a codec that starts playing.
            m.Run(50_000);
            Assert.That(m.Tape, Is.Not.Null, "the Run-loop pump spins up the tape codec from the streamed bytes");
            Assert.That(m.Tape!.BlockCount, Is.GreaterThanOrEqualTo(1), "the streamed block is parsed out of the byte stream");

            // The EAR level must toggle as the codec plays the pilot tone.
            bool first = m.Tape.EarLevel;
            bool changed = false;
            for (int i = 0; i < 40 && !changed; i++)
            {
                m.Run(50_000);
                if (m.Tape!.EarLevel != first) changed = true;
            }
            Assert.That(changed, Is.True, "the streamed tape plays (EAR toggles)");
        }

        // END-TO-END REGRESSION: typing LOAD "" with a tape inserted must drive the real
        // 48K ROM loader through a COMPLETE standard-block load — header + data — and put
        // the BASIC program in memory. This is the regression that locks the tape-decode
        // fix (the last-bit trailing edge): before it, every byte decoded but the parity
        // byte timed out, the header was rejected, and the program never loaded.
        [Test]
        [Timeout(120_000)]
        public void RomTapeLoad_LoadsBasicProgram()
        {
            if (!ZXSpectrumRoms.Has48kRom)
                Assert.Ignore("48.rom not present in ROOT/Machines/ZXSpectrum/ROMs.");

            // BASIC program: line 10, body "REM" ($EA), line terminator $0D.
            //   00 0A   line number 10 (big-endian)
            //   02 00   line body length 2 (little-endian)
            //   EA 0D   REM, ENTER
            byte[] prog = { 0x00, 0x0A, 0x02, 0x00, 0xEA, 0x0D };

            // Program header (17 bytes): type 0, name, total len, autostart (none),
            // program length (no variables).
            byte[] header = new byte[17];
            header[0] = 0x00;                                  // type = program
            for (int i = 1; i <= 10; i++) header[i] = (byte)' ';
            header[11] = (byte)prog.Length; header[12] = 0;    // total length
            header[13] = 0x00; header[14] = 0x80;              // autostart line = 32768 (none)
            header[15] = (byte)prog.Length; header[16] = 0;    // program-only length

            byte[] hb = TapImage.BuildBlock(0x00, header);
            byte[] db = TapImage.BuildBlock(0xFF, prog);
            byte[] tap = new byte[hb.Length + db.Length];
            System.Array.Copy(hb, 0, tap, 0, hb.Length);
            System.Array.Copy(db, 0, tap, hb.Length, db.Length);

            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            m.Reset();
            for (int i = 0; i < 40; i++) m.Run(250_000);   // boot to the BASIC "K" cursor

            // Type LOAD "" :  J (=LOAD), SYMBOL SHIFT+P (="), SYMBOL SHIFT+P (=").
            Key(m, HostKey.J, sym: false);
            Key(m, HostKey.P, sym: true);
            Key(m, HostKey.P, sym: true);

            // Start the tape and submit with ENTER, then run the full two-block load.
            Assert.That(m.InsertTape(tap, autoPlay: true), Is.True);
            Key(m, HostKey.Return, sym: false);

            // Drive the load to completion (a couple of seconds of emulated time), then
            // a little extra so BASIC relinks the loaded program.
            for (int i = 0; i < 400 && m.Tape!.IsPlaying; i++) m.Run(20_000);
            for (int i = 0; i < 20; i++) m.Run(100_000);

            // Success criteria: the program was stored. PROG points to the program,
            // VARS just past it; a loaded 6-byte line leaves VARS = PROG + 6, and the
            // REM line body (02 00 EA 0D) sits in the program area.
            ushort progPtr = (ushort)(m.Bus.ReadMemory(0x5C53) | (m.Bus.ReadMemory(0x5C54) << 8)); // PROG
            ushort vars = (ushort)(m.Bus.ReadMemory(0x5C4B) | (m.Bus.ReadMemory(0x5C4C) << 8));     // VARS
            Assert.That(vars - progPtr, Is.EqualTo(prog.Length),
                $"a 6-byte BASIC program must occupy PROG..VARS (PROG=${progPtr:X4}, VARS=${vars:X4})");

            bool body = false;
            for (int a = progPtr; a <= progPtr + 0x40 && !body; a++)
            {
                if (m.Bus.ReadMemory((uint)a) == 0x02 && m.Bus.ReadMemory((uint)(a + 1)) == 0x00
                    && m.Bus.ReadMemory((uint)(a + 2)) == 0xEA && m.Bus.ReadMemory((uint)(a + 3)) == 0x0D)
                {
                    body = true;
                }
            }
            Assert.That(body, Is.True, "the loaded REM line (02 00 EA 0D) must be in the program area");
        }

        // DIAGNOSTIC: disassemble the 48K ROM tape edge-detector and measure the
        // pulse count it computes for our pilot tone, to compare against the ROM's
        // acceptance threshold. (Retained as a tape-loader inspection tool; the
        // historic data-bit decode failure was the TapePlayer end-of-block trailing
        // edge — see RomTapeLoad_LoadsBasicProgram — NOT a Z80 T-state mismatch.)
        [Test]
        [Timeout(120_000)]
        public void Diag_48K_MeasureLdEdgeCount()
        {
            if (!ZXSpectrumRoms.Has48kRom)
                Assert.Ignore("48.rom not present.");

            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            m.Reset();

            // Disassemble the data-byte read loop (LD-MARKER / LD-8-BITS).
            Dictionary<uint, string> d = m.Z80.Disassembler.Disassemble(0x0596, 0x05E3);
            uint[] keys = new uint[d.Count];
            d.Keys.CopyTo(keys, 0);
            System.Array.Sort(keys);
            for (int i = 0; i < keys.Length; i++)
                TestContext.Out.WriteLine($"{keys[i]:X4}: {d[keys[i]]}");

            // Boot, type LOAD "", insert tape, then single-step and count EAR edges +
            // how many instructions pass between edges (should be a 2168 T half-pulse).
            for (int i = 0; i < 40; i++) m.Run(250_000);
            Key(m, HostKey.J, sym: false);
            Key(m, HostKey.P, sym: true);
            Key(m, HostKey.P, sym: true);
            m.InsertTape(TapImage.BuildBlock(0xFF, new byte[16]), autoPlay: true);
            Key(m, HostKey.Return, sym: false);

            int edges = 0, steps = 0, lastEdgeStep = 0, sumGap = 0;
            bool prev = m.Tape!.EarLevel;
            for (int i = 0; i < 20_000 && m.Tape!.IsPlaying; i++)
            {
                m.Run(1);
                steps++;
                bool now = m.Tape!.EarLevel;
                if (now != prev) { edges++; sumGap += steps - lastEdgeStep; lastEdgeStep = steps; prev = now; }
            }
            ushort pc2 = (ushort)m.Z80.Registers.PC;
            TestContext.Out.WriteLine($"in {steps} steps: EAR edges={edges}, avg instr/edge={(edges > 0 ? sumGap / edges : 0)}, PC=${pc2:X4}, stillPlaying={m.Tape!.IsPlaying}");
            Assert.Pass("diagnostic only");
        }

        // Press a key (optionally with SYMBOL SHIFT), then release. Timed by FRAMES
        // ($5C78) not instructions — instructions-per-frame swings wildly between
        // the idle HALT loop and busy code, so an instruction-based hold either
        // misses the press or runs past the auto-repeat delay. ~3 frames latches a
        // single press; ~14 frames released lets the ROM process + debounce.
        private static void Key(ZXSpectrumMachine m, HostKey key, bool sym)
        {
            if (sym) m.Keyboard.KeyDown(HostKey.RightCtrl);   // SYMBOL SHIFT cell
            m.Keyboard.KeyDown(key);
            RunFrames(m, 3);
            m.Keyboard.KeyUp(key);
            if (sym) m.Keyboard.KeyUp(HostKey.RightCtrl);
            RunFrames(m, 14);
        }

        // Run until the ROM's FRAMES counter ($5C78, 3-byte LE) advances by n.
        private static void RunFrames(ZXSpectrumMachine m, int n)
        {
            long target = ReadFrames(m) + n;
            int guard = 0;
            while (ReadFrames(m) < target && guard++ < 200) m.Run(2_000);
        }

        private static long ReadFrames(ZXSpectrumMachine m)
            => m.Bus.ReadMemory(0x5C78)
             | ((long)m.Bus.ReadMemory(0x5C79) << 8)
             | ((long)m.Bus.ReadMemory(0x5C7A) << 16);
    }
}
