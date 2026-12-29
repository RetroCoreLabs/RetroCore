//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using RetroCore.Common;
using SDL3;

namespace RetroCore.Hosting.Gamepads
{
    /// <summary>
    /// Says what the pad reader did, in plain words: a pad plugged in or pulled out, or why the
    /// reader could not start.
    /// </summary>
    /// <param name="message">
    /// The message.
    /// </param>
    public delegate void GamepadReaderLogHandler(string message);

    /// <summary>
    /// Reads the host's game pads through SDL3 and publishes each pad's state into a
    /// <see cref="GamepadInbox"/>. One reader serves both front ends.
    /// </summary>
    /// <remarks>
    /// <para><b>Use.</b> <see cref="Start"/> once, <see cref="Poll"/> again and again, then
    /// <see cref="Stop"/>, all on ONE thread: SDL3's gamepad calls belong to the thread that
    /// started the subsystem. The console program calls <see cref="Poll"/> once per frame from its
    /// own loop; the window program runs the reader on a background thread
    /// (<see cref="GamepadPollThread"/>). The inbox is the only thing shared with other threads.</para>
    /// <para><b>Hot-plug.</b> Each poll compares the pads SDL3 lists with the pads open, by
    /// instance id (<see cref="SdlGamepadMapping.Compare"/>): a new id is opened and connected to
    /// the inbox, which gives it the lowest free pad number; a vanished id is closed and
    /// disconnected. Any number of pads.</para>
    /// <para><b>Only the gamepad subsystem</b> is started: no window, no video, no audio, so the
    /// reader sits beside the console program's own SDL3 window without touching it. The hint
    /// <c>SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS</c> keeps the pads read while another window has
    /// the focus, as the machine window may.</para>
    /// <para>Verified with a real Xbox Series X controller over USB on Linux: found at the start,
    /// pulled out and plugged in again while running. Its buttons and sticks are not checked yet.</para>
    /// </remarks>
    public sealed class SdlGamepadReader : IDisposable
    {
        // ── Fields ──

        private readonly GamepadInbox _inbox;
        private readonly List<uint> _openIds = new List<uint>();
        private readonly List<IntPtr> _openHandles = new List<IntPtr>();
        private readonly List<uint> _added = new List<uint>();
        private readonly List<uint> _removed = new List<uint>();
        private readonly bool[] _pressed = new bool[SdlGamepadMapping.Buttons.Length];
        private bool _started;

        // ── Events ──

        /// <summary>
        /// Raised on the reader's thread when a pad comes or goes, or when the reader cannot start.
        /// </summary>
        public event GamepadReaderLogHandler? Log;

        // ── Constructors ──

        // Before the first SDL call: on Linux the library package holds only the name with the version.
        static SdlGamepadReader()
        {
            SystemLibrary.AlsoTry(typeof(SDL).Assembly, "SDL3", "libSDL3.so.0");
        }

        /// <summary>
        /// Builds a reader that publishes into an inbox.
        /// </summary>
        /// <param name="inbox">
        /// The inbox the controller router reads.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="inbox"/> is null.
        /// </exception>
        public SdlGamepadReader(GamepadInbox inbox)
        {
            _inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        }

        // ── Properties ──

        /// <summary>
        /// Gets a value indicating whether the gamepad subsystem started.
        /// </summary>
        public bool IsStarted => _started;

        /// <summary>
        /// Gets how many pads are open now.
        /// </summary>
        public int OpenCount => _openIds.Count;

        // ── Public methods ──

        /// <summary>
        /// Starts SDL3's gamepad subsystem.
        /// </summary>
        /// <param name="problem">
        /// Why it could not start, in plain words; empty on success.
        /// </param>
        /// <returns>
        /// True when the reader can poll.
        /// </returns>
        public bool Start(out string problem)
        {
            problem = string.Empty;
            if (_started)
            {
                return true;
            }
            try
            {
                SDL.SetHint(SDL.Hints.JoystickAllowBackgroundEvents, "1");
                if (!SDL.InitSubSystem(SDL.InitFlags.Gamepad))
                {
                    problem = "Game pads are not available: SDL3 could not start its gamepad part (" + SDL.GetError() + ").";
                }
            }
            catch (DllNotFoundException ex)
            {
                // Not a fallback: the reader reports it and stays off, so no pad works and the
                // user is told why.
                problem = "Game pads are not available: the library SDL3 was not found (" + ex.Message + ").";
            }
            if (problem.Length > 0)
            {
                Log?.Invoke(problem);
                return false;
            }
            _started = true;
            Poll();
            return true;
        }

