//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System.Collections.Generic;

using RetroCore.Abstractions.Controllers;

namespace RetroCore.Desktop.Hosting.Config
{
    /// <summary>
    /// Turns the pad choices the Joysticks window saved before 2026-11-18
    /// (<see cref="InputConfig.Joysticks"/>) into controller port settings, so an old saved
    /// choice still drives the same port.
    /// </summary>
    /// <remarks>
    /// <para>An old choice said "XInput pad C drives the machine's joystick port P", where P was
    /// the number the machine gave its port in the old joystick events. The shared code gives each
    /// port a default pad chosen so that pad P+1 drives the port that old number P drove (on the
    /// C64, old port 0 was control port 2, whose default is pad 1), so old port P is the port whose
    /// default pad is P+1. That port gets pad C+1.</para>
    /// <para>Once any choice was saved, the old window sent nothing to a port no pad was set to,
    /// so such a port gets source none. With no old choice at all the ports keep their defaults
    /// (null is returned).</para>
    /// <para>Only read: new settings are saved as <see cref="MachineConfig.Controllers"/>.</para>
    /// </remarks>
    public static class LegacyJoystickSettings
    {
        // ── Public methods ──

        /// <summary>
        /// Converts old pad choices for a machine's controller ports.
        /// </summary>
        /// <param name="assignments">
        /// The old choices; may be empty.
        /// </param>
        /// <param name="ports">
        /// The machine's controller ports.
        /// </param>
        /// <returns>
        /// One entry per port, or null when there is no old choice (the ports keep their defaults).
        /// </returns>
        public static List<ControllerPortSettings>? Convert(JoystickAssignment[] assignments, ControllerPortList ports)
        {
            bool any = false;
            for (int i = 0; i < assignments.Length; i++)
            {
                if (assignments[i] != null && assignments[i].Port >= 0) any = true;
            }
            if (!any)
            {
                return null;
            }
            IReadOnlyList<ControllerPort> list = ports.Ports;
            List<ControllerPortSettings> result = new List<ControllerPortSettings>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                ControllerPortSettings settings = ControllerPortSettings.DefaultFor(list[i].Info, list[i].Index);
                int oldPort = settings.Pad - 1;
                int controller = ControllerFor(assignments, oldPort);
                if (controller >= 0)
                {
                    settings.Source = ControllerSource.Pad;
                    settings.Pad = controller + 1;
                }
                else
                {
                    settings.Source = ControllerSource.None;
                }
                result.Add(settings);
            }
            return result;
        }

        // ── Private methods ──

        // The old XInput pad set to an old port number, or -1.
        private static int ControllerFor(JoystickAssignment[] assignments, int oldPort)
        {
            for (int i = 0; i < assignments.Length; i++)
            {
                if (assignments[i] != null && assignments[i].Port == oldPort && assignments[i].Controller >= 0)
                {
                    return assignments[i].Controller;
                }
            }
            return -1;
        }
    }
}
