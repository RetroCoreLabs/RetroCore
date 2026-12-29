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
    /// The window app with the IBM System/370 (<c>s370-generic</c>), checked as a person sees it: the
    /// console screen, a guest program's output, typing, the drawn operator panel, the toolbar and
    /// the log window. The checks are in <see cref="S370UiChecks"/>; each test writes
    /// <c>RetroCoreTestReports\S370\Reports\&lt;test&gt;.md</c> in the computer's temporary folder, and its
    /// pictures under <c>Screenshots</c> beside it.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class S370UiTests
    {
        /// <summary>The machine id.</summary>
        private const string MachineId = "s370-generic";

        /// <summary>True for the System/370.</summary>
        private const bool System370 = true;

        // Keep the machine assembly loaded so the catalogue scan finds the machine.
        private static readonly Type Pin = typeof(System370Machine);

        /// <summary>--machine: the description on the console screen, Running, the drawn panel with its keys and lamps, no toolbar strip.</summary>
        [AvaloniaTest]
        public void S370_Start_ShowsDescription_Runs_AndShowsThePanel()
        {
            S370UiSession.Run(MachineId, nameof(S370_Start_ShowsDescription_Runs_AndShowsThePanel), ui => S370UiChecks.StartShowsDescriptionAndPanel(ui, System370));
        }

        /// <summary>A program writes HELLO to the 3215 at 009: on the screen while running and after it waits.</summary>
        [AvaloniaTest]
        public void S370_Program_Hello_IsOnTheScreen_RunningAndInWait()
        {
            S370UiSession.Run(MachineId, nameof(S370_Program_Hello_IsOnTheScreen_RunningAndInWait), S370UiChecks.HelloIsOnTheScreen);
        }

        /// <summary>Typing on the machine screen reaches the 3215 read; the program's echo is on the screen.</summary>
        [AvaloniaTest]
        public void S370_Typing_ReachesThe3215Read_AndTheEchoIsShown()
        {
            S370UiSession.Run(MachineId, nameof(S370_Typing_ReachesThe3215Read_AndTheEchoIsShown), S370UiChecks.TypingReachesTheRead);
        }

        /// <summary>View, Operator Panel and panel.window open the drawn panel; its keys change the lamps.</summary>
        [AvaloniaTest]
        public void S370_DrawnPanel_Opens_IsDrawn_AndItsKeysChangeTheLamps()
        {
            S370UiSession.Run(MachineId, nameof(S370_DrawnPanel_Opens_IsDrawn_AndItsKeysChangeTheLamps), ui => S370UiChecks.DrawnPanelWorks(ui, System370));
        }

        /// <summary>The generic panel's storage rows are dark while stopped and follow a running program.</summary>
        [AvaloniaTest]
        public void S370_GenericPanel_StoppedAndRunning()
        {
            S370UiSession.Run(MachineId, nameof(S370_GenericPanel_StoppedAndRunning), ui =>
            {
                ui.WaitForMachine();
                S370UiChecks.PanelStoppedAndRunning(ui, "generic");
            });
        }

        /// <summary>The console's own keys are under its tab and under the drawn panel.</summary>
        [AvaloniaTest]
        public void S370_ConsoleKeys_AreOnlyInTheConsoleTab()
        {
            S370UiSession.Run(MachineId, nameof(S370_ConsoleKeys_AreOnlyInTheConsoleTab), ui => S370UiChecks.ConsoleKeysWork(ui, "3215"));
        }

        /// <summary>Every toolbar button shown works.</summary>
        [AvaloniaTest]
        public void S370_ToolbarButtons_AllWork()
        {
            S370UiSession.Run(MachineId, nameof(S370_ToolbarButtons_AllWork), ui => S370UiChecks.ToolbarButtonsWork(ui, System370));
        }

        /// <summary>The inactive controls of the generic panel on a System/370.</summary>
        [AvaloniaTest]
        public void S370_GenericPanel_InactiveControlsLookInactive()
        {
            S370UiSession.Run(MachineId, nameof(S370_GenericPanel_InactiveControlsLookInactive), ui => S370UiChecks.InactiveControls(ui, "generic"));
        }

        /// <summary>The panel's POWER OFF key switches the machine off.</summary>
        [AvaloniaTest]
        public void S370_PanelPowerOffKey_SwitchesTheMachineOff()
        {
            S370UiSession.Run(MachineId, nameof(S370_PanelPowerOffKey_SwitchesTheMachineOff), ui =>
            {
                ui.WaitForMachine();
                ui.ShowDisplayTab();
                Assert.That(ui.ViewModel.DisplayPanel.Panel.Panel.Click("power-off", -1, false), Is.EqualTo("panel.press power-off"));
                Assert.That(S370UiSession.PumpUntil(() => ui.Window.IsPoweredOff, 10000), Is.True, "POWER OFF on the panel switches the machine off");
            });
        }

        /// <summary>View -> Log Messages opens and shows lines from the machine.</summary>
        [AvaloniaTest]
        public void S370_LogWindow_ShowsMachineLines()
        {
            S370UiSession.Run(MachineId, nameof(S370_LogWindow_ShowsMachineLines), ui => S370UiChecks.LogWindowShowsMachineLines(ui, MachineId));
        }
    }
}
