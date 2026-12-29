//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun4c;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The Sun-4c SPARCstations as the RetroCore app sees them: in the machine list, started
    /// through the host with their PROM from the media folder, and fed by the host mouse.
    /// </summary>
    /// <remarks>
    /// The PROMs come from the user's media folder (Machines\Sun4c\ROMs). A missing PROM raises
    /// the host's missing-ROM notice, and the start test fails on it rather than skipping.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class Sun4cMachinesInTheHostTests
    {
        private static readonly string[] s_ids =
        {
            "sun4c", "sun4c-ss1", "sun4c-ss1p", "sun4c-ipc", "sun4c-ipx",
        };

        [Test]
        public void TheMachineList_HoldsEverySun4cModel()
        {
            RetroCoreHost host = NewHost();
            try
            {
                for (int i = 0; i < s_ids.Length; i++)
                {
                    MachineCatalogueEntry? entry = host.Catalogue.FindById(s_ids[i]);
                    Assert.That(entry, Is.Not.Null, s_ids[i] + " is not in the machine list");
                    Assert.That(entry!.Family, Is.EqualTo("SPARC"), s_ids[i]);
                    Assert.That(entry.FolderName, Is.EqualTo("Sun4c"), s_ids[i]);
                }
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        public void EverySun4cModel_StartsThroughTheHost_WithItsProm_AndRuns()
        {
            for (int i = 0; i < s_ids.Length; i++)
            {
                RetroCoreHost host = NewHost();
                try
                {
                    host.RunCommand("machine.start " + s_ids[i]);
                    long instructions = WaitForInstructions(host, 10000);
                    Assert.That(host.Session.CurrentEntry?.Id, Is.EqualTo(s_ids[i]), s_ids[i] + " did not attach");
                    Assert.That(host.Engine.HasNotice, Is.False, s_ids[i] + ": " + host.Engine.NoticeText);
                    Assert.That(instructions, Is.GreaterThan(0), s_ids[i] + " ran no instructions");

                    bool romLoaded = false;
                    host.Engine.Invoke(() => romLoaded = ((Sun4cMachine)host.Engine.CurrentMachine!).IsRomLoaded);
                    Assert.That(romLoaded, Is.True, s_ids[i] + " runs without its PROM");
                }
                finally
                {
                    host.Shutdown();
                }
            }
        }

        [Test]
        public void TheSS1Plus_PrintsItsBanner_OnTheHostsConsole()
        {
            RetroCoreHost host = NewHost();
            try
            {
                // With its cgthree and that card's PROM the banner goes to the screen. No PROM of a
                // bwtwo card exists here, so with that card the machine's console is ttya.
                host.RunCommand("machine.start sun4c-ss1p --args \"--display=bwtwo\"");
                const string Banner = "SPARCstation 1+, Type-4 Keyboard";
                string text = "";
                Stopwatch clock = Stopwatch.StartNew();
                while (!text.Contains(Banner, StringComparison.Ordinal) && clock.ElapsedMilliseconds < 120000)
                {
                    Thread.Sleep(200);
                    text = ConsoleText(host);
                }
                Assert.That(text, Does.Contain(Banner), "ttya so far: " + text);
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        public void TheHostMouse_ReachesTheSunMouse()
        {
            RetroCoreHost host = NewHost();
            try
            {
                host.RunCommand("machine.start sun4c-ss1p");
                WaitForInstructions(host, 10000);

                bool hostCursor = false;
                host.Engine.Invoke(() => hostCursor = HostCursorPolicy.HidesHostCursor(host.Engine.CurrentMachine!));
                Assert.That(hostCursor, Is.False, "the PROM draws no pointer, so the host cursor stays visible by default");

                // The event the display control makes for a relative move with the left button.
                Assert.That(host.Engine.Input.TryEnqueue(HostInputEvent.Pointer(5, 3, true, false, false)), Is.True);

                byte header = 0;
                Stopwatch clock = Stopwatch.StartNew();
                while (header != 0x83 && clock.ElapsedMilliseconds < 5000)
                {
                    Thread.Sleep(10);
                    host.Engine.Invoke(() => header = ((Sun4cMachine)host.Engine.CurrentMachine!).Mouse.LastButtonByte);
                }
                // Mouse Systems header: 0x80 plus the three button bits, a pressed button reads 0.
                Assert.That(header, Is.EqualTo((byte)0x83), "the host's mouse packet never left the Sun mouse");
            }
            finally
            {
                host.Shutdown();
            }
        }

        private static RetroCoreHost NewHost()
        {
            // No MCP listener, no background services: a test must not bind a port.
            RetroCoreHost.SuppressBackgroundServices = true;
            return new RetroCoreHost();
        }

        // Waits until the attached machine's CPU has run something, and returns how much.
        private static long WaitForInstructions(RetroCoreHost host, int milliseconds)
        {
            long count = 0;
            Stopwatch clock = Stopwatch.StartNew();
            while (count == 0 && clock.ElapsedMilliseconds < milliseconds)
            {
                host.Engine.TryInvoke(() =>
                {
                    MachineBase? m = host.Engine.CurrentMachine;
                    if (m != null && m.Cpu != null) count = (long)m.Cpu.TotalInstructionsExecuted;
                }, 500);
                if (count == 0) Thread.Sleep(50);
            }
            return count;
        }

        // What the machine has written to its primary console (ttya) so far.
        private static string ConsoleText(RetroCoreHost host)
        {
            StringBuilder text = new StringBuilder();
            host.Engine.TryInvoke(() =>
            {
                if (host.Engine.CurrentMachine?.PrimaryConsolePort is IConsoleHistory history)
                {
                    history.ReplayHistory(b =>
                    {
                        if (b >= 0x20 && b < 0x7F) text.Append((char)b);
                        else if (b == '\n') text.Append('\n');
                    });
                }
            }, 500);
            return text.ToString();
        }
    }
}
