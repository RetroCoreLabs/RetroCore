//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;
using NumericPresentation = RetroCore.Common.Numeric.NumericPresentation;

namespace RetroCore.CPU.Base.Registers
{
    /// <summary>Marks a CPU register property for automatic <c>RegisterInfo</c> generation by the debugger UI.</summary>
    /// <remarks>
    /// <para>
    /// <see cref="DisplayOrder"/> is <b>group-relative</b>: each group's registers number from 0 independently
    /// (Status: 0, 1, 2…; General: 0, 1, 2…). Groups themselves are ordered by
    /// <see cref="RegisterGroupAttribute.GroupOrder"/>; registers within a group by
    /// <see cref="DisplayOrder"/>. This eliminates the need for global numbering schemes.
    /// </para>
    /// <para>Example:</para>
    /// <code>
    /// [RegisterGroup("Status", "== CPU Status ==", 1)]
    /// [RegisterGroup("General", "== General Registers ==", 2)]
    /// public class Registers {
    ///     [Register("PC", Group = "Status", DisplayOrder = 0)]
    ///     [Register("SP", Group = "Status", DisplayOrder = 1)]
    ///     [Register("AX", Group = "General", DisplayOrder = 0)]
    ///     [Register("BX", Group = "General", DisplayOrder = 1)]
    /// }
    /// </code>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
    public class RegisterAttribute : Attribute
    {
        /// <summary>
        /// Display name for the register (default: property name)
        /// </summary>
        public string? Name { get; set; }

        /// <summary>
        /// Alias name for the register (optional)
        /// </summary>
        public string Alias { get; set; } = "";

        /// <summary>
        /// Whether this register is the Program Counter
        /// </summary>
        public bool IsPC { get; set; } = false;

        /// <summary>
        /// Whether this register is the FLAGS/condition code register
        /// </summary>
        public bool IsFlags { get; set; } = false;

        /// <summary>
        /// Numeric presentation format for this register (default: inherit from machine)
        /// Only specify this when you need to override the machine's default presentation
        /// </summary>
        public NumericPresentation Format { get; set; } = NumericPresentation.Default;

        /// <summary>
        /// Description of the register's purpose (optional)
        /// </summary>
        public string Description { get; set; } = "";

        /// <summary>
        /// Group name for organizing registers in layouts (default: "General")
        /// </summary>
        public string Group { get; set; } = "General";

        /// <summary>Group-relative display order within the register's group; default <see cref="int.MaxValue"/> places unordered registers last.</summary>
        /// <remarks>
        /// <para>
        /// Each group numbers its registers from 0 independently — there is no global numbering scheme.
        /// Final display order is composed: <see cref="RegisterGroupAttribute.GroupOrder"/> determines the
        /// group sequence; <see cref="DisplayOrder"/> determines the register sequence within each group.
        /// </para>
        /// <para><b>Group-relative numbering example</b>:</para>
        /// <list type="bullet">
        ///   <item>
        ///     <description>Status group registers: 0, 1, 2, 3.</description>
        ///   </item>
        ///   <item>
        ///     <description>General group registers: 0, 1, 2, 3.</description>
        ///   </item>
        ///   <item>
        ///     <description>Index group registers: 0, 1, 2, 3.</description>
        ///   </item>
        /// </list>
        /// <para>
        /// Benefits: easy insertion (next number in the group), no cross-group coordination, consistent
        /// numbering across CPU implementations. Older code may still carry global-numbering schemes;
        /// migrate when touched.
        /// </para>
        /// </remarks>
        public int DisplayOrder { get; set; } = int.MaxValue;

        /// <summary>
        /// Whether this register should be visible in displays (default: true)
        /// </summary>
        public bool IsVisible { get; set; } = true;

        /// <summary>
        /// Add a blank line after this register in display (default: false)
        /// </summary>
        public bool IsSpacerAfter { get; set; } = false;

        /// <summary>
        /// Whether this is a debug/status register (affects editability) (default: false)
        /// </summary>
        public bool IsDebugRegister { get; set; } = false;

        /// <summary>
        /// Order for trace output display (optional, for custom trace formatting)
        /// Lower numbers appear first in trace output
        /// If not set, uses DisplayOrder instead
        /// </summary>
        public int TraceOrder { get; set; } = int.MaxValue;

        /// <summary>
        /// Whether this register should appear in CPU trace output (default: false)
        /// Set to true for registers you want to see in trace logs
        /// </summary>
        public bool ShowInTrace { get; set; } = false;

        /// <summary>
        /// Whether this register is read-only and cannot be edited (default: false)
        /// </summary>
        public bool IsReadOnly { get; set; } = false;

        /// <summary>
        /// Custom alias content for special registers like INST (optional)
        /// </summary>
        public string CustomAlias { get; set; } = "";

        /// <summary>
        /// Whether this is a flags register needing special formatting (default: false)
        /// </summary>
        public bool IsFlagsRegister { get; set; } = false;

        /// <summary>
        /// Whether this is an address-related register that should use CPU address bus width formatting (default: false)
        /// </summary>
        public bool IsAddressRegister { get; set; } = false;

        /// <summary>
        /// Bit width of the register (8, 16, 32, 64). Leave at the default 0 to auto-detect
        /// from the property's CLR type (byte -> 8, ushort -> 16, uint -> 32, ulong -> 64,
        /// bool -> 1, enum -> its underlying type). Set it explicitly only when the register is
        /// narrower than its storage type -- a 6502 stack pointer held in a ushort, say.
        /// </summary>
        /// <remarks>
        /// This MUST default to 0, not to a width. Every consumer
        /// (<c>RegistersBase.GetRegisterInfo</c>, <c>RegistersBase.BuildLiveAccessor</c>) treats 0 as
        /// "auto-detect" and any non-zero value as an author-supplied override. A non-zero default
        /// silently forced that width onto every register that omitted the property, which made the
        /// auto-detect path dead code and reported 8-bit registers as 16-bit in the debugger.
        /// </remarks>
        public int BitWidth { get; set; } = 0;

        /// <summary>
        /// Create a register attribute with the given name
        /// </summary>
        /// <param name="name">Display name (default: property name if null)</param>
        public RegisterAttribute(string? name = null)
        {
            Name = name;
        }
    }
}
