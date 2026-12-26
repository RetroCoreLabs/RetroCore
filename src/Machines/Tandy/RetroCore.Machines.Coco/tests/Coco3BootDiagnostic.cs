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
    /// [Explicit] diagnostics for the CoCo 3 boot — used to discover WHERE in
    /// physical RAM the Super ECB writes its sign-on, so the boot test can assert
    /// on the real screen instead of a weak "did not crash" proxy.
    /// </summary>
    [TestFixture]
    [Category("Coco3")]
    [Explicit]
    public class Coco3BootDiagnostic
    {
        [Test]
        public void DumpNonZeroRamRegions()
        {
            Coco3Machine m = new Coco3Machine();
            if (m.HasMissingRequiredRoms) Assert.Ignore("coco3.rom not present.");

            m.ColdReset();
            m.Run(maxInstructions: 3_000_000);

            byte[] ram = m.Gime.Ram;
            TestContext.Out.WriteLine($"PC after boot = ${m.Cpu6809.Registers.PC:X4}");
            TestContext.Out.WriteLine($"Instructions  = {m.Cpu6809.TotalInstructionsExecuted}");

            // Report contiguous non-zero regions (merge gaps < 32 bytes).
            int i = 0;
            int regions = 0;
            while (i < ram.Length && regions < 40)
            {
                if (ram[i] == 0) { i++; continue; }

                int start = i;
                int lastNonZero = i;
                while (i < ram.Length && (i - lastNonZero) < 32)
                {
                    if (ram[i] != 0) lastNonZero = i;
                    i++;
                }
                int end = lastNonZero;
                int len = end - start + 1;
                if (len >= 16)
                {
                    TestContext.Out.WriteLine($"region ${start:X5}-${end:X5} ({len} bytes): {Decode(ram, start, System.Math.Min(len, 64))}");
                    regions++;
                }
            }
        }

        [Test]
        public void DumpLegacyTextPage()
        {
            Coco3Machine m = new Coco3Machine();
            if (m.HasMissingRequiredRoms) Assert.Ignore("coco3.rom not present.");

            m.ColdReset();
            m.Run(maxInstructions: 3_000_000);

            // Legacy 32x16 text page as the CPU sees it ($0400-$05FF).
            TestContext.Out.WriteLine("CPU $0400-$05FF (legacy text page):");
            for (int row = 0; row < 16; row++)
            {
                StringBuilder hex = new StringBuilder();
                StringBuilder asc = new StringBuilder();
                for (int col = 0; col < 32; col++)
                {
                    byte b = m.Gime.ReadCpu((ushort)(0x0400 + row * 32 + col));
                    hex.Append(b.ToString("X2"));
                    hex.Append(' ');
                    asc.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
                }
                TestContext.Out.WriteLine($"{0x0400 + row * 32:X4}: {asc}");
            }
        }

        [Test]
        public void DecbAutostart_WhereDoesItHang()
        {
            // WIP: with the Disk BASIC controller ROM (disk11.rom) at $C000, the
            // CoCo cold-start detects the 'DK' signature and enters DECB, but it
            // currently hangs early (~$C00F) — the DECB disk driver needs the FDC
            // HALT-mode handshake + RAM interrupt-vector path. This diagnostic
            // loads the ROM (if present), boots, and reports where the CPU lands.
            string romPath = Path.Combine(
                RetroCorePaths.GetMachineRomsRoot("Coco"), "disk11.rom");
            if (!File.Exists(romPath))
                Assert.Ignore($"disk11.rom not found at {romPath}");

            Coco3Machine m = new Coco3Machine();
            if (m.HasMissingRequiredRoms) Assert.Ignore("coco3.rom not present.");

            m.InsertDiskRom(File.ReadAllBytes(romPath));

            // Run in long chunks; after each, scan physical RAM for the DECB
            // banner bytes "DISK" (ASCII 44 49 53 4B). Stops as soon as the
            // banner appears — proving DECB completes its init and prints.
            byte[] needle = { 0x44, 0x49, 0x53, 0x4B }; // "DISK"
            int found = -1;
            for (int chunk = 0; chunk < 80 && found < 0; chunk++)
            {
                m.Run(maxInstructions: 1_000_000);
                found = IndexOf(m.Gime.Ram, needle);
                if (chunk % 10 == 0 || found >= 0)
                {
                    var s = m.Cpu6809.Registers.State;
                    TestContext.Out.WriteLine($"chunk {chunk}: PC=${s.PC:X4} X=${s.X:X4} instr={m.Cpu6809.TotalInstructionsExecuted} DISK@={(found >= 0 ? "$" + found.ToString("X5") : "no")}");
                }
            }
            if (found >= 0)
                TestContext.Out.WriteLine($"BANNER: '{Decode(m.Gime.Ram, found, 48)}'");

            var r = m.Cpu6809.Registers.State;
            TestContext.Out.WriteLine($"DECB present. PC=${r.PC:X4} X=${r.X:X4} U=${r.U:X4} S=${r.S:X4} CC=${(byte)r.CC:X2} " +
                $"GIME irq={m.Gime.IrqAsserted} firq={m.Gime.FirqAsserted}");

            // Single-step ~48 instructions and print the PC trail — shows whether
            // it is purely looping $C00F-$C014 or bouncing through an interrupt.
            for (int i = 0; i < 48; i++)
            {
                ushort pc = (ushort)m.Cpu6809.Registers.State.PC;
                ushort x = m.Cpu6809.Registers.State.X;
                m.Cpu6809.ExecuteOne();
                TestContext.Out.WriteLine($"  step {i,2}: PC=${pc:X4} X=${x:X4}");
            }
        }

        [Test]
        public void DisassembleDecbEntry()
        {
            string romPath = Path.Combine(RetroCorePaths.GetMachineRomsRoot("Coco"), "disk11.rom");
            if (!File.Exists(romPath)) Assert.Ignore($"disk11.rom not found at {romPath}");

            Coco3Machine m = new Coco3Machine();
            if (m.HasMissingRequiredRoms) Assert.Ignore("coco3.rom not present.");
            m.InsertDiskRom(File.ReadAllBytes(romPath));

            // Disassemble the DECB entry region (reads through the bus → GIME →
            // cart ROM at $C000) to see the $C00F loop.
            System.Collections.Generic.Dictionary<uint, string> lines =
                m.Cpu6809.Disassembler.Disassemble(0xC000, 0xC040);
            System.Collections.Generic.List<uint> addrs = new System.Collections.Generic.List<uint>(lines.Keys);
            addrs.Sort();
            for (int i = 0; i < addrs.Count; i++)
                TestContext.Out.WriteLine($"{addrs[i]:X4}: {lines[addrs[i]]}");

            // Run, then show the final PC + a disassembly there.
            m.Run(maxInstructions: 2_000_000);
            uint pc = m.Cpu6809.Registers.PC;
            TestContext.Out.WriteLine($"--- after run: PC=${pc:X4} ---");
            for (uint a = pc; a < pc + 0x14;)
            {
                string d = m.Cpu6809.Disassembler.DisassembleSingleInstruction(a);
                TestContext.Out.WriteLine($"{a:X4}: {d}");
                a += 1; // step byte-wise; the text already shows the full instruction
                if (lines.Count == 0) break;
                a = NextAddr(m, a - 1);
            }
        }

        private static uint NextAddr(Coco3Machine m, uint a)
        {
            // Re-disassemble one instruction to advance by its true length.
            System.Collections.Generic.Dictionary<uint, string> one =
                m.Cpu6809.Disassembler.Disassemble(a, a + 1);
            System.Collections.Generic.List<uint> k = new System.Collections.Generic.List<uint>(one.Keys);
            k.Sort();
            return k.Count >= 2 ? k[1] : a + 1;
        }

        [Test]
        public void Probe_ClrPostIncrement_And_Cmpx()
        {
            Coco3Machine m = new Coco3Machine();
            if (m.HasMissingRequiredRoms) Assert.Ignore("coco3.rom not present.");

            // A) CLR ,X+ must increment X. Poke at $2000:
            //    8E 06 00  LDX #$0600
            //    6F 80     CLR ,X+
            byte[] a = { 0x8E, 0x06, 0x00, 0x6F, 0x80 };
            for (int i = 0; i < a.Length; i++) m.Gime.WriteCpu((ushort)(0x2000 + i), a[i]);
            m.Cpu6809.Registers.State.PC = 0x2000;
            m.Cpu6809.ExecuteOne(); // LDX
            m.Cpu6809.ExecuteOne(); // CLR ,X+
            TestContext.Out.WriteLine($"A) after CLR ,X+ : X=${m.Cpu6809.Registers.State.X:X4} (expect 0601)");

            // B) The exact DECB loop. $2100:
            //    8E 06 00  LDX #$0600
            //    6F 80     CLR ,X+
            //    8C 09 89  CMPX #$0989
            //    26 F9     BNE -7  (back to CLR)
            byte[] b = { 0x8E, 0x06, 0x00, 0x6F, 0x80, 0x8C, 0x09, 0x89, 0x26, 0xF9 };
            for (int i = 0; i < b.Length; i++) m.Gime.WriteCpu((ushort)(0x2100 + i), b[i]);
            m.Cpu6809.Registers.State.PC = 0x2100;
            for (int i = 0; i < 20000 && m.Cpu6809.Registers.State.PC != 0x210A; i++)
                m.Cpu6809.ExecuteOne();
            TestContext.Out.WriteLine($"B) loop end: PC=${m.Cpu6809.Registers.State.PC:X4} X=${m.Cpu6809.Registers.State.X:X4} (expect PC=210A X=0989)");

            // C) CMPX equality sets Z?
            byte[] c = { 0x8E, 0x09, 0x89, 0x8C, 0x09, 0x89 }; // LDX #$0989; CMPX #$0989
            for (int i = 0; i < c.Length; i++) m.Gime.WriteCpu((ushort)(0x2200 + i), c[i]);
            m.Cpu6809.Registers.State.PC = 0x2200;
            m.Cpu6809.ExecuteOne(); // LDX
            m.Cpu6809.ExecuteOne(); // CMPX
            bool z = ((byte)m.Cpu6809.Registers.State.CC & 0x04) != 0; // CC.Z = bit 2
            TestContext.Out.WriteLine($"C) CMPX #$0989 vs X=$0989 : Z={z} (expect True)");
        }

        [Test]
        public void Decb_NoInterruptDriving_ReachesBanner()
        {
            string romPath = Path.Combine(RetroCorePaths.GetMachineRomsRoot("Coco"), "disk11.rom");
            if (!File.Exists(romPath)) Assert.Ignore($"disk11.rom not found at {romPath}");

            Coco3Machine m = new Coco3Machine();
            if (m.HasMissingRequiredRoms) Assert.Ignore("coco3.rom not present.");
            m.InsertDiskRom(File.ReadAllBytes(romPath));

            // Execute the CPU directly — NO DriveGimeTiming, so NO 60 Hz VBorder
            // interrupt is injected. If DECB now reaches its "DISK" banner, the
            // injected interrupt (or its handler routing) is what was re-entering
            // DECB init under the normal run loop.
            byte[] needle = { 0x44, 0x49, 0x53, 0x4B }; // "DISK"
            int found = -1;
            for (int sample = 0; sample < 10 && found < 0; sample++)
            {
                for (int i = 0; i < 1_000_000; i++) m.Cpu6809.ExecuteOne();
                found = IndexOf(m.Gime.Ram, needle);
                var s = m.Cpu6809.Registers.State;
                TestContext.Out.WriteLine($"sample {sample}: PC=${s.PC:X4} S=${s.S:X4} instr={m.Cpu6809.TotalInstructionsExecuted} DISK@={(found >= 0 ? "$" + found.ToString("X5") : "no")}");
            }
            if (found >= 0)
                TestContext.Out.WriteLine($"BANNER: '{Decode(m.Gime.Ram, found, 56)}'");
        }

        [Test]
        public void DosBoot_Attempt()
        {
            string diskRom = Path.Combine(RetroCorePaths.GetMachineRomsRoot("Coco"), "disk11.rom");
            string diskDir = RetroCorePaths.GetMediaPath("Coco", MachineMediaType.Disks);
            if (!File.Exists(diskRom)) Assert.Ignore("disk11.rom not present.");
            if (!Directory.Exists(diskDir)) Assert.Ignore("no Disks media folder.");
            string[] disks = Directory.GetFiles(diskDir, "*40d_1*.dsk");
            if (disks.Length == 0) disks = Directory.GetFiles(diskDir, "*coco3*.dsk");
            if (disks.Length == 0) Assert.Ignore("no NitrOS-9 .dsk present.");

            Coco3Machine m = new Coco3Machine();
            if (m.HasMissingRequiredRoms) Assert.Ignore("coco3.rom not present.");

            m.ColdReset();
            m.Run(maxInstructions: 2_000_000); // reach the DISK BASIC OK prompt

            // Mount the boot disk on every drive so whichever DECB selects has it.
            byte[] img = File.ReadAllBytes(disks[0]);
            for (byte d = 0; d < 4; d++) m.MountDisk(d, Path.GetFileName(disks[0]), img, writeProtected: true);
            TestContext.Out.WriteLine($"mounted {Path.GetFileName(disks[0])} on all drives");

            m.Keyboard.QueueText("DOS\r");
            for (int chunk = 0; chunk < 5; chunk++)
            {
                m.Run(maxInstructions: 8_000_000);
                var s = m.Cpu6809.Registers.State;
                TestContext.Out.WriteLine($"chunk {chunk}: PC=${s.PC:X4} selDrive={m.Fdc.SelectedDrive} motor={m.Fdc.MotorEnabled}");
            }

            foreach (string sig in new[] { "NitrOS", "OS9Boot", "Boot", "Krn", "IOMan", "RBF", "SysGo", "Shell", "CC3" })
            {
                int at = IndexOf(m.Gime.Ram, System.Text.Encoding.ASCII.GetBytes(sig));
                TestContext.Out.WriteLine($"  '{sig}' @ {(at >= 0 ? "$" + at.ToString("X5") : "no")}");
            }

            // Dump the ACTIVE 32x16 text screen (CPU $0400-$05FF via the MMU) so
            // we can see whether "DOS" was echoed + any error.
            TestContext.Out.WriteLine("active screen CPU $0400:");
            for (int row = 0; row < 16; row++)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder(32);
                for (int col = 0; col < 32; col++)
                {
                    byte b = m.Gime.ReadCpu((ushort)(0x0400 + row * 32 + col));
                    sb.Append(b == 0x60 ? ' ' : (b >= 0x20 && b < 0x60 ? (char)b : '.'));
                }
                TestContext.Out.WriteLine($"  |{sb}|");
            }
        }

        [Test]
        public void Init0Probe_AfterBoot()
        {
            string diskRom = Path.Combine(RetroCorePaths.GetMachineRomsRoot("Coco"), "disk11.rom");
            if (!File.Exists(diskRom)) Assert.Ignore("disk11.rom not present.");

            Coco3Machine m = new Coco3Machine();
            if (m.HasMissingRequiredRoms) Assert.Ignore("coco3.rom not present.");
            m.ColdReset();
            m.Run(maxInstructions: 3_000_000);

            byte init0 = m.Gime.ReadRegister(0xFF90);
            int romMode = init0 & 0x03;
            TestContext.Out.WriteLine($"INIT0=${init0:X2} romMode={romMode}");

            uint pc = (uint)m.Cpu6809.Registers.State.PC;
            TestContext.Out.WriteLine($"PC=${pc:X4} motor={m.Fdc.MotorEnabled} fdcStatus=${m.Fdc.GetDrive((byte)m.Fdc.SelectedDrive)?.PeekPort(0xFF48):X2}");
            for (uint a = pc; a < pc + 0x18;)
            {
                System.Collections.Generic.Dictionary<uint, string> one = m.Cpu6809.Disassembler.Disassemble(a, a + 1);
                System.Collections.Generic.List<uint> k = new System.Collections.Generic.List<uint>(one.Keys); k.Sort();
                TestContext.Out.WriteLine($"  {a:X4}: {(one.Count > 0 ? one[k[0]] : "?")}");
                a = k.Count >= 2 ? k[1] : a + 1;
            }
            byte vmode = m.Gime.ReadRegister(0xFF98), vres = m.Gime.ReadRegister(0xFF99);
            int voffMsb = m.Gime.ReadRegister(0xFF9D), voffLsb = m.Gime.ReadRegister(0xFF9E);
            TestContext.Out.WriteLine($"FF98 vmode=${vmode:X2} FF99 vres=${vres:X2} voff=${voffMsb:X2}{voffLsb:X2}");

            // The GIME video base from the vertical-offset regs (×8).
            uint videoBase = (uint)(((voffMsb << 8) | voffLsb) << 3);
            TestContext.Out.WriteLine($"videoBase=${videoBase:X5}");

            // Scan physical RAM for the active text and report where it lives.
            int dec = IndexOf(m.Gime.Ram, System.Text.Encoding.ASCII.GetBytes("DISK EXTENDED"));
            int eb = IndexOf(m.Gime.Ram, System.Text.Encoding.ASCII.GetBytes("EXTENDED COLOR"));
            TestContext.Out.WriteLine($"'DISK EXTENDED'@${(dec >= 0 ? dec.ToString("X5") : "no")}  'EXTENDED COLOR'@${(eb >= 0 ? eb.ToString("X5") : "no")}");
            if (dec >= 0)
            {
                int row0 = (dec & ~0x1F) - 32 * 2;
                for (int r = 0; r < 8; r++)
                    TestContext.Out.WriteLine($"  |{Decode(m.Gime.Ram, row0 + r * 32, 32)}|");
            }
        }

        private static int IndexOf(byte[] hay, byte[] needle)
        {
            for (int i = 0; i <= hay.Length - needle.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        private static string Decode(byte[] ram, int start, int len)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < len; i++)
            {
                byte b = ram[start + i];
                sb.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
            }
            return sb.ToString();
        }
    }
}
