//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Answers ONE question: after booting the real ROM, does the Mac IIci put anything on
    /// screen?
    ///
    /// <para>Every other display test in this package either hand-fills VRAM and checks the RBV
    /// renderer (<c>DisplayBuffer_RendersNonBlack_FromFixedVramBaseFramebuffer</c>) or dumps the
    /// buffer as diagnostic text. None of them boots the ROM and then asserts that pixels
    /// appeared, so the whole suite can pass with a permanently blank screen.</para>
    ///
    /// <para>Diagnostic, not a gate: it reports what it finds and writes a PPM you can open.
    /// The point is to tell two very different faults apart — the machine produces no pixels
    /// (an emulation problem) versus the machine produces pixels the host never shows (a host
    /// wiring problem).</para>
    /// </summary>
    [TestFixture]
    public class MacIIciFramebufferDiagnostic
    {
        [Test]
        public void Diag_RealRomBoot_ProducesPixels()
        {
            // Resolve the ROM through the SAME path API the running machine uses, rather than a
            // hardcoded folder. On this box MyDocuments is redirected into OneDrive, and there is
            // a second, ROM-less RetroCore tree under the non-redirected Documents — hardcoding
            // either one tells you nothing about what the real machine sees.
            string romsRoot = RetroCorePaths.GetMachineRomsRoot(typeof(MacIIciMachine));
            string machineHome = RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));
            TestContext.Out.WriteLine("Machine home : " + machineHome);
            TestContext.Out.WriteLine("ROMs root    : " + romsRoot);

            if (!Directory.Exists(romsRoot) || Directory.GetFiles(romsRoot).Length == 0)
            {
                Assert.Ignore("No ROMs at " + romsRoot + " — cannot judge the display without one.");
            }

            MacIIciMachine machine = new MacIIciMachine();
            bool loaded = machine.TryLoadRomFromDirectory(machineHome);
            TestContext.Out.WriteLine("ROM loaded   : " + loaded);
            Assert.That(loaded, Is.True, "Could not load a Mac IIci ROM from " + romsRoot);

            machine.Reset();
            TestContext.Out.WriteLine($"Reset PC     : 0x{machine.Cpu68030.State.PC:X8}");

            machine.Run(maxInstructions: 20_000_000);

            TestContext.Out.WriteLine($"PC after run : 0x{machine.Cpu68030.State.PC:X8}");

            uint[]? fb = machine.Display.GetDisplayBuffer();
            if (fb == null)
            {
                TestContext.Out.WriteLine("RESULT: GetDisplayBuffer() returned NULL — no framebuffer at all.");
                Assert.Fail("Mac IIci produced no framebuffer after booting the real ROM.");
                return;
            }

            int w = machine.Rbv.HorizontalResolution;
            int h = machine.Rbv.VerticalResolution;
            int nonBlack = 0;
            for (int i = 0; i < fb.Length; i++)
            {
                if ((fb[i] & 0x00FFFFFFu) != 0) nonBlack++;
            }

            TestContext.Out.WriteLine($"Framebuffer  : {w}x{h} ({fb.Length} px), {nonBlack} non-black");

            string ppm = Path.Combine(TestContext.CurrentContext.WorkDirectory, "MacIIci_boot_framebuffer.ppm");
            SaveArgbAsPpm(ppm, fb, w, h);
            TestContext.Out.WriteLine("PPM snapshot : " + ppm);

            Assert.That(nonBlack, Is.GreaterThan(0),
                "Mac IIci booted the real ROM but every pixel is black — nothing was drawn.");
        }

        /// <summary>Write an ARGB buffer as a binary P6 PPM so the frame can be opened / read back.</summary>
        /// <param name="path">Destination file.</param>
        /// <param name="argb">Source pixels, one packed ARGB value each.</param>
        /// <param name="width">Frame width in pixels.</param>
        /// <param name="height">Frame height in pixels.</param>
        private static void SaveArgbAsPpm(string path, uint[] argb, int width, int height)
        {
            using FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            byte[] header = System.Text.Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
            fs.Write(header, 0, header.Length);
            byte[] row = new byte[width * 3];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    uint p = argb[y * width + x];
                    int o = x * 3;
                    row[o] = (byte)((p >> 16) & 0xFF);
                    row[o + 1] = (byte)((p >> 8) & 0xFF);
                    row[o + 2] = (byte)(p & 0xFF);
                }
                fs.Write(row, 0, row.Length);
            }
        }
    }
}
