//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>
    /// One view of a machine in the debugger's variable browser, beside the views every machine
    /// has (registers, memory spaces). Opening it asks the machine for its values.
    /// </summary>
    public sealed class MachineDebugView
    {
        /// <summary>The name shown in the debugger, for example "Interrupt levels".</summary>
        public string Name { get; set; } = "";

        /// <summary>
        /// The number the debugger sends back to get this view's values. At or above
        /// <see cref="MachineDebugViewReferences.Base"/>.
        /// </summary>
        public int VariablesReference { get; set; }

        /// <summary>True when getting the values is slow, so the debugger does not open the view by itself.</summary>
        public bool Expensive { get; set; }
    }

    /// <summary>
    /// One line in a machine's own debugger view: a name and a value, and optionally a number that
    /// opens further lines below it.
    /// </summary>
    public sealed class MachineDebugVariable
    {
        /// <summary>The name of the line.</summary>
        public string Name { get; set; } = "";

        /// <summary>The value, as text.</summary>
        public string Value { get; set; } = "";

        /// <summary>The kind of value, as text, or null.</summary>
        public string? Type { get; set; }

        /// <summary>
        /// 0 for a plain line. Otherwise the number the debugger sends back to get the lines below
        /// this one; at or above <see cref="MachineDebugViewReferences.Base"/>.
        /// </summary>
        public int VariablesReference { get; set; }
    }

    /// <summary>The numbers a machine may use for its own debugger views.</summary>
    public static class MachineDebugViewReferences
    {
        /// <summary>
        /// The lowest number a machine may use. Everything below belongs to the debugger itself
        /// (registers, memory spaces and the chips in each space).
        /// </summary>
        public const int Base = 10000;
    }

    /// <summary>
    /// Implemented by a machine that has views of its own to show in the debugger: state that the
    /// register list cannot show, such as the register sets of interrupt levels that are not
    /// running, or the state of its terminal lines.
    /// </summary>
    /// <remarks>
    /// The debugger asks only while the machine is stopped or between instructions, on the thread
    /// that answers debugger requests. Reading the values must change nothing in the machine.
    /// </remarks>
    public interface IMachineDebugViews
    {
        /// <summary>Adds the machine's own views to the list the debugger shows.</summary>
        /// <param name="views">The list to add to.</param>
        void AddDebugViews(List<MachineDebugView> views);

        /// <summary>
        /// Fills in the lines of one of the machine's views, or of a line that opens further lines.
        /// </summary>
        /// <param name="variablesReference">
        /// The number of the view or line, as the machine handed it out.
        /// </param>
        /// <param name="variables">The list to add the lines to.</param>
        /// <returns>True when the number is one of this machine's.</returns>
        bool TryGetDebugVariables(int variablesReference, List<MachineDebugVariable> variables);
    }
}
