//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>Lookups over a machine's operator panel, shared by every host.</summary>
    public static class OperatorPanels
    {
        /// <summary>
        /// Gets a value indicating whether a machine's drawn operator panel is its main display
        /// (<see cref="IOperatorPanelLiveMachine.PanelIsMainDisplay"/> with a drawn layout).
        /// </summary>
        /// <param name="machine">The machine, or null.</param>
        /// <returns>True when a window host should show the drawn panel as the main display.</returns>
        public static bool IsMainDisplay(object? machine)
        {
            return machine is IOperatorPanelLiveMachine live && live.PanelIsMainDisplay && live.PanelLayout != null;
        }

        /// <summary>The machine's panel elements, or an empty list when it has no panel.</summary>
        /// <param name="machine">The machine, or null.</param>
        /// <returns>The elements; never null.</returns>
        public static IReadOnlyList<OperatorPanelElement> Of(object? machine)
        {
            IOperatorPanelMachine? panel = machine as IOperatorPanelMachine;
            IReadOnlyList<OperatorPanelElement>? list = panel?.OperatorPanel;
            return list ?? Array.Empty<OperatorPanelElement>();
        }

        /// <summary>The operator keys of one console, or an empty list.</summary>
        /// <param name="machine">The machine, or null.</param>
        /// <param name="console">The console, or null.</param>
        /// <returns>The keys; never null.</returns>
        public static IReadOnlyList<OperatorKey> ConsoleKeysOf(object? machine, RetroCore.Abstractions.Machines.Console.IMachineConsole? console)
        {
            return console != null && machine is IConsoleKeysMachine keys ? keys.ConsoleKeys(console) : Array.Empty<OperatorKey>();
        }

        /// <summary>Find a key by its name (case does not matter).</summary>
        /// <param name="machine">The machine, or null.</param>
        /// <param name="name">The key's name.</param>
        /// <returns>The key, or null when the machine has no key of that name.</returns>
        public static OperatorKey? FindKey(object? machine, string? name)
        {
            return FindKey(Of(machine), name);
        }

        /// <summary>Find a key on a panel by its name (case does not matter).</summary>
        /// <param name="list">The panel's elements.</param>
        /// <param name="name">The key's name.</param>
        /// <returns>The key, or null when the panel has no key of that name.</returns>
        public static OperatorKey? FindKey(IReadOnlyList<OperatorPanelElement> list, string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is OperatorKey key && string.Equals(key.Name, name, StringComparison.OrdinalIgnoreCase)) return key;
            }

            return null;
        }
        /// <summary>Find a switch (toggle, row of toggles, rotary) by its name (case does not matter).</summary>
        /// <param name="machine">The machine, or null.</param>
        /// <param name="name">The switch's name.</param>
        /// <returns>The switch, or null when the machine has no switch of that name.</returns>
        public static OperatorSwitch? FindSwitch(object? machine, string? name)
        {
            return Find(machine, name) as OperatorSwitch;
        }

        /// <summary>Find any element by its name (case does not matter).</summary>
        /// <param name="machine">The machine, or null.</param>
        /// <param name="name">The element's name.</param>
        /// <returns>The element, or null.</returns>
        public static OperatorPanelElement? Find(object? machine, string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            IReadOnlyList<OperatorPanelElement> list = Of(machine);
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Name, name, StringComparison.OrdinalIgnoreCase)) return list[i];
            }

            return null;
        }
    }
}
