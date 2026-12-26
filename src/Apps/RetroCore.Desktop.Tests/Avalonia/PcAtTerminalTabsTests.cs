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
using RetroCore.Desktop.Docking;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.ViewModels;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The PC/AT's serial ports in the RetroCore window: one terminal tab per fitted port, titled
    /// with the name the PC knows the port by (COM1, COM2, ...) while the port's setting name stays
    /// tty0, tty1, ..., and the tabs follow the <c>serial-ports</c> setting.
    /// </summary>
    /// <remarks>
    /// Runs the real host (<see cref="RetroCoreHost"/>, which starts the machine and makes the
    /// terminals), the tab list the main window builds (<see cref="TerminalTabViewModel.ForHost"/>)
    /// and the real dock layout. No MainWindow, because a MainWindow reads and writes the user's own
    /// config file (see <see cref="TerminalTabsDockTests"/>).
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtTerminalTabsTests
    {
        /// <summary>
        /// A pcat386 starts with two serial ports and gets two terminal tabs, COM1 (port tty0) and
        /// COM2 (port tty1). Setting four ports gives four tabs, one port gives one: the setting
        /// changes the ports the machine has, and the host makes the terminals again from them.
        /// </summary>
        [AvaloniaTest]
        public void PcAt386_OneTerminalTabPerSerialPort_FollowsTheSerialPortsSetting()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("pcat-terminal-tabs");
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            DisplayPanelViewModel display = new DisplayPanelViewModel(host);
            DockFactory factory = new DockFactory(display, new ConsolePanelViewModel());
            IRootDock root = factory.CreateLayout();
            factory.InitLayout(root);
            try
            {
                host.RunCommand("machine.start pcat386");
                Assert.That(host.Engine.CurrentMachine, Is.Not.Null, "pcat386 must start");

                factory.SetTerminalTabs(TerminalTabViewModel.ForHost(host));
                AssertTabs(factory, display, "COM1", "COM2");

                // Since 2026-11-18 the video card is in slot 5 of the default card set, so the
                // eight slots hold seven cards: COM3 and COM4 need a card taken out first.
                Assert.That(host.ConfigureCurrentMachine(new[] { "--isa2=empty" }), Is.True, host.LastOptionError);
                Assert.That(host.ConfigureCurrentMachine(new[] { "--serial-ports=4" }), Is.True, host.LastOptionError);
                factory.SetTerminalTabs(TerminalTabViewModel.ForHost(host));
                AssertTabs(factory, display, "COM1", "COM2", "COM3", "COM4");

                Assert.That(host.ConfigureCurrentMachine(new[] { "--serial-ports=1" }), Is.True, host.LastOptionError);
                factory.SetTerminalTabs(TerminalTabViewModel.ForHost(host));
                AssertTabs(factory, display, "COM1");
            }
            finally
            {
                factory.ClearTerminalTabs();
                host.Shutdown();
            }
        }

        /// <summary>
        /// A pcat386 started by the command line with its video card taken out
        /// (<c>machine.start pcat386 --args "--isa5=empty"</c>, as an .ini script does) shows the
        /// notice screen saying it has no video card, not the VGA's black screen; with the card put
        /// back through its settings, the VGA is the screen again.
        /// </summary>
        [AvaloniaTest]
        public void PcAt386_StartedWithNoVideoCard_ShowsTheNoticeScreen()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("pcat-no-video-card");
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                Assert.That(host.RunCommand("machine.start pcat386 --args \"--isa5=empty\""), Is.True);
                global::RetroCore.Machines.PCAT.PcAt386Machine? machine =
                    host.Engine.CurrentMachine as global::RetroCore.Machines.PCAT.PcAt386Machine;
                Assert.That(machine, Is.Not.Null, "pcat386 must start");
                Assert.That(machine!.Isa.CardIn(5), Is.Null, "the video card is out");
                Assert.That(host.Engine.ActiveDisplay, Is.Not.Null);
                Assert.That(host.Engine.ActiveDisplay, Is.Not.SameAs(machine.Video), "the engine shows the notice, not the VGA");
                Assert.That(host.Engine.ActiveDisplay, Is.SameAs(((global::RetroCore.Machines.Base.IGraphicsMachine)machine).Display), "the machine's no-video-card screen");

                // The card put back through the machine's settings: the VGA is the screen again.
                Assert.That(host.ConfigureCurrentMachine(new[] { "--isa5=vga" }), Is.True, host.LastOptionError);
                Assert.That(machine.Isa.CardIn(5), Is.InstanceOf<global::RetroCore.Devices.Isa.VgaDisplayAdapterCard>());
                Assert.That(host.Engine.ActiveDisplay, Is.SameAs(machine.Video), "with the card the VGA is the screen");
            }
            finally
            {
                host.Shutdown();
            }
        }

        // The terminal tabs are exactly one per port, in order, beside the display: tab i is titled
        // titles[i] (COM1, ...) and shows the machine's port tty<i>.
        private static void AssertTabs(DockFactory factory, DisplayPanelViewModel display, params string[] titles)
        {
            IReadOnlyList<TerminalTabViewModel> tabs = factory.TerminalTabs;
            Assert.That(tabs.Count, Is.EqualTo(titles.Length), "one terminal tab per fitted serial port");
            for (int i = 0; i < titles.Length; i++)
            {
                Assert.That(tabs[i].Title, Is.EqualTo(titles[i]));
                Assert.That(tabs[i].Port.Name, Is.EqualTo("tty" + i));
            }

            IDock? dock = display.Owner as IDock;
            Assert.That(dock, Is.Not.Null, "the display must sit in a dock");
            Assert.That(dock!.VisibleDockables!.Count, Is.EqualTo(titles.Length + 1), "the display and the terminal tabs");
        }
    }
}
