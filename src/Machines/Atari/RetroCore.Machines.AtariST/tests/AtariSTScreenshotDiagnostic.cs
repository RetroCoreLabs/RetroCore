//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.IO.Compression;
using RetroCore.Chips.Atari.Shifter;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Explicit diagnostic that boots each OS ROM (original Atari TOS 2.06 and the
    /// default EmuTOS) in BOTH monitor modes and writes a real PNG screenshot of
    /// the live framebuffer to <c>docs/screenshots/</c>, so the boot result can be
    /// verified visually instead of only by fill-percentage numbers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Four images are produced (when both ROM images are on disk): <c>tos-mono</c>,
    /// <c>tos-color</c>, <c>emutos-mono</c>, <c>emutos-color</c>. The frame is
    /// rendered through the Shifter with the LIVE palette the ROM actually
    /// programmed (not a synthetic one), so the colour you see is the colour the
    /// emulator produced. This is the proof artefact for "does each ROM boot in
    /// each mode" — and it shows the known colour GEM-desktop bug honestly (the
    /// colour shots are black/white, the mono shots are a full desktop).
    /// </para>
    /// <para>
    /// Marked <see cref="ExplicitAttribute"/> so it never runs in the normal suite
    /// (it boots four full machines — slow). Run on demand with
    /// <c>dotnet test --filter "FullyQualifiedName~AtariSTScreenshotDiagnostic"</c>.
    /// </para>
    /// </remarks>
    [TestFixture, Explicit("Diagnostic — writes boot screenshots for each ROM x monitor to docs/screenshots; run on demand.")]
    public class AtariSTScreenshotDiagnostic
    {
        /// <summary>Instructions per boot chunk.</summary>
        private const int BootChunk = 20_000_000;

        /// <summary>Number of boot chunks — enough to reach a painted desktop with a floppy inserted.</summary>
        private const int BootChunks = 14;

        /// <summary>Storage slot id the Atari ST registers for drive A. Mirrors AtariSTMachine.FloppyControllerId.</summary>
        private const string FloppySlot = "floppy0";

        [Test]
        public void Tos_Mono()
        {
            ShootTos(AtariSTMonitor.Monochrome, "tos-mono");
        }

        [Test]
        public void Tos_Color()
        {
            ShootTos(AtariSTMonitor.Color, "tos-color");
        }

        [Test]
        public void EmuTos_Mono()
        {
            ShootEmuTos(AtariSTMonitor.Monochrome, "emutos-mono");
        }

        /// <summary>
        /// EmuTOS mono WITHOUT a floppy — captures the diskless welcome /
        /// boot-info screen (the screen the user reported as a hang after only the
        /// version line). With no disk EmuTOS draws the full info block and waits
        /// for a startup disk rather than booting on into GEM.
        /// </summary>
        [Test]
        public void EmuTos_Mono_NoFloppy()
        {
            ShootEmuTos(AtariSTMonitor.Monochrome, "emutos-mono-welcome", mountFloppy: false);
        }

        /// <summary>
        /// EmuTOS colour WITHOUT a floppy — colour variant of the diskless welcome
        /// screen capture.
        /// </summary>
        /// <summary>
        /// EmuTOS mono booting with the EmuTOS bootloader sdcard-acsi.img mounted
        /// on acsi0 — captures the desktop with the ACSI hard disk's partition
        /// mounted as drive C: (proof of the ACSI hard-disk path).
        /// </summary>
        [Test]
        public void EmuTos_Mono_Acsi()
        {
            ShootEmuTos(AtariSTMonitor.Monochrome, "emutos-mono-acsi", mountFloppy: false, mountAcsi: true);
        }

        [Test]
        public void EmuTos_Color_NoFloppy()
        {
            ShootEmuTos(AtariSTMonitor.Color, "emutos-color-welcome", mountFloppy: false);
        }

        /// <summary>
        /// Reproduce the EXACT live `start-atarist.bat` / `machine.start atarist`
        /// path: parameterless ctor (default monitor strap), floppy + ACSI mounted,
        /// then render through the HOST display path <see cref="AtariSTShifter.GetDisplayBuffer"/>
        /// (NOT RenderFrame) so what we capture is what the SDL2 host actually
        /// blits. Prints the live monitor strap + Shifter resolution + the host
        /// xf/yf scale factors so we can see whether the boot is mono(2)/low(0) and
        /// whether the host doubles horizontally.
        /// </summary>
        [Test]
        public void EmuTos_LiveHostPath()
        {
            // Parameterless ctor — same as machine.create atarist (no explicit monitor).
            AtariSTMachine machine = new AtariSTMachine();
            if (machine.RomFamily != AtariSTRom.EmuTos)
                Assert.Ignore("No EmuTOS image on disk.");

            // Mount floppy + ACSI exactly like the bat (slot ids floppy0 / acsi0).
            string? floppy = FindFloppyOrNull();
            if (floppy != null)
                TestContext.Out.WriteLine($"[live] floppy0 {(machine.MountFile("floppy0", 0, floppy, true) ? "mounted" : "FAILED")}: {floppy}");
            string acsi = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "HardDisks", "sdcard-acsi.img");
            if (System.IO.File.Exists(acsi))
                TestContext.Out.WriteLine($"[live] acsi0 {(machine.MountFile("acsi0", 0, acsi, false) ? "mounted" : "FAILED")}");

            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);

            AtariSTShifter shifter = machine.Shifter;
            TestContext.Out.WriteLine($"[live] monitor strap = {machine.Monitor}");
            TestContext.Out.WriteLine($"[live] Shifter.Resolution = {shifter.Resolution} (0=Low 320x200x16, 1=Med 640x200x4, 2=High 640x400 mono)");

            // HOST PATH: GetDisplayBuffer renders at native res into shifter.Framebuffer
            // and reports the xf/yf the host must scale by.
            uint[]? buf = shifter.GetDisplayBuffer();
            int w = shifter.Capabilities.Width;
            int h = shifter.Capabilities.Height;
            TestContext.Out.WriteLine($"[live] GetDisplayBuffer native = {w}x{h}, ColorDepth={shifter.Capabilities.ColorDepth}, VideoMode={shifter.Capabilities.VideoMode}");

            if (buf != null)
            {
                string dir = Path.Combine(FindDocsDir(), "screenshots");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "emutos-livehost.png");
                WriteArgbPng(path, w, h, buf);
                TestContext.Out.WriteLine($"[live] native-res capture -> {path}");
            }
        }

        [Test]
        public void EmuTos_Color()
        {
            ShootEmuTos(AtariSTMonitor.Color, "emutos-color");
        }

        /// <summary>
        /// Boot original Atari TOS 2.06 in the requested monitor mode and write a
        /// screenshot, or <see cref="Assert.Ignore(string)"/> when no TOS image is
        /// on disk.
        /// </summary>
        /// <param name="monitor">Monitor strap to boot with.</param>
        /// <param name="label">Output filename stem.</param>
        private static void ShootTos(AtariSTMonitor monitor, string label)
        {
            AtariSTMachine machine = new AtariSTMachine();
            machine.SelectRom(AtariSTRom.Tos);
            if (machine.RomFamily != AtariSTRom.Tos)
            {
                Assert.Ignore("No original Atari TOS 2.06 ROM (tos.img) on disk; cannot shoot a TOS screenshot.");
            }
            BootAndShoot(machine, monitor, label);
        }

        /// <summary>
        /// Boot the default EmuTOS in the requested monitor mode and write a
        /// screenshot, or <see cref="Assert.Ignore(string)"/> when no EmuTOS image
        /// is on disk.
        /// </summary>
        /// <param name="monitor">Monitor strap to boot with.</param>
        /// <param name="label">Output filename stem.</param>
        private static void ShootEmuTos(AtariSTMonitor monitor, string label, bool mountFloppy = true, bool mountAcsi = false)
        {
            AtariSTMachine machine = new AtariSTMachine();
            if (machine.RomFamily != AtariSTRom.EmuTos)
            {
                Assert.Ignore("No EmuTOS image (emutos.img / etos256*.img) on disk; cannot shoot an EmuTOS screenshot.");
            }
            if (mountAcsi)
            {
                string acsi = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "RetroCore", "Machines", "AtariST", "HardDisks", "sdcard-acsi.img");
                if (!System.IO.File.Exists(acsi))
                    Assert.Ignore($"No ACSI image at {acsi}; stage sdcard-acsi.img to run this.");
                // Reset first so the monitor strap is sampled, then mount before the run.
                machine.Monitor = monitor;
                machine.Reset();
                bool ok = machine.MountFile("acsi0", 0, acsi, readOnly: false);
                TestContext.Out.WriteLine($"[screenshot] acsi0 {(ok ? "mounted" : "FAILED")}: {acsi}");
                RunAndShoot(machine, monitor, label);
                return;
            }
            BootAndShoot(machine, monitor, label, mountFloppy);
        }

        /// <summary>
        /// Set the monitor, reset so the ROM samples it from power-on, run the
        /// boot, render the live framebuffer, and write the PNG.
        /// </summary>
        /// <param name="machine">The machine with its ROM already installed.</param>
        /// <param name="monitor">Monitor strap (sampled live on MFP GPIP7).</param>
        /// <param name="label">Output filename stem.</param>
        private static void BootAndShoot(AtariSTMachine machine, AtariSTMonitor monitor, string label, bool mountFloppy = true)
        {
            // The monitor sense is read live, but TOS samples it during early boot —
            // set it BEFORE the boot run, then reset so the ROM sees it from $E00030.
            machine.Monitor = monitor;
            machine.Reset();

            // Insert a boot floppy so TOS/EmuTOS proceeds past the disk-scan to the
            // GEM desktop (without a disk the boot stalls at the welcome screen
            // waiting for a startup disk). Pass mountFloppy:false to capture that
            // diskless welcome / boot-info screen instead.
            if (mountFloppy)
            {
                string? floppy = FindFloppyOrNull();
                if (floppy != null)
                {
                    bool mounted = machine.MountFile(FloppySlot, 0, floppy, readOnly: true);
                    TestContext.Out.WriteLine($"[screenshot] floppy {(mounted ? "mounted" : "FAILED")}: {floppy}");
                }
                else
                {
                    TestContext.Out.WriteLine("[screenshot] no .st floppy found — shooting the diskless boot screen.");
                }
            }
            else
            {
                TestContext.Out.WriteLine("[screenshot] no floppy mounted (diskless welcome-screen capture).");
            }

            RunAndShoot(machine, monitor, label);
        }

        /// <summary>
        /// Run the boot and render the live framebuffer to a PNG. Assumes the
        /// monitor has been set, the machine reset, and any media mounted already.
        /// </summary>
        /// <param name="machine">The reset machine with media mounted.</param>
        /// <param name="monitor">Monitor strap (for the label only; already applied).</param>
        /// <param name="label">Output filename stem.</param>
        private static void RunAndShoot(AtariSTMachine machine, AtariSTMonitor monitor, string label)
        {
            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);

            AtariSTShifter shifter = machine.Shifter;
            byte res = shifter.Resolution;                  // what the ROM actually programmed
            int width = res == 0 ? 320 : 640;
            int height = res == 2 ? 400 : 200;

            // Render through the Shifter with the LIVE palette so the colours are
            // exactly what the emulator produced this boot.
            uint[] argb = new uint[width * height];
            shifter.RenderFrame(shifter.VideoBaseAddress, res, shifter.Palette, argb, width, height);

            string dir = Path.Combine(FindDocsDir(), "screenshots");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, label + ".png");
            WriteArgbPng(path, width, height, argb);

            TestContext.Out.WriteLine(
                $"[screenshot] {label}: res={res} {width}x{height} PC=0x{machine.Cpu68000.State.PC:X6} -> {path}");
        }

        /// <summary>
        /// Locate the machine package's <c>docs</c> directory by walking up from the
        /// test assembly to the package root.
        /// </summary>
        /// <returns>Absolute path to the <c>docs</c> directory (created if missing).</returns>
        private static string FindDocsDir()
        {
            // bin/Debug/net10.0 -> tests -> package root.
            DirectoryInfo? d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src")))
                d = d.Parent;
            string root = d?.FullName ?? TestContext.CurrentContext.TestDirectory;
            string docs = Path.Combine(root, "docs");
            Directory.CreateDirectory(docs);
            return docs;
        }

        /// <summary>
        /// Find the first <c>.st</c> floppy image anywhere under the machine's
        /// media home (<c>%MyDocuments%\RetroCore\Machines\AtariST</c>), or null
        /// when none exists.
        /// </summary>
        /// <returns>Absolute path to a <c>.st</c> image, or null.</returns>
        private static string? FindFloppyOrNull()
        {
            string home = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST");
            if (!Directory.Exists(home)) return null;

            string[] hits = Directory.GetFiles(home, "*.st", SearchOption.AllDirectories);
            return hits.Length > 0 ? hits[0] : null;
        }

        // ── Minimal PNG encoder (test infrastructure) ─────────────────────────

        /// <summary>CRC-32 table (IEEE polynomial 0xEDB88320), built once.</summary>
        private static readonly uint[] CrcTable = BuildCrcTable();

        /// <summary>8-byte PNG signature.</summary>
        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        /// <summary>
        /// Encode an ARGB (<c>0xAARRGGBB</c>) framebuffer as an 8-bit RGBA PNG.
        /// </summary>
        /// <param name="path">Absolute destination path (overwritten).</param>
        /// <param name="width">Image width in pixels.</param>
        /// <param name="height">Image height in pixels.</param>
        /// <param name="argb">Row-major ARGB pixels, top row first.</param>
        private static void WriteArgbPng(string path, int width, int height, uint[] argb)
        {
            int stride = width * 4;
            byte[] raw = new byte[height * (stride + 1)];
            int dst = 0;
            for (int y = 0; y < height; y++)
            {
                raw[dst++] = 0; // filter: None
                for (int x = 0; x < width; x++)
                {
                    uint p = argb[y * width + x];
                    raw[dst++] = (byte)(p >> 16); // R
                    raw[dst++] = (byte)(p >> 8);  // G
                    raw[dst++] = (byte)p;         // B
                    raw[dst++] = 0xFF;            // A (opaque)
                }
            }

            byte[] idat;
            using (MemoryStream ms = new MemoryStream())
            {
                using (ZLibStream zs = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                {
                    zs.Write(raw, 0, raw.Length);
                }
                idat = ms.ToArray();
            }

            using FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            fs.Write(Signature, 0, Signature.Length);

            byte[] ihdr = new byte[13];
            WriteBE32(ihdr, 0, (uint)width);
            WriteBE32(ihdr, 4, (uint)height);
            ihdr[8] = 8;  // bit depth
            ihdr[9] = 6;  // colour type 6 = RGBA
            WriteChunk(fs, "IHDR", ihdr);
            WriteChunk(fs, "IDAT", idat);
            WriteChunk(fs, "IEND", Array.Empty<byte>());
        }

        /// <summary>Write one PNG chunk (length, type, data, CRC-32).</summary>
        /// <param name="fs">Destination stream.</param>
        /// <param name="type">Four-character chunk type.</param>
        /// <param name="data">Chunk payload.</param>
        private static void WriteChunk(FileStream fs, string type, byte[] data)
        {
            byte[] len = new byte[4];
            WriteBE32(len, 0, (uint)data.Length);
            fs.Write(len, 0, 4);

            byte[] typeBytes = { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
            fs.Write(typeBytes, 0, 4);
            if (data.Length > 0) fs.Write(data, 0, data.Length);

            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc(crc, typeBytes, 4);
            crc = UpdateCrc(crc, data, data.Length);
            crc ^= 0xFFFFFFFFu;

            byte[] crcBytes = new byte[4];
            WriteBE32(crcBytes, 0, crc);
            fs.Write(crcBytes, 0, 4);
        }

        /// <summary>Fold bytes into a running CRC-32.</summary>
        /// <param name="crc">Running accumulator.</param>
        /// <param name="data">Source bytes.</param>
        /// <param name="count">Byte count.</param>
        /// <returns>Updated accumulator (not final-XORed).</returns>
        private static uint UpdateCrc(uint crc, byte[] data, int count)
        {
            for (int i = 0; i < count; i++)
                crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            return crc;
        }

        /// <summary>Store a 32-bit value big-endian.</summary>
        /// <param name="b">Destination buffer.</param>
        /// <param name="o">Offset.</param>
        /// <param name="v">Value.</param>
        private static void WriteBE32(byte[] b, int o, uint v)
        {
            b[o] = (byte)(v >> 24);
            b[o + 1] = (byte)(v >> 16);
            b[o + 2] = (byte)(v >> 8);
            b[o + 3] = (byte)v;
        }

        /// <summary>Build the IEEE CRC-32 lookup table.</summary>
        /// <returns>256-entry table.</returns>
        private static uint[] BuildCrcTable()
        {
            uint[] t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }
    }
}
