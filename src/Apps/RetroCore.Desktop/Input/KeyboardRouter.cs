//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia.Input;

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Hosting;

namespace RetroCore.Desktop.Input
{
    /// <summary>
    /// Turns Avalonia key and text events into engine input events, matching the SDL2 host's split.
    /// </summary>
    /// <remarks>
    /// <para><b>Layout-correct characters</b></para>
    /// Printable characters come from the platform's <c>TextInput</c> event (delivered through
    /// <see cref="Text"/>), so the user's keyboard layout, Shift, AltGr, and dead keys are all
    /// honoured — a Nordic <c>Shift+2</c> produces <c>"</c>, not the US symbol. Those characters
    /// flow to the machine through <see cref="HostInputDispatch"/>, which routes a matrix keyboard
    /// to <c>QueueChar</c> (the machine maps the character to the correct cell and synthesizes
    /// Shift) and a latch keyboard to <c>TextInput</c>.
    ///
    /// <para><b>Physical keys</b></para>
    /// Control and navigation keys (Enter, Backspace, arrows, function keys) have no text companion,
    /// so they are delivered as physical key events from <see cref="KeyDown"/> / <see cref="KeyUp"/>.
    /// While text input is enabled, char-producing keys are <b>not</b> delivered on the key path —
    /// their character arrives through <see cref="Text"/> instead, avoiding double entry. When text
    /// input is disabled (raw matrix mode) every key is delivered physically so a scanned-matrix
    /// machine can read the raw cell directly.
    ///
    /// The router has no Avalonia visual dependency, so it is unit-tested by feeding it keys/text
    /// and draining the queue.
    /// </remarks>
    public sealed class KeyboardRouter
    {
        /// <summary>The engine input queue events are enqueued into.</summary>
        private readonly InputEventQueue _queue;

        /// <summary>Reads whether host text-input mode is on (characters) vs. off (raw matrix keys).</summary>
        private readonly Func<bool> _textInputEnabled;

        /// <summary>
        /// One flag per <see cref="HostKey"/> value: set while this router has sent the key down
        /// to the machine and not yet sent it up.
        /// </summary>
        /// <remarks>
        /// The machine keeps a key held until it is told otherwise, so every key sent down must
        /// be sent up again, whatever the modifiers or the focus are when the host lets go of it.
        /// </remarks>
        private readonly bool[] _heldInMachine = new bool[HostKeySlots];

        /// <summary>
        /// One flag per <see cref="HostKey"/> value: set while this router has sent the key down
        /// as a keyboard joystick key and not yet sent it up, so it comes up the same way even if
        /// the keyboard joystick was switched in between.
        /// </summary>
        private readonly bool[] _heldInController = new bool[HostKeySlots];

        /// <summary>
        /// The engine's controller router, which says which keys the keyboard joystick takes; null
        /// for no keyboard joystick.
        /// </summary>
        private readonly ControllerRouter? _controllers;

        /// <summary>Keeps the keys that released the mouse from the machine.</summary>
        private readonly RetroCore.Hosting.Machines.Input.ReleaseKeyGuard _releaseKeys = new RetroCore.Hosting.Machines.Input.ReleaseKeyGuard();

        /// <summary>
        /// Size of the held-key table. The highest <see cref="HostKey"/> value is 208.
        /// </summary>
        private const int HostKeySlots = 256;

        /// <summary>
        /// Initializes a new <see cref="KeyboardRouter"/>.
        /// </summary>
        /// <param name="queue">
        /// The engine input queue to enqueue into.
        /// </param>
        /// <param name="textInputEnabled">
        /// Callback returning <c>true</c> when text input is enabled (default mode).
        /// </param>
        /// <param name="controllers">
        /// The engine's controller router (<see cref="EmulationEngine.Controllers"/>): a key it
        /// claims for the keyboard joystick goes to the joystick only, never to the machine's
        /// keyboard. Null for no keyboard joystick.
        /// </param>
        public KeyboardRouter(InputEventQueue queue, Func<bool> textInputEnabled, ControllerRouter? controllers = null)
        {
            _queue = queue;
            _textInputEnabled = textInputEnabled;
            _controllers = controllers;
        }

