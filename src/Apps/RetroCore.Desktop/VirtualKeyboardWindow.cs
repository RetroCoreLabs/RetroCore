//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;
using Avalonia.Media;

using RetroCore.Abstractions.Input;
using RetroCore.Hosting.VirtualKeyboard;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// A small always-available window that shows the on-screen virtual keyboard.
    /// </summary>
    /// <remarks>
    /// Hosts a <see cref="VirtualKeyboardControl"/> bound to the machine's input. It sizes to its
    /// content and does not take the taskbar slot, so it sits alongside the main window as a tool
    /// palette. Because the key buttons are non-focusable, clicking keys here does not disturb the
    /// physical keyboard focus on the main window's display.
    /// </remarks>
    public sealed class VirtualKeyboardWindow : Window
    {
        /// <summary>The inner keyboard control.</summary>
        private readonly VirtualKeyboardControl _keyboard;

        /// <summary>
        /// Raised after a key is pressed, carrying its label (forwarded from the inner control).
        /// </summary>
        public event VirtualKeyPressedHandler? KeyPressed;

        /// <summary>
        /// Initializes the virtual keyboard window for the given controller and layout.
        /// </summary>
        /// <param name="controller">
        /// The controller key presses are sent to.
        /// </param>
        /// <param name="layout">
        /// The keyboard layout to render.
        /// </param>
        public VirtualKeyboardWindow(VirtualKeyboardController controller, KeyboardLayout layout)
        {
            Title = "Virtual Keyboard — " + layout.DisplayName;

            _keyboard = new VirtualKeyboardControl();
            _keyboard.SetController(controller);
            _keyboard.SetLayout(layout);
            _keyboard.KeyPressed += OnControlKeyPressed;

            // Open at the keyboard's natural 1:1 size (compact), and let the user
            // resize freely — the Viewbox scales the keys uniformly to fit.
            CanResize = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Width = _keyboard.NaturalWidth;
            Height = _keyboard.NaturalHeight + 32.0;   // + title bar

            Content = new Viewbox
            {
                Stretch = Stretch.Uniform,
                Child = _keyboard
            };
        }

        /// <summary>
        /// Refreshes the modifier-key highlights (after a physical modifier key changed the latch).
        /// </summary>
        public void RefreshModifierHighlights()
        {
            _keyboard.RefreshModifierHighlights();
        }

        /// <summary>
        /// Lights (or clears) the on-screen key at a matrix cell while its physical
        /// counterpart is held, so the virtual keyboard mirrors the PC keyboard.
        /// </summary>
        /// <param name="matrixRow">Matrix row of the key.</param>
        /// <param name="matrixColumn">Matrix column of the key.</param>
        /// <param name="active"><see langword="true"/> to light, <see langword="false"/> to release.</param>
        public void SetKeyActive(int matrixRow, int matrixColumn, bool active)
        {
            _keyboard.SetCellActive(matrixRow, matrixColumn, active);
        }

        /// <summary>
        /// Lights (or clears) a non-matrix on-screen key (e.g. RESTORE) by its host key.
        /// </summary>
        /// <param name="hostKey">The host key the on-screen key emits.</param>
        /// <param name="active"><see langword="true"/> to light, <see langword="false"/> to release.</param>
        public void SetKeyActiveByHostKey(HostKey hostKey, bool active)
        {
            _keyboard.SetHostKeyActive(hostKey, active);
        }

        /// <summary>
        /// Sets an indicator lamp's lit/unlit state (the host polls the machine and pushes it here).
        /// </summary>
        /// <param name="id">The indicator id.</param>
        /// <param name="on"><see langword="true"/> to light the lamp.</param>
        public void SetIndicatorState(string id, bool on)
        {
            _keyboard.SetIndicatorState(id, on);
        }

        /// <summary>
        /// Forwards a key press from the inner control to listeners of this window.
        /// </summary>
        /// <param name="label">
        /// The pressed key's label.
        /// </param>
        private void OnControlKeyPressed(string label)
        {
            KeyPressed?.Invoke(label);
        }
    }
}
