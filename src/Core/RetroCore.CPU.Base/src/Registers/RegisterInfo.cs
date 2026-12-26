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
    /// Class that contains all registers and their metadata - for viewing in the debugger
    /// </summary>
    public class RegisterInfo
    {
        int gdbIndex = 0;

        /// <summary>Flags string representation (populated by RegistersBase consumers).</summary>
        public string Flags { get; set; } = string.Empty;

        /// <summary>Registers keyed by name.</summary>
        public Dictionary<string, RegisterDetail> Registers = new Dictionary<string, RegisterDetail>();

        /// <summary>
        /// Look up a register by name: the exact name first, then the one register whose name
        /// matches when case is ignored. Returns null when none or more than one matches.
        /// </summary>
        /// <remarks>
        /// Two registers can differ only in case: every CPU has FLAGS (the number) and Flags (the
        /// letters) from RegistersBase, so "flags" names neither rather than a guessed one.
        /// </remarks>
        public RegisterDetail? GetRegisterByName(string name)
        {
            RegisterDetail? rd = null;
            if (Registers.TryGetValue(name, out rd))
            {
                return rd;
            }

            RegisterDetail? found = null;
            Dictionary<string, RegisterDetail>.Enumerator e = Registers.GetEnumerator();
            while (e.MoveNext())
            {
                if (!string.Equals(e.Current.Key, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (found != null) return null;
                found = e.Current.Value;
            }
            return found;
        }

        /// <summary>Add a register. Non-placeholder registers receive a monotonically-increasing GDB index.</summary>
        public bool AddRegister(RegisterDetail rd)
        {
            if (rd.registerSize > 0)
            {
                rd.GdbIndex = gdbIndex;
                gdbIndex++;
            }
            Registers.Add(rd.registerName, rd);
            return true;
        }


        /// <summary>Read a register's numeric value by GDB index; 0 if the index is unknown.</summary>
        public ulong ReadRegisterByIndex(int index)
        {
            foreach (var reg in Registers.Values)
            {
                if (reg.GdbIndex == index)
                {
                    return reg.registerValue;
                }
            }
            return 0;
        }

        /// <summary>Return the <see cref="RegisterDetail"/> for the given GDB index, or null.</summary>
        public RegisterDetail? GetRegisterByIndex(int index)
        {
            foreach (var reg in Registers.Values)
            {
                if (reg.GdbIndex == index)
                {
                    return reg;
                }
            }
            return null;
        }

        /// <summary>Write a register by GDB index. Stub: returns 0 (CPU-specific override expected elsewhere).</summary>
        public int WriteRegister(int index, ulong value)
        {
            return 0;
        }


        /// <summary>Create an empty RegisterInfo.</summary>
        public RegisterInfo()
        {
            Clear();
        }

        void Clear()
        {
            Registers.Clear();
            Flags = String.Empty;
        }
    }
}