        /// <summary>
        /// The mouse was released with a key: lets go of Ctrl, Alt and Shift in the machine, and
        /// keeps these keys from it until the user has let go of them.
        /// </summary>
        /// <param name="key">
        /// The key pressed with Ctrl and Alt.
        /// </param>
        /// <param name="physical">
        /// The physical key.
        /// </param>
        public void MouseReleasedWith(Key key, PhysicalKey physical)
        {
            _releaseKeys.MouseReleased(AvaloniaKeyMap.Translate(key, physical), modifier => ReleaseHeld(modifier));
        }

        /// <summary>
        /// Routes a key press, enqueuing a physical key event for control/raw keys only.
        /// </summary>
        /// <remarks>
        /// Returns <c>true</c> only when a physical key event was enqueued, so the caller can mark
        /// the platform event handled in that case. For a suppressed char-producing key it returns
        /// <c>false</c> so the companion <c>TextInput</c> event is still generated by the platform.
        /// </remarks>
        /// <param name="key">
        /// The Avalonia physical key.
        /// </param>
        /// <param name="shift">
        /// Whether a Shift modifier is held (unused in text mode; reserved for raw-mode shift state).
        /// </param>
        /// <param name="ctrlOrAlt">
        /// Whether a Ctrl or Alt modifier is held. When set, a char-producing key is delivered on
        /// the physical-key path (not suppressed) so the machine can form control combinations such
        /// as Ctrl+C — those have no plain <c>TextInput</c> companion.
        /// </param>
        /// <param name="physical">
        /// The physical key, which tells the keypad Enter from the big Enter; None when unknown.
        /// </param>
        /// <returns>
        /// <c>true</c> when a physical key-down was enqueued; otherwise <c>false</c>.
        /// </returns>
        public bool KeyDown(Key key, bool shift, bool ctrlOrAlt, PhysicalKey physical = PhysicalKey.None)
        {
            HostKey hk = AvaloniaKeyMap.Translate(key, physical);
            if (_releaseKeys.KeepsDown(hk))
            {
                return true;
            }
            if (hk == HostKey.None)
            {
                return false;
            }

            // A key of the keyboard joystick drives the joystick only. It is taken before the
            // text-mode check, so W A S D or Space are not typed either; handling the key stops
            // its TextInput companion.
            int controllerSlot = (int)hk;
            if (_controllers != null && controllerSlot < HostKeySlots && _controllers.ClaimsKey(hk))
            {
                _queue.TryEnqueue(HostInputEvent.ControllerKeyDown(hk));
                _heldInController[controllerSlot] = true;
                return true;
            }

            // In text mode a char-producing key is suppressed here — its layout-correct character
            // arrives through Text(). Returning false lets the platform still raise TextInput.
            // EXCEPTION: with Ctrl/Alt held there is no plain TextInput companion, so deliver the
            // physical key (e.g. Ctrl+C to break a BASIC program).
            if (!ctrlOrAlt && _textInputEnabled() && HostKeyClassification.IsCharProducing(hk))
            {
                return false;
            }

            _queue.TryEnqueue(HostInputEvent.KeyDown(hk));
            _releaseKeys.SentToMachine(hk, down: true);
            int slot = (int)hk;
            if (slot < HostKeySlots)
            {
                _heldInMachine[slot] = true;
            }
            return true;
        }

        /// <summary>
        /// Routes a key release, symmetric to <see cref="KeyDown"/>.
        /// </summary>
        /// <param name="key">
        /// The Avalonia physical key.
        /// </param>
        /// <param name="shift">
        /// Whether a Shift modifier is held.
        /// </param>
        /// <param name="ctrlOrAlt">
        /// Whether a Ctrl or Alt modifier is held (see <see cref="KeyDown"/>).
        /// </param>
        /// <param name="physical">
        /// The physical key, which tells the keypad Enter from the big Enter; None when unknown.
        /// </param>
        /// <returns>
        /// <c>true</c> when a physical key-up was enqueued; otherwise <c>false</c>.
        /// </returns>
        public bool KeyUp(Key key, bool shift, bool ctrlOrAlt, PhysicalKey physical = PhysicalKey.None)
        {
            HostKey hk = AvaloniaKeyMap.Translate(key, physical);
            if (_releaseKeys.KeepsUp(hk))
            {
                return true;
            }
            if (hk == HostKey.None)
            {
                return false;
            }

            // A key that went down as a keyboard joystick key comes up the same way.
            int controllerSlot = (int)hk;
            if (controllerSlot < HostKeySlots && _heldInController[controllerSlot])
            {
                _heldInController[controllerSlot] = false;
                _queue.TryEnqueue(HostInputEvent.ControllerKeyUp(hk));
                return true;
            }

            // A key this router sent down is always sent up. It may have gone down with Ctrl or
            // Alt held (so on the physical path) and come up after the modifier was let go;
            // judged by the release's modifiers alone it would look like a text key and be
            // dropped, leaving it held in the machine.
            if (ReleaseHeld(hk))
            {
                return true;
            }

            if (!ctrlOrAlt && _textInputEnabled() && HostKeyClassification.IsCharProducing(hk))
            {
                return false;
            }

            _queue.TryEnqueue(HostInputEvent.KeyUp(hk));
            return true;
        }

