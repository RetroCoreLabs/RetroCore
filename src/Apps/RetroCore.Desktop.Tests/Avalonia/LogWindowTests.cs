//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using RetroCore.Hosting.Machines.Logging;
using RetroCore.Desktop.Themes;
using NUnit.Framework;
using EmuLogger = RetroCore.Common.Logger;
using HostLogLevel = RetroCore.Hosting.Abstractions.LogLevel;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Covers the log window.
    ///
    /// <para>It takes a bridge in its constructor, so the reflection sweeps in
    /// <see cref="WindowRenderSmokeTests"/> skip it — those only build parameterless windows. These
    /// tests exist so it is not the one window in the app that nothing opens.</para>
    ///
    /// <para>They check the ROWS, not just that the window opened: a log window that shows an empty
    /// list is exactly as useless as no log window, and it would sail through an opens-without-
    /// throwing check.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class LogWindowTests
    {
        private EmuLogger.LogDestination _destinationBefore;
        private EmuLogger.LogLevel _levelBefore;

        [SetUp]
        public void CaptureLoggerState()
        {
            _destinationBefore = EmuLogger.GetDestination();
            _levelBefore = EmuLogger.GetLogLevel();
        }

        [TearDown]
        public void RestoreLoggerState()
        {
            EmuLogger.SetDestination(_destinationBefore);
            EmuLogger.SetLogLevel(_levelBefore);
        }

        /// <summary>Find the first list box in a window's logical tree.</summary>
        /// <param name="root">Where to start.</param>
        /// <returns>The list box, or null.</returns>
        internal static ListBox? FindList(global::Avalonia.LogicalTree.ILogical root)
        {
            if (root is ListBox found) return found;

            IReadOnlyList<global::Avalonia.LogicalTree.ILogical> children = root.LogicalChildren;
            for (int i = 0; i < children.Count; i++)
            {
                ListBox? hit = FindList(children[i]);
                if (hit != null) return hit;
            }

            return null;
        }

        /// <summary>Whether a text block in the window contains a text.</summary>
        /// <param name="window">The window.</param>
        /// <param name="text">The text.</param>
        /// <returns>True when one does.</returns>
        private static bool FindText(Window window, string text)
        {
            System.Collections.Generic.IEnumerator<global::Avalonia.Visual> all =
                global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).GetEnumerator();
            while (all.MoveNext())
            {
                if (all.Current is TextBlock block && block.Text != null && block.Text.Contains(text, System.StringComparison.Ordinal)) return true;
            }

            return false;
        }

        /// <summary>Build a bridge holding a few entries, as if a machine had already booted.</summary>
        /// <returns>The populated bridge.</returns>
        private static LoggerLogBridge BridgeWithHistory()
        {
            LoggerLogBridge bridge = new LoggerLogBridge();
            bridge.Subscribe(HostLogLevel.Trace);

            EmuLogger.Log("[Boot] machine construction started", EmuLogger.LogLevel.Information);
            EmuLogger.Log("[MacIIci] CRITICAL: required ROM slot 'rom' unavailable", EmuLogger.LogLevel.Error);
            EmuLogger.Log("[Boot] running anyway", EmuLogger.LogLevel.Warning);

            bridge.Unsubscribe();
            return bridge;
        }

        [AvaloniaTest]
        public void TheWindowShowsTheMessagesLoggedBeforeItWasOpened()
        {
            // The whole reason for the history ring: by the time a user thinks "why did that fail?"
            // the interesting lines are minutes old.
            using LoggerLogBridge bridge = BridgeWithHistory();

            LogWindow window = new LogWindow(bridge);
            try
            {
                window.Show();
                window.Measure(new global::Avalonia.Size(1000, 600));
                window.Arrange(new global::Avalonia.Rect(0, 0, 1000, 600));

                ListBox? list = FindList(window);
                Assert.That(list, Is.Not.Null, "The window must contain a list of log rows.");
                Assert.That(list!.ItemCount, Is.GreaterThan(0),
                    "The window opened empty — the history replay did not happen, which makes the "
                    + "window useless for the case it was built for.");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// A flood of lines while the UI thread is busy must not pile up in memory: at most as many
        /// lines wait as the window can show, and afterwards the newest line is the last row.
        /// </summary>
        /// <remarks>
        /// One posted UI job per line took a testhost to 18 GB (2026-12-02): an S/370 log of every
        /// program interruption, written faster than the window could take it in.
        /// </remarks>
        [AvaloniaTest]
        public void AFloodOfLines_DoesNotPileUpInMemory_AndTheNewestLineIsShown()
        {
            const int Lines = 200_000;
            EmuLogger.LogDestination destination = EmuLogger.GetDestination();
            EmuLogger.LogLevel level = EmuLogger.GetLogLevel();
            using LoggerLogBridge bridge = new LoggerLogBridge();
            LogWindow window = new LogWindow(bridge);
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "logflood-" + System.Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                window.Show();
                EmuLogger.SetLogFile(file);
                EmuLogger.SetDestination(EmuLogger.LogDestination.Event | EmuLogger.LogDestination.File);
                string tail = new string('x', 200);
                for (int i = 0; i < 5_000; i++) EmuLogger.Log("[Flood] warm " + tail, EmuLogger.LogLevel.Information);
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                long before = System.GC.GetTotalMemory(true);
                for (int i = 0; i < Lines; i++) EmuLogger.Log("[Flood] " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + tail, EmuLogger.LogLevel.Information);
                long grown = System.GC.GetTotalMemory(true) - before;
                TestContext.Out.WriteLine("memory held after " + Lines + " lines: " + (grown / 1024) + " KB");
                Assert.That(grown, Is.LessThan(20L * 1024 * 1024), "bytes held by lines the window has not taken in yet");

                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                ListBox? list = FindList(window);
                Assert.That(list!.ItemCount, Is.EqualTo(5000), "the window shows its full 5000 rows");
                System.Collections.IList rows = (System.Collections.IList)list.ItemsSource!;
                object last = rows[rows.Count - 1]!;
                string text = (string)last.GetType().GetProperty("FullText")!.GetValue(last)!;
                Assert.That(text, Does.Contain((Lines - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "x"), "the newest line is the last row");
                Assert.That(FindText(window, "195000 not shown"), Is.True, "the window says how many lines it did not show");
                EmuLogger.SetLogFile(null);
                Assert.That(System.IO.File.ReadAllLines(file).Length, Is.EqualTo(Lines + 5000), "the log file has every line");
            }
            finally
            {
                window.Close();
                EmuLogger.SetDestination(destination);
                EmuLogger.SetLogFile(null);
                System.IO.File.Delete(file);
                EmuLogger.SetLogLevel(level);
            }
        }

        [AvaloniaTest]
        public void TickingFileAddsTheFileDestination_AndTheWindowKeepsGettingLines()
        {
            EmuLogger.LogDestination before = EmuLogger.GetDestination();
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "logwindow-" + System.Guid.NewGuid().ToString("N") + ".txt");
            EmuLogger.SetLogFile(file);
            EmuLogger.SetDestination(EmuLogger.LogDestination.Disabled);

            using LoggerLogBridge bridge = new LoggerLogBridge();
            LogWindow window = new LogWindow(bridge);
            try
            {
                window.Show();

                CheckBox? fileBox = FindCheckBox(window, "File");
                Assert.That(fileBox, Is.Not.Null, "The window must offer a File destination.");
                Assert.That(fileBox!.IsChecked, Is.False, "File was off, so the box must start clear.");

                fileBox.IsChecked = true;

                Assert.That(EmuLogger.GetDestination(),
                    Is.EqualTo(EmuLogger.LogDestination.File | EmuLogger.LogDestination.Event),
                    "Ticking File must add the file, and the open window must keep its own channel.");

                EmuLogger.Log("[Test] to both", EmuLogger.LogLevel.Warning);
                EmuLogger.SetLogFile(null);
                Assert.That(System.IO.File.ReadAllText(file), Does.Contain("to both"));
            }
            finally
            {
                window.Close();
                EmuLogger.SetLogFile(null);
                EmuLogger.SetDestination(before);
                System.IO.File.Delete(file);
            }
        }

        /// <summary>Find a tick box by its caption.</summary>
        /// <param name="root">Where to start looking.</param>
        /// <param name="caption">The caption.</param>
        /// <returns>The tick box, or null.</returns>
        private static CheckBox? FindCheckBox(global::Avalonia.LogicalTree.ILogical root, string caption)
        {
            if (root is CheckBox box && (box.Content as string) == caption) return box;

            IReadOnlyList<global::Avalonia.LogicalTree.ILogical> children = root.LogicalChildren;
            for (int i = 0; i < children.Count; i++)
            {
                CheckBox? hit = FindCheckBox(children[i], caption);
                if (hit != null) return hit;
            }

            return null;
        }

        [AvaloniaTest]
        public void RaisingTheLevelFilterHidesTheQuieterEntries()
        {
            using LoggerLogBridge bridge = BridgeWithHistory();

            LogWindow window = new LogWindow(bridge);
            try
            {
                window.Show();
                window.Measure(new global::Avalonia.Size(1000, 600));
                window.Arrange(new global::Avalonia.Rect(0, 0, 1000, 600));

                ListBox? list = FindList(window);
                Assert.That(list, Is.Not.Null);

                // Default is Info: the information, the warning and the error all qualify.
                int atInfo = list!.ItemCount;

                // The level box is the only ComboBox in the toolbar; pick Error.
                ComboBox? level = FindCombo(window);
                Assert.That(level, Is.Not.Null, "The window must offer a level filter.");
                level!.SelectedIndex = (int)HostLogLevel.Error;

                Assert.That(list.ItemCount, Is.LessThan(atInfo),
                    "Filtering to Error must drop the information and warning rows.");
                Assert.That(list.ItemCount, Is.EqualTo(1),
                    "Exactly one entry in the fixture is at Error.");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void ClosingTheWindowHandsTheLoggerBack()
        {
            // A log window that leaves the process-wide logger pointed at a dead subscriber would
            // silently kill logging for everything else.
            EmuLogger.SetDestination(EmuLogger.LogDestination.Console);

            using LoggerLogBridge bridge = new LoggerLogBridge();
            LogWindow window = new LogWindow(bridge);
            window.Show();
            window.Close();

            Assert.That(EmuLogger.GetDestination(), Is.EqualTo(EmuLogger.LogDestination.Console),
                "Closing the window must restore the destination the process had before.");
        }

        [AvaloniaTest]
        public void TheWindowOpensUnderEveryTheme()
        {
            using LoggerLogBridge bridge = BridgeWithHistory();

            for (int i = 0; i < BuiltInThemes.All.Length; i++)
            {
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.All[i], persist: false);

                LogWindow window = new LogWindow(bridge);
                try
                {
                    window.Show();
                    window.Measure(new global::Avalonia.Size(1000, 600));
                    window.Arrange(new global::Avalonia.Rect(0, 0, 1000, 600));
                }
                finally
                {
                    window.Close();
                }
            }

            Assert.Pass("Opened under all " + BuiltInThemes.All.Length + " themes.");
        }

        /// <summary>Find the first combo box in a window's logical tree.</summary>
        /// <param name="root">Where to start.</param>
        /// <returns>The combo box, or null.</returns>
        private static ComboBox? FindCombo(global::Avalonia.LogicalTree.ILogical root)
        {
            if (root is ComboBox found) return found;

            IReadOnlyList<global::Avalonia.LogicalTree.ILogical> children = root.LogicalChildren;
            for (int i = 0; i < children.Count; i++)
            {
                ComboBox? hit = FindCombo(children[i]);
                if (hit != null) return hit;
            }

            return null;
        }
    }
}
