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
using RetroCore.Desktop.Docking;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.ViewModels;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The extra screens of a multi-screen machine, in the screens=tabs layout: tabs beside the
    /// main display, a tab dragged out into a window, and all of them taken out again when the
    /// machine changes.
    /// </summary>
    /// <remarks>
    /// Built on the real <see cref="DockFactory"/> and layout, not on a MainWindow: a MainWindow
    /// reads and writes the user's own config file, and a machine switch would save into it.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class ScreenTabsDockTests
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
        /// Two extra screens become two tabs after the display, in order, and the display stays the
        /// active tab because keyboard input goes to it.
        /// </summary>
        [AvaloniaTest]
        public void TwoScreens_AreTabsAfterTheDisplay()
        {
            DockFactory factory = BuildLayout(out RetroCoreHost host, out DisplayPanelViewModel display, out IRootDock root);
            try
            {
                ScreenTabViewModel second = new ScreenTabViewModel("Screen2", "cgtwo", new FrameBufferExchange());
                ScreenTabViewModel third = new ScreenTabViewModel("Screen3", "bwtwo", new FrameBufferExchange());
                factory.SetScreenTabs(new List<ScreenTabViewModel> { second, third });

                IDock? dock = display.Owner as IDock;
                Assert.That(dock, Is.Not.Null, "the display must sit in a dock");
                IList<IDockable>? tabs = dock!.VisibleDockables;
                Assert.That(tabs!.Count, Is.EqualTo(3), "the display and two screen tabs");
                Assert.That(tabs[0], Is.SameAs(display));
                Assert.That(tabs[1], Is.SameAs(second));
                Assert.That(tabs[2], Is.SameAs(third));
                Assert.That(dock.ActiveDockable, Is.SameAs(display), "the display must stay the active tab");
                Assert.That(second.CanClose, Is.False, "a screen belongs to the machine and cannot be closed");
                Assert.That(second.CanFloat, Is.True, "a screen tab must be able to go into a window of its own");
            }
            finally
            {
                factory.ClearScreenTabs();
                host.Shutdown();
            }
        }

        /// <summary>
        /// A tab dragged out into a window is taken out of that window when the screens are cleared,
        /// and the window, now empty, is closed; the display dock is back to the display alone.
        /// </summary>
        [AvaloniaTest]
        public void AFloatedTab_IsTakenOut_AndItsWindowClosed()
        {
            DockFactory factory = BuildLayout(out RetroCoreHost host, out DisplayPanelViewModel display, out IRootDock root);
            try
            {
                ScreenTabViewModel second = new ScreenTabViewModel("Screen2", "VDC", new FrameBufferExchange());
                factory.SetScreenTabs(new List<ScreenTabViewModel> { second });

                // The same call the dock makes when a tab is dragged out of the window.
                factory.FloatDockable(second);
                Assert.That(root.Windows, Is.Not.Null);
                Assert.That(root.Windows!.Count, Is.EqualTo(1), "floating the tab must open a window");
                Assert.That(second.Owner, Is.Not.SameAs(display.Owner), "the floated tab must have left the display dock");

                factory.ClearScreenTabs();

                Assert.That(root.Windows.Count, Is.Zero, "the emptied window must be closed");

                // Dock leaves Owner pointing at the last dock after a remove (measured), so ask
                // the dock itself whether the tab is still in it.
                IDock lastOwner = (IDock)second.Owner!;
                Assert.That(lastOwner.VisibleDockables!.Contains(second), Is.False, "the tab must be out of its last dock");
                Assert.That(factory.FindDockable(root, d => ReferenceEquals(d, second)), Is.Null,
                    "the tab must be nowhere in the main layout");
                IDock dock = (IDock)display.Owner!;
                Assert.That(dock.VisibleDockables!.Count, Is.EqualTo(1), "only the display is left");
                Assert.That(factory.ScreenTabs.Count, Is.Zero);
            }
            finally
            {
                factory.ClearScreenTabs();
                host.Shutdown();
            }
        }
    }
}
