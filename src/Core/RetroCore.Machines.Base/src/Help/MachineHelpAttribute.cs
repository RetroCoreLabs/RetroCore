//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// Names the help sets of a machine: folders of chapter files compiled into the machine's package.
    /// </summary>
    /// <remarks>
    /// Not inherited, as <c>[Machine]</c> is not: a model that derives from another one names its own sets.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class MachineHelpAttribute : Attribute
    {
        private readonly string[] _sets;

        /// <summary>
        /// Initializes a new instance of the <see cref="MachineHelpAttribute"/> class.
        /// </summary>
        /// <param name="sets">
        /// The help sets, the machine's own first and shared ones after it. The text of a chapter is put
        /// together in this order.
        /// </param>
        public MachineHelpAttribute(params string[] sets)
        {
            _sets = sets ?? Array.Empty<string>();
        }

        /// <summary>
        /// Gets the help sets in the order their text is put together.
        /// </summary>
        public IReadOnlyList<string> Sets
        {
            get { return _sets; }
        }
    }
}
