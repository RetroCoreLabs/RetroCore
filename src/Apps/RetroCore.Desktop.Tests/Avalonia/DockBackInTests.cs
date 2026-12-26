//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Headless.NUnit;
using Dock.Model;
using Dock.Model.Controls;
using Dock.Model.Core;
using RetroCore.Hosting;
using RetroCore.Desktop.Debugger;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Docking;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.ViewModels;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Can a panel that was dragged out into its own window be docked back in beside the machine
    /// screen, and can a debugger panel (built by the debugger's own factory) be docked into the
    /// main window?
    /// </summary>
    /// <remarks>
    /// <para>What these tests drive: the same model call Dock (read from 11.3.11.16; the tests pass on 12.1.0.9) makes when a floating
    /// window is dropped on a dock target. In the library, HostWindowState.Drop takes the floating
    /// window layout's ActiveDockable as the source and the drop target's DataContext as the
    /// target, then DockManagerState.Execute calls
    /// <c>DockManager.ValidateDockable(source, target, DragAction.Move, operation, bExecute: true)</c>.
    /// The tests call exactly that.</para>
    /// <para>What they cannot prove: the mouse part. Finding the drop target under the pointer
    /// across real OS windows (HostWindowState.Process, EventType.Moved) only searches
    /// <c>Layout.Factory.DockControls</c> of the floating window's OWN factory. That is read from
    /// the library source, not run here.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class DockBackInTests
    {
        /// <summary>
        /// A host with no background services, the main display and console panels, and a laid-out
        /// main factory.
        /// </summary>
        /// <param name="host">The host, to shut down at the end.</param>
        /// <param name="display">The main display panel.</param>
        /// <param name="console">The console panel.</param>
        /// <param name="root">The root of the main layout.</param>
        /// <returns>The main factory.</returns>
        private static DockFactory BuildMain(out RetroCoreHost host, out DisplayPanelViewModel display,
            out ConsolePanelViewModel console, out IRootDock root)
        {
            RetroCoreHost.SuppressBackgroundServices = true;
            host = new RetroCoreHost();
            display = new DisplayPanelViewModel(host);
            console = new ConsolePanelViewModel();
            DockFactory factory = new DockFactory(display, console);
            root = factory.CreateLayout();
            factory.InitLayout(root);
            return factory;
        }

        /// <summary>
        /// Whether <paramref name="dockable"/> is anywhere in the tree under <paramref name="dock"/>.
        /// </summary>
        /// <param name="dock">The dock to search.</param>
        /// <param name="dockable">The dockable to look for.</param>
        /// <returns><c>true</c> when it is found.</returns>
        private static bool Contains(IDock dock, IDockable dockable)
        {
            IList<IDockable>? list = dock.VisibleDockables;
            if (list == null)
            {
                return false;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], dockable))
                {
                    return true;
                }

                if (list[i] is IDock child && Contains(child, dockable))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// A screen tab is dragged out into its own window, then dropped on the right-hand edge of
        /// the display dock. It must end up in the main layout beside the display, and the empty
        /// floating window must be gone.
        /// </summary>
        /// <remarks>
        /// A screen tab is used, not the console: the console is put into the layout by
        /// ToggleConsole after InitLayout, and measured here its Owner is then null, so
        /// FloatDockable does nothing with it in a headless model.
        /// </remarks>
        [AvaloniaTest]
        public void FloatedTab_DocksBackBesideTheDisplay()
        {
            DockFactory factory = BuildMain(out RetroCoreHost host, out DisplayPanelViewModel display,
                out ConsolePanelViewModel console, out IRootDock root);
            try
            {
                ScreenTabViewModel tab = new ScreenTabViewModel("Screen2", "VDC", new FrameBufferExchange());
                factory.SetScreenTabs(new List<ScreenTabViewModel> { tab });
                IDock displayDock = (IDock)display.Owner!;

                // The call the dock makes when a tab is dragged out of the window.
                factory.FloatDockable(tab);
                Assert.That(root.Windows!.Count, Is.EqualTo(1), "floating must open a window");
                Assert.That(Contains(root, tab), Is.False, "the tab must have left the main tree");

                // What HostWindowState.Drop uses as the source: the window layout's ActiveDockable.
                IRootDock windowRoot = root.Windows[0].Layout!;
                IDockable source = windowRoot.ActiveDockable!;
                Assert.That(displayDock, Is.InstanceOf<ILocalTarget>(), "the display dock must accept a local drop");

                DockManager manager = new DockManager(new DockService());
                bool done = manager.ValidateDockable(source, displayDock, DragAction.Move, DockOperation.Right, bExecute: true);

                Assert.That(done, Is.True, "the drop must be accepted");
                Assert.That(Contains(root, tab), Is.True, "the tab must be back in the main tree");
                Assert.That(Contains(root, display), Is.True, "the display must still be there");
                Assert.That(Contains(displayDock, tab), Is.False, "split right, not added as a tab of the display");

                // Beside the display: the tab's dock sits in the same proportional dock as the display dock.
                IDock tabDock = (IDock)tab.Owner!;
                Assert.That(tabDock.Owner, Is.SameAs(displayDock.Owner), "tab dock and display dock must share a parent");
                IList<IDockable> row = ((IDock)displayDock.Owner!).VisibleDockables!;
                Assert.That(row.IndexOf(tabDock), Is.GreaterThan(row.IndexOf(displayDock)), "tab must be to the right of the display");
                Assert.That(root.Windows.Count, Is.Zero, "the emptied floating window must be closed");
            }
            finally
            {
                factory.ClearScreenTabs();
                host.Shutdown();
            }
        }

        /// <summary>
        /// A debugger panel lives in the debugger window's own factory. It is floated out there,
        /// then the drop call is made with the MAIN window's display dock as the target. This shows
        /// what the model does when the two trees belong to different factories.
        /// </summary>
        [AvaloniaTest]
        public void DebuggerPanel_FromTheDebuggerFactory_DocksIntoTheMainWindow()
        {
            DockFactory factory = BuildMain(out RetroCoreHost host, out DisplayPanelViewModel display,
                out ConsolePanelViewModel console, out IRootDock root);
            try
            {
                DebuggerDockFactory debugFactory = new DebuggerDockFactory(new DapSession());
                IRootDock debugRoot = debugFactory.BuildPreset("source");
                IDockable variables = debugFactory.FindDockable(debugRoot, IsVariables)!;
                Assert.That(variables, Is.Not.Null);

                debugFactory.FloatDockable(variables);
                Assert.That(debugRoot.Windows!.Count, Is.EqualTo(1), "floating must open a window in the debugger root");
                IDockable source = debugRoot.Windows[0].Layout!.ActiveDockable!;

                // The UI search for a drop target only walks the floating window's own factory list.
                // The two factories keep separate lists, so the main window is never found by a real drag.
                Assert.That(debugFactory.DockControls, Is.Not.SameAs(factory.DockControls));

                IDock displayDock = (IDock)display.Owner!;
                DockManager manager = new DockManager(new DockService());
                bool done = manager.ValidateDockable(source, displayDock, DragAction.Move, DockOperation.Right, bExecute: true);

                Assert.That(done, Is.True, "the model accepts the drop across factories");
                Assert.That(Contains(root, variables), Is.True, "the debugger panel must now be in the main tree");
                IDock newOwner = (IDock)variables.Owner!;
                Assert.That(newOwner.Factory, Is.SameAs(factory), "its new dock is built by the main factory");
                Assert.That(newOwner.Owner, Is.SameAs(displayDock.Owner), "beside the display");
                Assert.That(debugRoot.Windows.Count, Is.Zero, "the emptied debugger floating window must be closed");
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>
        /// The whole debugger layout (two columns of docks) is dropped beside the display as one
        /// block. The library does not move a proportional dock as a unit: DockManager.DockDockIntoDock
        /// moves the first panel and tabs the rest onto it. This pins that the two-column shape is lost.
        /// </summary>
        [AvaloniaTest]
        public void WholeDebuggerLayout_IsNotMovedAsOneBlock()
        {
            DockFactory factory = BuildMain(out RetroCoreHost host, out DisplayPanelViewModel display,
                out ConsolePanelViewModel console, out IRootDock root);
            try
            {
                DebuggerDockFactory debugFactory = new DebuggerDockFactory(new DapSession());
                IRootDock debugRoot = debugFactory.BuildPreset("source");
                IDock debuggerMain = (IDock)debugRoot.ActiveDockable!;
                Assert.That(debuggerMain.Id, Is.EqualTo("DebuggerMain"));

                IDock displayDock = (IDock)display.Owner!;
                DockManager manager = new DockManager(new DockService());
                // Measured: the library throws here. DockManager.ValidateChildDocks walks the
                // proportional dock's children backwards by index while each move takes a child
                // out (and empty docks collapse), so the index runs past the end of the list.
                Assert.Throws<System.ArgumentOutOfRangeException>(DropWholeLayout,
                    "Dock 12.1.0.9 cannot move a two-column layout as one block");

                void DropWholeLayout()
                {
                    manager.ValidateDockable(debuggerMain, displayDock, DragAction.Move, DockOperation.Right, bExecute: true);
                }

                Assert.That(Contains(root, debuggerMain), Is.False, "the debugger's own proportional dock is not moved into the main tree");
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>Matches the debugger's Variables panel by id.</summary>
        /// <param name="dockable">A dockable.</param>
        /// <returns><c>true</c> for the Variables panel.</returns>
        private static bool IsVariables(IDockable dockable)
        {
            return dockable.Id == "Variables";
        }

        /// <summary>
        /// Writes the shape of a layout tree as text (ids, nesting, and each dock's panel order),
        /// so two snapshots can be compared to prove nothing inside moved.
        /// </summary>
        /// <param name="dockable">The top of the tree.</param>
        /// <param name="text">Where the text goes.</param>
        private static void Shape(IDockable dockable, System.Text.StringBuilder text)
        {
            text.Append(dockable.Id).Append('[').Append(dockable.GetType().Name);
            if (dockable is IDock dock)
            {
                text.Append(" active=").Append(dock.ActiveDockable?.Id);
                IList<IDockable>? list = dock.VisibleDockables;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        text.Append(' ');
                        Shape(list[i], text);
                    }
                }
            }
            text.Append(']');
        }

        /// <summary>Returns the shape text of a tree (see <see cref="Shape"/>).</summary>
        /// <param name="dockable">The top of the tree.</param>
        /// <returns>The shape as one string.</returns>
        private static string ShapeOf(IDockable dockable)
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            Shape(dockable, text);
            return text.ToString();
        }

        /// <summary>
        /// The whole debugger as ONE item of the main layout: a single tool whose content is the
        /// debugger's own layout root (built by its own <see cref="DebuggerDockFactory"/>). Test-only
        /// stand-in for a future "debugger view" dockable; no production code is changed.
        /// </summary>
        private sealed class DebuggerBlock : Dock.Model.Mvvm.Controls.Tool
        {
            /// <summary>Creates the block over the debugger's own factory and root.</summary>
            /// <param name="factory">The debugger's own factory.</param>
            /// <param name="root">The debugger's own layout root.</param>
            public DebuggerBlock(DebuggerDockFactory factory, IRootDock root)
            {
                Id = "DebuggerBlock";
                Title = "Debugger";
                CanFloat = true;
                CanClose = false;
                InnerFactory = factory;
                InnerRoot = root;
            }

            /// <summary>The debugger's own factory (separate from the main one).</summary>
            public DebuggerDockFactory InnerFactory { get; }

            /// <summary>The debugger's own layout root, shown by a nested DockControl.</summary>
            public IRootDock InnerRoot { get; }
        }

        /// <summary>
        /// The whole debugger, as one item, docks to the right of the display through the same
        /// call a drop makes, floats out into its own window, and docks back in. Its inner layout
        /// (its own two columns of panels) must be the same after every step.
        /// </summary>
        [AvaloniaTest]
        public void WholeDebuggerAsOneItem_DocksBesideTheDisplay_FloatsOut_AndDocksBack()
        {
            DockFactory factory = BuildMain(out RetroCoreHost host, out DisplayPanelViewModel display,
                out ConsolePanelViewModel console, out IRootDock root);
            try
            {
                DebuggerDockFactory debugFactory = new DebuggerDockFactory(new DapSession());
                IRootDock debugRoot = debugFactory.BuildPreset("source");
                string innerBefore = ShapeOf(debugRoot);
                DebuggerBlock block = new DebuggerBlock(debugFactory, debugRoot);

                // Put the block into the main layout as a tab of the display dock (so it has an
                // owner), then drop it on the display dock's right edge.
                IDock displayDock = (IDock)display.Owner!;
                factory.AddDockable(displayDock, block);
                DockManager manager = new DockManager(new DockService());

                bool docked = manager.ValidateDockable(block, displayDock, DragAction.Move, DockOperation.Right, bExecute: true);
                Assert.That(docked, Is.True, "the drop to the right must be accepted");
                IDock blockDock = (IDock)block.Owner!;
                Assert.That(blockDock.VisibleDockables!.Count, Is.EqualTo(1), "the block is alone in its dock: one item");
                Assert.That(blockDock.Owner, Is.SameAs(displayDock.Owner), "block dock and display dock share a parent");
                IList<IDockable> row = ((IDock)displayDock.Owner!).VisibleDockables!;
                Assert.That(row.IndexOf(blockDock), Is.GreaterThan(row.IndexOf(displayDock)), "the block is right of the display");
                Assert.That(Contains(displayDock, block), Is.False, "not a tab of the display any more");
                Assert.That(ShapeOf(debugRoot), Is.EqualTo(innerBefore), "docking must not touch the debugger's inner layout");
                Assert.That(debugRoot.Factory, Is.SameAs(debugFactory), "the inner layout keeps its own factory");

                // Undock: float the block into its own window.
                factory.FloatDockable(block);
                Assert.That(root.Windows!.Count, Is.EqualTo(1), "floating must open one window");
                Assert.That(Contains(root, block), Is.False, "the block has left the main tree");
                Assert.That(ShapeOf(debugRoot), Is.EqualTo(innerBefore), "floating must not touch the inner layout");

                // Dock back: the drop takes the floating window layout's ActiveDockable as source.
                IDockable source = root.Windows[0].Layout!.ActiveDockable!;
                bool back = manager.ValidateDockable(source, displayDock, DragAction.Move, DockOperation.Right, bExecute: true);
                Assert.That(back, Is.True, "the drop back in must be accepted");
                Assert.That(Contains(root, block), Is.True, "the block is back in the main tree");
                IDock backDock = (IDock)block.Owner!;
                Assert.That(backDock.Owner, Is.SameAs(displayDock.Owner), "back beside the display");
                row = ((IDock)displayDock.Owner!).VisibleDockables!;
                Assert.That(row.IndexOf(backDock), Is.GreaterThan(row.IndexOf(displayDock)), "back to the right of the display");
                Assert.That(root.Windows.Count, Is.Zero, "the emptied floating window must be closed");
                Assert.That(ShapeOf(debugRoot), Is.EqualTo(innerBefore), "docking back must not touch the inner layout");
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>
        /// A DockControl placed inside the block's content builds the debugger's own layout and
        /// registers with the DEBUGGER factory only, so drags inside it search only the debugger's
        /// docks (inner rearranging stays possible) and never the main window's.
        /// </summary>
        [AvaloniaTest]
        public void NestedDockControl_BuildsTheDebuggerLayout_InItsOwnFactory()
        {
            DockFactory factory = BuildMain(out RetroCoreHost host, out DisplayPanelViewModel display,
                out ConsolePanelViewModel console, out IRootDock root);
            global::Avalonia.Controls.Window? window = null;
            Dock.Avalonia.Themes.Fluent.DockFluentTheme? dockTheme = null;
            try
            {
                DebuggerDockFactory debugFactory = new DebuggerDockFactory(new DapSession());
                IRootDock debugRoot = debugFactory.BuildPreset("source");

                // The shared test app leaves out the dock theme (no other test hosts a dock), and
                // without it a DockControl has no template and draws nothing. App.axaml loads it at
                // application level, so it is added there here, BEFORE the controls are built
                // (measured: added after the window got its content, no template was found), and
                // removed at the end so other tests are not affected.
                dockTheme = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
                global::Avalonia.Application.Current!.Styles.Add(dockTheme);

                // The block goes into the main layout, docked right of the display, and the window
                // gets a data template that turns the block into a DockControl over the debugger's
                // own root. So the inner control is really INSIDE the main dock's panel content.
                IDock displayDock = (IDock)display.Owner!;
                DebuggerBlock block = new DebuggerBlock(debugFactory, debugRoot);
                factory.AddDockable(displayDock, block);
                DockManager manager = new DockManager(new DockService());
                Assert.That(manager.ValidateDockable(block, displayDock, DragAction.Move, DockOperation.Right, bExecute: true), Is.True);
                string innerBefore = ShapeOf(debugRoot);

                Dock.Avalonia.Controls.DockControl outer = new Dock.Avalonia.Controls.DockControl { Layout = root };
                window = new global::Avalonia.Controls.Window { Width = 1200, Height = 800 };
                window.DataTemplates.Add(new global::Avalonia.Controls.Templates.FuncDataTemplate<DebuggerBlock>(BuildBlockView));
                window.Content = outer;

                window.Show();
                Dispatch();
                window.UpdateLayout();
                Dispatch();

                // Find the nested DockControl inside the outer one.
                Dock.Avalonia.Controls.DockControl? inner = null;
                IEnumerable<global::Avalonia.Visual> all = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(outer);
                using (IEnumerator<global::Avalonia.Visual> e = all.GetEnumerator())
                {
                    while (e.MoveNext())
                    {
                        if (e.Current is Dock.Avalonia.Controls.DockControl d && !ReferenceEquals(d, outer))
                        {
                            inner = d;
                            break;
                        }
                    }
                }
                Assert.That(inner, Is.Not.Null, "the block's content must be a DockControl nested inside the main DockControl");

                Assert.That(debugFactory.DockControls.Contains(inner!), Is.True, "the nested control registers with the debugger factory");
                Assert.That(factory.DockControls.Contains(inner!), Is.False, "and NOT with the main factory");
                Assert.That(factory.DockControls.Contains(outer), Is.True, "the outer control registers with the main factory");
                Assert.That(debugFactory.DockControls.Contains(outer), Is.False);
                Assert.That(ShapeOf(debugRoot), Is.EqualTo(innerBefore), "showing it must not change the inner layout");

                // The inner control built visuals for the debugger layout: one of its panels is in the visual tree.
                window.UpdateLayout();
                Dispatch();
                bool foundPanel = false;
                int count = 0;
                System.Text.StringBuilder seen = new System.Text.StringBuilder();
                IEnumerable<global::Avalonia.Visual> visuals = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(inner!);
                using (IEnumerator<global::Avalonia.Visual> e = visuals.GetEnumerator())
                {
                    while (e.MoveNext())
                    {
                        count++;
                        if (e.Current is global::Avalonia.Controls.Control c && c.DataContext is IDockable d)
                        {
                            if (seen.Length < 400)
                            {
                                seen.Append(d.Id).Append(' ');
                            }
                            if (d.Id == "Variables")
                            {
                                foundPanel = true;
                            }
                        }
                    }
                }
                Assert.That(foundPanel, Is.True,
                    "the nested control must render the debugger's Variables panel; visuals=" + count + " ids seen: " + seen
                    + " attached=" + (global::Avalonia.Controls.TopLevel.GetTopLevel(inner!) != null)
                    + " template=" + (inner!.Template != null)
                    + " bounds=" + inner.Bounds + " windowVisible=" + window.IsVisible);
            }
            finally
            {
                window?.Close();
                if (dockTheme != null)
                {
                    global::Avalonia.Application.Current!.Styles.Remove(dockTheme);
                }
                host.Shutdown();
            }
        }

        /// <summary>The view for a debugger block: a DockControl over the debugger's own root.</summary>
        /// <param name="block">The block.</param>
        /// <param name="scope">Name scope (unused).</param>
        /// <returns>The nested DockControl.</returns>
        private static global::Avalonia.Controls.Control BuildBlockView(DebuggerBlock block, global::Avalonia.Controls.INameScope scope)
        {
            return new Dock.Avalonia.Controls.DockControl { Layout = block.InnerRoot };
        }

        /// <summary>Runs queued UI work and renders one frame.</summary>
        private static void Dispatch()
        {
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            global::Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
    }
}
