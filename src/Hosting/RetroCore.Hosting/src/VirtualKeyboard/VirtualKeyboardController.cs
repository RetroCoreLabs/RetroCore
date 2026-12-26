//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Input;

namespace RetroCore.Hosting.VirtualKeyboard
{
    /// <summary>
    /// Sends virtual key presses into the engine input queue, latching modifiers and resolving the
    /// per-modifier output of each key.
    /// </summary>
    /// <remarks>
    /// Host-neutral: the Avalonia (or Blazor) keyboard control calls <see cref="Press"/> when a key
    /// is clicked and queries <see cref="IsModifierLatched"/> to highlight latched modifiers. A
    /// modifier key toggles its <see cref="KeyDefinition.LatchModifier"/> (and, if it carries a host
    /// key output, holds that host key down while latched). A normal key resolves the
    /// <see cref="KeyOutput"/> for the currently-active modifier and sends it: a character is queued
    /// as text (routed to the machine's matrix or latch keyboard), a host key as a press/release, a
    /// sequence as its characters in order.
    /// </remarks>
    public sealed class VirtualKeyboardController
    {
        /// <summary>
        /// Priority order for choosing the active modifier when several are latched. Earlier wins.
        /// </summary>
        private static readonly KeyModifier[] ModifierPriority =
        {
            KeyModifier.Ctrl,
            KeyModifier.SymbolShift,
            KeyModifier.Commodore,
            KeyModifier.Command,
            KeyModifier.Option,
            KeyModifier.Meta,
            KeyModifier.Graph,
            KeyModifier.Extended,
            KeyModifier.Alt,
            KeyModifier.Shift,
        };

        /// <summary>The engine input queue presses are enqueued into.</summary>
        private readonly InputEventQueue _queue;

        /// <summary>Currently latched modifiers (held until toggled off).</summary>
        private readonly HashSet<KeyModifier> _latched = new HashSet<KeyModifier>();

        /// <summary>Host keys held down on behalf of latched modifier keys, keyed by modifier.</summary>
        private readonly Dictionary<KeyModifier, HostKey> _heldHostKeys = new Dictionary<KeyModifier, HostKey>();

        /// <summary>
        /// Initializes a new <see cref="VirtualKeyboardController"/>.
        /// </summary>
        /// <param name="queue">
        /// The engine input queue to enqueue into.
        /// </param>
        public VirtualKeyboardController(InputEventQueue queue)
        {
            _queue = queue;
        }

        /// <summary>
        /// Sends a key press to the machine.
        /// </summary>
        /// <param name="key">
        /// The key that was pressed.
        /// </param>
        public void Press(KeyDefinition key)
        {
            if (key.IsModifier)
            {
                ToggleModifier(key);
                return;
            }

            KeyOutput? output = key.ResolveOutput(ActiveModifier());
            if (output != null)
            {
                Send(output);
            }
        }

        /// <summary>
        /// Reports whether a modifier is currently latched.
        /// </summary>
        /// <param name="modifier">
        /// The modifier to query.
        /// </param>
        /// <returns>
        /// <c>true</c> when the modifier is latched; otherwise <c>false</c>.
        /// </returns>
        public bool IsModifierLatched(KeyModifier modifier)
        {
            return _latched.Contains(modifier);
        }

        /// <summary>
        /// Releases a single latched modifier, emitting a key-up for any host key it held.
        /// </summary>
        /// <remarks>
        /// Called when the user presses and releases the matching physical modifier key, so a
        /// modifier latched on the on-screen keyboard does not stay stuck.
        /// </remarks>
        /// <param name="modifier">
        /// The modifier to release.
        /// </param>
        /// <returns>
        /// <c>true</c> if the modifier had been latched and was released; otherwise <c>false</c>.
        /// </returns>
        public bool ReleaseModifier(KeyModifier modifier)
        {
            if (!_latched.Remove(modifier))
            {
                return false;
            }

            if (_heldHostKeys.TryGetValue(modifier, out HostKey held))
            {
                _queue.TryEnqueue(HostInputEvent.KeyUp(held));
                _heldHostKeys.Remove(modifier);
            }

            return true;
        }

