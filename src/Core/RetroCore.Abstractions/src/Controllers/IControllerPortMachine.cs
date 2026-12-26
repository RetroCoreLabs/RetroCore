//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// A machine with controller ports (joystick, analog stick, paddle), or with none.
    /// </summary>
    /// <remarks>
    /// The shared machine class implements this for every machine; a machine only declares its
    /// ports and reads them. The host's <see cref="ControllerRouter"/>, the
    /// <see cref="ControllerSettingsKeeper"/>, the configuration window and the
    /// <c>machine.controller.setup</c> command all work through this interface only, so every
    /// front end handles controllers the same way.
    /// </remarks>
    public interface IControllerPortMachine
    {
        /// <summary>
        /// Gets the machine's controller ports and its keyboard joystick switch.
        /// </summary>
        ControllerPortList ControllerPorts { get; }
    }
}
