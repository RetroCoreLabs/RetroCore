//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Text;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Bounded diagnostics for the VGA-wired PC/AT — used to measure raw emulation
    /// throughput (so a per-instruction regression in the video path is visible) and to
    /// inspect what the BIOS programmed into the VGA after a short run.
    /// </summary>
    [TestFixture]
    public class PcAtVgaDiagnosticTests
    {
        /// <summary>
        /// Measure how fast the machine runs a bounded number of instructions with the
        /// VGA installed. A healthy machine should manage millions of instructions per
        /// second; a result in the tens-of-thousands signals a per-cycle hot path.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — measures VGA-wired throughput, not a pass/fail gate.")]
        public void Diag_286_vga_throughput()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            machine.Reset();

            Stopwatch sw = Stopwatch.StartNew();
            long executed = machine.Run(5_000_000);
            sw.Stop();

            double ips = executed / sw.Elapsed.TotalSeconds;
            TestContext.Out.WriteLine($"Executed {executed} instructions in {sw.Elapsed.TotalSeconds:F2}s = {ips / 1_000_000.0:F2} M instr/s");
            TestContext.Out.WriteLine(DumpVga(machine));
            Assert.Pass();
        }

        /// <summary>
        /// Run a short boot burst, then dump the VGA register state and whether the text
        /// page rendered any non-black pixels — to confirm the BIOS text is visible.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — inspects VGA state after a short boot burst.")]
        public void Diag_286_vga_renders_after_boot_burst()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            machine.Reset();

            long total = 0;
            for (int i = 0; i < 10; i++)
            {
                total += machine.Run(2_000_000);
            }

            TestContext.Out.WriteLine($"Ran {total} instructions.");
            TestContext.Out.WriteLine(DumpVga(machine));

            uint[]? fb = machine.Video.GetDisplayBuffer();
            int nonBlack = 0;
            if (fb != null)
            {
                for (int i = 0; i < fb.Length; i++)
                {
                    if ((fb[i] & 0x00FFFFFFu) != 0)
                    {
                        nonBlack++;
                    }
                }
            }
            TestContext.Out.WriteLine($"Framebuffer {machine.Video.Capabilities.Width}x{machine.Video.Capabilities.Height} mode='{machine.Video.Capabilities.VideoMode}' nonBlackPixels={nonBlack}");
            Assert.Pass();
        }

        /// <summary>
        /// Regression: after early POST the VGA must render the BIOS text to a non-black
        /// framebuffer in text mode — proving the card replaced CGA without losing the
        /// POST screen (the font is served from plane 2, pre-loaded at power-up).
        /// </summary>
        [Test]
        public void Vga_renders_bios_post_text_to_framebuffer()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            bool resolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
            {
                if (machine.RomReport[i].State == RomSlotState.Resolved || machine.RomReport[i].State == RomSlotState.Overridden)
                {
                    resolved = true;
                }
            }
            if (!resolved)
            {
                Assert.Ignore("No 286 BIOS resolved — VGA POST-text render skipped.");
            }

            machine.Reset();
            long total = 0;
            for (int i = 0; i < 4; i++)
            {
                total += machine.Run(2_000_000);
            }

            // Scrape the text page; early POST writes readable status text to B8000.
            StringBuilder screen = new StringBuilder();
            for (int col = 0; col < 80; col++)
            {
                byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)(col * 2));
                screen.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
            }
            string row0 = screen.ToString();

            uint[]? fb = machine.Video.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null, "VGA produced no framebuffer");

            int nonBlack = 0;
            for (int i = 0; i < fb!.Length; i++)
            {
                if ((fb[i] & 0x00FFFFFFu) != 0)
                {
                    nonBlack++;
                }
            }

            Assert.Multiple(() =>
            {
                Assert.That(machine.Video.IsGraphicsMode, Is.False, "POST should be in text mode");
                Assert.That(row0.Trim().Length, Is.GreaterThan(0), $"no POST text in B8000 after {total} instructions");
                Assert.That(nonBlack, Is.GreaterThan(0), "VGA text rendered an all-black frame (font/plane-2 broken?)");
            });
        }

        /// <summary>
        /// Bounded boot-path probe: mount the PC-DOS floppy, run a while, and report
        /// whether the BIOS touched the FDC, loaded a boot sector to 0x7C00, and where
        /// the CPU ended up — to tell apart "BIOS never attempts boot" from "boot read
        /// failed" from "booted but derailed".
        /// </summary>
        [Test]
        [Explicit("Diagnostic — traces the 286 disk-boot attempt.")]
        public void Diag_286_boot_attempt()
        {
            string[] candidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCXT\pcdos330.img",
            };
            string? img = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) { img = candidates[i]; break; }
            }
            if (img == null) Assert.Ignore("pcdos330.img not found.");

            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            byte[] floppy = File.ReadAllBytes(img!);
            Assert.That(machine.MountFloppy(0, floppy, "pcdos330.img"), Is.True);

            int fdcAccesses = 0;
            System.Collections.Generic.List<byte> rawDataWrites = new System.Collections.Generic.List<byte>();
            System.Collections.Generic.List<string> readCmds = new System.Collections.Generic.List<string>();
            // Tiny framer: when a READ DATA opcode (low 5 bits == 6) is written to 0x3F5,
            // collect the next 8 bytes as its parameters and decode them.
            int paramsLeft = 0;
            byte[] cmdBuf = new byte[9];
            int cmdLen = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port >= 0x3F0 && port <= 0x3F7) { fdcAccesses++; }
                if (port == 0x3F5 && isWrite && rawDataWrites.Count < 90) { rawDataWrites.Add(value); }
                if (port == 0x3F5 && isWrite)
                {
                    if (paramsLeft > 0)
                    {
                        cmdBuf[cmdLen++] = value;
                        paramsLeft--;
                        if (paramsLeft == 0 && readCmds.Count < 8)
                        {
                            readCmds.Add($"cmd=0x{cmdBuf[0]:X2} drive=0x{cmdBuf[1]:X2} C={cmdBuf[2]} H={cmdBuf[3]} R={cmdBuf[4]} N={cmdBuf[5]} EOT={cmdBuf[6]} GPL=0x{cmdBuf[7]:X2} DTL=0x{cmdBuf[8]:X2}");
                        }
                    }
                    else if ((value & 0x1F) == 0x06)
                    {
                        cmdBuf[0] = value;
                        cmdLen = 1;
                        paramsLeft = 8;
                    }
                }
            };

            // Authoritative: the exact command-FIFO bytes the FDC parsed for each READ.
            System.Collections.Generic.List<string> parsedCmds = new System.Collections.Generic.List<string>();
            machine.Fdc.OnDebugCommand += (byte[] cmd) =>
            {
                if (parsedCmds.Count < 8)
                {
                    StringBuilder p = new StringBuilder($"len={cmd.Length}: ");
                    for (int i = 0; i < cmd.Length; i++) { p.Append(cmd[i].ToString("X2")).Append(' '); }
                    parsedCmds.Add(p.ToString());
                }
            };

            // Record each DMA transfer's outcome at the DRQ falling edge (how many bytes
            // the FDC actually delivered, the sector size, EOT, and ST1 error bits).
            System.Collections.Generic.List<string> xfers = new System.Collections.Generic.List<string>();
            machine.Fdc.OnDRQ += requesting =>
            {
                if (!requesting && machine.Fdc.DebugBytesTransferred > 0 && xfers.Count < 10)
                {
                    xfers.Add($"bytes={machine.Fdc.DebugBytesTransferred} sectorSize={machine.Fdc.DebugSectorSize} EOT={machine.Fdc.DebugEndOfTrack} curSec={machine.Fdc.DebugCurrentSector} ST1=0x{machine.Fdc.DebugStatusRegister1:X2} active={machine.Fdc.DebugDmaActive}");
                }
            };

            machine.Reset();
            long total = 0;
            for (int i = 0; i < 20; i++)
            {
                total += machine.Run(2_000_000);
                if (machine.RunState == MachineRunState.Halted) { break; }
            }

            StringBuilder raw = new StringBuilder();
            for (int i = 0; i < rawDataWrites.Count; i++) { raw.Append(rawDataWrites[i].ToString("X2")).Append(' '); }
            TestContext.Out.WriteLine($"RAW 0x3F5 writes (first {rawDataWrites.Count}): {raw}");
            TestContext.Out.WriteLine($"FDC-parsed READ command FIFOs (first {parsedCmds.Count}):");
            for (int i = 0; i < parsedCmds.Count; i++) { TestContext.Out.WriteLine($"  [{i}] {parsedCmds[i]}"); }
            TestContext.Out.WriteLine($"DMA transfers (first {xfers.Count}):");
            for (int i = 0; i < xfers.Count; i++) { TestContext.Out.WriteLine($"  [{i}] {xfers[i]}"); }

            ushort sig = (ushort)(machine.Bus.ReadMemory(0x7DFE) | (machine.Bus.ReadMemory(0x7DFF) << 8));
            StringBuilder b = new StringBuilder();
            for (uint a = 0x7C00; a < 0x7C10; a++) { b.Append(machine.Bus.ReadMemory(a).ToString("X2")).Append(' '); }

            // Compare the loaded sector (0x7C00..0x7DFF) against the image's first 512 bytes.
            int firstMismatch = -1, mismatches = 0;
            for (int i = 0; i < 512; i++)
            {
                byte mem = machine.Bus.ReadMemory((uint)(0x7C00 + i));
                if (mem != floppy[i])
                {
                    if (firstMismatch < 0) { firstMismatch = i; }
                    mismatches++;
                }
            }
            TestContext.Out.WriteLine($"sector compare: firstMismatch={firstMismatch} totalMismatches={mismatches}/512  image[0x1FE..0x1FF]={floppy[0x1FE]:X2} {floppy[0x1FF]:X2}");
            StringBuilder tailMem = new StringBuilder(), tailImg = new StringBuilder();
            for (int i = 0x1F0; i < 0x200; i++)
            {
                tailMem.Append(machine.Bus.ReadMemory((uint)(0x7C00 + i)).ToString("X2")).Append(' ');
                tailImg.Append(floppy[i].ToString("X2")).Append(' ');
            }
            TestContext.Out.WriteLine($"tail mem(0x7DF0): {tailMem}");
            TestContext.Out.WriteLine($"tail img(0x1F0):  {tailImg}");

            TestContext.Out.WriteLine($"first {readCmds.Count} READ DATA commands:");
            for (int i = 0; i < readCmds.Count; i++)
            {
                TestContext.Out.WriteLine($"  [{i}] {readCmds[i]}");
            }

            TestContext.Out.WriteLine($"instr={total} runState={machine.RunState} fdcAccesses={fdcAccesses}");
            TestContext.Out.WriteLine($"CS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}");
            TestContext.Out.WriteLine($"bootsig@0x7DFE=0x{sig:X4} (want 0xAA55)  0x7C00: {b}");
            TestContext.Out.WriteLine(DumpVga(machine));
            Assert.Pass();
        }

        /// <summary>
        /// Test whether the 286 resolves and runs the VGA option BIOS: does the system
        /// BIOS scan 0xC0000 (read the 0x55AA signature) and far-call the init, does it
        /// hang, and does it then report VGA?
        /// </summary>
        [Test]
        [Explicit("Diagnostic — probes 286 VGA option-ROM init at 0xC0000.")]
        public void Diag_286_vgabios_init()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);

            bool vgabiosResolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
            {
                if (string.Equals(machine.RomReport[i].Slot, "vgabios", System.StringComparison.OrdinalIgnoreCase) &&
                    (machine.RomReport[i].State == RomSlotState.Resolved || machine.RomReport[i].State == RomSlotState.Overridden))
                {
                    vgabiosResolved = true;
                }
            }

            int c0Reads = 0;
            uint firstC0 = 0, lastC0 = 0;
            machine.Bus.MemoryAccessed += (uint address, int space, byte value, bool isWrite, string dev, RetroCore.Abstractions.Memory.MemoryAccessType type) =>
            {
                if (!isWrite && address >= 0xC0000 && address <= 0xC7FFF)
                {
                    c0Reads++;
                    if (firstC0 == 0) { firstC0 = address; }
                    lastC0 = address;
                }
            };

            machine.Reset();
            long total = 0;
            for (int i = 0; i < 6; i++)
            {
                total += machine.Run(2_000_000);
                if (machine.RunState == MachineRunState.Halted) { break; }
            }

            byte sigA = machine.Bus.ReadMemory(0xC0000);
            byte sigB = machine.Bus.ReadMemory(0xC0001);

            TestContext.Out.WriteLine($"vgabiosResolved={vgabiosResolved} sig@C0000={sigA:X2}{sigB:X2} (want 55AA)");
            TestContext.Out.WriteLine($"C0000-C7FFF reads={c0Reads} first=0x{firstC0:X5} last=0x{lastC0:X5}  (nonzero => BIOS scanned/ran the video ROM)");
            ushort cs = machine.Cpu80x86.Registers.State.CS;
            ushort ip = machine.Cpu80x86.Registers.State.IP;
            uint lin = (uint)((cs << 4) + ip);
            StringBuilder code = new StringBuilder();
            for (uint a = lin; a < lin + 12; a++) { code.Append(machine.Bus.ReadMemory(a).ToString("X2")).Append(' '); }
            TestContext.Out.WriteLine($"CS:IP={cs:X4}:{ip:X4} (lin 0x{lin:X5})  bytes: {code}");
            TestContext.Out.WriteLine($"instr={total} runState={machine.RunState}");
            TestContext.Out.WriteLine(DumpVga(machine));
            Assert.Pass();
        }

        /// <summary>
        /// Dump the INT 1Eh diskette parameter table (the source of the N/EOT/DTL fields
        /// the BIOS builds floppy READ commands from). A zeroed table explains a boot read
        /// coming out as N=0/EOT=0/DTL=0.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — inspects the INT 1Eh diskette parameter table after POST.")]
        public void Diag_286_diskette_param_table()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            machine.Reset();
            long total = 0;
            for (int i = 0; i < 6; i++) { total += machine.Run(2_000_000); }

            // INT 1Eh vector lives at 0x0000:0x0078 (1Eh * 4).
            ushort off = (ushort)(machine.Bus.ReadMemory(0x78) | (machine.Bus.ReadMemory(0x79) << 8));
            ushort seg = (ushort)(machine.Bus.ReadMemory(0x7A) | (machine.Bus.ReadMemory(0x7B) << 8));
            uint tableLin = (uint)((seg << 4) + off);

            StringBuilder t = new StringBuilder();
            for (uint a = tableLin; a < tableLin + 11; a++) { t.Append(machine.Bus.ReadMemory(a).ToString("X2")).Append(' '); }

            TestContext.Out.WriteLine($"instr={total} INT 1Eh vector = {seg:X4}:{off:X4} (lin 0x{tableLin:X5})");
            TestContext.Out.WriteLine($"diskette param table (11 bytes): {t}");
            TestContext.Out.WriteLine($"  byte3 N(sector-size code)=0x{machine.Bus.ReadMemory(tableLin + 3):X2}  byte4 EOT=0x{machine.Bus.ReadMemory(tableLin + 4):X2}  byte6 DTL=0x{machine.Bus.ReadMemory(tableLin + 6):X2}");
            // BDA floppy fields.
            TestContext.Out.WriteLine($"BDA 40:8B (last rate)=0x{machine.Bus.ReadMemory(0x48B):X2}  40:90/91 media state=0x{machine.Bus.ReadMemory(0x490):X2} 0x{machine.Bus.ReadMemory(0x491):X2}");
            Assert.Pass();
        }

        /// <summary>
        /// Identify the ACTUAL boot-sector read: tie the FDC READ command to the one whose
        /// DMA writes land at 0x7C00. Runs long enough to pass POST and reach the INT 19h
        /// boot attempt, so it is not confused by POST floppy-test reads.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — identifies the 0x7C00 boot-sector read command.")]
        public void Diag_286_boot_read_identify()
        {
            string[] candidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCXT\pcdos330.img",
            };
            string? img = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) { img = candidates[i]; break; }
            }
            if (img == null) Assert.Ignore("pcdos330.img not found.");

            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img"), Is.True);

            string lastReadCmd = "(none)";
            int readCount = 0;
            System.Collections.Generic.List<string> allReads = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> bootReads = new System.Collections.Generic.List<string>();
            machine.Fdc.OnDebugCommand += (byte[] cmd) =>
            {
                readCount++;
                var st = machine.Cpu80x86.Registers.State;
                uint sp = (uint)((st.SS << 4) + st.SP);
                StringBuilder stack = new StringBuilder();
                for (int s = 0; s < 6; s++)
                {
                    ushort w = (ushort)(machine.Bus.ReadMemory(sp + (uint)(s * 2)) | (machine.Bus.ReadMemory(sp + (uint)(s * 2 + 1)) << 8));
                    stack.Append(w.ToString("X4")).Append(' ');
                }
                // The send loop reads the command bytes from DS:SI — dump that buffer.
                uint bufLin = (uint)((st.DS << 4) + st.SI);
                StringBuilder buf = new StringBuilder();
                for (int s = -10; s < 2; s++)
                {
                    buf.Append(machine.Bus.ReadMemory((uint)(bufLin + s)).ToString("X2")).Append(' ');
                }
                lastReadCmd = $"#{readCount} C={cmd[2]} R={cmd[4]} N={cmd[5]} EOT={cmd[6]} DTL=0x{cmd[8]:X2} @{st.CS:X4}:{st.IP:X4} DS:SI={st.DS:X4}:{st.SI:X4} buf[{buf}] stk[{stack}]";
                if (allReads.Count < 12) { allReads.Add(lastReadCmd); }
            };
            // Watch writes to the boot-read command buffer at 0x9F000-0x9F00A: do the
            // format fields (offsets +5 N, +6 EOT, +7 GPL, +8 DTL) ever get written?
            machine.Bus.MemoryAccessed += (uint address, int space, byte value, bool isWrite, string dev, RetroCore.Abstractions.Memory.MemoryAccessType type) =>
            {
                // Watch only the cmd byte (+0) and the N field (+5) so the memory-test
                // full-buffer zero-fills don't drown out the real command build.
                if (isWrite && (address == 0x9F000 || address == 0x9F005))
                {
                    var s2 = machine.Cpu80x86.Registers.State;
                    bootReads.Add($"W +{address - 0x9F000}=0x{value:X2} @{s2.CS:X4}:{s2.IP:X4}");
                    if (bootReads.Count > 24) { bootReads.RemoveAt(0); }
                }
            };

            machine.Reset();
            long total = 0;
            for (int i = 0; i < 30; i++)
            {
                total += machine.Run(2_000_000);
                ushort sig = (ushort)(machine.Bus.ReadMemory(0x7DFE) | (machine.Bus.ReadMemory(0x7DFF) << 8));
                if (sig == 0xAA55) { break; }
                if (machine.RunState == MachineRunState.Halted) { break; }
            }

            ushort finalSig = (ushort)(machine.Bus.ReadMemory(0x7DFE) | (machine.Bus.ReadMemory(0x7DFF) << 8));
            TestContext.Out.WriteLine($"instr={total} totalReads={readCount} bootsig@0x7DFE=0x{finalSig:X4}");
            TestContext.Out.WriteLine($"all reads ({allReads.Count}):");
            for (int i = 0; i < allReads.Count; i++) { TestContext.Out.WriteLine($"  {allReads[i]}"); }
            TestContext.Out.WriteLine($"writes to cmd buffer 0x9F000-0x9F00A ({bootReads.Count}):");
            for (int i = 0; i < bootReads.Count; i++) { TestContext.Out.WriteLine($"  {bootReads[i]}"); }
            Assert.Pass();
        }

        private static string DumpVga(PcAt286Machine machine)
        {
            StringBuilder sb = new StringBuilder();

            // CRTC registers R00-R18 via the colour index/data ports.
            sb.Append("CRTC: ");
            for (byte r = 0; r <= 0x18; r++)
            {
                machine.Bus.WriteIO(0x3D4, r);
                sb.Append(machine.Bus.ReadIO(0x3D5).ToString("X2")).Append(' ');
            }
            sb.Append('\n');

            // Sequencer SR0-SR4.
            sb.Append("SEQ:  ");
            for (byte r = 0; r <= 0x04; r++)
            {
                machine.Bus.WriteIO(0x3C4, r);
                sb.Append(machine.Bus.ReadIO(0x3C5).ToString("X2")).Append(' ');
            }
            sb.Append('\n');

            // Graphics controller GR0-GR8.
            sb.Append("GFX:  ");
            for (byte r = 0; r <= 0x08; r++)
            {
                machine.Bus.WriteIO(0x3CE, r);
                sb.Append(machine.Bus.ReadIO(0x3CF).ToString("X2")).Append(' ');
            }
            sb.Append('\n');

            sb.Append($"VGA graphicsMode={machine.Video.IsGraphicsMode} chain4={machine.Video.IsChain4}\n");

            // First line of text page B8000 (char bytes only).
            sb.Append("B8000 row0: ");
            for (int col = 0; col < 40; col++)
            {
                byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)(col * 2));
                sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : '.');
            }
            return sb.ToString();
        }
    }
}
