//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Enums
{
    /// <summary>
    /// Address space for a memory-touching DAP command (data breakpoint,
    /// readMemory, writeMemory, disassemble). This is a <c>libdap</c>
    /// extension to the DAP spec and is transported on the wire via a prefix
    /// on the memory reference; modelled here as a first-class enum so higher
    /// layers can reason about it without parsing strings.
    ///
    /// <para>
    /// Integer ordinals match libdap's <c>DAPDataBreakpointAddressSpace</c> at
    /// <c>libdap/include/dap_types.h</c> exactly (Virtual=0, Physical=1,
    /// ISpace=2, DSpace=3) so structs round-trip cleanly between
    /// libdap-compiled clients and RetroCore-native ones.
    /// </para>
    ///
    /// <para>Wire-level prefixes accepted on <c>memoryReference</c> strings:</para>
    /// <list type="bullet">
    ///   <item><description><c>phys:</c> or <c>P:</c> → <see cref="Physical"/></description></item>
    ///   <item><description><c>ispace:</c> or <c>I:</c> → <see cref="ISpace"/></description></item>
    ///   <item><description><c>dspace:</c> or <c>D:</c> → <see cref="DSpace"/></description></item>
    ///   <item><description><c>virt:</c> or <c>V:</c> or no prefix → <see cref="Virtual"/></description></item>
    /// </list>
    /// </summary>
    public enum DapDataAddressSpace
    {
        /// <summary>Pre-MMU virtual address (default — what source code refers to). libdap ordinal 0.</summary>
        [EnumMember(Value = "virtual")]
        Virtual = 0,

        /// <summary>Post-MMU physical / bus address. libdap ordinal 1.</summary>
        [EnumMember(Value = "physical")]
        Physical = 1,

        /// <summary>Instruction space (ND-100 PT — PT field of PCR). libdap ordinal 2.</summary>
        [EnumMember(Value = "ispace")]
        ISpace = 2,

        /// <summary>Data space (ND-100 APT — Alternate Page Table). libdap ordinal 3.</summary>
        [EnumMember(Value = "dspace")]
        DSpace = 3,
    }
}
