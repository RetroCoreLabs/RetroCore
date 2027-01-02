//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;
using RetroCore.Chips.GeneralInstruments;
using RetroCore.Machines.ZXSpectrum.IO;
using RetroCore.Machines.ZXSpectrum.Memory;
using RetroCore.Machines.ZXSpectrum.Rom;
using NUnit.Framework;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    [TestFixture]
    public class ZXSpectrum128Tests
    {
        [Test]
        public void PagedWindow_SwitchesBanks()
        {
            byte[][] banks = new byte[8][];
            for (int i = 0; i < 8; i++) { banks[i] = new byte[0x4000]; banks[i][0] = (byte)(0x10 + i); }
            PagedRamWindow window = new PagedRamWindow(0xC000, banks, 0, "Paged");

            Assert.That(window.Read(0xC000), Is.EqualTo(0x10), "bank 0 initially");
            window.SelectBank(3);
            Assert.That(window.Read(0xC000), Is.EqualTo(0x13), "bank 3 after select");

            // A write at $C000 lands in the active bank's array.
            window.Write(0xC001, 0xEE);
            Assert.That(banks[3][1], Is.EqualTo(0xEE));
        }

        [Test]
        public void PagingPort_DecodesOnly7ffd()
        {
            Spectrum128PagingPort port = new Spectrum128PagingPort();
            Assert.That(port.IsMappedPort(0x7FFD), Is.True, "$7FFD decodes (A15=0,A14=1,A1=0)");
            Assert.That(port.IsMappedPort(0xFFFD), Is.False, "$FFFD is the AY, not paging");
            Assert.That(port.IsMappedPort(0x00FE), Is.False, "even ULA port not claimed");
        }

        [Test]
        public void PagingPort_DecodesFieldsAndLocks()
        {
            Spectrum128PagingPort port = new Spectrum128PagingPort();
            int bank = -1; bool screen7 = false, rom1 = false, locked = false;
            port.OnPagingWrite += (b, s, r, l) => { bank = b; screen7 = s; rom1 = r; locked = l; };

            // value 0x13 = 0001_0011 → bank 3, screen bank 5 (bit3=0), ROM 1 (bit4=1), no lock.
            port.WritePort(0x7FFD, 0x13);
            Assert.That(bank, Is.EqualTo(3));
            Assert.That(screen7, Is.False);
            Assert.That(rom1, Is.True);
            Assert.That(port.IsLocked, Is.False);

            // value 0x20 sets the paging lock; further writes are ignored.
            port.WritePort(0x7FFD, 0x20);
            Assert.That(port.IsLocked, Is.True);
            int bankBefore = bank;
            port.WritePort(0x7FFD, 0x07);     // would select bank 7 — but paging is locked
            Assert.That(bank, Is.EqualTo(bankBefore), "writes ignored after lock");
        }

        [Test]
        public void AyAdapter_RoutesSelectAndDataPorts()
        {
            AY38910 ay = new AY38910(0xFFFD, "AY", 1_750_000f, 44100, 0.5f, AY38910ChipType.AY38912);
            Ay128PortAdapter adapter = new Ay128PortAdapter(ay);

            Assert.That(adapter.IsMappedPort(0xFFFD), Is.True, "register select");
            Assert.That(adapter.IsMappedPort(0xBFFD), Is.True, "data");
            Assert.That(adapter.IsMappedPort(0x7FFD), Is.False, "paging port, not AY");

            // Select register 7 (mixer/enable), write a value, read it back.
            adapter.WritePort(0xFFFD, 0x07);   // select reg 7
            adapter.WritePort(0xBFFD, 0x3F);   // data
            Assert.That(adapter.ReadPort(0xFFFD), Is.EqualTo(0x3F), "selected register reads back");
        }

        /// <summary>
        /// A look by the debugger at the selected register does not ask the part on the sound chip's port A.
        /// </summary>
        [Test]
        public void AyAdapter_PeekDoesNotAskThePartOnThePort()
        {
            AY38910 ay = new AY38910(0xFFFD, "AY", 1_750_000f, 44100, 0.5f, AY38910ChipType.AY38912);
            Ay128PortAdapter adapter = new Ay128PortAdapter(ay);
            int asked = 0;
            ay.OnPortRead = port => { asked++; return 0x77; };
            adapter.WritePort(0xFFFD, 0x07);
            adapter.WritePort(0xBFFD, 0x7F);
            adapter.WritePort(0xFFFD, 0x0E);
            adapter.PeekPort(0xFFFD);
            Assert.That(asked, Is.Zero);
            adapter.ReadPort(0xFFFD);
            Assert.That(asked, Is.EqualTo(1), "a read does ask it");
        }

        // The AY-3-8912 runs at half the CPU's 3.5469 MHz; a tone is that clock / (16 x period), AY-3-8910 data
        // manual, "Tone Generator Control". The +2 the same: "The basic clock frequency of the circuit is 1.7734 MHz",
        // "The basic unit of tone is the clock frequency divided by 16" ("ZX Spectrum +2" manual, Amstrad 1986, pages
        // 166 and 167).
        [TestCase("128k")]
        [TestCase("+2")]
        public void Machine128_AySound_HasTheRightRateAndPitch(string model)
        {
            const int Period = 111;    // 998.6 Hz
            ZXSpectrumMachine m = new ZXSpectrumMachine(model);
            m.Reset();
            m.Cpu.TurboMode = true;
            for (uint i = 0; i < 2; i++) m.Bus.WriteMemory(0x9000 + i, i == 0 ? (byte)0x18 : (byte)0xFE);    // JR to itself
            m.Z80.Registers.PC = 0x9000;
            AY38910 ay = FindAy(m.Mixer);
            CaptureMixer capture = new CaptureMixer();
            ay.RegisterWithSoundMixer(capture);
            WriteAy(m, 0, Period);
            WriteAy(m, 1, 0);
            WriteAy(m, 7, 0x3E);    // tone on channel A only
            WriteAy(m, 8, 0x0F);

            long start = m.Cpu.TotalCycles;
            while (m.Cpu.TotalCycles - start < 3_546_900) m.Run(1000);
            double seconds = (m.Cpu.TotalCycles - start) / 3_546_900.0;

            Assert.That(capture.Count / seconds, Is.EqualTo(44100.0).Within(0.1).Percent, "samples a second");
            Assert.That(capture.Rises * 44100.0 / capture.Count, Is.EqualTo(3_546_900 / 2.0 / (16 * Period)).Within(0.5).Percent, "Hz");
        }

        private static AY38910 FindAy(SoundMixer mixer)
        {
            IReadOnlyList<ISoundChip> chips = mixer.GetChips();
            for (int i = 0; i < chips.Count; i++)
            {
                if (chips[i] is AY38910 ay) return ay;
            }
            throw new AssertionException("no AY in the mixer");
        }

        private static void WriteAy(ZXSpectrumMachine machine, byte register, byte value)
        {
            machine.Bus.WriteIO(0xFFFD, register);
            machine.Bus.WriteIO(0xBFFD, value);
        }

        // Counts the samples and how often the wave goes from below zero to above it.
        private sealed class CaptureMixer : ISoundMixer
        {
            private float _last;

            public int Count { get; private set; }

            public int Rises { get; private set; }

            public int SampleRate => 44100;

            public void PushSample(ISoundChip chip, float sample)
            {
                Count++;
                if (_last <= 0 && sample > 0) Rises++;
                _last = sample;
            }

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }

        [Test]
        public void Machine128_PagingWrite_SwitchesC000Bank()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("128k");
            m.Reset();

            // Write a sentinel to $C000 (bank 0 active after reset), then page in
            // bank 1 (via the $7FFD I/O port) and confirm $C000 now reads bank 1.
            m.Bus.WriteMemory(0xC000, 0xA1);
            m.Bus.WriteIO(0x7FFD, 0x01);              // select RAM bank 1 at $C000
            m.Bus.WriteMemory(0xC000, 0xB2);          // write into bank 1
            Assert.That(m.Bus.ReadMemory(0xC000), Is.EqualTo(0xB2));

            m.Bus.WriteIO(0x7FFD, 0x00);              // back to bank 0
            Assert.That(m.Bus.ReadMemory(0xC000), Is.EqualTo(0xA1), "bank 0 contents preserved");
        }

        [Test]
        public void Machine128_Bank5SharedBetweenScreenAndC000()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("128k");
            m.Reset();

            // Bank 5 is the ULA screen RAM at $4000 AND selectable at $C000.
            m.Bus.WriteMemory(0x4000, 0x5A);          // write screen RAM via $4000
            m.Bus.WriteIO(0x7FFD, 0x05);              // page bank 5 into $C000
            Assert.That(m.Bus.ReadMemory(0xC000), Is.EqualTo(0x5A),
                "bank 5 is shared — the $4000 write is visible at $C000");
        }

        // REGRESSION: the 128 must boot its MENU (Tape Loader / 128 BASIC / … ©1986)
        // and not derail into 48 BASIC. The menu box is drawn into the top two
        // thirds of the screen bitmap ($4000-$4FFF); the 48K "© 1982" banner only
        // writes the bottom third — so non-zero bytes in $4000-$4FFF distinguish the
        // 128 menu from a 48-BASIC derail. Needs both 128 ROMs (editor + the 128's
        // own ROM 1 — the plain 48K image substituted for ROM 1 was the original
        // derail bug). Skips cleanly when the ROMs are absent.
        [Test]
        [Timeout(60_000)]
        public void Spectrum128K_BootsItsMenu_NotDerailedTo48Basic()
        {
            if (!ZXSpectrumRoms.Has128kRoms || !ZXSpectrumRoms.Has128kRom1)
                Assert.Ignore("128 ROMs (128-0.rom + 128-1.rom) not present in ROOT/Machines/ZXSpectrum/ROMs.");

            ZXSpectrumMachine machine = new ZXSpectrumMachine("128k");
            machine.Reset();
            Assert.That(machine.Bus.ReadMemory(0x0001), Is.EqualTo(0x01),
                "sanity: ROM 0 (the editor ROM) must be mapped at reset");

            // Run until the menu box appears in the upper-screen bitmap.
            int menuPixels = 0;
            long executed = 0;
            while (executed < 12_000_000)
            {
                executed += machine.Run(250_000);
                menuPixels = CountNonZero(machine, 0x4000, 0x4FFF);
                if (menuPixels >= 100) break;
            }

            Assert.That(menuPixels, Is.GreaterThanOrEqualTo(100),
                "the 128 must render its menu box into the upper screen ($4000-$4FFF). "
                + "Few/no pixels there means it derailed into 48 BASIC (the © 1982 banner "
                + "writes only the bottom third). Check that 128-1.rom — not the 48K image — is ROM 1.");
        }

        private static int CountNonZero(ZXSpectrumMachine m, uint start, uint end)
        {
            int count = 0;
            for (uint a = start; a <= end; a++)
                if (m.Bus.ReadMemory(a) != 0) count++;
            return count;
        }

        // DIAGNOSTIC: which ROM is actually mapped at $0000 after reset?
        //  - 128 editor ROM 0 begins  F3 01 2B 69 …
        //  - the 48K image begins      F3 AF 11 FF FF …
        // A non-false-positive check: the 48K-fallback banner ALSO fills the
        // bitmap, so "non-zero pixels" cannot tell the menu from the 48K banner.
        // The mapped-ROM signature can.
        [Test]
        public void Diag_128K_WhichRomIsMappedAtReset()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("128k");
            m.Reset();

            byte b0 = m.Bus.ReadMemory(0x0000);
            byte b1 = m.Bus.ReadMemory(0x0001);
            byte b2 = m.Bus.ReadMemory(0x0002);
            bool romPresent = Rom.ZXSpectrumRoms.Has128kRoms;
            TestContext.Out.WriteLine($"Has128kRoms={romPresent}  $0000={b0:X2} $0001={b1:X2} $0002={b2:X2}");
            TestContext.Out.WriteLine(b1 == 0x01 ? "→ 128 editor ROM 0 is mapped" :
                                  b1 == 0xAF ? "→ 48K image is mapped (fallback)" :
                                  "→ unknown ROM");

            if (romPresent)
                Assert.That(b1, Is.EqualTo(0x01),
                    "with 128-0.rom present, ROM 0 (the editor ROM) must be mapped at reset — not the 48K fallback");
        }

        // Boot the 128, let it settle, and write the framebuffer to a BMP so we can
        // SEE whether it's the 128 menu or the 48K © 1982 banner — the ground truth.
        [Test]
        [Timeout(120_000)]
        public void Diag_128K_DumpScreenBmp()
        {
            if (!Rom.ZXSpectrumRoms.Has128kRoms)
                Assert.Ignore("128-0.rom not present.");

            ZXSpectrumMachine m = new ZXSpectrumMachine("128k");
            m.Reset();
            for (int i = 0; i < 24; i++) m.Run(250_000);   // ~6M instr — menu settled

            uint[]? fb = m.Ula.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            int w = m.Ula.Capabilities.Width;
            int h = m.Ula.Capabilities.Height;
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zx128_screen.bmp");
            WriteBmp(path, fb!, w, h);
            TestContext.Out.WriteLine($"wrote {path} ({w}x{h}, fb.Length={fb!.Length})");
        }

        // INTERACTIVITY REGRESSION: from the 128 menu, cursor-down (CAPS SHIFT + 6)
        // to highlight "128 BASIC", ENTER to select it, then type PRINT. Proves the
        // menu navigates, the mode switches, and keyboard input reaches the editor —
        // the whole-screen pixel signature must change substantially in response.
        [Test]
        [Timeout(120_000)]
        public void Spectrum128K_MenuIsInteractive_EntersBasicAndTypes()
        {
            if (!ZXSpectrumRoms.Has128kRoms || !ZXSpectrumRoms.Has128kRom1)
                Assert.Ignore("128 ROMs not present.");

            ZXSpectrumMachine m = new ZXSpectrumMachine("128k");
            m.Reset();
            for (int i = 0; i < 24; i++) m.Run(250_000);   // settle on the menu

            // Compare the actually-DISPLAYED framebuffer (the 128 BASIC editor uses
            // the shadow screen, so reading bank 5 via the bus is unreliable).
            long menuSig = FbSignature(m.Ula.GetDisplayBuffer()!);

            // Cursor down once (Tape Loader -> 128 BASIC), ENTER to select.
            Tap(m, HostKey.D6, withCaps: true);
            Tap(m, HostKey.Return, withCaps: false);
            for (int i = 0; i < 12; i++) m.Run(250_000);   // let 128 BASIC come up

            // Type PRINT — echoes at the top-left of the editor.
            Tap(m, HostKey.P, false);
            Tap(m, HostKey.R, false);
            Tap(m, HostKey.I, false);
            Tap(m, HostKey.N, false);
            Tap(m, HostKey.T, false);
            for (int i = 0; i < 8; i++) m.Run(250_000);

            uint[]? fb = m.Ula.GetDisplayBuffer();
            long basicSig = FbSignature(fb!);
            WriteBmp(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zx128_basic.bmp"),
                fb!, m.Ula.Capabilities.Width, m.Ula.Capabilities.Height);
            TestContext.Out.WriteLine($"menuSig={menuSig} basicSig={basicSig} delta={System.Math.Abs(basicSig - menuSig)}");

            // A big framebuffer change proves the menu navigated + the mode switched
            // + the typed text reached the editor in response to the keyboard.
            Assert.That(menuSig, Is.GreaterThan(0), "sanity: the menu rendered");
            Assert.That(System.Math.Abs(basicSig - menuSig), Is.GreaterThan(50_000),
                "the displayed screen must change substantially after navigating into 128 BASIC "
                + "and typing — no change means the 128 menu didn't respond to the keyboard");
        }

        // Cheap whole-framebuffer signature: sum the blue channel of every pixel.
        private static long FbSignature(uint[] fb)
        {
            long s = 0;
            for (int i = 0; i < fb.Length; i++) s += (fb[i] & 0xFF);
            return s;
        }

        // Press a key (optionally with CAPS SHIFT held) for a few frames, release.
        private static void Tap(ZXSpectrumMachine m, HostKey key, bool withCaps)
        {
            if (withCaps) m.Keyboard.KeyDown(HostKey.LeftShift);
            m.Keyboard.KeyDown(key);
            for (int i = 0; i < 3; i++) m.Run(70_000);   // hold ~3 frames
            m.Keyboard.KeyUp(key);
            if (withCaps) m.Keyboard.KeyUp(HostKey.LeftShift);
            for (int i = 0; i < 6; i++) m.Run(70_000);   // debounce gap
        }

        // Minimal 24-bit BMP writer (bottom-up rows, 4-byte aligned). fb is ARGB.
        private static void WriteBmp(string path, uint[] fb, int w, int h)
        {
            int rowPad = (4 - (w * 3) % 4) % 4;
            int imgSize = (w * 3 + rowPad) * h;
            using System.IO.FileStream fs = new System.IO.FileStream(path, System.IO.FileMode.Create);
            using System.IO.BinaryWriter bw = new System.IO.BinaryWriter(fs);
            bw.Write((byte)'B'); bw.Write((byte)'M');
            bw.Write(54 + imgSize); bw.Write(0); bw.Write(54);
            bw.Write(40); bw.Write(w); bw.Write(h);
            bw.Write((short)1); bw.Write((short)24);
            bw.Write(0); bw.Write(imgSize);
            bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
            for (int y = h - 1; y >= 0; y--)
            {
                for (int x = 0; x < w; x++)
                {
                    uint p = fb[y * w + x];
                    bw.Write((byte)(p & 0xFF));          // B
                    bw.Write((byte)((p >> 8) & 0xFF));   // G
                    bw.Write((byte)((p >> 16) & 0xFF));  // R
                }
                for (int p = 0; p < rowPad; p++) bw.Write((byte)0);
            }
        }

        // Static disassembly of ROM 0 straight from the local 128-0.rom (ROM 0 is
        // mapped at reset) — read the boot-decision code directly, no external ref.
        [Test]
        public void Diag_128K_DisassembleRom0Boot()
        {
            if (!Rom.ZXSpectrumRoms.Has128kRoms)
                Assert.Ignore("128-0.rom not present.");

            ZXSpectrumMachine m = new ZXSpectrumMachine("128k");
            m.Reset();   // ROM 0 mapped at $0000-$3FFF
            DumpRange(m, 0x00C7, 0x0260);
            TestContext.Out.WriteLine("==== $1F45 (called at boot $0257) ====");
            DumpRange(m, 0x1F45, 0x1FE0);
        }

        private static void DumpRange(ZXSpectrumMachine m, uint start, uint end)
        {
            System.Collections.Generic.Dictionary<uint, string> d =
                m.Z80.Disassembler.Disassemble(start, end);
            uint[] keys = new uint[d.Count];
            d.Keys.CopyTo(keys, 0);
            System.Array.Sort(keys);
            for (int i = 0; i < keys.Length; i++)
                TestContext.Out.WriteLine($"{keys[i]:X4}: {d[keys[i]]}");
        }
    }
}
