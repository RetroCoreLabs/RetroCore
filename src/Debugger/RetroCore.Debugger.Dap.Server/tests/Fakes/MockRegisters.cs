//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.Debugger.Dap.Server.Tests.Fakes
{
    /// <summary>
    /// Test <see cref="RegistersBase"/> with a small bank of attributed
    /// properties so handler tests can exercise <c>scopes</c>/<c>variables</c>/
    /// <c>setVariable</c>/<c>evaluate</c> against something realistic.
    /// </summary>
    [RegisterGroup("Main", "Main registers", 1)]
    [RegisterGroup("Control", "Control registers", 2)]
    public sealed class MockRegisters : RegistersBase
    {
        /// <summary>8-bit accumulator.</summary>
        [Register("A", Group = "Main", DisplayOrder = 0, Description = "Accumulator")]
        public byte A { get; set; }

        /// <summary>8-bit general-purpose B.</summary>
        [Register("B", Group = "Main", DisplayOrder = 1, Description = "General B")]
        public byte B { get; set; }

        /// <summary>8-bit general-purpose C.</summary>
        [Register("C", Group = "Main", DisplayOrder = 2, Description = "General C")]
        public byte C { get; set; }

        /// <summary>
        /// A register shown under another name than its property has.
        /// </summary>
        [Register("X1", Group = "Main", DisplayOrder = 3, Description = "Index 1")]
        public ushort FirstIndex { get; set; }

        /// <summary>Stack pointer.</summary>
        [Register("SP", Group = "Control", DisplayOrder = 0, Description = "Stack pointer", IsAddressRegister = true)]
        public ushort SP { get; set; }

        // PC / FLAGS already declared on RegistersBase as virtual.
    }
}
