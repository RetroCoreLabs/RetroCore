//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Base.Registers
{
    /// <summary>Defines a named register group with a display title for layout organisation in the debugger UI.</summary>
    /// <remarks>
    /// <para>
    /// Apply to the registers class once per group; reference the group name from each
    /// <see cref="RegisterAttribute.Group"/>. Group sequence in the UI follows
    /// <see cref="GroupOrder"/> ascending.
    /// </para>
    /// <para>Example:</para>
    /// <code>
    /// [RegisterGroup("Status", "== CPU Status and Control ==", 1)]
    /// [RegisterGroup("General", "== General Purpose Registers ==", 2)]
    /// [RegisterGroup("Index", "== Index and Pointer Registers ==", 3)]
    /// [RegisterGroup("Debug", "== Debug Information ==", 9)]
    /// public class Registers {
    ///     [Register("PC", Group = "Status", DisplayOrder = 0)]
    ///     [Register("SP", Group = "Status", DisplayOrder = 1)]
    ///     [Register("AX", Group = "General", DisplayOrder = 0)]
    ///     [Register("BX", Group = "General", DisplayOrder = 1)]
    /// }
    /// </code>
    /// <para><b>Numbering convention</b>:</para>
    /// <list type="bullet">
    ///   <item>
    ///     <description>1–5 — core groups (Status, General, Index, Segment, Flags).</description>
    ///   </item>
    ///   <item>
    ///     <description>6–8 — architecture-specific groups.</description>
    ///   </item>
    ///   <item>
    ///     <description>9+ — debug / development registers.</description>
    ///   </item>
    /// </list>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public class RegisterGroupAttribute : Attribute
    {
        /// <summary>
        /// Internal group name used by RegisterAttribute.Group
        /// </summary>
        public string GroupName { get; set; }

        /// <summary>
        /// Display title shown in GUI (e.g., "== General Purpose Registers ==")
        /// </summary>
        public string DisplayTitle { get; set; }

        /// <summary>Display order for the group; lower numbers appear first in the UI.</summary>
        /// <remarks>
        /// <para><b>Recommended numbering</b>:</para>
        /// <list type="bullet">
        ///   <item>
        ///     <description>1 — Status / Control registers (PC, SP, FLAGS).</description>
        ///   </item>
        ///   <item>
        ///     <description>2 — General-purpose registers (AX, BX, CX, …).</description>
        ///   </item>
        ///   <item>
        ///     <description>3 — Index / Pointer registers (SI, DI, BP, …).</description>
        ///   </item>
        ///   <item>
        ///     <description>4 — Segment registers (CS, DS, ES, SS).</description>
        ///   </item>
        ///   <item>
        ///     <description>5 — Flags / condition codes (individual flag bits).</description>
        ///   </item>
        ///   <item>
        ///     <description>6–8 — architecture-specific groups.</description>
        ///   </item>
        ///   <item>
        ///     <description>9+ — debug / development registers.</description>
        ///   </item>
        /// </list>
        /// </remarks>
        public int GroupOrder { get; set; }

        /// <summary>
        /// Optional description of the group's purpose
        /// </summary>
        public string Description { get; set; } = "";

        /// <summary>
        /// Create a register group attribute
        /// </summary>
        /// <param name="groupName">Internal group name used in RegisterAttribute.Group</param>
        /// <param name="displayTitle">Display title with formatting (e.g., "== Group Name ==")</param>
        /// <param name="groupOrder">Display order - lower numbers appear first (default: 100)</param>
        public RegisterGroupAttribute(string groupName, string displayTitle, int groupOrder = 100)
        {
            GroupName = groupName;
            DisplayTitle = displayTitle;
            GroupOrder = groupOrder;
        }
    }
}