        /// <summary>
        /// Releases every latched modifier, emitting key-up events for any held host keys.
        /// </summary>
        public void ReleaseAllModifiers()
        {
            // Snapshot to avoid mutating while iterating; the project bans foreach.
            int count = _latched.Count;
            if (count == 0)
            {
                return;
            }

            KeyModifier[] mods = new KeyModifier[count];
            _latched.CopyTo(mods);
            for (int i = 0; i < count; i++)
            {
                if (_heldHostKeys.TryGetValue(mods[i], out HostKey held))
                {
                    _queue.TryEnqueue(HostInputEvent.KeyUp(held));
                }
            }

            _latched.Clear();
            _heldHostKeys.Clear();
        }

        /// <summary>
        /// Toggles a modifier key's latched state, holding or releasing any host key it carries.
        /// </summary>
        /// <param name="key">
        /// The modifier key.
        /// </param>
        private void ToggleModifier(KeyDefinition key)
        {
            KeyModifier modifier = key.LatchModifier;
            HostKey hostKey = FindModifierHostKey(key);

            if (_latched.Contains(modifier))
            {
                _latched.Remove(modifier);
                if (_heldHostKeys.TryGetValue(modifier, out HostKey held))
                {
                    _queue.TryEnqueue(HostInputEvent.KeyUp(held));
                    _heldHostKeys.Remove(modifier);
                }
            }
            else
            {
                _latched.Add(modifier);
                if (hostKey != HostKey.None)
                {
                    _queue.TryEnqueue(HostInputEvent.KeyDown(hostKey));
                    _heldHostKeys[modifier] = hostKey;
                }
            }
        }

        /// <summary>
        /// Returns the highest-priority currently-latched modifier, or <see cref="KeyModifier.None"/>.
        /// </summary>
        /// <returns>
        /// The active modifier.
        /// </returns>
        private KeyModifier ActiveModifier()
        {
            for (int i = 0; i < ModifierPriority.Length; i++)
            {
                if (_latched.Contains(ModifierPriority[i]))
                {
                    return ModifierPriority[i];
                }
            }

            return KeyModifier.None;
        }

        /// <summary>
        /// Sends one resolved output to the input queue.
        /// </summary>
        /// <param name="output">
        /// The output to send.
        /// </param>
        private void Send(KeyOutput output)
        {
            switch (output.Kind)
            {
                case KeyOutputKind.Character:
                    _queue.TryEnqueue(HostInputEvent.Text(output.Character));
                    break;

                case KeyOutputKind.HostKey:
                    _queue.TryEnqueue(HostInputEvent.KeyDown(output.Key));
                    _queue.TryEnqueue(HostInputEvent.KeyUp(output.Key));
                    break;

                case KeyOutputKind.Sequence:
                    string sequence = output.Sequence ?? string.Empty;
                    for (int i = 0; i < sequence.Length; i++)
                    {
                        _queue.TryEnqueue(HostInputEvent.Text(sequence[i]));
                    }

                    break;

                case KeyOutputKind.KeyCode:
                    // A key the machine's own keyboard has and a PC keyboard has not: the code goes
                    // to the machine as it stands, and no host key is pressed or released for it.
                    _queue.TryEnqueue(HostInputEvent.KeyCode(output.KeyCode));
                    break;
            }
        }

        /// <summary>
        /// Finds the host key a modifier key holds while latched (its unmodified host-key output).
        /// </summary>
        /// <param name="key">
        /// The modifier key.
        /// </param>
        /// <returns>
        /// The host key, or <see cref="HostKey.None"/> when the modifier is latch-only.
        /// </returns>
        private static HostKey FindModifierHostKey(KeyDefinition key)
        {
            for (int i = 0; i < key.Outputs.Count; i++)
            {
                KeyOutput output = key.Outputs[i];
                if (output.Kind == KeyOutputKind.HostKey)
                {
                    return output.Key;
                }
            }

            return HostKey.None;
        }
    }
}
