//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Headless.NUnit;
using Dock.Model.Controls;
using Dock.Model.Core;
using RetroCore.Hosting;
using RetroCore.Machines.Base.Console;
using RetroCore.Desktop.Docking;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.ViewModels;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The serial-port terminal tabs ("Terminal 1 (ttya)", ...): tabs beside the main display,
    /// a report to the shell when one comes to the front or leaves it, and all of them taken out
    /// again when the machine changes.
    /// </summary>
    /// <remarks>
    /// Built on the real <see cref="DockFactory"/> and layout, not on a MainWindow, for the same
    /// reason as <see cref="ScreenTabsDockTests"/>: a MainWindow reads and writes the user's own
    /// config file.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class TerminalTabsDockTests
    {
        /// <summary>
        /// A host with no background services, the display and console panels, and a laid-out factory.
        /// </summary>
        /// <param name="host">The host, to shut down at the end.</param>
        /// <param name="display">The main display panel.</param>
        /// <param name="root">The root of the layout.</param>
        /// <returns>The factory.</returns>
        private static DockFactory BuildLayout(out RetroCoreHost host, out DisplayPanelViewModel display, out IRootDock root)
        {
            RetroCoreHost.SuppressBackgroundServices = true;
            host = new RetroCoreHost();
            display = new DisplayPanelViewModel(host);
            DockFactory factory = new DockFactory(display, new ConsolePanelViewModel());
            root = factory.CreateLayout();
            factory.InitLayout(root);
            return factory;
        }

        /// <summary>
        /// Two terminals become two tabs after the display, in order. The display stays in front,
        /// so the machine keeps the keyboard until the user picks a terminal.
        /// </summary>
        [AvaloniaTest]
        public void TwoTerminals_AreTabsAfterTheDisplay()
        {
            DockFactory factory = BuildLayout(out RetroCoreHost host, out DisplayPanelViewModel display, out IRootDock root);
            try
            {
                TerminalTabViewModel ttya = new TerminalTabViewModel(
                    "Terminal1", "Terminal 1 (ttya)", new FrameBufferExchange(), new MachineConsole("ttya"));
                TerminalTabViewModel ttyb = new TerminalTabViewModel(
                    "Terminal2", "Terminal 2 (ttyb)", new FrameBufferExchange(), new MachineConsole("ttyb"));
                factory.SetTerminalTabs(new List<TerminalTabViewModel> { ttya, ttyb });

                IDock? dock = display.Owner as IDock;
                Assert.That(dock, Is.Not.Null, "the display must sit in a dock");
                IList<IDockable>? tabs = dock!.VisibleDockables;
                Assert.That(tabs!.Count, Is.EqualTo(3), "the display and two terminal tabs");
                Assert.That(tabs[0], Is.SameAs(display));
                Assert.That(tabs[1], Is.SameAs(ttya));
                Assert.That(tabs[2], Is.SameAs(ttyb));
                Assert.That(ttya.Title, Is.EqualTo("Terminal 1 (ttya)"));
                Assert.That(dock.ActiveDockable, Is.SameAs(display), "the display must stay the tab in front");
                Assert.That(ttya.CanClose, Is.False, "a serial port belongs to the machine and cannot be closed");
                Assert.That(ttya.CanFloat, Is.True, "a terminal tab must be able to go into a window of its own");
            }
            finally
            {
                factory.ClearTerminalTabs();
                host.Shutdown();
            }
        }

        /// <summary>
        /// A machine that cannot draw opens on its first terminal, and the keys go to that port.
        /// </summary>
        [AvaloniaTest]
        public void TerminalInFront_OpensOnTheFirstTerminal_WithTheKeys()
        {
            DockFactory factory = BuildLayout(out RetroCoreHost host, out DisplayPanelViewModel display, out IRootDock root);
            try
            {
                TerminalTabViewModel ttya = new TerminalTabViewModel(
                    "Terminal1", "Terminal 1 (ttya)", new FrameBufferExchange(), new MachineConsole("ttya"));
                TerminalTabViewModel ttyb = new TerminalTabViewModel(
                    "Terminal2", "Terminal 2 (ttyb)", new FrameBufferExchange(), new MachineConsole("ttyb"));
                TerminalTabViewModel? front = null;
                factory.OnFrontTerminalChanged += t => front = t;

                factory.SetTerminalTabs(new List<TerminalTabViewModel> { ttya, ttyb }, terminalInFront: true);

                Assert.That(((IDock)display.Owner!).ActiveDockable, Is.SameAs(ttya));
                Assert.That(front, Is.SameAs(ttya));
            }
            finally
            {
                factory.ClearTerminalTabs();
                host.Shutdown();
            }
        }

        /// <summary>
        /// Bringing a terminal tab to the front reports that terminal, so the shell can send keys
        /// to its port; going back to the display reports none, so the keys go back to the machine.
        /// </summary>
        [AvaloniaTest]
        public void FrontTerminal_IsReported_AndClearedWhenTheDisplayComesBack()
        {
            DockFactory factory = BuildLayout(out RetroCoreHost host, out DisplayPanelViewModel display, out IRootDock root);
            try
            {
                MachineConsole port = new MachineConsole("ttya");
                TerminalTabViewModel ttya = new TerminalTabViewModel(
                    "Terminal1", "Terminal 1 (ttya)", new FrameBufferExchange(), port);
                factory.SetTerminalTabs(new List<TerminalTabViewModel> { ttya });

                List<TerminalTabViewModel?> reported = new List<TerminalTabViewModel?>();
                factory.OnFrontTerminalChanged += t => reported.Add(t);

                // The same call the dock makes when the user clicks a tab.
                factory.SetActiveDockable(ttya);
                Assert.That(reported.Count, Is.GreaterThan(0), "bringing a terminal forward must be reported");
                Assert.That(reported[reported.Count - 1], Is.SameAs(ttya));
                Assert.That(reported[reported.Count - 1]!.Port, Is.SameAs(port));

                factory.SetActiveDockable(display);
                Assert.That(reported[reported.Count - 1], Is.Null,
                    "back on the display, no terminal may keep the keyboard");
            }
            finally
            {
                factory.ClearTerminalTabs();
                host.Shutdown();
            }
        }

        /// <summary>
        /// Clearing the terminals (machine switch or stop) takes every tab out, floated ones too,
        /// and reports that no terminal is in front any more.
        /// </summary>
        [AvaloniaTest]
        public void ClearingTheTerminals_TakesThemOut_AndReportsNoneInFront()
        {
            DockFactory factory = BuildLayout(out RetroCoreHost host, out DisplayPanelViewModel display, out IRootDock root);
            try
            {
                TerminalTabViewModel ttya = new TerminalTabViewModel(
                    "Terminal1", "Terminal 1 (ttya)", new FrameBufferExchange(), new MachineConsole("ttya"));
                factory.SetTerminalTabs(new List<TerminalTabViewModel> { ttya });
                factory.SetActiveDockable(ttya);
                factory.FloatDockable(ttya);
                Assert.That(root.Windows!.Count, Is.EqualTo(1), "floating the tab must open a window");

                List<TerminalTabViewModel?> reported = new List<TerminalTabViewModel?>();
                factory.OnFrontTerminalChanged += t => reported.Add(t);
                factory.ClearTerminalTabs();

                Assert.That(root.Windows.Count, Is.Zero, "the emptied window must be closed");
                Assert.That(factory.FindDockable(root, d => ReferenceEquals(d, ttya)), Is.Null,
                    "the tab must be nowhere in the main layout");
                Assert.That(factory.TerminalTabs.Count, Is.Zero);
                Assert.That(reported.Count, Is.GreaterThan(0));
                Assert.That(reported[reported.Count - 1], Is.Null,
                    "keys must stop going to a port whose tab is gone");
                IDock dock = (IDock)display.Owner!;
                Assert.That(dock.VisibleDockables!.Count, Is.EqualTo(1), "only the display is left");
            }
            finally
            {
                factory.ClearTerminalTabs();
                host.Shutdown();
            }
        }
    }
}
