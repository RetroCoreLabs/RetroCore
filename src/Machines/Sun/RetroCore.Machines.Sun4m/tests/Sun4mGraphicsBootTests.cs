//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Validates that Sun-4m boots OpenBIOS into <b>graphics</b> mode when
    /// the cgthree FCode ROM (<c>QEMU,cgthree.bin</c>) is present in the
    /// host's media root. The serial-mode boot test
    /// (<see cref="Sun4mPcHistogramTests"/>) covers the no-FCode path.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What "graphics mode" means in OpenBIOS:
    /// </para>
    /// <list type="number">
    ///   <item><description>SBus slot 3 probe reads byte 0 of <c>0x50000000</c>, sees <c>0xF1</c> (FCode start byte), executes the FCode program.</description></item>
    ///   <item><description>The FCode program registers a <c>display</c> device in the OBP device tree.</description></item>
    ///   <item><description><c>setup_stdin_stdout()</c> in <c>arch/sparc32/openbios.c</c> finds the display node via <c>dt_iterate_type(0, "display")</c> and picks <c>output-device=screen</c> instead of <c>ttya</c>.</description></item>
    ///   <item><description>OpenBIOS then paints the banner into the framebuffer at <c>0x50800000</c> instead of (or in addition to) the SCC.</description></item>
    /// </list>
    /// <para>
    /// We validate steps (1)-(4) by:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>Constructing the machine via parameterless ctor — which auto-loads from <c>%MyDocuments%\RetroCore\Machines\Sun4m\Fcode\QEMU,cgthree.bin</c>.</description></item>
    ///   <item><description>Tapping the framebuffer's underlying byte[] before boot, then checking after 2 B instructions that at least one byte was written (banner text painted = non-zero bytes).</description></item>
    ///   <item><description>Capturing ttya separately — graphics-mode ttya should be silent of the banner because OpenBIOS now routes printk to the screen.</description></item>
    /// </list>
    /// <para>
    /// Fails (it used to fall Inconclusive, which hid the gap) when either the PROM or the
    /// FCode ROM file is not on disk. The host has to populate
    /// <c>%MyDocuments%\RetroCore\Machines\Sun4m\</c> with both before
    /// this test produces signal.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Sun4mGraphicsBootTests
    {
        [Test]
        public void SS5_OpenBIOSBootsToGraphics_FramebufferWritten()
        {
            // Resolve via the same data folder the parameterless ctor uses.
            string root = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "Sun4m");

            string promDir = Path.Combine(root, "ROMs");
            string fcodeDir = Path.Combine(root, "Fcode");
            string promPath = Path.Combine(promDir, "openbios-sparc32");
            string fcodePath = Path.Combine(fcodeDir, "QEMU,cgthree.bin");
            if (!File.Exists(promPath))
            {
                Assert.Fail($"OpenBIOS PROM not at {promPath}. Drop pc-bios/openbios-sparc32 there.");
                return;
            }
            if (!File.Exists(fcodePath))
            {
                Assert.Fail(
                    $"FCode ROM not in {fcodeDir}\\QEMU,cgthree.bin. Without it OpenBIOS won't detect a display " +
                    "and will fall back to serial — which is what Sun4mPcHistogramTests covers.");
                return;
            }

            // OpenBIOS with the FCode ROM.
            Sun4mMachine machine = new Sun4mMachine("openbios", File.ReadAllBytes(promPath), File.ReadAllBytes(fcodePath));

            // Tap ttya so we can compare its content (graphics-mode should
            // be QUIETER than serial-mode — banner goes to screen).
            System.Text.StringBuilder ttya = new System.Text.StringBuilder();
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if (b >= 0x20 && b < 0x7F) ttya.Append((char)b);
                else if (b == (byte)'\n' || b == (byte)'\r' || b == (byte)'\t') ttya.Append((char)b);
            };

            // Reach into the cgthree's VRAM byte[] to count non-zero pixels
            // after boot. The framebuffer is 1152*900 = ~1 MB; if OpenBIOS
            // painted anything, at least one byte will be non-zero.
            IMemoryDevice? vram = machine.DisplayChip?.GetType()
                .GetProperty("Vram")?.GetValue(machine.DisplayChip) as IMemoryDevice;
            Assert.That(vram, Is.Not.Null, "Sun-4m machine must expose its cgthree VRAM as IMemoryDevice");

            machine.Reset();

            // Runs until the banner, the "Trying disk" lines and the "0 >" prompt are drawn.
            const int InstructionBudget = 2_000_000_000;
            const int LookEvery = 1 << 22;
            const int PromptPixels = 3000;
            int executed = 0;
            int drawn = 0;
            for (int i = 0; i < InstructionBudget; i++)
            {
                if (machine.Sparc.State.HaltedFlag != 0) break;
                machine.Step();
                executed++;
                if (executed % LookEvery != 0) continue;
                int pixels = FrameProof.DifferingPixels(((IGraphicsMachine)machine).Display);
                if (pixels != drawn)
                {
                    drawn = pixels;
                    TestContext.Out.WriteLine($"[graphics-boot] {executed:N0} instr, {machine.DeviceScheduler!.CurrentTime.Nanoseconds / 1_000_000:N0} ms of machine time: {pixels:N0} pixels drawn");
                }
                if (pixels >= PromptPixels) break;
            }

            // Count VRAM non-zero bytes by reading through the IMemoryDevice
            // surface (it sits at PA 0x50800000 in the bus map — but reading
            // through Bus.ReadMemory would need ASI bookkeeping, so read the
            // device directly).
            int painted = 0;
            uint scanLimit = vram!.EndAddress - vram.StartAddress + 1;
            for (uint addr = vram.StartAddress; addr <= vram.EndAddress && scanLimit-- > 0; addr++)
            {
                if (vram.ReadByte(addr) != 0) { painted++; if (painted > 100) break; }
            }

            TestContext.Out.WriteLine($"[graphics-boot] {executed:N0} instr retired, final PC 0x{machine.Sparc.State.PC:X8}");
            TestContext.Out.WriteLine($"[graphics-boot] ttya ({ttya.Length} bytes): {ttya}");
            TestContext.Out.WriteLine($"[graphics-boot] VRAM non-zero bytes (cap 100): {painted}");

            Assert.That(painted, Is.GreaterThan(0),
                "OpenBIOS must paint at least one pixel into VRAM in graphics mode. Zero non-zero bytes " +
                "means the FCode ROM probably didn't execute or didn't register a display device, so OBP " +
                "fell back to ttya — check that QEMU,cgthree.bin starts with 0xF1.");
            // A non-zero count passes on one stray pixel; the saved and measured frame does not.
            // OpenBIOS draws white text on black: its banner, "Trying disk" lines and the "0 >"
            // prompt light 3113 of 786432 pixels (0.40%, measured 2026-10-29). 0.2% is about three
            // full text lines, so the banner must be on screen; a blank screen or a few stray
            // pixels fails.
            FrameProof.AssertShowsSomething(((IGraphicsMachine)machine).Display, "SS5_OpenBIOSBootsToGraphics", 0.002);
        }
    }
}
