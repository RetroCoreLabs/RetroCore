//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using Dock.Model.Core;

using RetroCore.Desktop.Debugger.ViewModels;
using RetroCore.Desktop.Hosting;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// What the tests of the whole debugger window share: the styles App.axaml gives it, a host with a real
    /// machine, and waiting that lets the window's own timer run.
    /// </summary>
    internal static class DebuggerStage
    {
        /// <summary>Says whether something has happened.</summary>
        /// <returns>True when it has.</returns>
        internal delegate bool Condition();

        /// <summary>What a test does with the host.</summary>
        /// <param name="host">The host.</param>
        /// <returns>The running work.</returns>
        internal delegate Task Act(RetroCoreHost host);

        /// <summary>
        /// Runs work with the dock's styles, the view locator and the debugger's brushes in the application, in the
        /// places they have in App.axaml, and takes them away again.
        /// </summary>
        /// <param name="work">The work.</param>
        /// <returns>The running work.</returns>
        internal static async Task WithStyles(Func<Task> work)
        {
            Dock.Avalonia.Themes.Fluent.DockFluentTheme dock = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            ViewLocator views = new ViewLocator();
            ResourceInclude[] brushes = { Brushes("DebugSemanticBrushes"), Brushes("SuiteBrushes") };
            Application app = Application.Current!;
            app.Styles.Insert(1, dock);
            app.DataTemplates.Add(views);
            for (int i = 0; i < brushes.Length; i++) app.Resources.MergedDictionaries.Insert(i, brushes[i]);
            try
            {
                await work();
            }
            finally
            {
                for (int i = 0; i < brushes.Length; i++) app.Resources.MergedDictionaries.Remove(brushes[i]);
                app.DataTemplates.Remove(views);
                app.Styles.Remove(dock);
            }
        }

        /// <summary>Starts a host with a folder of its own and the ROM files of one machine, and shuts it down.</summary>
        /// <param name="prefix">The name of the folder that groups these tests' folders.</param>
        /// <param name="machineType">The machine whose ROM files are needed.</param>
        /// <param name="act">What to do.</param>
        /// <returns>The running work.</returns>
        internal static async Task WithMachine(string prefix, Type machineType, Act act)
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.CreateWithRoms(prefix, machineType);
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                await act(host);
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>Gives a command, which must succeed.</summary>
        /// <param name="host">The host.</param>
        /// <param name="line">The command.</param>
        /// <returns>What it answered.</returns>
        internal static string Command(RetroCoreHost host, string line)
        {
            bool worked = host.TryRunCommand(line, out string answer);
            TestContext.Out.WriteLine("> " + line + Environment.NewLine + answer);
            Assert.That(worked, Is.True, line + ": " + answer);
            return answer;
        }

        /// <summary>Waits until something has happened.</summary>
        /// <param name="met">What to wait for.</param>
        /// <param name="what">The same in words, for the failure.</param>
        /// <param name="seconds">How long at most.</param>
        /// <returns>The running wait.</returns>
        internal static async Task Until(Condition met, string what, int seconds = 30)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (!met())
            {
                Assert.That(watch.Elapsed.TotalSeconds, Is.LessThan(seconds), "waited " + seconds + " s: " + what);
                await Task.Delay(5);
            }
        }

        /// <summary>Lets the window's own timer run for a while.</summary>
        /// <param name="milliseconds">How long.</param>
        /// <returns>The running wait.</returns>
        internal static async Task PumpFor(int milliseconds)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < milliseconds) await Task.Delay(10);
        }

        /// <summary>Brings a panel to the front of the panels it shares a place with.</summary>
        /// <param name="debugger">The window's view model.</param>
        /// <param name="id">The panel's id.</param>
        internal static void Front(DebuggerWindowViewModel debugger, string id)
        {
            IDockable? panel = Find(debugger.Layout!, id);
            Assert.That(panel, Is.Not.Null, "no panel " + id);
            ((IDock)panel!.Owner!).ActiveDockable = panel;
        }

        /// <summary>Finds a panel in the dock's tree.</summary>
        /// <param name="from">Where to start.</param>
        /// <param name="id">The panel's id.</param>
        /// <returns>The panel, or null.</returns>
        internal static IDockable? Find(IDockable from, string id)
        {
            if (from.Id == id) return from;
            IList<IDockable>? inside = (from as IDock)?.VisibleDockables;
            for (int i = 0; inside != null && i < inside.Count; i++)
            {
                IDockable? found = Find(inside[i], id);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>Draws a window and writes the picture to a PNG file.</summary>
        /// <param name="window">The window.</param>
        /// <param name="file">The file.</param>
        internal static void Save(Window window, string file)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            using WriteableBitmap? frame = window.CaptureRenderedFrame();
            Assert.That(frame, Is.Not.Null, "the window was not drawn");
            using FileStream stream = File.Create(file);
            frame!.Save(stream, PngBitmapEncoderOptions.Default);
            TestContext.Out.WriteLine(file);
        }

        private static ResourceInclude Brushes(string name)
        {
            return new ResourceInclude(new Uri("avares://RetroCore/")) { Source = new Uri("avares://RetroCore/Debugger/Themes/" + name + ".axaml") };
        }
    }
}
