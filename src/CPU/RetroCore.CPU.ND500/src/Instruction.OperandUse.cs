//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// What an instruction does with an operand, as far as descriptor addressing asks.
    /// </summary>
    public enum OperandUse : byte
    {
        /// <summary>
        /// Read, written or both. DESC counts the index register, once.
        /// </summary>
        Data = 0,

        /// <summary>
        /// Only the address is wanted, "/aa/" in ND-05.009.4. No count.
        /// </summary>
        Address = 1,

        /// <summary>
        /// The operand is itself a descriptor, as in the string and decimal instructions (14.1, 17). A DESC prefix is illegal.
        /// </summary>
        Descriptor = 2
    }

    public partial class Instruction
    {
        private const int UseSlots = 4;

        private static readonly string[] AddressOnlyFirst = { "laddr", "rladdr", "bladdr", "chain", "phyladr" };

        // How many operands, from the first, are descriptors.
        private static readonly string[] ThreeDescriptors = { "padd", "paddr", "psub", "psubr", "pmpy", "pmpyr" };
        private static readonly string[] TwoDescriptors =
        {
            "smove", "smvwh", "smvun", "smvtr", "smvtu", "smovn", "scomp", "scotr", "scopa", "scopt", "smatch",
            "pcomp", "pshift", "pshiftr", "ppack", "ppackr", "pupack", "pupackr"
        };
        private static readonly string[] OneDescriptor =
        {
            "sfill", "sfilln", "sskip", "sloca", "sscan", "sspan", "sspar", "schpar", "pwconv", "wpconv"
        };

        // The third operand is a translation table, "addressed directly, not via an implicit descriptor" (14.1).
        private static readonly string[] WithTable = { "smvtr", "smvtu", "scotr", "scopt", "sscan", "sspan" };

        private readonly OperandUse[] _operandUses = new OperandUse[UseSlots];

        /// <summary>
        /// What the instruction does with one operand.
        /// </summary>
        /// <param name="index">
        /// The number of the operand, from 0. All arguments of a call from 3 on are as 3.
        /// </param>
        /// <returns>
        /// The use.
        /// </returns>
        public OperandUse UseOf(int index)
        {
            return _operandUses[Math.Min(index, UseSlots - 1)];
        }

        /// <summary>
        /// Fills in what the formats of ND-05.009.4 say about each operand: its use, and its data type where that is not the one of the prefix.
        /// </summary>
        /// <remarks>
        /// The formats with an operand of another type, operands counted from 0:
        ///  - SHL, SHA, SHR, GETBI, PUTBI, CLEBI, SETBI and POLY: 1 is a byte.
        ///  - GETBF and PUTBF: 1 and 2 are bytes.
        ///  - FREEB, GETB, SETE and CLTE: 0 is a byte.
        ///  - AXI, SFILLN: 1 is a word. SMOVN, BMOVE: 2 is a word. RIOM: 0 and 2 are words.
        ///  - the conversions: 1 has the type that the name says.
        /// A post-indexed operand is scaled by its own type (8.2.2).
        /// </remarks>
        internal void DescribeOperands()
        {
            string name = OpCodeName;
            switch (name)
            {
                case "shl":
                case "sha":
                case "shr":
                case "getbi":
                case "putbi":
                case "clebi":
                case "setbi":
                case "poly":
                    SetType(1, OperandDataTypeConstraint.ByteOnly);
                    break;
                case "getbf":
                case "putbf":
                    SetType(1, OperandDataTypeConstraint.ByteOnly);
                    SetType(2, OperandDataTypeConstraint.ByteOnly);
                    break;
                case "freeb":
                case "getb":
                case "sete":
                case "clte":
                    SetType(0, OperandDataTypeConstraint.ByteOnly);
                    break;
                case "axi":
                case "sfilln":
                case "wconv":
                case "wconr":
                case "entier":
                    SetType(1, OperandDataTypeConstraint.WordOnly);
                    break;
                case "smovn":
                case "bmove":
                    SetType(2, OperandDataTypeConstraint.WordOnly);
                    break;
                case "riom":
                    SetType(0, OperandDataTypeConstraint.WordOnly);
                    SetType(2, OperandDataTypeConstraint.WordOnly);
                    break;
                case "biconv":
                    SetType(1, OperandDataTypeConstraint.BitfieldOnly);
                    break;
                case "byconv":
                case "byconr":
                    SetType(1, OperandDataTypeConstraint.ByteOnly);
                    break;
                case "hconv":
                case "hconr":
                    SetType(1, OperandDataTypeConstraint.HalfwordOnly);
                    break;
                case "fconv":
                case "fconr":
                    SetType(1, OperandDataTypeConstraint.FloatOnly);
                    break;
                case "dconv":
                case "dconr":
                    SetType(1, OperandDataTypeConstraint.DoubleOnly);
                    break;
                default:
                    break;
            }

            if (name == "call" || name == "callg")
            {
                _operandUses[2] = OperandUse.Address;
                _operandUses[3] = OperandUse.Address;
            }
            else if (name == "freeb")
            {
                // "if <element> is addressed with a DESC prefix, the index register is not updated" (15.14)
                _operandUses[1] = OperandUse.Address;
            }
            else if (IsOneOf(AddressOnlyFirst))
            {
                _operandUses[0] = OperandUse.Address;
            }

            int descriptors = IsOneOf(ThreeDescriptors) ? 3 : IsOneOf(TwoDescriptors) ? 2 : IsOneOf(OneDescriptor) ? 1 : 0;
            for (int i = 0; i < descriptors; i++)
            {
                _operandUses[i] = OperandUse.Descriptor;
            }

            if (IsOneOf(WithTable))
            {
                _operandUses[2] = OperandUse.Address;
            }
        }

        private bool IsOneOf(string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i] == OpCodeName)
                {
                    return true;
                }
            }

            return false;
        }

        private void SetType(int operand, OperandDataTypeConstraint type)
        {
            if (Metadata != null && operand < Metadata.Length)
            {
                Metadata[operand].DataTypeConstraint = type;
            }
        }
    }
}