        /// <summary>
        /// Sends a release for one key, but only when the machine holds it.
        /// </summary>
        /// <remarks>
        /// For a key that goes up while the host is not routing keys to the machine (a text box
        /// has focus): a key the machine holds must still be let go, any other key must not reach
        /// the machine.
        /// </remarks>
        /// <param name="key">
        /// The Avalonia physical key that went up.
        /// </param>
        /// <param name="physical">
        /// The physical key, which tells the keypad Enter from the big Enter; None when unknown.
        /// </param>
        /// <returns>
        /// <c>true</c> when a key-up was enqueued; otherwise <c>false</c>.
        /// </returns>
        public bool ReleaseIfHeld(Key key, PhysicalKey physical = PhysicalKey.None)
        {
            HostKey hk = AvaloniaKeyMap.Translate(key, physical);
            if (_releaseKeys.KeepsUp(hk))
            {
                return false;
            }
            if (hk == HostKey.None)
            {
                return false;
            }
            int slot = (int)hk;
            if (slot < HostKeySlots && _heldInController[slot])
            {
                _heldInController[slot] = false;
                _queue.TryEnqueue(HostInputEvent.ControllerKeyUp(hk));
                return true;
            }
            return ReleaseHeld(hk);
        }

        /// <summary>
        /// Sends a release for every key the machine still holds.
        /// </summary>
        /// <remarks>
        /// Called when the window loses focus. The host then sends the key releases to whatever
        /// window has focus now, so without this a key held at that moment (Alt in Alt+Tab, most
        /// often) stays held in the machine. A PC BIOS then stores every Enter as Alt+Enter.
        /// </remarks>
        /// <returns>
        /// The number of keys released.
        /// </returns>
        public int ReleaseAll()
        {
            _releaseKeys.Clear();
            int released = 0;
            for (int slot = 1; slot < HostKeySlots; slot++)
            {
                if (_heldInMachine[slot])
                {
                    ReleaseHeld((HostKey)slot);
                    released++;
                }
                if (_heldInController[slot])
                {
                    _heldInController[slot] = false;
                    _queue.TryEnqueue(HostInputEvent.ControllerKeyUp((HostKey)slot));
                    released++;
                }
            }
            return released;
        }

        /// <summary>
        /// Enqueues each printable, layout-correct character from a platform text-input event.
        /// </summary>
        /// <param name="text">
        /// The platform-resolved text (already honours the active keyboard layout).
        /// </param>
        public void Text(string? text)
        {
            if (string.IsNullOrEmpty(text) || _releaseKeys.KeepsText)
            {
                return;
            }

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                // Skip control characters — Enter/Tab/Backspace flow through the physical-key path,
                // so a companion control char here would double-deliver.
                if (c < 0x20)
                {
                    continue;
                }

                _queue.TryEnqueue(HostInputEvent.Text(c));
            }
        }

        /// <summary>
        /// Sends the release for a key the machine holds and clears its held flag.
        /// </summary>
        /// <param name="hk">
        /// The host key.
        /// </param>
        /// <returns>
        /// <c>true</c> when the key was held and a key-up was enqueued.
        /// </returns>
        private bool ReleaseHeld(HostKey hk)
        {
            int slot = (int)hk;
            if (slot >= HostKeySlots || !_heldInMachine[slot])
            {
                return false;
            }

            _heldInMachine[slot] = false;
            _queue.TryEnqueue(HostInputEvent.KeyUp(hk));
            _releaseKeys.SentToMachine(hk, down: false);
            return true;
        }
    }
}
