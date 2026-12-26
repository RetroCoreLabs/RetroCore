//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Machines.M68000.Tests
{
    /// <summary>
    /// Verifies that the Generic 68K machine renders Tiny BASIC banner text into
    /// the terminal display framebuffer and saves a PPM snapshot as a test
    /// artifact so the user can visually confirm the SDL window will show text.
    /// </summary>
    [TestFixture]
    public class Machine68000FramebufferTest
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the Tiny BASIC image is
        /// not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Machine68000));
        }

        [Test]
        public void Boot_RendersBannerToFramebuffer()
        {
            Machine68000 machine = new Machine68000();
            machine.Run(maxInstructions: 200_000);

            IDisplayChip display = machine.Display;
            uint[]? frame = display.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null, "Framebuffer should be available.");

            DisplayCapabilities caps = display.Capabilities;
            Assert.That(frame!.Length, Is.EqualTo(caps.Width * caps.Height),
                $"Framebuffer length should be {caps.Width}x{caps.Height} = {caps.Width * caps.Height}");

            // Count non-black pixels — at minimum the banner should produce a lot of them.
            int nonBlack = 0;
            for (int i = 0; i < frame.Length; i++)
            {
                if (frame[i] != 0xFF000000) nonBlack++;
            }
            TestContext.Out.WriteLine($"Framebuffer is {caps.Width}x{caps.Height}, {nonBlack} non-black pixels.");
            Assert.That(nonBlack, Is.GreaterThan(0),
                "Expected at least one foreground pixel after Tiny BASIC banner.");

            // Dump as a PPM (P6 binary) so the user can open it and confirm visuals.
            string outDir = TestContext.CurrentContext.WorkDirectory;
            string ppmPath = Path.Combine(outDir, "Machine68000_boot_framebuffer.ppm");
            SaveArgbAsPpm(ppmPath, frame, caps.Width, caps.Height);
            TestContext.AddTestAttachment(ppmPath, "Tiny BASIC framebuffer snapshot");
            TestContext.Out.WriteLine($"PPM snapshot saved to: {ppmPath}");
        }

        private static void SaveArgbAsPpm(string path, uint[] argb, int width, int height)
        {
            using FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            // PPM "P6" binary RGB header
            byte[] header = System.Text.Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
            fs.Write(header, 0, header.Length);
            byte[] row = new byte[width * 3];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    uint p = argb[y * width + x];
                    row[x * 3 + 0] = (byte)((p >> 16) & 0xFF); // R
                    row[x * 3 + 1] = (byte)((p >> 8) & 0xFF);  // G
                    row[x * 3 + 2] = (byte)(p & 0xFF);         // B
                }
                fs.Write(row, 0, row.Length);
            }
        }
    }
}
