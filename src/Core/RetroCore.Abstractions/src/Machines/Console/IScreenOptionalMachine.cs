//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// A machine that can run with no screen and no keyboard fitted, its console then on a serial line.
    /// </summary>
    /// <remarks>
    /// <para>Real machines of this kind (Sun workstations, many minicomputers) find their console
    /// themselves: at power-on the firmware looks for a graphics card and a keyboard, and when it
    /// finds neither it uses a serial port. A host with no window asks the machine to be built that
    /// way, so the machine's own firmware makes the choice, the same as on the real hardware; the
    /// host never forces a console on it.</para>
    /// <para>The host decides whether it needs a window by asking <see cref="HasScreen"/> after the
    /// machine is built and its settings applied: a machine with a screen fitted gets a window, a
    /// machine with none runs as text on its console.</para>
    /// </remarks>
    public interface IScreenOptionalMachine
    {
        /// <summary>
        /// Gets whether a screen (a graphics card the firmware will draw on) is fitted now.
        /// </summary>
        bool HasScreen { get; }

        /// <summary>
        /// Takes the screen and the keyboard out, as on a real machine with neither plugged in, and
        /// restarts the machine so its firmware looks again and finds its console on the serial line.
        /// </summary>
        void RemoveScreenAndKeyboard();
    }
}
