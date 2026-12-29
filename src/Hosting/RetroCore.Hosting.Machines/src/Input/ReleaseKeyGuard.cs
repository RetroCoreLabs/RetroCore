//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;

using RetroCore.Abstractions.Input;

namespace RetroCore.Hosting.Machines.Input
{
    /// <summary>
    /// Sends the machine the release of a key it holds.
    /// </summary>
    /// <param name="key">
    /// The key.
    /// </param>
    public delegate void MachineKeyUpSender(HostKey key);

    /// <summary>
    /// Keeps the keys that released the mouse (<see cref="PointerCapture.IsReleaseKey"/>) away from
    /// the machine, for both hosts.
    /// </summary>
    /// <remarks>
    /// The machine has seen Ctrl and Alt go down when the release key comes, but the user meant them
    /// for the host. So the machine is told at once that they are up, and what the user still does
    /// with these keys (the repeats while they are held, their release) is kept from it. Used on the
    /// host's UI thread only.
    /// </remarks>
    public sealed class ReleaseKeyGuard
    {
        private const int FirstModifier = (int)HostKey.LeftShift;   // LeftShift .. RightAlt are in a row
        private const int LastModifier = (int)HostKey.RightAlt;

        // One flag per modifier: the machine holds it; it is kept from the machine until it is up.
        private readonly bool[] _inMachine = new bool[LastModifier - FirstModifier + 1];
        private readonly bool[] _kept = new bool[LastModifier - FirstModifier + 1];
        private HostKey _releaseKey;
        private bool _releaseKeyDown;
        private bool _releaseKeyTypes;

        /// <summary>
        /// Gets a value indicating whether typed text comes from the release key, still held, and
        /// must not reach the machine.
        /// </summary>
        public bool KeepsText => _releaseKeyTypes;

        /// <summary>
        /// Notes a key event that was sent to the machine.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <param name="down">
        /// True for a press, false for a release.
        /// </param>
        public void SentToMachine(HostKey key, bool down)
        {
            if (IsModifier(key)) _inMachine[(int)key - FirstModifier] = down;
        }

        /// <summary>
        /// The release key was pressed and the mouse is free: lets go of the modifiers the machine
        /// holds, and keeps them and the release key from it until the user has let go of them.
        /// </summary>
        /// <param name="releaseKey">
        /// The key pressed with Ctrl and Alt, as the host names it; None when it has no name.
        /// </param>
        /// <param name="sendUp">
        /// Sends a key's release to the machine.
        /// </param>
        public void MouseReleased(HostKey releaseKey, MachineKeyUpSender sendUp)
        {
            _releaseKey = releaseKey;
            _releaseKeyDown = true;
            _releaseKeyTypes = true;
            for (int i = 0; i < _inMachine.Length; i++)
            {
                if (!_inMachine[i]) continue;
                _inMachine[i] = false;
                _kept[i] = true;
                sendUp((HostKey)(FirstModifier + i));
            }
        }

        /// <summary>
        /// Whether a key press must not reach the machine: a repeat of a key that is kept.
        /// </summary>
        /// <param name="key">
        /// The key that went down.
        /// </param>
        /// <returns>
        /// True when the host must drop it.
        /// </returns>
        public bool KeepsDown(HostKey key)
        {
            if (_releaseKeyDown && key == _releaseKey) return true;
            if (IsModifier(key)) return _kept[(int)key - FirstModifier];
            _releaseKeyTypes = false;       // another key repeats now, and its text is the machine's
            return false;
        }

        /// <summary>
        /// Whether a key release must not reach the machine. The key is an ordinary key again after.
        /// </summary>
        /// <param name="key">
        /// The key that went up.
        /// </param>
        /// <returns>
        /// True when the host must drop it.
        /// </returns>
        public bool KeepsUp(HostKey key)
        {
            if (_releaseKeyDown && key == _releaseKey)
            {
                _releaseKeyDown = false;
                _releaseKeyTypes = false;
                return true;
            }
            if (!IsModifier(key) || !_kept[(int)key - FirstModifier]) return false;
            _kept[(int)key - FirstModifier] = false;
            return true;
        }

        /// <summary>
        /// Forgets the kept keys: the window lost the keyboard, so their releases go to another window.
        /// </summary>
        public void Clear()
        {
            Array.Clear(_kept);
            _releaseKeyDown = false;
            _releaseKeyTypes = false;
        }

        private static bool IsModifier(HostKey key)
        {
            return (int)key >= FirstModifier && (int)key <= LastModifier;
        }
    }
}
