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
    /// <summary>
    /// Single register's value + metadata used by the debugger / GDB stub to expose CPU state.
    /// </summary>
    public class RegisterDetail
    {
        /// <summary>What is the name of the register</summary>
        public string registerName { get; set; }

        /// <summary>Is the register known under an alias, set it here</summary>
        public string registerAlias { get; set; }

        /// <summary>What the register is, in words, from <c>[Register(Description)]</c>. Empty when it has none.</summary>
        public string registerDescription { get; set; } = "";

        /// <summary>What is the size of the register (default 2 bytes)</summary>
        public byte registerSize { get; set; }

        /// <summary>Register width in bits, derived from <see cref="registerSize"/>.</summary>
        public byte registerBits
        {
            get
            {
                switch (registerSize)
                {

                    case 16: // ulong (set by GetRegisterSizeFromBitWidth(64) when [Register(BitWidth=64)] is present)
                        return 64;

                    case 8: // int / uint
                        return 32;

                    case 4: // ushort / short
                        return 16;

                    case 2: // byte
                        return 8;

                    case 1: // bool / 1-bit flag (CCR bits, mode bits set via [Register(BitWidth=1)] on a byte field)
                        return 1;

                    case 0:
                    default:
                        return 0;
                }
            }
        }

        /// <summary>Current numeric value of the register (when <see cref="IsStringValue"/> is false).</summary>
        /// <remarks>
        /// 64 bits, so a 64-bit register (RV64 x registers, SPARC V9 PC64, cycle counters) is shown
        /// whole. Narrower registers are zero-extended into it.
        /// </remarks>
        public ulong registerValue { get; set; }

        /// <summary>
        /// String value for string registers (mutually exclusive with registerValue)
        /// </summary>
        public string registerStringValue { get; set; } = "";

        /// <summary>
        /// True if this register contains a string value instead of numeric
        /// </summary>
        public bool IsStringValue { get; set; } = false;

        /// <summary>Whether this register is the Program Counter.</summary>
        public bool IsPC { get; set; }

        // What numeric presentation should we use. Default use the same as the machine setting
        /// <summary>Numeric presentation for this register's value (inherits from machine default unless overridden).</summary>
        public NumericPresentation registerPresentation { get; set; } = NumericPresentation.Default;

        /// <summary>Index assigned by <see cref="RegisterInfo"/> for GDB stub ordering.</summary>
        public int GdbIndex { get; internal set; }

        /// <summary>
        /// Whether this register is included in CPU execution-trace lines.
        /// </summary>
        /// <remarks>
        /// Mirrors <see cref="RegisterAttribute.ShowInTrace"/>. The generic
        /// execution tracer dumps only the registers a CPU explicitly opts into,
        /// in <see cref="TraceOrder"/> sequence.
        /// </remarks>
        public bool ShowInTrace { get; set; }

        /// <summary>
        /// Sort key for this register within an execution-trace line; lower numbers
        /// appear first.
        /// </summary>
        /// <remarks>
        /// Mirrors <see cref="RegisterAttribute.TraceOrder"/>.
        /// </remarks>
        public int TraceOrder { get; set; }

        /// <summary>Return the low 8 bits of the register value.</summary>
        public byte getByteRegisterValue()
        {
            return (byte)registerValue;
        }

        /// <summary>Return the low 16 bits of the register value.</summary>
        public ushort getShortRegisterValue()
        {
            return (ushort)registerValue;
        }

        /// <summary>Return the 32-bit register value.</summary>
        public uint getLongRegisterValue()
        {
            return (uint)registerValue;
        }

        /// <summary>Construct an empty placeholder register with a unique name (used for display spacers).</summary>
        public RegisterDetail()
        {
            // Adds an empty split
            registerName = Guid.NewGuid().ToString();   // make unique name as its the key in the Dictionary
            registerSize = 0;
            registerAlias = new string(String.Empty);
        }

        /// <summary>Construct a 16-bit register.</summary>
        public RegisterDetail(string name, ushort value, string alias = "", bool isPC = false)
        {
            registerName = name;
            registerAlias = alias;
            registerValue = value;
            registerSize = 4;
            IsPC = isPC;
        }

        /// <summary>Construct a 32-bit register.</summary>
        public RegisterDetail(string name, uint value, string alias = "", bool isPC = false)
        {
            registerName = name;
            registerAlias = alias;
            registerValue = value;
            registerSize = 8;
            IsPC = isPC;
        }


        /// <summary>Construct a 64-bit register.</summary>
        public RegisterDetail(string name, ulong value, string alias = "", bool isPC = false)
        {
            registerName = name;
            registerAlias = alias;
            registerValue = value;
            registerSize = 16;
            IsPC = isPC;
        }

        /// <summary>Construct a 16-bit register with an explicit presentation.</summary>
        public RegisterDetail(string name, ushort value, NumericPresentation presentation, string alias = "", bool isPC = false)
        {

            registerName = name;
            registerAlias = alias;
            registerValue = value;
            registerSize = 4;
            registerPresentation = presentation;
            IsPC = isPC;
        }

        /// <summary>Construct an 8-bit register.</summary>
        public RegisterDetail(string name, byte value, string alias = "")
        {
            registerName = name;
            registerAlias = alias;
            registerValue = value;
            registerSize = 2;
            IsPC = false;
        }

        /// <summary>Construct a 1-bit (bool) register.</summary>
        public RegisterDetail(string name, bool value, string alias = "")
        {
            registerName = name;
            registerAlias = alias;
            registerValue = (uint)(value ? 1 : 0);
            registerSize = 1;
            IsPC = false;
        }

        /// <summary>Construct a string-valued register (e.g. flags-as-ASCII).</summary>
        public RegisterDetail(string name, string value, string alias = "")
        {
            registerName = name;
            registerAlias = alias;
            registerStringValue = value;
            registerSize = 0; // String registers have no specific size
            IsStringValue = true;
            IsPC = false;
        }
    }
}
