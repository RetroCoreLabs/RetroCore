//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Client.Events;
using RetroCore.Debugger.Dap.Protocol.Events;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>
    /// What a debugger said about the machine standing still and running on. Its messages come on the thread the
    /// machine runs on, or on the one that listens to another program.
    /// </summary>
    internal sealed class StopNotes
    {
        private readonly object _lock = new object();
        private StoppedEventBody? _last;
        private int _told;
        private int _changes;
        private bool _runs = true;

        /// <summary>Puts what was said about the stop, and how many stops were told, in a picture.</summary>
        /// <param name="picture">Receives them.</param>
        /// <returns>Whether the machine runs, as far as the messages say.</returns>
        internal bool Fill(DebugPicture picture)
        {
            lock (_lock)
            {
                picture.Stop = _last;
                picture.StopsTold = _told;
                picture.Changes = _changes;
                return _runs;
            }
        }

        /// <summary>
        /// Says whether the machine has stopped or gone on since a picture was begun. What was read before and after
        /// that does not belong together.
        /// </summary>
        /// <param name="picture">The picture, filled by <see cref="Fill"/> before the reading.</param>
        /// <returns>True when nothing was told since.</returns>
        internal bool StillTrue(DebugPicture picture)
        {
            lock (_lock) return picture.Changes == _changes;
        }

        /// <summary>Starts taking the messages.</summary>
        /// <param name="events">Where they come from.</param>
        internal void Hear(DapEventDispatcher events)
        {
            events.Stopped += OnStopped;
            events.Continued += OnContinued;
        }

        /// <summary>Forgets the stop, when nothing was told since.</summary>
        /// <param name="told">How many stops had been told.</param>
        internal void Forget(int told)
        {
            lock (_lock)
            {
                if (_told == told) _last = null;
            }
        }

        private void OnStopped(StoppedEventBody body)
        {
            lock (_lock)
            {
                _last = body;
                _told++;
                _changes++;
                _runs = false;
            }
        }

        private void OnContinued(ContinuedEventBody body)
        {
            lock (_lock)
            {
                _last = null;
                _changes++;
                _runs = true;
            }
        }
    }
}