        /// <summary>
        /// Reads every pad once: opens pads plugged in, closes pads pulled out, and publishes the
        /// state of each open pad. Does nothing before <see cref="Start"/>.
        /// </summary>
        public void Poll()
        {
            if (!_started)
            {
                return;
            }
            // Not UpdateGamepads: on Linux SDL3 hears of a pad plugged in or pulled out only while it
            // pumps events (SDL_PumpEventMaintenance in SDL_events.c). Pumping reads the pads too.
            SDL.PumpEvents();
            uint[]? listed = SDL.GetGamepads(out int count);
            SdlGamepadMapping.Compare(listed, count, _openIds, _added, _removed);
            for (int i = 0; i < _removed.Count; i++)
            {
                Close(_removed[i]);
            }
            for (int i = 0; i < _added.Count; i++)
            {
                Open(_added[i]);
            }
            for (int i = 0; i < _openIds.Count; i++)
            {
                _inbox.Publish(_openIds[i], Read(_openHandles[i]));
            }
        }

        /// <summary>
        /// Closes every pad and stops the gamepad subsystem.
        /// </summary>
        public void Stop()
        {
            if (!_started)
            {
                return;
            }
            for (int i = _openIds.Count - 1; i >= 0; i--)
            {
                Close(_openIds[i]);
            }
            SDL.QuitSubSystem(SDL.InitFlags.Gamepad);
            _started = false;
        }

        /// <summary>
        /// Stops the reader (<see cref="Stop"/>).
        /// </summary>
        public void Dispose()
        {
            Stop();
        }

        // ── Private methods ──

        // Opens a pad SDL3 listed and gives it a number in the inbox.
        private void Open(uint id)
        {
            IntPtr handle = SDL.OpenGamepad(id);
            if (handle == IntPtr.Zero)
            {
                Log?.Invoke("A game pad could not be opened: " + SDL.GetError());
                return;
            }
            string name = SDL.GetGamepadNameForID(id) ?? "Game pad";
            _openIds.Add(id);
            _openHandles.Add(handle);
            int pad = _inbox.Connect(id, name);
            Log?.Invoke("Game pad " + (pad + 1) + " plugged in: " + name + ".");
        }

        // Closes a pad that is gone and frees its number in the inbox.
        private void Close(uint id)
        {
            int index = _openIds.IndexOf(id);
            if (index < 0)
            {
                return;
            }
            SDL.CloseGamepad(_openHandles[index]);
            _openIds.RemoveAt(index);
            _openHandles.RemoveAt(index);
            _inbox.Disconnect(id);
            Log?.Invoke("A game pad was pulled out.");
        }

        // Reads one open pad.
        private GamepadState Read(IntPtr handle)
        {
            SDL.GamepadButton[] buttons = SdlGamepadMapping.Buttons;
            for (int i = 0; i < buttons.Length; i++)
            {
                _pressed[i] = SDL.GetGamepadButton(handle, buttons[i]);
            }
            return SdlGamepadMapping.ToState(
                _pressed,
                SDL.GetGamepadAxis(handle, SDL.GamepadAxis.LeftX),
                SDL.GetGamepadAxis(handle, SDL.GamepadAxis.LeftY),
                SDL.GetGamepadAxis(handle, SDL.GamepadAxis.RightX),
                SDL.GetGamepadAxis(handle, SDL.GamepadAxis.RightY),
                SDL.GetGamepadAxis(handle, SDL.GamepadAxis.LeftTrigger),
                SDL.GetGamepadAxis(handle, SDL.GamepadAxis.RightTrigger));
        }
    }
}
