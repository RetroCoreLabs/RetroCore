//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Where does the Sun-3 actually put its boot output — the framebuffer, or the serial console?
    ///
    /// <para>It matters because the Sun-3 is BOTH <c>IGraphicsMachine</c> and
    /// <c>IConsoleHost</c>, and <c>EmulationEngine.ActiveDisplay</c> prefers a machine's own
    /// framebuffer whenever it has one. If the PROM writes its banner to ttya instead of the
    /// bwtwo, the host faithfully shows an empty framebuffer while the thing the user wants to
    /// read sits unshown on the console port. The machine's own documentation says the banner,
    /// memory test and <c>ok&gt;</c> prompt all land on ttya.</para>
    ///
    /// <para>It also dumps the framebuffer to a file, because a 99%-lit screen might be a
    /// uniform field or dark text on a white ground — the ratio alone cannot tell those apart
    /// and they mean opposite things.</para>
    /// </summary>
    [TestFixture]
    [Category("Diagnostic")]
    [NonParallelizable]
    public class Sun3ConsoleVsFramebufferDiagTests
    {
        /// <summary>Where the framebuffer dump is written for inspection.</summary>
        private static string DumpPath => Path.Combine(TestContext.CurrentContext.WorkDirectory, "sun3-fb.ppm");

        [Test]
        public void WhereDoesTheSun3WriteItsBootOutput()
        {
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();

            try
            {
                host.RunCommand("machine.start sun3");
                Thread.Sleep(20000);

                uint[]? frame = host.Engine.ActiveDisplay?.GetDisplayBuffer();
                int pixels = frame?.Length ?? 0;
                int lit = 0;
                if (frame != null)
                {
                    for (int i = 0; i < frame.Length; i++)
                    {
                        if ((frame[i] & 0x00FFFFFFu) != 0) lit++;
                    }
                }

                TestContext.Out.WriteLine("ActiveDisplay : " + (host.Engine.ActiveDisplay?.Name ?? "NULL"));
                TestContext.Out.WriteLine("framebuffer   : " + lit + "/" + pixels + " lit");

                StringBuilder console = new StringBuilder();
                object? port = host.Engine.CurrentMachine?.PrimaryConsolePort;
                if (port is IConsoleHistory history)
                {
                    history.ReplayHistory(b =>
                    {
                        if (b == '\r') return;
                        console.Append(b >= 0x20 && b < 0x7F ? (char)b : (b == '\n' ? '\n' : '.'));
                    });
                }

                TestContext.Out.WriteLine("console port  : " + (port == null ? "NULL" : port.GetType().Name));
                TestContext.Out.WriteLine("console bytes : " + console.Length);
                TestContext.Out.WriteLine("---- console output ----");
                TestContext.Out.WriteLine(console.ToString());
                TestContext.Out.WriteLine("---- end ----");

                if (frame != null && pixels > 0 && host.Engine.ActiveDisplay != null)
                {
                    DumpPpm(frame, host.Engine.ActiveDisplay.Capabilities.Width,
                        host.Engine.ActiveDisplay.Capabilities.Height);
                }

                Assert.Pass("Report written to the test output.");
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>Write an ARGB frame out as a binary PPM so it can be viewed.</summary>
        /// <param name="frame">ARGB pixels.</param>
        /// <param name="width">Frame width.</param>
        /// <param name="height">Frame height.</param>
        private static void DumpPpm(uint[] frame, int width, int height)
        {
            if (width <= 0 || height <= 0) return;

            Directory.CreateDirectory(Path.GetDirectoryName(DumpPath)!);

            using FileStream fs = File.Create(DumpPath);

            byte[] header = Encoding.ASCII.GetBytes("P6\n" + width + " " + height + "\n255\n");
            fs.Write(header, 0, header.Length);

            byte[] row = new byte[width * 3];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = (y * width) + x;
                    uint p = index < frame.Length ? frame[index] : 0u;
                    row[(x * 3) + 0] = (byte)((p >> 16) & 0xFF);
                    row[(x * 3) + 1] = (byte)((p >> 8) & 0xFF);
                    row[(x * 3) + 2] = (byte)(p & 0xFF);
                }
                fs.Write(row, 0, row.Length);
            }

            TestContext.Out.WriteLine("wrote " + DumpPath + " (" + width + "x" + height + ")");
        }
    }
}
