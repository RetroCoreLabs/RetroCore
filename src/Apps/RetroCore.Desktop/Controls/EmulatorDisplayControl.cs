//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;
using Avalonia.Input;
using Avalonia.Threading;

using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Input;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The primary machine display: a <see cref="FrameSurfaceControl"/> that also routes keyboard
    /// and pointer input to the running machine.
    /// </summary>
    /// <remarks>
    /// The frame rendering — triple-buffer polling, scaling, the reused <see cref="System.Span{T}"/>
    /// memory copy — lives in <see cref="FrameSurfaceControl"/>, and the mouse in
    /// <see cref="MachineScreenControl"/>; the extra screens share both. This subclass adds the keyboard
    /// and the console.
    ///
    /// <para><b>Input</b></para>
    /// The control is the keyboard surface of the machine. Physical keys translate to
    /// <see cref="HostKey"/> and enqueue into the engine's input ring; printable characters arrive
    /// through <see cref="SubmitText"/> and are routed by the engine to the machine's matrix or latch
    /// input. Char-producing keys are suppressed on the key path while text input is enabled (the
    /// <see cref="InputModeState"/> toggle) so the same keystroke is not delivered twice — the same
    /// single host-level guard the SDL2 host uses.
    /// </remarks>
    public sealed class EmulatorDisplayControl : MachineScreenControl
    {
        /// <summary>Host text-input mode (drives char-producing-key suppression), or <c>null</c>.</summary>
        private InputModeState? _inputMode;

        /// <summary>Machine-console surface, when the attached machine has no framebuffer of its own.</summary>
        private ConsoleAutoAttach? _console;

        /// <summary>Console lines scrolled per wheel notch — matches the SDL2 host.</summary>
        private const int WheelLinesPerNotch = 3;

        /// <summary>The engine the typed keys go to: <see cref="MachineScreenControl.Engine"/>, or an emulated terminal's.</summary>
        private EmulationEngine? _keyEngine;

        /// <summary>Translates key events into engine input events; rebuilt when the engine changes.</summary>
        private KeyboardRouter? _keyboard;

        /// <inheritdoc/>
        /// <remarks>
        /// The main screen holds the mouse until another screen is clicked, and tells the window about the
        /// mouse of every screen.
        /// </remarks>
        public override void UsePointerCapture(RetroCore.Hosting.Machines.Input.PointerCapture capture)
        {
            base.UsePointerCapture(capture);
            capture.HostLock = this;
            capture.OnCaptureChanged += TellPointerGrab;
        }

        /// <summary>
        /// Attaches the engine whose primary frames this control displays and whose machine receives input.
        /// </summary>
        /// <param name="engine">
        /// The emulation engine, or <c>null</c> to detach.
        /// </param>
        public void SetEngine(EmulationEngine? engine)
        {
            SetMouseEngine(engine);
            SetSource(engine?.Frames);
            KeysGoTo(engine);
        }

        /// <summary>
        /// Sends the typed keys to another engine than the one whose screen this control shows, for as
        /// long as an emulated terminal's tab is in front.
        /// </summary>
        /// <param name="terminal">
        /// The engine that runs the terminal, or <c>null</c> to give the keys back to the machine.
        /// </param>
        public void SetTerminalInFront(EmulationEngine? terminal)
        {
            EmulationEngine? wanted = terminal ?? Engine;
            if (ReferenceEquals(wanted, _keyEngine)) return;

            // A key held down now would never be let go in the machine it went down in.
            _keyboard?.ReleaseAll();
            KeysGoTo(wanted);
        }

        /// <summary>Gets a value indicating whether the typed keys go to an emulated terminal.</summary>
        public bool TerminalInFront => _keyEngine != null && !ReferenceEquals(_keyEngine, Engine);

        private void KeysGoTo(EmulationEngine? engine)
        {
            _keyEngine = engine;
            _keyboard = engine == null
                ? null
                : new KeyboardRouter(engine.Input, () => _inputMode == null || _inputMode.TextInputEnabled, engine.Controllers);
        }

        /// <summary>
        /// Supplies the host text-input mode used to suppress double-typing.
        /// </summary>
        /// <param name="inputMode">
        /// The shared <see cref="InputModeState"/>, or <c>null</c> to treat text input as enabled.
        /// </param>
        public void SetConsole(ConsoleAutoAttach? console)
        {
            _console = console;
        }

        /// <summary>
        /// Drip-feed any pending console paste, honouring the port's back-pressure.
        /// </summary>
        /// <remarks>
        /// Called from the same ~60 Hz frame timer that consumes frames. Without it a queued
        /// console paste would sit in the queue for ever and never reach the machine.
        /// </remarks>
        protected override void OnFrameTick()
        {
            _console?.TickPaste();
        }

        /// <summary>
        /// Scroll the console back / forward on the mouse wheel, and drip-feed any pending paste.
        /// </summary>
        /// <param name="e">Wheel event data.</param>
        /// <remarks>
        /// Only meaningful while a console renderer is attached (a machine with no framebuffer of
        /// its own). A machine showing its own framebuffer has no scrollback, so the wheel is left
        /// to the base control.
        /// </remarks>
        protected override void OnPointerWheelChanged(global::Avalonia.Input.PointerWheelEventArgs e)
        {
            ConsoleAutoAttach? console = _console;
            if (console != null && console.HasConsole)
            {
                double dy = e.Delta.Y;
                if (dy > 0) console.ScrollUp((int)(dy * WheelLinesPerNotch));
                else if (dy < 0) console.ScrollDown((int)(-dy * WheelLinesPerNotch));
                e.Handled = true;
                return;
            }

            base.OnPointerWheelChanged(e);
        }

        public void SetInputMode(InputModeState? inputMode)
        {
            _inputMode = inputMode;
        }

        /// <summary>
        /// Takes keyboard focus when the control enters the visual tree so typing works immediately.
        /// </summary>
        /// <param name="e">
        /// Event data.
        /// </param>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);

            // Defer the focus to after layout — focusing a bare control synchronously during
            // attach is unreliable. A focused element is required for the platform to deliver
            // TextInput (layout-correct character) events.
            Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Input);
        }

        /// <summary>
        /// Routes a key press to the machine, synthesizing a character or a physical-key event.
        /// </summary>
        /// <remarks>
        /// Called by the window's tunnelling key handler so input works regardless of which child
        /// holds focus.
        /// </remarks>
        /// <param name="key">
        /// The Avalonia physical key that went down.
        /// </param>
        /// <param name="shift">
        /// Whether a Shift modifier is held.
        /// </param>
        /// <param name="ctrlOrAlt">
        /// Whether a Ctrl or Alt modifier is held.
        /// </param>
        /// <param name="physical">
        /// The physical key, which tells the keypad Enter from the big Enter; None when unknown.
        /// </param>
        /// <returns>
        /// <c>true</c> when the key was consumed; otherwise <c>false</c>.
        /// </returns>
        public bool SubmitKeyDown(Key key, bool shift, bool ctrlOrAlt, PhysicalKey physical = PhysicalKey.None)
        {
            // Shift + PageUp / PageDown / End scrolls the console history rather than reaching the
            // machine — the same binding the SDL2 host uses. Only while a console renderer is
            // attached; a machine showing its own framebuffer has no scrollback to move.
            ConsoleAutoAttach? console = _console;
            if (shift && console != null && console.HasConsole)
            {
                if (key == Key.PageUp) { console.ScrollPageUp(); return true; }
                if (key == Key.PageDown) { console.ScrollPageDown(); return true; }
                if (key == Key.End) { console.ScrollToLive(); return true; }
            }

            return _keyboard != null && _keyboard.KeyDown(key, shift, ctrlOrAlt, physical);
        }

        /// <summary>
        /// Routes a key release to the machine, symmetric to <see cref="SubmitKeyDown"/>.
        /// </summary>
        /// <param name="key">
        /// The Avalonia physical key that went up.
        /// </param>
        /// <param name="shift">
        /// Whether a Shift modifier is held.
        /// </param>
        /// <param name="ctrlOrAlt">
        /// Whether a Ctrl or Alt modifier is held.
        /// </param>
        /// <param name="physical">
        /// The physical key, which tells the keypad Enter from the big Enter; None when unknown.
        /// </param>
        /// <returns>
        /// <c>true</c> when the key was consumed; otherwise <c>false</c>.
        /// </returns>
        public bool SubmitKeyUp(Key key, bool shift, bool ctrlOrAlt, PhysicalKey physical = PhysicalKey.None)
        {
            return _keyboard != null && _keyboard.KeyUp(key, shift, ctrlOrAlt, physical);
        }

        /// <summary>
        /// Lets go of one key in the machine, but only when the machine holds it.
        /// </summary>
        /// <param name="key">
        /// The Avalonia physical key that went up.
        /// </param>
        /// <param name="physical">
        /// The physical key, which tells the keypad Enter from the big Enter; None when unknown.
        /// </param>
        /// <returns>
        /// <c>true</c> when a key-up was sent.
        /// </returns>
        public bool ReleaseKeyIfHeld(Key key, PhysicalKey physical = PhysicalKey.None)
        {
            return _keyboard != null && _keyboard.ReleaseIfHeld(key, physical);
        }

        /// <summary>
        /// Lets go of every key the machine still holds.
        /// </summary>
        /// <remarks>
        /// Called when the window loses focus, because the key releases then go to another window.
        /// </remarks>
        public void ReleaseAllHeldKeys()
        {
            _keyboard?.ReleaseAll();
        }

        /// <summary>
        /// Routes layout-correct typed text from the platform to the machine.
        /// </summary>
        /// <param name="text">
        /// The platform-resolved text (honours the active keyboard layout).
        /// </param>
        public void SubmitText(string? text)
        {
            _keyboard?.Text(text);
        }

        /// <summary>
        /// Gives the host pointer back when a key press is the release key.
        /// </summary>
        /// <param name="key">
        /// The key that went down.
        /// </param>
        /// <param name="physical">
        /// The physical key.
        /// </param>
        /// <param name="modifiers">
        /// The modifiers held.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the pointer was held and is free now: the key is the host's,
        /// and neither it nor its Ctrl and Alt stay down in the machine. False without a held
        /// pointer: the key is the machine's.
        /// </returns>
        public bool TryReleaseMouseWithKey(Key key, PhysicalKey physical, KeyModifiers modifiers)
        {
            if (!MachineHasMouse || !RetroCore.Hosting.Machines.Input.PointerCapture.IsReleaseKey(
                AvaloniaKeyMap.Translate(key, physical), physical == PhysicalKey.G,
                modifiers.HasFlag(KeyModifiers.Control), modifiers.HasFlag(KeyModifiers.Alt)))
            {
                return false;
            }

            _keyboard?.MouseReleasedWith(key, physical);
            ReleasePointerGrab();
            return true;
        }
    }
}
