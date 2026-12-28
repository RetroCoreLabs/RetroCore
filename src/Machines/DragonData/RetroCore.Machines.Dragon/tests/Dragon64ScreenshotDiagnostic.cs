//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.IO.Compression;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Renders a real PNG screenshot of the Dragon 64 MC6847 framebuffer after
    /// booting NitrOS-9 from the DragonDOS floppy, and writes it to the package's
    /// <c>docs/screenshots</c> directory. Self-skips when the boot disk is absent
    /// (machine-specific media) so CI never fails on it.
    /// </summary>
    /// <remarks>
    /// Mirrors the AtariST screenshot-diagnostic convention (same self-contained
    /// minimal PNG encoder). The image is the LIVE VDG framebuffer
    /// (<see cref="Chips.Motorola.Video.MC6847.MC6847VDG.GetDisplayBuffer"/>),
    /// 256-px wide ARGB8888, so it shows exactly what NitrOS-9 drew this boot.
    /// </remarks>
    [TestFixture]
    [Category("Dragon64")]
    [Category("DragonDOS")]
    [Category("Screenshot")]
    public class Dragon64ScreenshotDiagnostic
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
            DragonTestRoms.DragonDos(typeof(Dragon64Machine));
        }

        private static string DiskDir => Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(Dragon64Machine)), "Media", "Disks", "Drives");
        private const string BootDisk = "nos96809l1v030300d64_40s_1.dsk";
        private const int FrameInstructions = 17_000;
        private const int DisplayWidth = 256;   // MC6847 active display width (Machine attribute ScreenWidth)

        [Test]
        public void Screenshot_NitrOS9_Booting()
        {
            string diskPath = Path.Combine(DiskDir, BootDisk);
            if (!File.Exists(diskPath))
                Assert.Ignore($"Disk not installed. Wanted: {diskPath}. Put the NitrOS-9 boot disk there to run this test.");

            Dragon64Machine machine = new Dragon64Machine();
            Assert.That(machine.MountDisk(0, diskPath), Is.True, "failed to mount NitrOS-9 boot disk");
            machine.Reset();                      // cold-start sees the cart from instruction 0

            // Boot BASIC to the DragonDOS READY prompt FIRST — typing BOOT before
            // the keyboard scan is live just drops the keystrokes (the prompt must
            // exist to accept the command).
            machine.Run(FrameInstructions * 60);

            // Type BOOT.
            foreach (char c in "BOOT\r")
            {
                machine.Keyboard.QueueChar(c);
                for (int f = 0; f < 3; f++) machine.Run(FrameInstructions);
            }

            // Run until the boot settles into its post-load loop (modules stop
            // growing). ~1500 frames is plenty — the kernel is fully loaded by ~1000.
            for (int frame = 0; frame < 1500; frame++)
            {
                machine.Run(FrameInstructions);
                if (frame % 300 == 0)
                    TestContext.Out.WriteLine($"  @{frame}: PC=${machine.Cpu6809.Registers.PC:X4} modules={CountOs9Modules(machine.Bus)}");
            }

            TestContext.Out.WriteLine("── OS-9 text screen @ $8000 (SAM video base, RAM in TY=1) ──");
            DumpVdgText(machine.Bus, 0x8000);

            // Locate the kernel: OS9Cold = orcc #IntMasks / lds #$500 / ldx #0 =
            // bytes 1A 50 10 CE 05 00 (per krn.lst $0011). Kernel module base =
            // OS9Cold - $11. This anchors the krn.lst/krnp2.lst offsets to the
            // runtime addresses so the post-banner loop PCs can be mapped.
            byte[] pat = { 0x1A, 0x50, 0x10, 0xCE, 0x05, 0x00 };
            long cold = FindPattern(machine.Bus, 0x0100, 0xFF00, pat);
            TestContext.Out.WriteLine(cold < 0
                ? "OS9Cold pattern NOT found in RAM."
                : $"OS9Cold @ ${cold:X4}  →  kernel module base ${cold - 0x11:X4}");

            // Dump the bytes at the addresses the boot loops over so they can be
            // disassembled against the listings.
            foreach (uint pc in new uint[] { 0xF086, 0xFC68, 0xFD53 })
            {
                System.Text.StringBuilder b = new System.Text.StringBuilder($"  ${pc:X4}: ");
                for (uint a = pc; a < pc + 16; a++) b.Append(machine.Bus.ReadMemory(a).ToString("X2")).Append(' ');
                TestContext.Out.WriteLine(b.ToString());
            }

            // ── Single-step the steady-state loop to capture its exact cycle ──
            // (in-process equivalent of a DAP trace: step the CPU, log PC, so the
            // repeating loop body is visible — which branch/call cycle is stuck).
            TestContext.Out.WriteLine("── single-step past the $FC68 delay to capture the OUTER loop ──");
            // Step (pumping VDG + scheduler so FDC interrupts can fire) until PC
            // leaves the $FC68-$FC6D delay, then log the outer-loop instructions.
            int guard = 0;
            while (machine.Cpu6809.Registers.PC >= 0xFC68 && machine.Cpu6809.Registers.PC <= 0xFC6D && guard++ < 20_000_000)
            {
                int c = machine.Cpu6809.ExecuteOne();
                machine.Vdg.Tick(c);
                if (machine.DeviceScheduler != null) for (int k = 0; k < c; k++) machine.DeviceScheduler.ProcessTick();
            }
            TestContext.Out.WriteLine($"  left delay after {guard} steps, PC=${machine.Cpu6809.Registers.PC:X4}");

            // WD2797 deferred-timing state while CommandWait spins on BUSY — does a
            // Type I completion get scheduled, and is the scheduler advancing nowNs?
            if (machine.InstalledCartridge is RetroCore.Machines.Dragon.Cartridge.DragonDosCartridge dbg)
            {
                var drv = dbg.FloppyController.GetDrive(0);
                TestContext.Out.WriteLine($"  WD2797 drive0: {drv?.DebugTimingState}");
                TestContext.Out.WriteLine($"  CMDREG $FF40=${machine.Bus.ReadMemory(0xFF40):X2} TRK $FF41=${machine.Bus.ReadMemory(0xFF41):X2} SEC $FF42=${machine.Bus.ReadMemory(0xFF42):X2}");
            }
            System.Text.StringBuilder tr = new System.Text.StringBuilder();
            for (int i = 0; i < 160; i++)
            {
                uint pc = machine.Cpu6809.Registers.PC;
                tr.Append($"{pc:X4} ");
                if ((i & 0x0F) == 0x0F) { TestContext.Out.WriteLine("  " + tr.ToString()); tr.Clear(); }
                int c = machine.Cpu6809.ExecuteOne();
                machine.Vdg.Tick(c);
                if (machine.DeviceScheduler != null) for (int k = 0; k < c; k++) machine.DeviceScheduler.ProcessTick();
            }
            if (tr.Length > 0) TestContext.Out.WriteLine("  " + tr.ToString());

            // ── Map the loop PCs to OS-9 modules ──
            // Scan loaded module headers ($87 $CD sync; size@+2, name-off@+4; name
            // is an OS-9 string with bit7 set on its last char) and report which
            // module's [base,base+size) range contains each looping PC. Tells us
            // exactly which driver/module is stuck before the clock starts.
            TestContext.Out.WriteLine("── loaded OS-9 modules + which one owns each loop PC ──");
            DumpModuleMap(machine.Bus, new uint[] { 0xF086, 0xFC68, 0xFD53, 0xB8C4 });

            // ── IRQ / clock chain check (the "kernel up, no shell" suspect) ──
            // 6809 hardware vectors $FFF0-$FFFF and where the IRQ/NMI vectors point,
            // plus OS-9's secondary RAM vectors D.XIRQ=$010C / D.XFIRQ=$010F.
            System.Text.StringBuilder vec = new System.Text.StringBuilder("  $FFF0: ");
            for (uint a = 0xFFF0; a <= 0xFFFF; a++) vec.Append(machine.Bus.ReadMemory(a).ToString("X2")).Append(' ');
            TestContext.Out.WriteLine(vec.ToString());
            uint irqVec = (uint)((machine.Bus.ReadMemory(0xFFF8) << 8) | machine.Bus.ReadMemory(0xFFF9));
            uint nmiVec = (uint)((machine.Bus.ReadMemory(0xFFFC) << 8) | machine.Bus.ReadMemory(0xFFFD));
            TestContext.Out.WriteLine($"  IRQ vector $FFF8 -> ${irqVec:X4}; NMI $FFFC -> ${nmiVec:X4}");
            System.Text.StringBuilder it = new System.Text.StringBuilder($"  @IRQtarget ${irqVec:X4}: ");
            for (uint a = irqVec; a < irqVec + 12; a++) it.Append(machine.Bus.ReadMemory(a).ToString("X2")).Append(' ');
            TestContext.Out.WriteLine(it.ToString());
            System.Text.StringBuilder dp = new System.Text.StringBuilder("  D.XIRQ $010C: ");
            for (uint a = 0x010C; a <= 0x0111; a++) dp.Append(machine.Bus.ReadMemory(a).ToString("X2")).Append(' ');
            TestContext.Out.WriteLine(dp.ToString());

            // Is the CPU actually taking IRQs? Run a bit more and watch whether an
            // IRQ is pending / the line toggles (a stalled clock = no scheduling).
            TestContext.Out.WriteLine($"  PIA0 ctrl $FF01=${machine.Bus.ReadMemory(0xFF01):X2} $FF03=${machine.Bus.ReadMemory(0xFF03):X2} (CA1/CB1 IRQ enable bits)");

            uint[]? fb = machine.Vdg.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null.And.Length.GreaterThan(0), "VDG produced no framebuffer");

            int height = fb!.Length / DisplayWidth;
            string dir = Path.Combine(FindDocsDir(), "screenshots");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "nitros9-boot.png");
            WriteArgbPng(path, DisplayWidth, height, fb);

            TestContext.Out.WriteLine($"[screenshot] {DisplayWidth}x{height}  PC=${machine.Cpu6809.Registers.PC:X4}  modules={CountOs9Modules(machine.Bus)}");
            TestContext.Out.WriteLine($"[screenshot] wrote {path}");
            Assert.That(File.Exists(path), Is.True);
        }

        /// <summary>Decode a 32×16 MC6847 alphanumeric screen at <paramref name="baseAddr"/> to text.</summary>
        private static void DumpVdgText(Abstractions.ISystemBus bus, uint baseAddr)
        {
            for (int row = 0; row < 16; row++)
            {
                System.Text.StringBuilder line = new System.Text.StringBuilder("  | ");
                for (int col = 0; col < 32; col++)
                {
                    int code = bus.ReadMemory((uint)(baseAddr + row * 32 + col)) & 0x3F;
                    char ch = code < 0x20 ? (char)('@' + code) : (char)(' ' + (code - 0x20));
                    if (ch < 0x20 || ch > 0x7E) ch = '.';
                    line.Append(ch);
                }
                TestContext.Out.WriteLine(line.Append(" |").ToString());
            }
        }

        /// <summary>Find the first occurrence of <paramref name="pat"/> in bus memory in [lo,hi), or -1.</summary>
        private static long FindPattern(Abstractions.ISystemBus bus, uint lo, uint hi, byte[] pat)
        {
            for (uint a = lo; a < hi - pat.Length; a++)
            {
                int i = 0;
                while (i < pat.Length && bus.ReadMemory(a + (uint)i) == pat[i]) i++;
                if (i == pat.Length) return a;
            }
            return -1;
        }

        /// <summary>Scan OS-9 module headers ($87CD) and report each module's range/name + which one contains each PC.</summary>
        private static void DumpModuleMap(Abstractions.ISystemBus bus, uint[] pcs)
        {
            for (uint a = 0x0100; a < 0xFE00; a++)
            {
                if (bus.ReadMemory(a) != 0x87 || bus.ReadMemory(a + 1) != 0xCD) continue;
                int size = (bus.ReadMemory(a + 2) << 8) | bus.ReadMemory(a + 3);
                int nameOff = (bus.ReadMemory(a + 4) << 8) | bus.ReadMemory(a + 5);
                if (size <= 0 || size > 0x4000) continue;             // sanity
                uint end = a + (uint)size;
                // Decode the OS-9 module name (chars; last has bit 7 set).
                System.Text.StringBuilder nm = new System.Text.StringBuilder();
                uint na = a + (uint)nameOff;
                for (int i = 0; i < 16; i++)
                {
                    byte c = bus.ReadMemory(na + (uint)i);
                    nm.Append((char)(c & 0x7F));
                    if ((c & 0x80) != 0) break;
                }
                // Does any looping PC fall inside this module?
                System.Text.StringBuilder hit = new System.Text.StringBuilder();
                foreach (uint pc in pcs) if (pc >= a && pc < end) hit.Append($" <== PC ${pc:X4}");
                if (hit.Length > 0)
                    TestContext.Out.WriteLine($"  ${a:X4}-${end - 1:X4}  {nm}{hit}");
            }
        }

        private static int CountOs9Modules(Abstractions.ISystemBus bus)
        {
            int n = 0;
            for (uint a = 0x0100; a < 0xFE00; a++)
                if (bus.ReadMemory(a) == 0x87 && bus.ReadMemory(a + 1) == 0xCD) n++;
            return n;
        }

        /// <summary>Walk up from the test assembly to the package root, return its <c>docs</c> dir.</summary>
        private static string FindDocsDir()
        {
            DirectoryInfo? d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src")))
                d = d.Parent;
            string root = d?.FullName ?? TestContext.CurrentContext.TestDirectory;
            string docs = Path.Combine(root, "docs");
            Directory.CreateDirectory(docs);
            return docs;
        }

        // ── Minimal PNG encoder (test infrastructure — mirrors AtariSTScreenshotDiagnostic) ──

        private static readonly uint[] CrcTable = BuildCrcTable();
        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        /// <summary>Encode an ARGB (0xAARRGGBB) framebuffer as an 8-bit RGBA PNG.</summary>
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
                    zs.Write(raw, 0, raw.Length);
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

        private static uint UpdateCrc(uint crc, byte[] data, int count)
        {
            for (int i = 0; i < count; i++)
                crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            return crc;
        }

        private static void WriteBE32(byte[] b, int o, uint v)
        {
            b[o] = (byte)(v >> 24);
            b[o + 1] = (byte)(v >> 16);
            b[o + 2] = (byte)(v >> 8);
            b[o + 3] = (byte)v;
        }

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
