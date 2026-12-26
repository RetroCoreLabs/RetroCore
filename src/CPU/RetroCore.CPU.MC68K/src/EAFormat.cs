// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Text;
using RetroCore.Abstractions;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Layer 3: EA formatting for disassembly.
    /// Produces human-readable text like "(A0)+", "#$1234", "$1000(A2,D0.W)".
    /// Reads extension words from memory at the given address (does NOT advance CPU PC).
    /// </summary>
    internal static class EAFormat
    {
        /// <summary>
        /// Format an EA operand for disassembly. Reads extension words from memory
        /// starting at extensionAddr and returns the formatted string.
        /// Also outputs the number of extension bytes consumed.
        /// </summary>
        internal static string Format(
            AddressingMode mode,
            int reg,
            OperationSize size,
            Mc68kCodeReader bus,
            uint extensionAddr,
            out int extensionBytes)
        {
            extensionBytes = 0;

            switch (mode)
            {
                case AddressingMode.DataRegDirect:
                    return $"D{reg}";

                case AddressingMode.AddrRegDirect:
                    return $"A{reg}";

                case AddressingMode.AddrRegIndirect:
                    return $"(A{reg})";

                case AddressingMode.PostIncrement:
                    return $"(A{reg})+";

                case AddressingMode.PreDecrement:
                    return $"-(A{reg})";

                case AddressingMode.Displacement:
                    return FormatDisplacement(reg, bus, extensionAddr, out extensionBytes, isPC: false);

                case AddressingMode.Index:
                    return FormatIndex(reg, bus, extensionAddr, out extensionBytes, isPC: false);

                case AddressingMode.Extended:
                    return FormatExtended(reg, size, bus, extensionAddr, out extensionBytes);

                default:
                    return "???";
            }
        }

        /// <summary>
        /// Format displacement mode: (d16,An) or (d16,PC)
        /// </summary>
        internal static string FormatDisplacement(int reg, Mc68kCodeReader bus, uint extensionAddr, out int extensionBytes, bool isPC)
        {
            short disp = (short)bus.ReadMemory16(extensionAddr);
            extensionBytes = 2;
            string baseReg = isPC ? "PC" : $"A{reg}";
            if (disp >= 0)
            {
                return $"(${disp:X4},{baseReg})";
            }
            return $"(-${-disp:X4},{baseReg})";
        }

        /// <summary>
        /// Format indexed mode: (d8,An,Xn.SIZE*SCALE)
        /// </summary>
        internal static string FormatIndex(int reg, Mc68kCodeReader bus, uint extensionAddr, out int extensionBytes, bool isPC)
        {
            ushort ext = bus.ReadMemory16(extensionAddr);
            extensionBytes = 2;

            int idxReg = (ext >> 12) & 0xF;
            string idxName = idxReg < 8 ? $"D{idxReg}" : $"A{idxReg - 8}";
            string idxSize = (ext & 0x0800) != 0 ? "L" : "W";
            string baseReg = isPC ? "PC" : $"A{reg}";

            // Check for brief vs full extension
            if ((ext & 0x0100) == 0)
            {
                // Brief format
                sbyte d8 = (sbyte)(ext & 0xFF);
                int scale = (ext >> 9) & 3;
                string scaleStr = scale > 0 ? $"*{1 << scale}" : "";

                if (d8 >= 0)
                {
                    return $"(${d8:X2},{baseReg},{idxName}.{idxSize}{scaleStr})";
                }
                return $"(-${-d8:X2},{baseReg},{idxName}.{idxSize}{scaleStr})";
            }

            // Full extension format (020+) — simplified formatting
            int scale020 = (ext >> 9) & 3;
            string scaleStr020 = scale020 > 0 ? $"*{1 << scale020}" : "";

            bool suppressBase = (ext & 0x0080) != 0;
            bool suppressIndex = (ext & 0x0040) != 0;

            StringBuilder sb = new StringBuilder(32);
            sb.Append('(');

            // Base displacement
            int bdSize = (ext >> 4) & 3;
            if (bdSize == 2)
            {
                short bd = (short)bus.ReadMemory16(extensionAddr + (uint)extensionBytes);
                extensionBytes += 2;
                sb.Append($"${bd:X4},");
            }
            else if (bdSize == 3)
            {
                uint bd = bus.ReadMemory32(extensionAddr + (uint)extensionBytes);
                extensionBytes += 4;
                sb.Append($"${bd:X8},");
            }

            if (!suppressBase)
            {
                sb.Append(baseReg);
            }

            int iis = ext & 7;
            if (iis != 0)
            {
                // Memory indirect
                sb.Append(']');
                if (!suppressIndex && (ext & 0x0004) != 0)
                {
                    // Postindex
                    sb.Append($",{idxName}.{idxSize}{scaleStr020}");
                }
            }
            else
            {
                if (!suppressIndex)
                {
                    sb.Append($",{idxName}.{idxSize}{scaleStr020}");
                }
            }

            // Outer displacement
            if ((iis & 3) == 2)
            {
                short od = (short)bus.ReadMemory16(extensionAddr + (uint)extensionBytes);
                extensionBytes += 2;
                sb.Append($",${od:X4}");
            }
            else if ((iis & 3) == 3)
            {
                uint od = bus.ReadMemory32(extensionAddr + (uint)extensionBytes);
                extensionBytes += 4;
                sb.Append($",${od:X8}");
            }

            sb.Append(')');
            return sb.ToString();
        }

        private static string FormatExtended(int reg, OperationSize size, Mc68kCodeReader bus, uint extensionAddr, out int extensionBytes)
        {
            extensionBytes = 0;

            switch ((ExtendedMode)reg)
            {
                case ExtendedMode.AbsoluteShort:
                {
                    ushort addr = bus.ReadMemory16(extensionAddr);
                    extensionBytes = 2;
                    return $"(${addr:X4}).W";
                }

                case ExtendedMode.AbsoluteLong:
                {
                    uint addr = bus.ReadMemory32(extensionAddr);
                    extensionBytes = 4;
                    return $"(${addr:X8}).L";
                }

                case ExtendedMode.PCDisplacement:
                    return FormatDisplacement(0, bus, extensionAddr, out extensionBytes, isPC: true);

                case ExtendedMode.PCIndex:
                    return FormatIndex(0, bus, extensionAddr, out extensionBytes, isPC: true);

                case ExtendedMode.Immediate:
                    return FormatImmediate(size, bus, extensionAddr, out extensionBytes);

                default:
                    return "???";
            }
        }

        private static string FormatImmediate(OperationSize size, Mc68kCodeReader bus, uint extensionAddr, out int extensionBytes)
        {
            switch (size)
            {
                case OperationSize.Byte:
                {
                    ushort word = bus.ReadMemory16(extensionAddr);
                    extensionBytes = 2;
                    return $"#${word & 0xFF:X2}";
                }

                case OperationSize.Word:
                {
                    ushort word = bus.ReadMemory16(extensionAddr);
                    extensionBytes = 2;
                    return $"#${word:X4}";
                }

                case OperationSize.Long:
                {
                    uint val = bus.ReadMemory32(extensionAddr);
                    extensionBytes = 4;
                    return $"#${val:X8}";
                }

                default:
                    extensionBytes = 0;
                    return "#???";
            }
        }

        /// <summary>
        /// Get the size suffix string for an operation size.
        /// </summary>
        internal static string SizeSuffix(OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return ".B";
                case OperationSize.Word: return ".W";
                case OperationSize.Long: return ".L";
                default: return "";
            }
        }
    }
}
