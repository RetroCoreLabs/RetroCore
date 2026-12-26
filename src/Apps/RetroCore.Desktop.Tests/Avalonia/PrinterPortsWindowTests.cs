//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using RetroCore.Desktop.Themes;
using NUnit.Framework;
using RetroCore.Devices.S370.UnitRecord;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// View, Printer ports (Ronny, 13 December 2026: "bot sides has their own fucking setup ...
    /// enable/disable ... status must be able to show if its connected ok or not"): every System/370
    /// printer TCP port with an on/off switch and its status, driven against real sockets.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class PrinterPortsWindowTests
    {
        /// <summary>A 1403 with a port is listed; on listens, a client shows as connected, off stops, a taken port says so.</summary>
        [AvaloniaTest]
        public void A_port_is_switched_on_and_off_and_its_status_follows_the_client()
        {
            var machines = new List<S370MachineBase>();
            S370PrinterPortService port = NewPort(machines, "1403:00E:*:N1:0");
            using var taken = new TcpListener(IPAddress.Loopback, 0);
            taken.Start();
            int takenPort = ((IPEndPoint)taken.LocalEndpoint).Port;
            S370PrinterPortService blocked = NewPort(machines, "3211:002:*:" + takenPort);
            var window = new PrinterPortsWindow(new List<S370PrinterPortService> { port, blocked });
            try
            {
                window.Show();
                Assert.That(window.Rows.Count, Is.EqualTo(2));
                Assert.That(window.Rows[0].PrinterText, Is.EqualTo("1403 at 00E"));
                Assert.That(window.Rows[0].StateText, Is.EqualTo("off"));
                Assert.That(window.Rows[0].IsOn, Is.False);

                window.Switch(window.Rows[0], true);
                Assert.That(window.Rows[0].StateText, Is.EqualTo("listening"));
                int listening = window.Rows[0].PortNumber;
                Assert.That(listening, Is.GreaterThan(0));

                using (var client = new TcpClient())
                {
                    client.Connect(IPAddress.Loopback, listening);
                    PumpUntil(() => window.Rows[0].StateText == "client connected");
                    Assert.That(window.Rows[0].Detail, Does.StartWith("127.0.0.1:"));
                }

                PumpUntil(() => window.Rows[0].StateText == "listening");

                // Another program holds the 3211's port: it says so, and why.
                window.Switch(window.Rows[1], true);
                Assert.That(window.Rows[1].StateText, Is.EqualTo("port in use"));
                Assert.That(window.Rows[1].Detail, Is.Not.Empty);

                window.Switch(window.Rows[0], false);
                Assert.That(window.Rows[0].StateText, Is.EqualTo("off"));
                Assert.That(port.Socket.LocalPort, Is.EqualTo(0), "switched off, the port no longer listens");
            }
            finally
            {
                window.Close();
                port.Dispose();
                blocked.Dispose();
                for (int i = 0; i < machines.Count; i++) machines[i].Dispose();
            }
        }

        /// <summary>A machine with no printer port shows the empty-state text, not an empty grid.</summary>
        [AvaloniaTest]
        public void No_port_shows_the_empty_state()
        {
            var window = new PrinterPortsWindow((object?)null);
            try
            {
                window.Show();
                Assert.That(window.Rows, Is.Empty);
                Assert.That(window.EmptyStateShown, Is.True);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>Drawn in the dark and the light theme, each status badge in the theme's colour. Look at the PNGs.</summary>
        [AvaloniaTest]
        public void The_window_is_drawn_in_the_dark_and_the_light_theme()
        {
            var machines = new List<S370MachineBase>();
            S370PrinterPortService on = NewPort(machines, "1403:00E:*:N1:0");
            S370PrinterPortService off = NewPort(machines, "3211:002:*:0:0.0.0.0");
            using var taken = new TcpListener(IPAddress.Loopback, 0);
            taken.Start();
            S370PrinterPortService blocked = NewPort(machines, "1403:00F:*:N1:" + ((IPEndPoint)taken.LocalEndpoint).Port);
            ThemeDefinition before = ThemeManager.Instance.CurrentTheme;
            string folder = Path.Combine(Path.GetTempPath(), "RetroCorePrinterPorts");
            Directory.CreateDirectory(folder);
            var window = new PrinterPortsWindow(new List<S370PrinterPortService> { on, off, blocked });
            try
            {
                window.Show();
                window.Switch(window.Rows[0], true);
                window.Switch(window.Rows[2], true);
                using var client = new TcpClient();
                client.Connect(IPAddress.Loopback, on.Socket.LocalPort);
                PumpUntil(() => window.Rows[0].StateText == "client connected");

                ThemeDefinition[] themes = { BuiltInThemes.RetroDark, BuiltInThemes.Light };
                string[] names = { "dark", "light" };
                for (int t = 0; t < themes.Length; t++)
                {
                    ThemeManager.Instance.ApplyTheme(themes[t], persist: false);
                    window.Switch(window.Rows[1], false); // fill again, so the badges take the theme's brushes
                    Pump(300);
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    WriteableBitmap frame = window.CaptureRenderedFrame()!;
                    string path = Path.Combine(folder, "printer-ports-" + names[t] + ".png");
                    frame.Save(path);
                    TestContext.Out.WriteLine(path);
                }
            }
            finally
            {
                window.Close();
                ThemeManager.Instance.ApplyTheme(before, persist: false);
                on.Dispose();
                off.Dispose();
                blocked.Dispose();
                for (int i = 0; i < machines.Count; i++) machines[i].Dispose();
            }
        }

        /// <summary>A printer port made by the real device type from a device-list entry.</summary>
        /// <param name="machines">Machines to dispose afterwards.</param>
        /// <param name="entry">The entry, for example 1403:00E:*:N1:0.</param>
        /// <returns>The port service, not started.</returns>
        private static S370PrinterPortService NewPort(List<S370MachineBase> machines, string entry)
        {
            var machine = new System370Machine();
            machines.Add(machine);
            S370DeviceRegistry r = machine.DeviceTypes;
            string kind = entry.Substring(0, 4);
            Assert.That(r.TryFind(kind, out IS370DeviceType? type), Is.True);
            S370InstalledDevice installed = type!.Create(S370DeviceEntry.Parse(entry, r)!);
            return (S370PrinterPortService)installed.Service!;
        }

        private static void PumpUntil(Func<bool> condition)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(5);
            while (!condition())
            {
                Assert.That(DateTime.UtcNow, Is.LessThan(end), "the status did not change within 5 seconds");
                Pump(20);
            }
        }

        private static void Pump(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            do
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
            while (DateTime.UtcNow < end);
        }
    }
}
