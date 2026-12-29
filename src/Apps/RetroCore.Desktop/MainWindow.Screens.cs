//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Desktop
{
    /// <summary>
    /// The main window's screens follow the console: display.show and the display-scaling option.
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>The scaling name of the machine when it was last looked at.</summary>
        private string? _scalingSeen;

        /// <summary>The screen the display commands had chosen when it was last looked at.</summary>
        private int _screenSeen;

        /// <summary>The screen whose tab was in front when it was last looked at (see <see cref="Docking.DockFactory.FrontScreen"/>).</summary>
        private int _frontSeen;

        /// <summary>
        /// Brings the screen display.show chose to the front, tells the display commands about a tab the
        /// user brought to the front, and draws with the scaling the machine asks for now. Runs on the
        /// status tick: a command runs on another thread and in any host, and only changes the state.
        /// </summary>
        private void FollowDisplayCommands()
        {
            string? scaling = _host.Engine.CurrentMachine?.DisplayScalingModeName;
            if (scaling != _scalingSeen)
            {
                _scalingSeen = scaling;
                ApplyDisplayScaling();
            }

            int chosen = _host.DisplaySelection.ActiveIndex;
            if (chosen != _screenSeen)
            {
                _screenSeen = chosen;
                BringScreenToFront(chosen);
                _frontSeen = _vm.Docking.FrontScreen;
                return;
            }

            int front = _vm.Docking.FrontScreen;
            if (front == _frontSeen) return;
            _frontSeen = front;
            if (front < 0) return; // a terminal or Settings is in front: no screen was chosen
            _screenSeen = front;
            _host.DisplaySelection.ActiveIndex = front;
        }

        // Screen 0 is the main display; the others are tabs or windows, in their order.
        private void BringScreenToFront(int index)
        {
            if (index >= 1 && index <= _secondaryWindows.Count) _secondaryWindows[index - 1].Activate();
            else _vm.Docking.BringScreenToFront(index);
        }
    }
}
