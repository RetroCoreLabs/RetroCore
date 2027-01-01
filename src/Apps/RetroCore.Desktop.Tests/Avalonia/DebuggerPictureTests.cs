//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.VisualTree;

using RetroCore.Debugger.Dap.Protocol.Enums;

using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;
using RetroCore.Desktop.Debugger.Views;
using RetroCore.Desktop.Themes;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Pictures of the debugger window over a Commodore 64, in a dark and a light theme and in two sizes, for a
    /// person to look at.
    /// </summary>
    /// <remarks>The run setting <c>DebuggerPictures</c> is the folder for them.</remarks>
    [TestFixture]
    [NonParallelizable]
    public class DebuggerPictureTests
    {
        private static readonly string[] s_presets = { "source", "disasm", "memory", "triage" };

        /// <summary>Every layout in both themes and both sizes, while the machine stands at a breakpoint.</summary>
        /// <returns>The running test.</returns>
        [AvaloniaTest]
        [Explicit("Writes pictures to look at; needs the ROM files of the Commodore 64.")]
        public Task EveryLayout()
        {
            return DebuggerStage.WithStyles(() => DebuggerStage.WithMachine("RetroCoreDebuggerPictures", typeof(RetroCore.Machines.C64.C64Machine), async host =>
            {
                string folder = TestContext.Parameters.Get("DebuggerPictures", Path.Combine(TestContext.CurrentContext.WorkDirectory, "debugger-pictures"));
                Directory.CreateDirectory(folder);
                DebuggerStage.Command(host, "machine.start c64");
                await DebuggerStage.PumpFor(3000);
                DebuggerWindow window = new DebuggerWindow(host.Engine) { Width = 1200, Height = 720 };
                window.Show();
                DebuggerWindowViewModel debugger = (DebuggerWindowViewModel)window.DataContext!;
                DapSession session = debugger.Session;
                debugger.BreakCommand.Execute(null);
                await DebuggerStage.Until(() => session.IsStopped, "Break stops it");
                // In the C64's wait for a key (KERNAL, $E5CD LDA $C6).
                session.ToggleBreakpoint(0xE5CD);
                session.AddWatch("A");
                session.AddWatch("*0x00C6");
                debugger.ContinueCommand.Execute(null);
                await DebuggerStage.PumpFor(300);
                await DebuggerStage.Until(() => session.IsStopped, "it stops in the wait for a key");
                session.SetBreakpoint(new BreakpointWish { Place = "EA31", Condition = "A == 0x10 && X != 0", HitCondition = ">= 3" }, _ => { });
                session.SetBreakpoint(new BreakpointWish { Kind = BreakpointKind.Data, Place = "D020", Access = DapDataAccessType.ReadWrite }, _ => { });
                session.SetBreakpoint(new BreakpointWish { Kind = BreakpointKind.Data, Place = "reg:X", Condition = "== 0x10" }, _ => { });
                session.EnableTrace();
                debugger.StepInCommand.Execute(null);
                await DebuggerStage.PumpFor(300);
                try
                {
                    await Shoot(window, debugger, folder, BuiltInThemes.Dark, "dark");
                    await ShootPanelsAndDialogs(window, debugger, folder, "dark");
                    await Shoot(window, debugger, folder, BuiltInThemes.Light, "light");
                    await ShootPanelsAndDialogs(window, debugger, folder, "light");
                }
                finally
                {
                    ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
                    window.Close();
                }
            }));
        }

        // Panels that are not in front in any layout, and the windows that ask something.
        private static async Task ShootPanelsAndDialogs(DebuggerWindow window, DebuggerWindowViewModel debugger, string folder, string name)
        {
            window.Width = 1200;
            window.Height = 720;
            debugger.SwitchPresetCommand.Execute("source");
            string[] panels = { "Symbols", "Modules", "Terminal", "Threads", "DebugStatus", "Memory", "Breakpoints" };
            for (int i = 0; i < panels.Length; i++)
            {
                debugger.ShowPanel(panels[i]);
                await DebuggerStage.PumpFor(300);
                if (panels[i] == "Breakpoints") Lists(window).SelectedIndex = 2;
                DebuggerStage.Save(window, Path.Combine(folder, name + "-panel-" + panels[i] + ".png"));
            }
            Window[] dialogs =
            {
                new BreakpointDialog(debugger.Session, BreakpointKind.Data, debugger.Session.Watchpoints[0]), new RegisterWatchDialog(debugger.Session, debugger.Session.Watchpoints[1]),
                new ConnectDialog(debugger.Session), new LaunchDialog(debugger.Session),
            };
            for (int i = 0; i < dialogs.Length; i++)
            {
                _ = dialogs[i].ShowDialog(window);
                if (dialogs[i] is LaunchDialog launch) launch.Problem.Show("Say which program.");
                DebuggerStage.Save(dialogs[i], Path.Combine(folder, name + "-dialog-" + dialogs[i].GetType().Name + ".png"));
                dialogs[i].Close();
            }
        }

        private static TabControl Lists(DebuggerWindow window)
        {
            TabControl? lists = window.FindDescendantOfType<BreakpointsToolView>()?.FindControl<TabControl>("Lists");
            Assert.That(lists, Is.Not.Null, "the Breakpoints panel is not shown");
            return lists!;
        }

        private static async Task Shoot(DebuggerWindow window, DebuggerWindowViewModel debugger, string folder, ThemeDefinition theme, string name)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);
            int[] widths = { 1200, 800 };
            int[] heights = { 720, 480 };
            for (int size = 0; size < widths.Length; size++)
            {
                window.Width = widths[size];
                window.Height = heights[size];
                for (int i = 0; i < s_presets.Length; i++)
                {
                    debugger.SwitchPresetCommand.Execute(s_presets[i]);
                    await DebuggerStage.PumpFor(400);
                    DebuggerStage.Save(window, Path.Combine(folder, name + "-" + widths[size] + "x" + heights[size] + "-" + s_presets[i] + ".png"));
                }
            }
        }
    }
}
