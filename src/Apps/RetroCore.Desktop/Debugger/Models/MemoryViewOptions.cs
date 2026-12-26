//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Desktop.Debugger.Models
{
    /// <summary>Number base the Memory panel shows values and addresses in.</summary>
    public enum MemoryRadixChoice
    {
        /// <summary>Whatever the CPU declares in its description (octal for the ND machines, hex for most others).</summary>
        Auto,

        /// <summary>Base 16.</summary>
        Hex,

        /// <summary>Base 8.</summary>
        Octal,

        /// <summary>Base 10.</summary>
        Decimal,
    }

    /// <summary>How many bytes make one unit in the Memory panel.</summary>
    public enum MemoryWidthChoice
    {
        /// <summary>One byte per unit. The CPU description carries no data width, so Auto is a byte.</summary>
        Auto,

        /// <summary>One byte per unit.</summary>
        Byte,

        /// <summary>Two bytes per unit, joined in the CPU's byte order.</summary>
        Word,
    }

    /// <summary>What the Memory panel's search box holds.</summary>
    public enum MemorySearchKind
    {
        /// <summary>Hex bytes, e.g. <c>DE AD BE EF</c> or <c>DEADBEEF</c>.</summary>
        Hex,

        /// <summary>Text, matched byte for byte as ASCII.</summary>
        Text,
    }

    /// <summary>
    /// The fixed choice lists the Memory panel's dropdowns bind to. Static so the XAML can reference
    /// them with <c>x:Static</c> and the view model stays free of presentation lists.
    /// </summary>
    public static class MemoryViewOptions
    {
        /// <summary>Bytes shown per row.</summary>
        public static readonly int[] BytesPerRowChoices = { 8, 16, 32 };

        /// <summary>Rows shown per dump.</summary>
        public static readonly int[] RowCountChoices = { 16, 32, 64, 128 };

        /// <summary>Every <see cref="MemoryRadixChoice"/>.</summary>
        public static readonly MemoryRadixChoice[] RadixChoices =
        {
            MemoryRadixChoice.Auto, MemoryRadixChoice.Hex, MemoryRadixChoice.Octal, MemoryRadixChoice.Decimal,
        };

        /// <summary>Every <see cref="MemoryWidthChoice"/>.</summary>
        public static readonly MemoryWidthChoice[] WidthChoices =
        {
            MemoryWidthChoice.Auto, MemoryWidthChoice.Byte, MemoryWidthChoice.Word,
        };

        /// <summary>Every <see cref="MemorySearchKind"/>.</summary>
        public static readonly MemorySearchKind[] SearchKinds =
        {
            MemorySearchKind.Hex, MemorySearchKind.Text,
        };
    }
}
