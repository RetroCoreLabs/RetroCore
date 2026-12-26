//
// SPDX-License-Identifier: MIT
// Diagnostic test — traces the first N instructions of a boot to pinpoint
// where execution gets stuck. Not a normal regression test; tagged Explicit
// so `dotnet test` skips it unless asked.
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    [TestFixture]
    public class BootTraceTest
    {
        [Test]
        [Explicit("Diagnostic — run manually when triaging boot hangs.")]
        public void Trace_AppleIIPlus_AppleRom()
        {
            string romPath = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AppleII\ROMs\apple.rom";
            if (!File.Exists(romPath))
            {
                Assert.Ignore($"ROM not at {romPath}");
            }

            AppleIIMachine machine = new AppleIIMachine();
            machine.LoadRomAutoDetect(File.ReadAllBytes(romPath));
            machine.Reset();

            // Run up to 2M instructions, watching for the first time PC enters
            // the $C000..$CFFF I/O / slot-firmware page. Dump the 30 preceding
            // unique PCs so we can see how we got there.
            Queue<string> lastPcs = new Queue<string>(64);

            for (int i = 0; i < 2_000_000; i++)
            {
                uint pc = machine.MOS6502.Registers.State.PC;

                string line = $"[{i,7}] PC=${pc:X4}  A=${machine.MOS6502.Registers.A:X2} X=${machine.MOS6502.Registers.X:X2} Y=${machine.MOS6502.Registers.Y:X2} SP=${machine.MOS6502.Registers.SP:X2} P=${machine.MOS6502.Registers.FLAGS:X2}";
                lastPcs.Enqueue(line);
                if (lastPcs.Count > 30) lastPcs.Dequeue();

                if (pc >= 0xC000 && pc < 0xD000)
                {
                    TestContext.Out.WriteLine($"CPU entered $C000..$CFFF range at instruction {i}, PC=${pc:X4}");
                    TestContext.Out.WriteLine("Last 30 instructions before this point:");
                    foreach (string l in lastPcs)
                    {
                        TestContext.Out.WriteLine("  " + l);
                    }
                    TestContext.Out.WriteLine($"Stack contents at $01F0..$01FF:");
                    StringBuilder sb = new StringBuilder();
                    for (uint s = 0x01F0; s <= 0x01FF; s++)
                    {
                        sb.Append($"[{s:X4}]=${machine.Ram.Memory[s]:X2} ");
                    }
                    TestContext.Out.WriteLine("  " + sb.ToString());
                    return;
                }

                machine.MOS6502.ExecuteOne();
            }

            TestContext.Out.WriteLine("Never entered $C000..$CFFF within 2M instructions — CPU must be looping inside ROM only.");
            TestContext.Out.WriteLine($"Final PC=${machine.MOS6502.Registers.State.PC:X4}");
        }

        [Test]
        [Explicit("Diagnostic — trace Apple IIe 32KB ROM boot to find where the hang happens.")]
        public void Trace_AppleIIe_32kRom()
        {
            string romPath = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AppleII\ROMs\APPLE2E.ROM";
            if (!File.Exists(romPath))
            {
                Assert.Ignore($"ROM not at {romPath}");
            }

            AppleIIMachine machine = new AppleIIMachine();
            machine.LoadRomAutoDetect(File.ReadAllBytes(romPath));
            machine.Reset();

            TestContext.Out.WriteLine($"After Reset, PC=${machine.MOS6502.Registers.State.PC:X4}");

            // Trace until PC visits $C3FA or we run out of instructions.
            Queue<string> lastPcs = new Queue<string>(64);
            Dictionary<uint, int> pcHitCount = new Dictionary<uint, int>();
            for (int i = 0; i < 1_000_000; i++)
            {
                uint pc = machine.MOS6502.Registers.State.PC;
                pcHitCount.TryGetValue(pc, out int count);
                pcHitCount[pc] = count + 1;

                byte op = machine.Ram.Memory[pc];
                string line = $"[{i,7}] PC=${pc:X4}  op=${op:X2}  A=${machine.MOS6502.Registers.A:X2} X=${machine.MOS6502.Registers.X:X2} Y=${machine.MOS6502.Registers.Y:X2} SP=${machine.MOS6502.Registers.SP:X2}";
                lastPcs.Enqueue(line);
                if (lastPcs.Count > 40) lastPcs.Dequeue();

                if (pc == 0xC3FA)
                {
                    TestContext.Out.WriteLine($"Reached $C3FA at instruction {i}. Last 40 PCs:");
                    foreach (string l in lastPcs) TestContext.Out.WriteLine("  " + l);
                    break;
                }

                machine.MOS6502.ExecuteOne();
            }

            TestContext.Out.WriteLine("Top 30 most-visited PCs in trace:");
            List<KeyValuePair<uint, int>> sorted = new List<KeyValuePair<uint, int>>(pcHitCount);
            sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
            int shown = 0;
            foreach (KeyValuePair<uint, int> kv in sorted)
            {
                TestContext.Out.WriteLine($"  ${kv.Key:X4}: {kv.Value} hits");
                if (++shown >= 30) break;
            }
        }

        [Test]
        [Explicit("Diagnostic — mimics the graphics-runner's machine.Run(N) loop to check for discrepancy with direct ExecuteOne.")]
        public void Trace_AppleIIPlus_ViaRun()
        {
            string romPath = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AppleII\ROMs\apple.rom";
            if (!File.Exists(romPath))
            {
                Assert.Ignore($"ROM not at {romPath}");
            }

            AppleIIMachine machine = new AppleIIMachine();
            machine.LoadRomAutoDetect(File.ReadAllBytes(romPath));
            machine.Reset();

            TestContext.Out.WriteLine($"After Reset, PC=${machine.MOS6502.Registers.State.PC:X4}, stopMode={machine.MOS6502.Registers.State.stopMode}");

            for (int frame = 0; frame < 100; frame++)
            {
                long retired = machine.Run(10000);
                TestContext.Out.WriteLine($"[frame {frame,3}] Run retired {retired,5} instr  PC=${machine.MOS6502.Registers.State.PC:X4}  stopMode={machine.MOS6502.Registers.State.stopMode}  RunState={machine.RunState}");
            }
        }

        [Test]
        [Explicit("Diagnostic — run APPLE2E.ROM via machine.Run(N) to see if it progresses past $C3FA.")]
        public void Trace_AppleIIe_ViaRun()
        {
            string romPath = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AppleII\ROMs\APPLE2E.ROM";
            if (!File.Exists(romPath))
            {
                Assert.Ignore($"ROM not at {romPath}");
            }

            AppleIIMachine machine = new AppleIIMachine();
            machine.LoadRomAutoDetect(File.ReadAllBytes(romPath));
            machine.Reset();

            TestContext.Out.WriteLine($"After Reset, PC=${machine.MOS6502.Registers.State.PC:X4}, stopMode={machine.MOS6502.Registers.State.stopMode}");

            for (int frame = 0; frame < 50; frame++)
            {
                long retired = machine.Run(20000);
                TestContext.Out.WriteLine($"[frame {frame,3}] Run retired {retired,5} instr  PC=${machine.MOS6502.Registers.State.PC:X4}  SP=${machine.MOS6502.Registers.State.SP:X2}  stopMode={machine.MOS6502.Registers.State.stopMode}  RunState={machine.RunState}");

                if (machine.MOS6502.Registers.State.stopMode != StopMode.NONE)
                {
                    TestContext.Out.WriteLine($"CPU halted with stopMode={machine.MOS6502.Registers.State.stopMode} at frame {frame}");
                    break;
                }
            }

            // Dump what's in text page 1 ($0400..$07FF) to see if the prompt rendered.
            TestContext.Out.WriteLine("Text page 1 (first 3 lines + last line):");
            DumpTextLine(machine, 0x0400, "row 0");
            DumpTextLine(machine, 0x0480, "row 1");
            DumpTextLine(machine, 0x0500, "row 8");
            DumpTextLine(machine, 0x07D0, "row 23");
        }

        [Test]
        [Explicit("Diagnostic — disassemble the 80-col firmware around $C3FA and trace the first 200 instructions from $C3FA.")]
        public void Trace_AppleIIe_C3FA_Loop()
        {
            string romPath = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AppleII\ROMs\APPLE2E.ROM";
            if (!File.Exists(romPath))
            {
                Assert.Ignore($"ROM not at {romPath}");
            }

            AppleIIMachine machine = new AppleIIMachine();
            machine.LoadRomAutoDetect(File.ReadAllBytes(romPath));
            machine.Reset();

            // Dump $C3F0..$C410 bytes.
            TestContext.Out.WriteLine("Bytes $C3F0..$C410:");
            StringBuilder hex = new StringBuilder();
            for (uint a = 0xC3F0; a < 0xC410; a++)
            {
                if ((a - 0xC3F0) % 16 == 0) hex.Append($"\n  ${a:X4}: ");
                hex.Append($"{machine.Bus.ReadMemory(a):X2} ");
            }
            TestContext.Out.WriteLine(hex.ToString());

            // Step until PC leaves $C3F0..$C40F region OR after 500 instrs.
            int seenC3FA = 0;
            for (int i = 0; i < 500; i++)
            {
                uint pc = machine.MOS6502.Registers.State.PC;
                byte sp = machine.MOS6502.Registers.State.SP;
                if (pc == 0xC3FA) seenC3FA++;
                byte op = machine.Bus.ReadMemory(pc);
                byte b1 = machine.Bus.ReadMemory((pc + 1) & 0xFFFF);
                byte b2 = machine.Bus.ReadMemory((pc + 2) & 0xFFFF);

                if (pc >= 0xC3F0 && pc <= 0xC41F)
                {
                    TestContext.Out.WriteLine($"[{i,4}] PC=${pc:X4} SP=${sp:X2} op=${op:X2} b1=${b1:X2} b2=${b2:X2}  A=${machine.MOS6502.Registers.A:X2} X=${machine.MOS6502.Registers.X:X2} Y=${machine.MOS6502.Registers.Y:X2} IntCxRom={machine.SoftSwitches.IntCxRom} SlotC3={machine.SoftSwitches.SlotC3Rom}");
                }
                machine.MOS6502.ExecuteOne();
                if (seenC3FA > 10) break;
            }
        }

        [Test]
        [Explicit("Diagnostic — boot the real DOS 3.3 floppy through the Disk II card and dump the text screen.")]
        public void Diag_BootDos33_DiskII()
        {
            string disk = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AppleII\Media\Disks\Apple_DOS_v3.3_1980_Apple.do";
            if (!File.Exists(disk)) { Assert.Ignore($"disk not at {disk}"); }

            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            bool mounted = machine.LoadDisk(File.ReadAllBytes(disk), prodosOrder: false);
            TestContext.Out.WriteLine($"LoadDisk mounted={mounted}; PC after reset = ${machine.MOS6502.Registers.State.PC:X4}");

            // Instrument: trace whether PC ever reaches the slot-6 boot ROM ($C6xx),
            // the slot-6 expansion ROM ($C800+), and the loaded boot code ($0800+).
            bool reached08xx = false, reachedB6 = false, reached9D = false;
            uint[] ring = new uint[48];
            int ringPos = 0;
            bool captured = false;
            uint[] snapshot = new uint[48];
            // Histogram of PCs visited in the LAST 2M instructions, to spot a
            // stuck retry loop (e.g. RWTS re-reading a sector that won't verify).
            Dictionary<uint, int> tailHist = new Dictionary<uint, int>(4096);
            const int Total = 40_000_000;
            int minTrack = 99, maxTrack = -1;
            DiskIICard trackCard = (DiskIICard)machine.Slots.CardInSlot(6)!;
            for (int i = 0; i < Total && !captured; i++)
            {
                uint pc = machine.MOS6502.Registers.State.PC;
                if (pc >= 0x0800 && pc <= 0x08FF) reached08xx = true;
                if (pc >= 0xB600 && pc <= 0xBFFF) reachedB6 = true;
                if (pc >= 0x9D00 && pc <= 0x9FFF) reached9D = true;
                if (i >= Total - 2_000_000)
                {
                    tailHist.TryGetValue(pc, out int c);
                    tailHist[pc] = c + 1;
                    int t = trackCard.Track;
                    if (t < minTrack) minTrack = t;
                    if (t > maxTrack) maxTrack = t;
                }
                ring[ringPos % ring.Length] = pc;
                ringPos++;
                if (pc == 0x0000 && ringPos > ring.Length)
                {
                    for (int k = 0; k < ring.Length; k++) snapshot[k] = ring[(ringPos + k) % ring.Length];
                    captured = true;
                }
                machine.MOS6502.ExecuteOne();
            }
            // Report the hottest PCs in the tail — a stuck loop shows up as a few
            // PCs with enormous counts.
            List<KeyValuePair<uint, int>> hot = new List<KeyValuePair<uint, int>>(tailHist);
            hot.Sort((a, b) => b.Value.CompareTo(a.Value));
            System.Text.StringBuilder hb = new System.Text.StringBuilder("Hottest tail PCs: ");
            for (int k = 0; k < hot.Count && k < 12; k++) hb.Append($"${hot[k].Key:X4}={hot[k].Value} ");
            TestContext.Out.WriteLine(hb.ToString());
            TestContext.Out.WriteLine($"tail card-track range: min={minTrack} max={maxTrack}");
            // Disassemble the hot loops to identify them.
            foreach (uint baseA in new uint[] { 0x3D9C, 0x3A00, 0xBA00, 0x1C10 })
            {
                System.Text.StringBuilder d = new System.Text.StringBuilder($"  bytes ${baseA:X4}: ");
                for (uint a = baseA; a < baseA + 14; a++) d.Append($"{machine.Bus.ReadMemory(a):X2} ");
                TestContext.Out.WriteLine(d.ToString());
            }
            TestContext.Out.WriteLine($"reached$08xx={reached08xx} reached$B6xx(RWTS)={reachedB6} reached$9Dxx(DOS)={reached9D}");
            if (captured)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder("PC ring before $0000: ");
                for (int k = 0; k < snapshot.Length; k++) sb.Append($"{snapshot[k]:X4} ");
                TestContext.Out.WriteLine(sb.ToString());
            }

            // Definitive GCR check: the loaded boot sector ($0800-$08FF) must be
            // byte-for-byte the .do file's first 256 bytes (track 0, logical sec 0).
            byte[] image = File.ReadAllBytes(disk);
            int mism = 0; int firstMism = -1;
            for (int i = 0; i < 256; i++)
            {
                byte got = machine.Bus.ReadMemory((uint)(0x0800 + i));
                if (got != image[i]) { mism++; if (firstMism < 0) firstMism = i; }
            }
            TestContext.Out.WriteLine($"boot sector vs .do[0..255]: mismatches={mism} firstAt={firstMism}");

            // CODEC ISOLATION: encode track 0 and decode physical sector 0's data
            // field directly (no card, no timing). If THIS mismatches, the codec is
            // wrong; if it matches, the corruption is in the card read path.
            byte[] trk0 = new byte[DiskIIGcr.TrackImageSize];
            System.Array.Copy(image, 0, trk0, 0, DiskIIGcr.TrackImageSize);
            byte[] gcr = DiskIIGcr.EncodeTrack(trk0, 0, 254, DiskIIGcr.Dos33Interleave);
            int dp = 0; while (!(gcr[dp] == 0xD5 && gcr[dp + 1] == 0xAA && gcr[dp + 2] == 0xAD)) dp++;
            dp += 3;
            byte[] dec = new byte[256];
            bool ok = DiskIIGcr.TryDecodeSector(new System.ReadOnlySpan<byte>(gcr, dp, 343), dec);
            int cmism = 0; for (int i = 0; i < 256; i++) if (dec[i] != image[i]) cmism++;
            TestContext.Out.WriteLine($"CODEC self-check: decodeOK={ok} mismatchesVsDo={cmism}");

            // CARD-DELIVERY check: read the stream off the card (as the boot ROM
            // does), find the FIRST data field, decode with the proven decoder, and
            // compare to .do sector 0. Isolates the card read path from the boot ROM.
            {
                AppleIIPlusMachine m2 = new AppleIIPlusMachine();
                m2.LoadDisk(image, prodosOrder: false);
                DiskIICard c2 = (DiskIICard)m2.Slots.CardInSlot(6)!;
                c2.ReadIo(9); c2.ReadIo(10); c2.ReadIo(14);   // motor on, drive1, read mode
                byte[] str = new byte[7000];
                for (int i = 0; i < str.Length; i++) str[i] = c2.ReadIo(12);
                int q = 0; while (q + 3 < str.Length && !(str[q] == 0xD5 && str[q + 1] == 0xAA && str[q + 2] == 0xAD)) q++;
                q += 3;
                byte[] d2 = new byte[256];
                bool ok2 = DiskIIGcr.TryDecodeSector(new System.ReadOnlySpan<byte>(str, q, 343), d2);
                int cm2 = 0; for (int i = 0; i < 256; i++) if (d2[i] != image[i]) cm2++;
                TestContext.Out.WriteLine($"CARD delivery+decode: ok={ok2} mismatchesVsDo={cm2}");
            }
            if (firstMism >= 0)
            {
                System.Text.StringBuilder w = new System.Text.StringBuilder();
                for (int i = System.Math.Max(0, firstMism - 2); i < System.Math.Min(256, firstMism + 8); i++)
                    w.Append($"[{i}] do={image[i]:X2} got={machine.Bus.ReadMemory((uint)(0x0800 + i)):X2}  ");
                TestContext.Out.WriteLine("  " + w);
            }

            DiskIICard? card = machine.Slots.CardInSlot(6) as DiskIICard;
            TestContext.Out.WriteLine($"card: motor={card?.MotorOn} track={card?.Track} hasDisk={card?.HasDisk}");
            byte Z(uint a) => machine.Bus.ReadMemory(a);
            TestContext.Out.WriteLine($"zp: $26={Z(0x26):X2} $27={Z(0x27):X2} $2B={Z(0x2B):X2}  $3D={Z(0x3D):X2} $3E={Z(0x3E):X2} $3F={Z(0x3F):X2}  $08FE={Z(0x8FE):X2} $08FF={Z(0x8FF):X2}");
            System.Text.StringBuilder cr = new System.Text.StringBuilder();
            for (uint a = 0xC65A; a < 0xC662; a++) cr.Append($"{Z(a):X2} ");
            TestContext.Out.WriteLine($"bootROM $C65A..$C661: {cr}");
            System.Text.StringBuilder b0 = new System.Text.StringBuilder();
            for (uint a = 0x081F; a < 0x0842; a++) b0.Append($"{Z(a):X2} ");
            TestContext.Out.WriteLine($"boot0 $081F..$0841: {b0}");
            System.Text.StringBuilder hx = new System.Text.StringBuilder();
            for (uint a = 0x0800; a < 0x0820; a++) hx.Append($"{machine.Bus.ReadMemory(a):X2} ");
            TestContext.Out.WriteLine($"$0800..$081F: {hx}");
            TestContext.Out.WriteLine($"After run: PC=${machine.MOS6502.Registers.State.PC:X4}");
            TestContext.Out.WriteLine("Text page 1 ($0400..$07FF):");
            for (int row = 0; row < 24; row++)
            {
                int ro = ((row & 0x07) << 7) + ((row >> 3) * 40);
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int col = 0; col < 40; col++)
                {
                    byte b = machine.Bus.ReadMemory((uint)(0x0400 + ro + col));
                    byte a = (byte)(b & 0x7F);
                    if (a < 0x20) a = (byte)(a + 0x40);
                    sb.Append((char)a);
                }
                TestContext.Out.WriteLine($"  {row,2}: [{sb}]");
            }
        }

        [Test]
        [Explicit("Diagnostic — contiguous instruction trace of boot0's boot1→RWTS hand-off.")]
        public void Diag_BootDos33_Handoff()
        {
            string disk = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AppleII\Media\Disks\Apple_DOS_v3.3_1980_Apple.do";
            if (!File.Exists(disk)) { Assert.Ignore($"disk not at {disk}"); }

            AppleIIPlusMachine machine = new AppleIIPlusMachine();

            // Before loading the disk: is the system (Monitor) ROM actually mapped?
            TestContext.Out.WriteLine("ROM report:");
            foreach (var r in machine.RomReport)
                TestContext.Out.WriteLine($"  slot={r.Slot} satisfied={r.IsSatisfied} path={System.IO.Path.GetFileName(r.ResolvedPath ?? string.Empty)}");
            TestContext.Out.WriteLine($"At reset: $FE89=${machine.Bus.ReadMemory(0xFE89):X2} $FFFC/D=${machine.Bus.ReadMemory(0xFFFD):X2}{machine.Bus.ReadMemory(0xFFFC):X2} LcReadRam={machine.SoftSwitches.LcReadRam}");

            machine.LoadDisk(File.ReadAllBytes(disk), prodosOrder: false);

            // Run until boot0 reaches its done-path entry ($0839), then capture a
            // CONTIGUOUS instruction trace until PC derails to $0000 (or 6000 steps).
            bool tracing = false;
            int traced = 0;
            List<string> log = new List<string>(6000);

            // Watch for the instruction that first flips the Language Card into
            // read-RAM mode (the spurious switch that banks out the Monitor ROM).
            bool lcWas = machine.SoftSwitches.LcReadRam;
            bool lcFlipReported = false;
            uint prevPc = 0;
            bool slotTraceDone = false;
            int slotTraceN = 0;

            for (int i = 0; i < 12_000_000; i++)
            {
                uint pc = machine.MOS6502.Registers.State.PC;

                // Trace the boot ROM's slot-detection sequence ($C621..$C634) the
                // first time through, with stack contents — this is where X (the
                // slot*16 value) is computed from the JSR $FF58 / TSX trick.
                if (!slotTraceDone && pc >= 0xC621 && pc <= 0xC634)
                {
                    byte sp = machine.MOS6502.Registers.SP;
                    byte op = machine.Bus.ReadMemory(pc);
                    uint s0 = 0x0100u + sp;
                    TestContext.Out.WriteLine($"  slot[{slotTraceN}] PC=${pc:X4} op=${op:X2} A=${machine.MOS6502.Registers.A:X2} X=${machine.MOS6502.Registers.X:X2} SP=${sp:X2}  stk[$1{sp:X2}]=${machine.Bus.ReadMemory(s0):X2} stk[$1{(byte)(sp+1):X2}]=${machine.Bus.ReadMemory(0x0100u + (byte)(sp + 1)):X2} stk[$1{(byte)(sp+2):X2}]=${machine.Bus.ReadMemory(0x0100u + (byte)(sp + 2)):X2}");
                    slotTraceN++;
                    if (pc == 0xC632) slotTraceDone = true;
                }

                if (!lcFlipReported && !lcWas && machine.SoftSwitches.LcReadRam)
                {
                    byte op = machine.Bus.ReadMemory(prevPc);
                    byte b1 = machine.Bus.ReadMemory((prevPc + 1) & 0xFFFF);
                    byte b2 = machine.Bus.ReadMemory((prevPc + 2) & 0xFFFF);
                    TestContext.Out.WriteLine($"LC→read-RAM first set by instr at ${prevPc:X4}  {op:X2} {b1:X2} {b2:X2}  (next PC ${pc:X4})  at step {i}");
                    lcFlipReported = true;
                }
                lcWas = machine.SoftSwitches.LcReadRam;
                prevPc = pc;

                if (!tracing && pc == 0x0839)
                {
                    tracing = true;
                    TestContext.Out.WriteLine($"At $0839 done-path: $FE89=${machine.Bus.ReadMemory(0xFE89):X2} LcReadRam={machine.SoftSwitches.LcReadRam} LcBank2={machine.SoftSwitches.LcBank2} IntCxRom={machine.SoftSwitches.IntCxRom} AltZp={machine.SoftSwitches.AltZp}");
                }

                if (tracing)
                {
                    byte op = machine.Bus.ReadMemory(pc);
                    byte b1 = machine.Bus.ReadMemory((pc + 1) & 0xFFFF);
                    byte b2 = machine.Bus.ReadMemory((pc + 2) & 0xFFFF);
                    log.Add($"[{traced,5}] PC=${pc:X4} {op:X2} {b1:X2} {b2:X2}  A=${machine.MOS6502.Registers.A:X2} X=${machine.MOS6502.Registers.X:X2} Y=${machine.MOS6502.Registers.Y:X2} SP=${machine.MOS6502.Registers.SP:X2} P=${machine.MOS6502.Registers.FLAGS:X2}");
                    traced++;
                    if (pc == 0x0000 || traced >= 6000) break;
                }

                machine.MOS6502.ExecuteOne();
            }

            TestContext.Out.WriteLine($"Captured {log.Count} instructions from $0839 done-path:");
            // Print the whole trace — it's short (the derail happens fast).
            foreach (string l in log) TestContext.Out.WriteLine("  " + l);

            // Stack region, in case the derail is a bad RTS.
            System.Text.StringBuilder sb = new System.Text.StringBuilder("stack $01F0..$01FF: ");
            for (uint s = 0x01F0; s <= 0x01FF; s++) sb.Append($"{machine.Bus.ReadMemory(s):X2} ");
            TestContext.Out.WriteLine(sb.ToString());
        }

        private static void DumpTextLine(AppleIIMachine machine, uint start, string label)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 40; i++)
            {
                byte b = machine.Bus.ReadMemory(start + (uint)i);
                byte ascii = (byte)(b & 0x7F);
                // Apple II text memory stores chars offset so space = $A0 → ASCII $20.
                if (ascii < 0x20) ascii = (byte)(ascii + 0x40);
                sb.Append((char)ascii);
            }
            TestContext.Out.WriteLine($"  {label}: [{sb}]");
        }
    }
}
