//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The routine of each opcode, as the address of its code.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="DispatchTableBuilder"/> makes a table of delegates. A call through a delegate reads the
    /// delegate, then the address in it, and most of these delegates go through a small piece of code
    /// that moves the arguments first, because the handlers are static methods. This table holds the address
    /// itself, so an instruction is one read and one call.
    /// </para>
    /// <para>
    /// All CPUs of one level share the table: it is 512 KB, and no CPU changes it.
    /// </para>
    /// </remarks>
    internal static unsafe class RoutineTable
    {
        private const int EntryCount = 65536;

        private static readonly object _tablesLock = new();
        private static readonly IntPtr[] _tables = new IntPtr[(int)CpuLevel.M68060 + 1];

        /// <summary>
        /// The addresses of the routines of one CPU level, made when the first CPU of that level asks.
        /// </summary>
        /// <param name="level">
        /// The CPU level.
        /// </param>
        /// <returns>
        /// 65,536 addresses. They lie in memory that never moves and stays until the program ends, so a CPU
        /// can keep the pointer.
        /// </returns>
        public static delegate*<ref CpuState, ushort, void>* For(CpuLevel level)
        {
            lock (_tablesLock)
            {
                IntPtr addresses = _tables[(int)level];
                if (addresses == IntPtr.Zero)
                {
                    OpHandler[] handlers = DispatchTableBuilder.BuildTable(level);
                    addresses = RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(RoutineTable), EntryCount * sizeof(IntPtr));
                    for (int i = 0; i < EntryCount; i++)
                    {
                        ((IntPtr*)addresses)[i] = handlers[i].Method.MethodHandle.GetFunctionPointer();
                    }
                    _tables[(int)level] = addresses;
                }
                return (delegate*<ref CpuState, ushort, void>*)addresses;
            }
        }
    }
}
