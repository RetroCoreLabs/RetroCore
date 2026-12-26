//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.CPU.Base.Registers
{
    /// <summary>
    /// Layout information for organizing register display
    /// </summary>
    public class RegisterLayout
    {
        /// <summary>Groups of registers in display order.</summary>
        public List<RegisterGroup> Groups { get; set; } = new List<RegisterGroup>();
    }

    /// <summary>
    /// Group of related registers with display metadata
    /// </summary>
    public class RegisterGroup
    {
        /// <summary>Internal group key referenced by <see cref="RegisterAttribute.Group"/>.</summary>
        public string GroupName { get; set; } = string.Empty;

        /// <summary>Human-readable title shown in the debugger UI.</summary>
        public string DisplayTitle { get; set; } = string.Empty;

        /// <summary>Display order for the group (lower = earlier).</summary>
        public int GroupOrder { get; set; }

        /// <summary>Optional description of the group's purpose.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>Registers that belong to this group.</summary>
        public List<RegisterEntry> Registers { get; set; } = new List<RegisterEntry>();
    }

    /// <summary>
    /// Individual register entry with metadata and current value
    /// </summary>
    public class RegisterEntry
    {
        /// <summary>Register identifier.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Current value (boxed; value type depends on the concrete register).</summary>
        public object? Value { get; set; }

        /// <summary>Declared CLR type of the register property.</summary>
        public Type? ValueType { get; set; }

        /// <summary>Original attribute captured so the UI can honour format, alias, flags, etc.</summary>
        public RegisterAttribute? Metadata { get; set; }

        /// <summary>True when the layout should emit a blank line after this register.</summary>
        public bool IsSpacerAfter { get; set; }
    }
}
