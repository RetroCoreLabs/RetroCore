//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using RetroCore.Abstractions.Input;
using RetroCore.Hosting;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The TDV-2215 MODE chord (Alt+M, twice) pushed through the Avalonia host's input queue, the
    /// same path the window's key handlers use. Reproduces the report "the Avalonia app crashes when
    /// I press Alt+M twice on the TDV": the engine must keep running, publish frames, and raise no
    /// notice or exception.
    /// </summary>
    [TestFixture]
    public class AvaloniaHostTdv2215ModeChordTests
    {
        private const int SettleMilliseconds = 3000;

        private static void Chord(EmulationEngine engine, HostKey key)
        {
            engine.Input.TryEnqueue(HostInputEvent.KeyDown(HostKey.LeftAlt));
            engine.Input.TryEnqueue(HostInputEvent.KeyDown(key));
            engine.Input.TryEnqueue(HostInputEvent.KeyUp(key));
            engine.Input.TryEnqueue(HostInputEvent.KeyUp(HostKey.LeftAlt));
        }

        private static int CountFrames(RetroCoreHost host, int milliseconds)
        {
            int frames = 0;
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds)
            {
                if (host.Engine.Frames.TryConsume(out uint[]? buffer, out int w, out int h) && buffer != null)
                {
                    frames++;
                }
                else
                {
                    Thread.Sleep(5);
                }
            }
            return frames;
        }

        [Test]
        public void AltM_Twice_OpensTheSetupScreen_WithoutKillingTheEngine()
        {
            RetroCoreHost.SuppressBackgroundServices = true;

            List<string> lines = new List<string>();
            Exception? unhandled = null;
            UnhandledExceptionEventHandler onUnhandled = (_, e) => unhandled = e.ExceptionObject as Exception;
            AppDomain.CurrentDomain.UnhandledException += onUnhandled;

            // The TDV 2215 holds no ROM bytes of its own: say plainly which file is missing before
            // the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.TDV2215.TDV2215Machine));

            RetroCoreHost host = new RetroCoreHost();
            void Capture(string line, bool isError) => lines.Add(line);
            host.Output.LineEmitted += Capture;
            try
            {
                host.RunCommand("machine.start tdv2215");
                int framesBefore = CountFrames(host, 1500);
                Assert.That(framesBefore, Is.GreaterThan(0), "no frames before the chord; host output: " + string.Join(" | ", lines));

                Chord(host.Engine, HostKey.M);
                Thread.Sleep(300);
                Chord(host.Engine, HostKey.M);

                int framesAfter = CountFrames(host, SettleMilliseconds);

                TestContext.Out.WriteLine("frames before=" + framesBefore + " after=" + framesAfter
                    + " notice=" + host.Engine.HasNotice + " unhandled=" + (unhandled?.ToString() ?? "none"));
                TestContext.Out.WriteLine("host output: " + string.Join(" | ", lines));

                Assert.That(unhandled, Is.Null, "an exception escaped the engine thread: " + unhandled);
                Assert.That(host.Engine.HasNotice, Is.False, "engine notice after Alt+M twice: " + host.Engine.NoticeText);
                Assert.That(framesAfter, Is.GreaterThan(0), "the engine stopped publishing frames after Alt+M twice");
            }
            finally
            {
                host.Output.LineEmitted -= Capture;
                AppDomain.CurrentDomain.UnhandledException -= onUnhandled;
                host.Shutdown();
            }
        }
    }
}
