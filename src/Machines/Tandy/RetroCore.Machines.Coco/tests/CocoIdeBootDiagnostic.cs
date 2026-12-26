//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// [Explicit] bring-up diagnostic for the Glenside IDE / HDB-DOS hard-disk
    /// boot. Loads the HDB-DOS LBA cart ROM (<c>hdblba.rom</c>) at $C000, mounts
    /// the NitrOS-9 EOU <c>68IDE.VHD</c> on the IDE channel, runs, and reports
    /// where the CPU lands + the active text screen. Not a pass/fail regression
    /// test — it is the harness for debugging the boot.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("IDE")]
    [Explicit("Manual bring-up: needs coco3.rom + hdblba.rom + 68IDE.VHD in the Coco machine folders.")]
    public class CocoIdeBootDiagnostic
    {
        [Test]
        public void HdbDos_Ide_BootAttempt_ReportsScreenAndPc()
        {
            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("coco3.rom (32 KB) not present.");

            string romsDir = RetroCorePaths.GetMachineRomsRoot("Coco");
            string hdbPath = Path.Combine(romsDir, "hdblba.rom");
            if (!File.Exists(hdbPath))
                Assert.Ignore($"hdblba.rom not found in {romsDir}");

            string hddDir = RetroCorePaths.GetMediaPath("Coco", MachineMediaType.HardDisks);
            string vhdPath = Path.Combine(hddDir, "68IDE.VHD");
            if (!File.Exists(vhdPath))
                Assert.Ignore($"68IDE.VHD not found in {hddDir}");

            // Exercise the EXACT CLI / start-coco3.bat flow:
            //   machine.rom disk <hdblba.rom>   → ConfigureFromArgs(--rom:disk=...)
            //   machine.mount ide <68IDE.VHD>   → MountIdeDisk
            //   machine.run                     → Run (NO ColdReset)
            machine.ConfigureFromArgs(new[] { "--rom:disk=" + hdbPath });
            TestContext.Out.WriteLine($"cart ROM after override: {(machine.Gime.CartRom != null ? machine.Gime.CartRom.Length + " bytes" : "null")}");

            // Read with FileShare.ReadWrite so this can run even while the live
            // emulator (start-coco3.bat) still has the .VHD open.
            byte[] vhd;
            using (FileStream fs = new FileStream(vhdPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (MemoryStream ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                vhd = ms.ToArray();
            }
            bool mounted = machine.MountIdeDisk(0, "68IDE.VHD", vhd);
            TestContext.Out.WriteLine($"IDE mount: {mounted}  ({vhd.Length} bytes, {vhd.Length / 512} sectors)");

            // Run the cold start: Super ECB should detect the 'DK' cart and enter
            // HDB-DOS, which probes the IDE at $FF50.
            machine.Run(maxInstructions: 5_000_000);
            DumpState(machine, "after cold start");

            // HDB-DOS LBA typically boots NitrOS-9 with the DOS command.
            machine.Keyboard.QueueText("DOS\r");
            machine.Run(maxInstructions: 60_000_000);
            DumpState(machine, "after DOS (60M)");

            // If NitrOS-9 has switched to a GIME NATIVE text screen, decode it.
            TestContext.Out.WriteLine($"--- GIME video: LegacyVideo={machine.Gime.LegacyVideo}  " +
                $"mode=${machine.Gime.VideoModeRegister:X2} res=${machine.Gime.VideoResolutionRegister:X2} " +
                $"base=${machine.Gime.VideoBaseAddress:X5} ---");
            if (!machine.Gime.LegacyVideo)
                TestContext.Out.WriteLine(ReadNativeTextScreen(machine, 80, 24));

            Assert.Pass("Diagnostic only — see the console output for the screen + PC trace.");
        }

        /// <summary>
        /// [Explicit] Drives NitrOS-9 all the way into <c>gshell</c> and samples the
        /// GIME video mode register across the run, so we can see whether gshell ever
        /// switches the GIME into a graphics window (BP=1 in $FF98) or stays in a
        /// text screen — and what it actually writes into video RAM. This is the
        /// ground-truth probe for the "gshell → solid violet" report.
        /// </summary>
        [Test]
        public void Gshell_SamplesVideoModeAcrossRun()
        {
            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("coco3.rom (32 KB) not present.");

            string romsDir = RetroCorePaths.GetMachineRomsRoot("Coco");
            string hdbPath = Path.Combine(romsDir, "hdblba.rom");
            if (!File.Exists(hdbPath))
                Assert.Ignore($"hdblba.rom not found in {romsDir}");

            string hddDir = RetroCorePaths.GetMediaPath("Coco", MachineMediaType.HardDisks);
            string vhdPath = Path.Combine(hddDir, "68IDE.VHD");
            if (!File.Exists(vhdPath))
                Assert.Ignore($"68IDE.VHD not found in {hddDir}");

            machine.ConfigureFromArgs(new[] { "--rom:disk=" + hdbPath });

            byte[] vhd;
            using (FileStream fs = new FileStream(vhdPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (MemoryStream ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                vhd = ms.ToArray();
            }
            machine.MountIdeDisk(0, "68IDE.VHD", vhd);

            // Keyboard timing now comes from CocoKeyboardMatrix itself (it sets
            // RequireFullIdleScans=true so OS-9's fast all-columns poll can't merge
            // queued keys). No per-test overrides — this validates the real fix.

            // Cold start → DOS boots NitrOS-9.
            machine.Run(maxInstructions: 5_000_000);
            machine.Keyboard.QueueText("DOS\r");
            machine.Run(maxInstructions: 60_000_000);

            // EOU asks for the time on first boot; skip it, then launch the GUI.
            machine.Keyboard.QueueText("\r");
            machine.Run(maxInstructions: 15_000_000);
            machine.Keyboard.QueueText("gshell\r");

            // gshell (the MultiVue GUI) loads 49 fonts + graphics patterns from disk,
            // so give it a long window and sample the GIME video mode. We specifically
            // watch for $FF98 bit 7 (BP) going high = a GIME graphics window.
            int lastMode = -1, lastRes = -1, lastBase = -1;
            bool sawGraphics = false;
            for (int i = 0; i < 60; i++)
            {
                machine.Run(maxInstructions: 5_000_000);
                int mode = machine.Gime.VideoModeRegister;
                int res = machine.Gime.VideoResolutionRegister;
                int baseAddr = machine.Gime.VideoBaseAddress;
                bool graphics = (mode & 0x80) != 0;
                if (graphics) sawGraphics = true;
                if (mode != lastMode || res != lastRes || baseAddr != lastBase)
                {
                    TestContext.Out.WriteLine(
                        $"[{i * 5}M] $FF98={mode:X2} ({(graphics ? "GRAPHICS BP=1" : "text")}) " +
                        $"$FF99={res:X2} base=${baseAddr:X5} legacy={machine.Gime.LegacyVideo}");
                    lastMode = mode; lastRes = res; lastBase = baseAddr;
                }
            }

            TestContext.Out.WriteLine($"--- sawGraphics(BP=1) during gshell run: {sawGraphics} ---");

            // Render the ACTUAL framebuffer the SDL host would blit and histogram the
            // top colours — this is the definitive "what does the user see" check.
            DumpFramebufferHistogram(machine);

            // Save the framebuffer as a BMP so we can EYEBALL the gshell screen and
            // see whether it is a coherent desktop or sheared/garbled ("goes crazy").
            string bmpPath = Path.Combine(Path.GetTempPath(), "coco3-gshell.bmp");
            SaveFramebufferBmp(machine, bmpPath);
            TestContext.Out.WriteLine($"--- framebuffer BMP saved: {bmpPath} ---");

            // Dump the 16 GIME palette registers ($FFB0-$FFBF) and the RGB they map to.
            // The "solid violet" report means the foreground and background palette
            // entries the attributes point at render to nearly the same colour.
            TestContext.Out.WriteLine("--- GIME palette $FFB0-$FFBF ---");
            for (int i = 0; i < 16; i++)
            {
                byte v = machine.Gime.GetPaletteEntry(i);
                uint argb = RetroCore.Machines.Coco.Chips.GimeVideo.PaletteToArgb(v);
                TestContext.Out.WriteLine($"    pal[{i,2}] = ${v:X2}  ARGB=#{argb & 0xFFFFFF:X6}");
            }

            // Dump the active video buffer so we can see if gshell wrote any non-space
            // characters (text content) or left it as a cleared window.
            int finalBase = machine.Gime.VideoBaseAddress;
            bool attrs = (machine.Gime.VideoResolutionRegister & 0x01) != 0;
            DumpVideoRamHistogram(machine, finalBase, attrs);
            TestContext.Out.WriteLine("--- active screen text decode ---");
            TestContext.Out.WriteLine(ReadNativeTextScreen(machine, 40, 25));

            Assert.Pass("Diagnostic only — see console output.");
        }

        /// <summary>
        /// Writes the current GIME framebuffer to a 32-bpp BMP file so the rendered
        /// gshell screen can be inspected by eye (coherent desktop vs sheared garbage).
        /// </summary>
        private static void SaveFramebufferBmp(Coco3Machine machine, string path)
        {
            RetroCore.Machines.Base.IGraphicsMachine gfx = machine;
            RetroCore.Abstractions.Chips.IDisplayChip display = gfx.Display;
            uint[]? fb = display.GetDisplayBuffer();
            if (fb == null) return;
            int w = display.Capabilities.Width;
            int h = display.Capabilities.Height;
            if (w < 1 || h < 1 || fb.Length < w * h) return;

            // BITMAPFILEHEADER (14) + BITMAPINFOHEADER (40), 32-bpp BGRA top-down.
            int dataSize = w * h * 4;
            int fileSize = 14 + 40 + dataSize;
            byte[] buf = new byte[fileSize];
            int p = 0;
            void U16(int v) { buf[p++] = (byte)v; buf[p++] = (byte)(v >> 8); }
            void U32(int v) { buf[p++] = (byte)v; buf[p++] = (byte)(v >> 8); buf[p++] = (byte)(v >> 16); buf[p++] = (byte)(v >> 24); }
            buf[p++] = (byte)'B'; buf[p++] = (byte)'M';
            U32(fileSize); U16(0); U16(0); U32(54);          // file header
            U32(40); U32(w); U32(-h); U16(1); U16(32);       // info header (negative h = top-down)
            U32(0); U32(dataSize); U32(2835); U32(2835); U32(0); U32(0);
            for (int i = 0; i < w * h; i++)
            {
                uint argb = fb[i];
                buf[p++] = (byte)argb;          // B
                buf[p++] = (byte)(argb >> 8);   // G
                buf[p++] = (byte)(argb >> 16);  // R
                buf[p++] = (byte)(argb >> 24);  // A
            }
            File.WriteAllBytes(path, buf);
        }

        /// <summary>
        /// Renders the GIME framebuffer (exactly what the SDL host blits) and reports
        /// the most common pixel colours. If the screen is "solid violet", one violet
        /// ARGB dominates; if text is rendering, foreground and background both appear.
        /// </summary>
        private static void DumpFramebufferHistogram(Coco3Machine machine)
        {
            RetroCore.Machines.Base.IGraphicsMachine gfx = machine;
            RetroCore.Abstractions.Chips.IDisplayChip display = gfx.Display;
            uint[]? fb = display.GetDisplayBuffer();
            if (fb == null)
            {
                TestContext.Out.WriteLine("--- framebuffer: null ---");
                return;
            }
            System.Collections.Generic.Dictionary<uint, int> hist = new System.Collections.Generic.Dictionary<uint, int>();
            for (int i = 0; i < fb.Length; i++)
            {
                hist.TryGetValue(fb[i], out int n);
                hist[fb[i]] = n + 1;
            }
            TestContext.Out.WriteLine($"--- framebuffer {display.Capabilities.Width}x{display.Capabilities.Height} ({fb.Length} px), {hist.Count} distinct colours ---");
            // Print the colours in descending count (simple selection, no LINQ).
            int shown = 0;
            while (shown < 8 && hist.Count > 0)
            {
                uint bestColour = 0; int bestCount = -1;
                foreach (System.Collections.Generic.KeyValuePair<uint, int> kv in hist)
                    if (kv.Value > bestCount) { bestCount = kv.Value; bestColour = kv.Key; }
                double pct = 100.0 * bestCount / fb.Length;
                TestContext.Out.WriteLine($"    #{bestColour & 0xFFFFFF:X6}  {bestCount} px ({pct:F1}%)");
                hist.Remove(bestColour);
                shown++;
            }
        }

        /// <summary>
        /// Summarises the active video buffer: how many cells are spaces vs printable,
        /// and the distinct attribute bytes in use. A "cleared" window shows up as
        /// nearly-all-space with a single attribute value.
        /// </summary>
        private static void DumpVideoRamHistogram(Coco3Machine machine, int baseAddr, bool attributes)
        {
            int stride = attributes ? 2 : 1;
            int cells = 40 * 25;
            int spaces = 0, printable = 0, other = 0;
            System.Collections.Generic.Dictionary<byte, int> attrHist = new System.Collections.Generic.Dictionary<byte, int>();
            for (int i = 0; i < cells; i++)
            {
                byte ch = machine.Gime.ReadPhysical((uint)(baseAddr + i * stride));
                byte masked = (byte)(ch & 0x7F);
                if (masked == 0x20 || masked == 0x00) spaces++;
                else if (masked >= 0x21 && masked < 0x7F) printable++;
                else other++;
                if (attributes)
                {
                    byte attr = machine.Gime.ReadPhysical((uint)(baseAddr + i * stride + 1));
                    attrHist.TryGetValue(attr, out int n);
                    attrHist[attr] = n + 1;
                }
            }
            TestContext.Out.WriteLine($"--- video RAM @ ${baseAddr:X5}: {spaces} space, {printable} printable, {other} other (of {cells}) ---");
            foreach (System.Collections.Generic.KeyValuePair<byte, int> kv in attrHist)
                TestContext.Out.WriteLine($"    attr ${kv.Key:X2}: {kv.Value} cells  (fg=pal[{8 + ((kv.Key >> 3) & 7)}] bg=pal[{kv.Key & 7}] underline={((kv.Key & 0x40) != 0)})");
        }

        // Decode the GIME native text buffer (char/attr or char-only) as ASCII.
        private static string ReadNativeTextScreen(Coco3Machine machine, int cols, int rows)
        {
            bool attributes = (machine.Gime.VideoResolutionRegister & 0x01) != 0;
            int stride = attributes ? 2 : 1;
            int baseAddr = machine.Gime.VideoBaseAddress;
            StringBuilder sb = new StringBuilder();
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    byte ch = machine.Gime.ReadPhysical((uint)(baseAddr + (r * cols + c) * stride));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : '.');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static void DumpState(Coco3Machine machine, string label)
        {
            uint pc = machine.Cpu6809.Registers.PC;
            TestContext.Out.WriteLine($"--- {label}: PC=${pc:X4} ---");
            TestContext.Out.WriteLine(ReadTextScreen(machine));
        }

        // Decode the legacy 32x16 text page ($0400-$05FF): space = $60, ASCII
        // $20-$5F printable, else '.'.
        private static string ReadTextScreen(Coco3Machine machine)
        {
            StringBuilder sb = new StringBuilder(16 * 33);
            for (int row = 0; row < 16; row++)
            {
                for (int col = 0; col < 32; col++)
                {
                    byte b = machine.Gime.ReadCpu((ushort)(0x0400 + row * 32 + col));
                    char c = b == 0x60 ? ' ' : (b >= 0x20 && b < 0x60 ? (char)b : '.');
                    sb.Append(c);
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
