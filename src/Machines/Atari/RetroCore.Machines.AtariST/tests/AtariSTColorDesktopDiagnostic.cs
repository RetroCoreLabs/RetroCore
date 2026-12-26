//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.Chips.Atari.Shifter;
using RetroCore.CPU.MC68K;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Explicit colour-desktop diagnostic — boots TOS with a COLOUR monitor and
    /// probes the Shifter state (resolution, video base, palette) plus the
    /// actual screen-RAM content, to localise the "colour GEM desktop blanks to
    /// white" symptom. Not part of the normal suite; run on demand.
    /// </summary>
    /// <remarks>
    /// The question this answers: is the colour desktop white because
    ///  - (a) the screen RAM at the Shifter's video base is BLANK (all index 0 →
    ///        GEM never drew there, e.g. wrong base or draw skipped), or
    ///  - (b) the screen RAM HAS content but the palette makes it render white
    ///        (a palette / render-path bug)?
    /// We answer it by re-rendering the live screen RAM through the Shifter's own
    /// <see cref="AtariSTShifter.RenderFrame"/> with a synthetic palette
    /// (index 0 = black, all other indices = white): the count of white output
    /// pixels equals the number of non-zero bitplane pixels actually present in
    /// screen RAM. Zero white → blank; many white → content present.
    /// We run the same probe for a MONO boot (which DOES reach a painted desktop)
    /// as a reference baseline.
    /// </remarks>
    [TestFixture, Explicit("Diagnostic — run on demand to investigate the colour desktop blank.")]
    public class AtariSTColorDesktopDiagnostic
    {
        // Total instructions to run before probing — enough for TOS to size RAM,
        // detect the monitor, init GEM/AES, and reach its idle desktop loop. Run
        // in chunks so a single Run() cap can't short-change the boot.
        private const int BootChunk = 20_000_000;
        private const int BootChunks = 8;

        [Test]
        public void ProbeColorVsMono()
        {
            Probe(AtariSTMonitor.Color);
            TestContext.Out.WriteLine(new string('-', 60));
            Probe(AtariSTMonitor.Monochrome);
        }

        /// <summary>
        /// Decisive write-vs-render probe. Reads RAW screen RAM directly through
        /// the CPU's translator-aware <c>ReadByteForDebugger</c> (bypassing the
        /// Shifter renderer entirely) and prints it next to what
        /// <see cref="AtariSTShifter.RenderFrame"/> reports for the same frame.
        /// </summary>
        /// <remarks>
        /// This separates the two hypotheses the render-only probe cannot:
        ///  - RAW RAM ≈ empty AND render ≈ empty → the fill WRITES never reached
        ///    screen memory (a CPU→RAM write / addressing-mode bug on the colour
        ///    path).
        ///  - RAW RAM has data BUT render ≈ empty → the writes landed and the
        ///    low-res 4-bitplane interleave in <c>RenderLowRes</c> misreads them.
        /// Mono is the control (it fills fully on our emulator).
        /// </remarks>
        [Test]
        public void ProbeRawScreenRamVsRender()
        {
            RawProbe(AtariSTMonitor.Color);
            TestContext.Out.WriteLine(new string('-', 60));
            RawProbe(AtariSTMonitor.Monochrome);
        }

        /// <summary>
        /// Per-bitplane distribution of work-area screen RAM in colour low-res.
        /// In interleaved low-res a 16-pixel group is 4 words at consecutive
        /// addresses: word0=plane0, word1=plane1, word2=plane2, word3=plane3.
        /// A correct GREEN (palette index 2 = binary 0010) work-area fill sets
        /// ONLY plane 1; if the non-zero bytes are concentrated in other planes,
        /// the blit's colour→plane mapping or interleave stride is wrong.
        /// </summary>
        [Test]
        public void ProbeWorkAreaPlaneDistribution()
        {
            AtariSTMachine machine = new AtariSTMachine();
            if (machine.Cpu68000.State.PC != 0xE00030u)
            {
                Assert.Ignore($"No TOS 2.06 ROM (reset PC=0x{machine.Cpu68000.State.PC:X6}).");
            }

            machine.Monitor = AtariSTMonitor.Color;
            machine.Reset();
            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);

            uint videoBase = machine.Shifter.VideoBaseAddress;

            // Work area = whole screen past the menu band (offset 0x1000..32000),
            // 8 bytes per 16-pixel group (4 interleaved plane-words of 2 bytes).
            int[] planeNonZeroBytes = new int[4];
            for (uint off = 0x1000; off + 8 <= 32000; off += 8)
            {
                for (int plane = 0; plane < 4; plane++)
                {
                    uint wordAddr = videoBase + off + (uint)(plane * 2);
                    byte b0 = machine.Cpu68000.ReadByteForDebugger(wordAddr);
                    byte b1 = machine.Cpu68000.ReadByteForDebugger(wordAddr + 1);
                    if (b0 != 0) planeNonZeroBytes[plane]++;
                    if (b1 != 0) planeNonZeroBytes[plane]++;
                }
            }

            TestContext.Out.WriteLine($"=== Color work-area per-plane non-zero bytes (base 0x{videoBase:X6}) ===");
            for (int plane = 0; plane < 4; plane++)
            {
                TestContext.Out.WriteLine(
                    $"  plane {plane} {(plane == 1 ? "(GREEN bit — expected dominant)" : "")}: {planeNonZeroBytes[plane]} non-zero bytes");
            }
        }

        private static void RawProbe(AtariSTMonitor monitor)
        {
            AtariSTMachine machine = new AtariSTMachine();
            if (machine.Cpu68000.State.PC != 0xE00030u)
            {
                Assert.Ignore($"No TOS 2.06 ROM (reset PC=0x{machine.Cpu68000.State.PC:X6}).");
            }

            machine.Monitor = monitor;
            machine.Reset();
            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);

            AtariSTShifter shifter = machine.Shifter;
            byte res = shifter.Resolution;
            uint videoBase = shifter.VideoBaseAddress;

            // ST screen RAM is 32000 bytes in every mode (640x400x1, 640x200x2,
            // and 320x200x4 all pack to 32000 bytes).
            const int ScreenBytes = 32000;

            // RAW read straight from screen memory — NOT through the renderer.
            int rawNonZero = 0;
            for (int i = 0; i < ScreenBytes; i++)
            {
                if (machine.Cpu68000.ReadByteForDebugger(videoBase + (uint)i) != 0)
                    rawNonZero++;
            }
            double rawPct = 100.0 * rawNonZero / ScreenBytes;

            // RENDER-measured fill for direct A/B comparison (synthetic palette:
            // index 0 = black, all others = white → white count = non-index-0).
            int width = res == 2 ? 640 : (res == 1 ? 640 : 320);
            int height = res == 2 ? 400 : 200;
            ushort[] probePalette = new ushort[16];
            probePalette[0] = 0x000;
            for (int i = 1; i < 16; i++) probePalette[i] = 0x777;

            uint[] output = new uint[width * height];
            shifter.RenderFrame(videoBase, res, probePalette, output, width, height);

            const uint Black = 0xFF000000u;
            int renderNonBlack = 0;
            for (int p = 0; p < output.Length; p++)
                if (output[p] != Black) renderNonBlack++;
            double renderPct = 100.0 * renderNonBlack / output.Length;

            TestContext.Out.WriteLine($"=== {monitor} === res={res} base=0x{videoBase:X6}");
            TestContext.Out.WriteLine(
                $"  RAW screen-RAM non-zero bytes = {rawNonZero}/{ScreenBytes} ({rawPct:F1}%)   |   " +
                $"RENDER non-index0 pixels = {renderPct:F1}%");
            TestContext.Out.WriteLine(
                rawPct < 1.0
                    ? "  => RAW RAM is ~EMPTY: the fill WRITES never landed (CPU→RAM write / addressing bug on the colour path)."
                    : (renderPct < 5.0
                        ? "  => RAW RAM HAS data but RENDER ~empty: RenderLowRes 4-bitplane interleave misreads it."
                        : "  => RAW RAM and RENDER agree: this mode fills normally."));
        }

        /// <summary>
        /// Capture every CPU write that lands in screen RAM during boot (via an
        /// attached <see cref="IMemoryStreamer"/> on the physical bus) and report,
        /// per monitor, how many hit the menu-bar band vs the work area, how many
        /// carried a non-zero value, and the PC of the writing instruction.
        /// </summary>
        /// <remarks>
        /// This is the decisive trace for the colour work-area bug. The fill the
        /// desktop runs (VDI <c>vr_recfl</c> → <c>draw_rect</c>) writes the four
        /// interleaved bitplanes; comparing colour vs mono tells us whether, in
        /// colour, the fill (a) never writes the work area, (b) writes it with a
        /// zero value (wrong colour), or (c) writes from a different PC than mono.
        /// </remarks>
        [Test]
        public void ProbeWorkAreaWrites()
        {
            WriteProbe(AtariSTMonitor.Color);
            TestContext.Out.WriteLine(new string('-', 60));
            WriteProbe(AtariSTMonitor.Monochrome);
        }

        /// <summary>
        /// Confirming experiment: boot EMU TOS (which definitively fills the
        /// colour desktop with GREEN — desk/deskapp.c INF_Q5 = GREEN) and read the
        /// VDI fill colour (A5) at the last work-area write. If EmuTOS's A5 is also
        /// 0/white on our emulator, the colour is being zeroed by OUR emulation
        /// upstream of the fill — confirming it is our bug, not a TOS-2.06 default.
        /// EmuTOS's fill PC differs from TOS 2.06, so we capture the LAST non-zero
        /// work-area write rather than filtering on a hard-coded fill PC.
        /// </summary>
        [Test]
        public void ProbeEmuTosFillColour()
        {
            string romFolder = System.IO.Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "ROMs");
            string emutosPath = System.IO.Path.Combine(romFolder, "emutos.img");
            if (!System.IO.File.Exists(emutosPath))
            {
                Assert.Ignore($"No EmuTOS image at {emutosPath} (place EmuTOS 1.4 etos256uk.img there as emutos.img).");
            }

            byte[] emutos = System.IO.File.ReadAllBytes(emutosPath);
            AtariSTMachine machine = new AtariSTMachine("1040");
            Assert.That(machine.LoadTosRom(emutos), Is.True, "EmuTOS 256 KB image must install at $E00000");
            machine.Monitor = AtariSTMonitor.Color;
            machine.Reset();
            if (machine.Cpu68000.State.PC != 0xE00030u)
            {
                Assert.Ignore($"EmuTOS did not reset to $E00030 (PC=0x{machine.Cpu68000.State.PC:X6}).");
            }

            ScreenWriteStreamer streamer = new ScreenWriteStreamer(
                machine.Cpu68000, screenBase: 0x0F8000, screenBytes: 32000, menuBandBytes: 0x1000);
            machine.Cpu68000.State.PhysicalBus!.MemoryStreamer = streamer;
            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);
            machine.Cpu68000.State.PhysicalBus!.MemoryStreamer = null;

            TestContext.Out.WriteLine("=== EmuTOS (colour) — work-area fill content ===");
            TestContext.Out.WriteLine(
                $"  work-area writes={streamer.WorkWrites}  non-zero-value writes={streamer.WorkWritesNonZeroValue}");
            TestContext.Out.WriteLine(
                $"  LAST work write: PC=0x{streamer.LastPc:X6} addr=0x{streamer.LastAddr:X6} val=0x{streamer.LastVal:X8} (A5/D6 are ROM-specific here)");
            // The robust, ROM-agnostic signal is the non-zero-value write count:
            // EmuTOS definitively fills the colour desktop with GREEN, so a correct
            // emulation would show many non-zero (green-bit) writes. Zero non-zero
            // writes => EmuTOS painted an all-white work area on our emulator.
            TestContext.Out.WriteLine(
                streamer.WorkWritesNonZeroValue == 0
                    ? "  => EmuTOS writes the work area ALL ZEROS (white) — its GREEN fill produced no colour on our emulator (CONFIRMS our bug; the colour is lost in our VDI colour path)."
                    : "  => EmuTOS writes non-zero (coloured) data to the work area — colour reaches screen RAM.");
        }

        private static void WriteProbe(AtariSTMonitor monitor)
        {
            AtariSTMachine machine = new AtariSTMachine();
            if (machine.Cpu68000.State.PC != 0xE00030u)
            {
                Assert.Ignore($"No TOS 2.06 ROM (reset PC=0x{machine.Cpu68000.State.PC:X6}).");
            }

            machine.Monitor = monitor;
            machine.Reset();

            // Screen RAM: base 0x0F8000, 32000 bytes. Treat the first 0x1000 bytes
            // as the menu-bar band (top scanlines) and the rest as the work area.
            ScreenWriteStreamer streamer = new ScreenWriteStreamer(
                machine.Cpu68000, screenBase: 0x0F8000, screenBytes: 32000, menuBandBytes: 0x1000);

            machine.Cpu68000.State.PhysicalBus!.MemoryStreamer = streamer;
            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);
            machine.Cpu68000.State.PhysicalBus!.MemoryStreamer = null;

            TestContext.Out.WriteLine($"=== {monitor} ===");
            TestContext.Out.WriteLine(
                $"  screen writes: total={streamer.TotalScreenWrites}  menu-band={streamer.MenuWrites}  " +
                $"work-area={streamer.WorkWrites}  (work non-zero value={streamer.WorkWritesNonZeroValue})");
            TestContext.Out.WriteLine("  first NON-ZERO work-area writes (the fill loop) with fill registers:");
            for (int i = 0; i < streamer.SampleCount; i++)
            {
                TestContext.Out.WriteLine(
                    $"    [{i}] PC=0x{streamer.SamplePc[i]:X6} addr=0x{streamer.SampleAddr[i]:X6} val=0x{streamer.SampleVal[i]:X8} " +
                    $"| A5(colour)=0x{streamer.SampleA5[i]:X8} D6=0x{streamer.SampleD6[i]:X8} " +
                    $"D0=0x{streamer.SampleD0[i]:X8} D1=0x{streamer.SampleD1[i]:X8} D2=0x{streamer.SampleD2[i]:X8}");
            }
            TestContext.Out.WriteLine(
                $"  LAST non-zero work-area write: PC=0x{streamer.LastPc:X6}  addr=0x{streamer.LastAddr:X6}  val=0x{streamer.LastVal:X8}");
        }

        /// <summary>
        /// Disassemble the two screen-write routines the write-trace identified —
        /// the boot-screen draw (~0xE00788) and the desktop work-area fill
        /// (~0xE0E650) — through the translator-aware disassembler, so the
        /// interleaved-plane write loop can be read directly.
        /// </summary>
        [Test]
        public void DisasmFillRoutines()
        {
            AtariSTMachine machine = new AtariSTMachine();
            if (machine.Cpu68000.State.PC != 0xE00030u)
            {
                Assert.Ignore($"No TOS 2.06 ROM (reset PC=0x{machine.Cpu68000.State.PC:X6}).");
            }

            machine.Monitor = AtariSTMonitor.Color;
            machine.Reset();

            global::RetroCore.CPU.MC68K.MC68KDisassembler d =
                (global::RetroCore.CPU.MC68K.MC68KDisassembler)machine.Cpu68000.DebuggerDisassembler!;

            // Low-memory resolution / screen variables the VDI/Line-A read to
            // decide the plane count and fill colour. _sshiftmod ($44C) shadows
            // the Shifter resolution (0=low/4-plane, 1=med/2-plane, 2=high/1-plane);
            // _v_bas_ad ($44E) is the screen base.
            byte sshiftmod = machine.Cpu68000.ReadByteForDebugger(0x44Cu);
            uint vbas = ((uint)machine.Cpu68000.ReadByteForDebugger(0x44Eu) << 24)
                      | ((uint)machine.Cpu68000.ReadByteForDebugger(0x44Fu) << 16)
                      | ((uint)machine.Cpu68000.ReadByteForDebugger(0x450u) << 8)
                      | machine.Cpu68000.ReadByteForDebugger(0x451u);
            TestContext.Out.WriteLine(
                $"Shifter.Resolution={machine.Shifter.Resolution}  _sshiftmod($44C)={sshiftmod}  _v_bas_ad($44E)=0x{vbas:X6}");

            DumpDisasm(d, "fill routine setup + loop", 0xE0E5C0u, 0xE0E660u);
            DumpDisasm(d, "boot-screen draw (control)", 0xE00770u, 0xE007B0u);
        }

        private static void DumpDisasm(
            global::RetroCore.CPU.MC68K.MC68KDisassembler d, string label, uint from, uint to)
        {
            TestContext.Out.WriteLine($"--- {label}: 0x{from:X6}..0x{to:X6} ---");
            System.Collections.Generic.Dictionary<uint, string> lines = d.Disassemble(from, to);
            for (uint a = from; a < to;)
            {
                if (!lines.TryGetValue(a, out string? text))
                {
                    a += 2;
                    continue;
                }
                int len = 2;
                for (int l = 2; l <= 12; l += 2)
                {
                    if (lines.ContainsKey(a + (uint)l)) { len = l; break; }
                }
                string bytes = d.FormatBytes(a, len);
                TestContext.Out.WriteLine($"  0x{a:X6}: {bytes,-22} {text}");
                a += (uint)len;
            }
        }

        /// <summary>
        /// Diagnostic <see cref="IMemoryStreamer"/> that tallies CPU writes landing
        /// in a screen-RAM window, split into a menu-bar band and the work area,
        /// and snapshots the first few work-area writes with their writing PC.
        /// </summary>
        private sealed class ScreenWriteStreamer : IMemoryStreamer
        {
            private readonly MC68KCpu _cpu;
            private readonly uint _lo;
            private readonly uint _hi;
            private readonly uint _menuBandBytes;

            /// <summary>Total writes into the screen-RAM window.</summary>
            public int TotalScreenWrites;
            /// <summary>Writes into the top menu-bar band.</summary>
            public int MenuWrites;
            /// <summary>Writes into the work area (below the menu band).</summary>
            public int WorkWrites;
            /// <summary>Work-area writes whose value was non-zero (i.e. actually set bitplane bits).</summary>
            public int WorkWritesNonZeroValue;

            /// <summary>Writing-instruction PC for the first sampled work-area writes.</summary>
            public readonly uint[] SamplePc = new uint[12];
            /// <summary>Target address for the first sampled work-area writes.</summary>
            public readonly uint[] SampleAddr = new uint[12];
            /// <summary>Widened value for the first sampled work-area writes.</summary>
            public readonly uint[] SampleVal = new uint[12];
            /// <summary>A5 (VDI fill colour) at each sampled work-area write.</summary>
            public readonly uint[] SampleA5 = new uint[12];
            /// <summary>D0 (smeared plane mask) at each sampled work-area write.</summary>
            public readonly uint[] SampleD0 = new uint[12];
            /// <summary>D1 (smeared plane mask) at each sampled work-area write.</summary>
            public readonly uint[] SampleD1 = new uint[12];
            /// <summary>D2 (smeared plane mask) at each sampled work-area write.</summary>
            public readonly uint[] SampleD2 = new uint[12];
            /// <summary>D6 (colour bits being smeared) at each sampled work-area write.</summary>
            public readonly uint[] SampleD6 = new uint[12];
            /// <summary>Number of populated sample slots.</summary>
            public int SampleCount;

            /// <summary>Writing PC of the most-recent non-zero work-area write (final fill state).</summary>
            public uint LastPc;
            /// <summary>Address of the most-recent non-zero work-area write.</summary>
            public uint LastAddr;
            /// <summary>Value of the most-recent non-zero work-area write.</summary>
            public uint LastVal;
            /// <summary>A5 (VDI fill colour) at the most-recent non-zero work-area write.</summary>
            public uint LastA5;
            /// <summary>D6 (colour bits being smeared) at the most-recent non-zero work-area write.</summary>
            public uint LastD6;

            /// <summary>
            /// Construct the streamer over a screen-RAM window.
            /// </summary>
            /// <param name="cpu">CPU whose <c>State.PPC</c> identifies the writing instruction.</param>
            /// <param name="screenBase">First byte of screen RAM.</param>
            /// <param name="screenBytes">Length of screen RAM in bytes.</param>
            /// <param name="menuBandBytes">Byte offset boundary below which a write is the menu-bar band.</param>
            public ScreenWriteStreamer(MC68KCpu cpu, uint screenBase, uint screenBytes, uint menuBandBytes)
            {
                _cpu = cpu;
                _lo = screenBase;
                _hi = screenBase + screenBytes;
                _menuBandBytes = menuBandBytes;
            }

            /// <inheritdoc/>
            public bool IsEnabled => true;

            /// <inheritdoc/>
            /// <remarks>
            /// The ST CPU reaches RAM through its one memory space (space 0, "ST"), so its writes arrive here; screen RAM is counted by address alone, as before the space was passed.
            /// </remarks>
            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space)
            {
                RecordMemoryAccess(address, value, accessType);
            }

            /// <inheritdoc/>
            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType)
            {
                if (accessType != MemoryAccessType.Write) return;
                if (address < _lo || address >= _hi) return;

                TotalScreenWrites++;
                uint offset = address - _lo;
                if (offset < _menuBandBytes)
                {
                    MenuWrites++;
                    return;
                }

                WorkWrites++;

                // Rolling capture of the most-recent work write — including A5,
                // the VDI fill colour — on EVERY work write (zero-valued too).
                // EmuTOS fills the work area with ZERO writes (colour 0), so the
                // non-zero-only capture below would never sample its fill colour;
                // this unconditional capture reads A5 regardless of value.
                LastPc = _cpu.State.PPC;
                LastAddr = address;
                LastVal = value;
                LastA5 = _cpu.State.A5;
                LastD6 = _cpu.State.D6;

                if (value == 0)
                    return;

                // Capture only NON-ZERO work-area writes for the detailed samples
                // — these are the actual content/fill writes (the boot RAM-clear
                // writes zero and is not interesting).
                WorkWritesNonZeroValue++;
                // Sample only writes coming from the desktop work-area FILL
                // routine (0xE0E5C0..0xE0E660) — skip the earlier boot-screen draw
                // (0xE007xx) which otherwise saturates the sample buffer.
                uint ppc = _cpu.State.PPC;
                if (SampleCount < SamplePc.Length && ppc >= 0xE0E5C0u && ppc <= 0xE0E660u)
                {
                    SamplePc[SampleCount] = _cpu.State.PPC;
                    SampleAddr[SampleCount] = address;
                    SampleVal[SampleCount] = value;
                    // Register snapshot: A5 = the fill colour the VDI passed in
                    // (D6 reloads from it each plane); D0/D1/D2 = the smeared
                    // per-plane masks; D4/D5 = the AND masks. This reveals whether
                    // the colour is GREEN (index 2) or monochrome (0 / all-1s).
                    SampleA5[SampleCount] = _cpu.State.A5;
                    SampleD0[SampleCount] = _cpu.State.D0;
                    SampleD1[SampleCount] = _cpu.State.D1;
                    SampleD2[SampleCount] = _cpu.State.D2;
                    SampleD6[SampleCount] = _cpu.State.D6;
                    SampleCount++;
                }
            }
        }

        /// <summary>
        /// Boot COLOUR once and sample the screen-RAM fill percentage at rising
        /// instruction counts. A plateau = the colour desktop draw is complete
        /// (and wrong); a rising curve = it is merely slow / still drawing.
        /// </summary>
        [Test]
        public void ProbeColorProgressive()
        {
            AtariSTMachine machine = new AtariSTMachine();
            if (machine.Cpu68000.State.PC != 0xE00030u)
            {
                Assert.Ignore($"No TOS 2.06 ROM (reset PC=0x{machine.Cpu68000.State.PC:X6}).");
            }

            machine.Monitor = AtariSTMonitor.Color;
            machine.Reset();

            for (int checkpoint = 1; checkpoint <= 12; checkpoint++)
            {
                machine.Run(BootChunk);   // +20M instructions each checkpoint

                AtariSTShifter shifter = machine.Shifter;
                byte res = shifter.Resolution;
                int width = res == 2 ? 640 : (res == 1 ? 640 : 320);
                int height = res == 2 ? 400 : 200;

                ushort[] probePalette = new ushort[16];
                probePalette[0] = 0x000;
                for (int i = 1; i < 16; i++) probePalette[i] = 0x777;

                uint[] output = new uint[width * height];
                shifter.RenderFrame(shifter.VideoBaseAddress, res, probePalette, output, width, height);

                const uint Black = 0xFF000000u;
                int nonZero = 0;
                for (int p = 0; p < output.Length; p++)
                    if (output[p] != Black) nonZero++;

                double pct = 100.0 * nonZero / output.Length;
                TestContext.Out.WriteLine(
                    $"+{checkpoint * 20}M instr: PC=0x{machine.Cpu68000.State.PC:X6} res={res} " +
                    $"base=0x{shifter.VideoBaseAddress:X6} non-index0={pct:F1}%");
            }
        }

        private static void Probe(AtariSTMonitor monitor)
        {
            AtariSTMachine machine = new AtariSTMachine();
            if (machine.Cpu68000.State.PC != 0xE00030u)
            {
                Assert.Ignore($"No TOS 2.06 ROM (reset PC=0x{machine.Cpu68000.State.PC:X6}).");
            }

            // Select the monitor BEFORE boot (GPIP7 is sampled live from it) and
            // re-reset so TOS reads the sense line cleanly from power-on.
            machine.Monitor = monitor;
            machine.Reset();
            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);

            AtariSTShifter shifter = machine.Shifter;
            byte res = shifter.Resolution;
            uint videoBase = shifter.VideoBaseAddress;

            TestContext.Out.WriteLine($"=== {monitor} ===");
            TestContext.Out.WriteLine($"PC=0x{machine.Cpu68000.State.PC:X6}  resolution={res}  videoBase=0x{videoBase:X6}");

            // Dump the live 16-entry palette as ARGB (what GEM actually programmed).
            ushort[] palette = shifter.Palette;
            for (int i = 0; i < 16; i++)
            {
                uint argb = AtariSTShifter.PaletteToArgb(palette[i]);
                TestContext.Out.WriteLine($"  palette[{i,2}] = ST 0x{palette[i]:X3}  ARGB 0x{argb:X8}");
            }

            // Probe screen RAM: render the LIVE screen through the Shifter with a
            // synthetic palette — index 0 = black, indices 1..15 = white — so the
            // white-pixel count = number of non-zero bitplane pixels in screen RAM.
            int width = res == 2 ? 640 : (res == 1 ? 640 : 320);
            int height = res == 2 ? 400 : 200;

            ushort[] probePalette = new ushort[16];
            probePalette[0] = 0x000;                 // index 0 → black
            for (int i = 1; i < 16; i++)
                probePalette[i] = 0x777;             // index 1..15 → white

            uint[] output = new uint[width * height];
            shifter.RenderFrame(videoBase, res, probePalette, output, width, height);

            const uint Black = 0xFF000000u;
            int nonZeroPixels = 0;
            int distinctRealColours = CountDistinctNonBlackInLiveRender(shifter, videoBase, res, palette, width, height);
            for (int p = 0; p < output.Length; p++)
            {
                if (output[p] != Black)
                    nonZeroPixels++;
            }

            double pct = output.Length == 0 ? 0 : (100.0 * nonZeroPixels / output.Length);
            TestContext.Out.WriteLine(
                $"  screen-RAM non-zero bitplane pixels = {nonZeroPixels}/{output.Length} ({pct:F1}%)  " +
                $"distinct real palette colours in frame = {distinctRealColours}");
            TestContext.Out.WriteLine(
                nonZeroPixels == 0
                    ? "  => screen RAM at videoBase is BLANK (all index 0) — GEM drew nothing here."
                    : "  => screen RAM HAS content; if the live frame still looks white the palette/render is the issue.");
        }

        // Render the live screen with the REAL palette and count how many distinct
        // non-black ARGB values appear — a quick read on whether the frame is a
        // single flat colour (uniform) or actually varied desktop content.
        private static int CountDistinctNonBlackInLiveRender(
            AtariSTShifter shifter, uint videoBase, byte res, ushort[] palette, int width, int height)
        {
            uint[] output = new uint[width * height];
            shifter.RenderFrame(videoBase, res, palette, output, width, height);

            // Up to 16 distinct values possible; track them in a small fixed array.
            uint[] seen = new uint[16];
            int seenCount = 0;
            for (int p = 0; p < output.Length; p++)
            {
                uint v = output[p];
                bool found = false;
                for (int s = 0; s < seenCount; s++)
                {
                    if (seen[s] == v) { found = true; break; }
                }
                if (!found && seenCount < seen.Length)
                {
                    seen[seenCount] = v;
                    seenCount++;
                }
            }
            return seenCount;
        }
    }
}
