//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The window app with the IBM System/360 (<c>s360-generic</c>), checked as a person sees it: the
    /// console screen, a guest program's output, typing, the drawn operator panel, the toolbar and
    /// the log window. The checks are in <see cref="S370UiChecks"/>; each test writes
    /// <c>RetroCoreTestReports\S370\Reports\&lt;test&gt;.md</c> in the computer's temporary folder, and its
    /// pictures under <c>Screenshots</c> beside it.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class S360UiTests
    {
        /// <summary>The machine id.</summary>
        private const string MachineId = "s360-generic";

        /// <summary>True for the System/370.</summary>
        private const bool System370 = false;

        // Keep the machine assembly loaded so the catalogue scan finds the machine.
        private static readonly Type Pin = typeof(System360Machine);

        /// <summary>--machine: the description on the console screen, Running, the drawn panel with its keys and lamps, no toolbar strip.</summary>
        [AvaloniaTest]
        public void S360_Start_ShowsDescription_Runs_AndShowsThePanel()
        {
            S370UiSession.Run(MachineId, nameof(S360_Start_ShowsDescription_Runs_AndShowsThePanel), ui => S370UiChecks.StartShowsDescriptionAndPanel(ui, System370));
        }

        /// <summary>A program writes HELLO to the 3215 at 009: on the screen while running and after it waits.</summary>
        [AvaloniaTest]
        public void S360_Program_Hello_IsOnTheScreen_RunningAndInWait()
        {
            S370UiSession.Run(MachineId, nameof(S360_Program_Hello_IsOnTheScreen_RunningAndInWait), S370UiChecks.HelloIsOnTheScreen);
        }

        /// <summary>Typing on the machine screen reaches the 3215 read; the program's echo is on the screen.</summary>
        [AvaloniaTest]
        public void S360_Typing_ReachesThe3215Read_AndTheEchoIsShown()
        {
            S370UiSession.Run(MachineId, nameof(S360_Typing_ReachesThe3215Read_AndTheEchoIsShown), S370UiChecks.TypingReachesTheRead);
        }

        /// <summary>The Model 50 panel (panel=360-50) is drawn in the Display tab.</summary>
        [AvaloniaTest]
        public void S360_Model50Panel_IsDrawn()
        {
            ModelPanelIsDrawn(nameof(S360_Model50Panel_IsDrawn), "360-50", "IBM System/360 Model 50");
        }

        /// <summary>The Model 65 panel (panel=360-65) is drawn in the Display tab.</summary>
        [AvaloniaTest]
        public void S360_Model65Panel_IsDrawn()
        {
            ModelPanelIsDrawn(nameof(S360_Model65Panel_IsDrawn), "360-65", "IBM System/360 Model 65");
        }

        /// <summary>The inactive controls of the generic panel on a System/360.</summary>
        [AvaloniaTest]
        public void S360_GenericPanel_InactiveControlsLookInactive()
        {
            S370UiSession.Run(MachineId, nameof(S360_GenericPanel_InactiveControlsLookInactive), ui => S370UiChecks.InactiveControls(ui, "generic"));
        }

        /// <summary>The inactive controls of the Model 50 panel.</summary>
        [AvaloniaTest]
        public void S360_Model50Panel_InactiveControlsLookInactive()
        {
            S370UiSession.Run(MachineId, nameof(S360_Model50Panel_InactiveControlsLookInactive), ui => S370UiChecks.InactiveControls(ui, "360-50"));
        }

        /// <summary>The inactive controls of the Model 65 panel.</summary>
        [AvaloniaTest]
        public void S360_Model65Panel_InactiveControlsLookInactive()
        {
            S370UiSession.Run(MachineId, nameof(S360_Model65Panel_InactiveControlsLookInactive), ui => S370UiChecks.InactiveControls(ui, "360-65"));
        }

        /// <summary>A model's panel, chosen with the panel setting, is drawn in the Display tab.</summary>
        /// <param name="testName">The test.</param>
        /// <param name="panel">The panel setting.</param>
        /// <param name="title">The layout's title.</param>
        private static void ModelPanelIsDrawn(string testName, string panel, string title)
        {
            S370UiSession.Run(MachineId, testName, ui =>
            {
                ui.WaitForMachine();
                ui.Window.HostForTests.Engine.Invoke(() => ui.Machine.ConfigureFromArgs(new[] { "--panel=" + panel }));
                bool shown = S370UiSession.PumpUntil(() => ui.ViewModel.DisplayPanel.Panel.PanelTitle == title, 5000);
                Assert.That(shown, Is.True, "the Display tab shows the panel: " + ui.ViewModel.DisplayPanel.Panel.PanelTitle);
                int drawn = 0;
                S370UiSession.PumpUntil(() => (drawn = ui.CaptureDisplayTab("08-panel-" + panel, title)) > 5000, 5000);
                Assert.That(drawn, Is.GreaterThan(5000), "the panel is drawn");
                S370UiChecks.PanelStoppedAndRunning(ui, panel);
            });
        }

        /// <summary>View, Operator Panel and panel.window open the drawn panel; its keys change the lamps.</summary>
        [AvaloniaTest]
        public void S360_DrawnPanel_Opens_IsDrawn_AndItsKeysChangeTheLamps()
        {
            S370UiSession.Run(MachineId, nameof(S360_DrawnPanel_Opens_IsDrawn_AndItsKeysChangeTheLamps), ui => S370UiChecks.DrawnPanelWorks(ui, System370));
        }

        /// <summary>The generic panel's storage rows are dark while stopped and follow a running program.</summary>
        [AvaloniaTest]
        public void S360_GenericPanel_StoppedAndRunning()
        {
            S370UiSession.Run(MachineId, nameof(S360_GenericPanel_StoppedAndRunning), ui =>
            {
                ui.WaitForMachine();
                S370UiChecks.PanelStoppedAndRunning(ui, "generic");
            });
        }

        /// <summary>The console's own keys are under its tab and under the drawn panel.</summary>
        [AvaloniaTest]
        public void S360_ConsoleKeys_AreOnlyInTheConsoleTab()
        {
            S370UiSession.Run(MachineId, nameof(S360_ConsoleKeys_AreOnlyInTheConsoleTab), ui => S370UiChecks.ConsoleKeysWork(ui, "1052"));
        }

        /// <summary>Every toolbar button shown works.</summary>
        [AvaloniaTest]
        public void S360_ToolbarButtons_AllWork()
        {
            S370UiSession.Run(MachineId, nameof(S360_ToolbarButtons_AllWork), ui => S370UiChecks.ToolbarButtonsWork(ui, System370));
        }

        /// <summary>View -> Log Messages opens and shows lines from the machine.</summary>
        [AvaloniaTest]
        public void S360_LogWindow_ShowsMachineLines()
        {
            S370UiSession.Run(MachineId, nameof(S360_LogWindow_ShowsMachineLines), ui => S370UiChecks.LogWindowShowsMachineLines(ui, MachineId));
        }
    }
}
