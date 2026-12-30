//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;
using SDL3;

namespace RetroCore.Hosting.Gamepads
{
    /// <summary>
    /// Starts and stops the parts of SDL3 a program uses: game pads, sound.
    /// </summary>
    /// <remarks>
    /// SDL counts how often each part was started, so every user starts and stops its own. SDL does not
    /// promise that two threads may do that at the same time, and the window program reads its pads on a
    /// thread of their own, so it happens under one lock here.
    /// </remarks>
    public static class SdlParts
    {
        private static readonly object s_gate = new object();

        // Before the first SDL call: on Linux the library package holds only the name with the version.
        static SdlParts()
        {
            SystemLibrary.AlsoTry(typeof(SDL).Assembly, "SDL3", "libSDL3.so.0");
        }

        /// <summary>
        /// Starts parts of SDL3.
        /// </summary>
        /// <param name="parts">
        /// The parts.
        /// </param>
        /// <param name="problem">
        /// Why they did not start, in plain words; empty on success.
        /// </param>
        /// <returns>
        /// True when they run; then <see cref="Stop"/> must be called once for them.
        /// </returns>
        public static bool Start(SDL.InitFlags parts, out string problem)
        {
            problem = string.Empty;
            lock (s_gate)
            {
                try
                {
                    if (SDL.InitSubSystem(parts))
                    {
                        return true;
                    }

                    problem = SDL.GetError();
                }
                catch (DllNotFoundException ex)
                {
                    problem = "the library SDL3 was not found: " + ex.Message;
                }
            }

            return false;
        }

        /// <summary>
        /// Stops parts that <see cref="Start"/> started.
        /// </summary>
        /// <param name="parts">
        /// The same parts.
        /// </param>
        public static void Stop(SDL.InitFlags parts)
        {
            lock (s_gate)
            {
                SDL.QuitSubSystem(parts);
            }
        }
    }
}
