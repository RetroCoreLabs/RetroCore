//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Hosting;
using RetroCore.Desktop.Controls;
using NUnit.Framework;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// What the drawn System/360 Model 50 panel costs while the machine is busy: the machine's speed
    /// with the panel watched and not, and the window thread's time and memory for one picture.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    [Category("Performance")]
    public sealed class S370PanelWindowSpeedTests
    {
        /// <summary>Three seconds each: no panel, the panel drawn 30 times a second.</summary>
        [AvaloniaTest]
        [Explicit("Runs for seconds and measures this host")]
        public void Busy_machine_with_the_drawn_Model_50_panel()
        {
            using System370Machine machine = NewMachine();
            using EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            engine.Start();
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 3000) System.Threading.Thread.Sleep(10);
            string without = machine.HostSpeedMeter.Describe();

            OperatorPanelControl panel = new OperatorPanelControl();
            Window window = new Window { Width = 1300, Height = 900, Content = panel };
            window.Show();
            panel.ShowMachine(machine);
            Dispatcher.UIThread.RunJobs();
            int frames = 0;
            long update = 0;
            long record = 0;
            DrawingGroup drawing = new DrawingGroup();
            long memory = GC.GetAllocatedBytesForCurrentThread();
            RenderTargetBitmap picture = new RenderTargetBitmap(new PixelSize(1300, 900));
            watch.Restart();
            while (watch.ElapsedMilliseconds < 3000)
            {
                if (machine.PanelValues.TryTake(out OperatorPanelSnapshot snap))
                {
                    long at = Stopwatch.GetTimestamp();
                    panel.Update(snap);
                    using (DrawingContext context = drawing.Open()) panel.Render(context);
                    record += Stopwatch.GetTimestamp() - at;
                    picture.Render(panel);
                    update += Stopwatch.GetTimestamp() - at;
                    frames++;
                }

                System.Threading.Thread.Sleep(33);
            }

            memory = GC.GetAllocatedBytesForCurrentThread() - memory;
            string with = machine.HostSpeedMeter.Describe();
            engine.Stop();
            panel.Detach();
            window.Close();
            TestContext.Out.WriteLine("no panel: " + without);
            TestContext.Out.WriteLine("panel drawn: " + with);
            TestContext.Out.WriteLine(frames + " pictures, " + (update * 1000.0 / Stopwatch.Frequency / Math.Max(1, frames)).ToString("0.00")
                + " ms each on the window thread, of it " + (record * 1000.0 / Stopwatch.Frequency / Math.Max(1, frames)).ToString("0.00")
                + " ms to work out what to draw, " + (memory / Math.Max(1, frames) / 1024) + " KB each");
            Assert.That(frames, Is.GreaterThan(10));
        }

        /// <summary>A machine with the Model 50 panel and a loop at 700, started.</summary>
        /// <returns>The machine.</returns>
        private static System370Machine NewMachine()
        {
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--panel=360-50" });
            uint[] loop = { 0x58100800, 0x5A100804, 0x50100808, 0x47F00700 };
            for (int n = 0; n < loop.Length; n++) BinaryPrimitives.WriteUInt32BigEndian(m.MainStorage.AsSpan(0x700 + (n * 4)), loop[n]);
            m.S370.Registers.Psw = 0x000C000000000700ul;
            m.PressStartKey();
            return m;
        }
    }
}
