//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// What happened on a bus at one position, as recorded into a <see cref="BusActivityMap"/>.
    /// One bit per kind so a viewer can filter with a mask. Each bus uses the kinds that mean
    /// something on it: a memory bus records reads, writes, fetches and port accesses; a SCSI bus
    /// records control edges and data bytes; an Econet bus records frames as data.
    /// </summary>
    [Flags]
    public enum BusActivityKind
    {
        /// <summary>Nothing recorded.</summary>
        None = 0,

        /// <summary>A memory read.</summary>
        Read = 1 << 0,

        /// <summary>A memory write.</summary>
        Write = 1 << 1,

        /// <summary>An instruction fetch.</summary>
        Execute = 1 << 2,

        /// <summary>A read from an I/O port or a register.</summary>
        IoRead = 1 << 3,

        /// <summary>A write to an I/O port or a register.</summary>
        IoWrite = 1 << 4,

        /// <summary>A DMA transfer.</summary>
        Dma = 1 << 5,

        /// <summary>A control line changed (an edge on a serial bus, a phase change).</summary>
        Control = 1 << 6,

        /// <summary>A data byte or frame moved.</summary>
        Data = 1 << 7,

        /// <summary>A command was issued.</summary>
        Command = 1 << 8,
    }

    /// <summary>Helpers for <see cref="BusActivityKind"/> as a dense index.</summary>
    public static class BusActivityKinds
    {
        /// <summary>How many distinct kinds exist. Also the stride of per-kind tables.</summary>
        public const int Count = 9;

        /// <summary>Every kind, in bit order; index into this with <see cref="IndexOf"/>.</summary>
        public static readonly BusActivityKind[] All =
        {
            BusActivityKind.Read, BusActivityKind.Write, BusActivityKind.Execute,
            BusActivityKind.IoRead, BusActivityKind.IoWrite, BusActivityKind.Dma,
            BusActivityKind.Control, BusActivityKind.Data, BusActivityKind.Command,
        };

        /// <summary>Dense index of a single-bit kind: Read is 0, Command is 8. -1 for None or a multi-bit mask.</summary>
        /// <param name="kind">One kind.</param>
        /// <returns>The index, or -1.</returns>
        public static int IndexOf(BusActivityKind kind)
        {
            int bits = (int)kind;
            if (bits == 0 || (bits & (bits - 1)) != 0) return -1;
            int index = 0;
            while ((bits & 1) == 0)
            {
                bits >>= 1;
                index++;
            }

            return index < Count ? index : -1;
        }

        /// <summary>Plain-words name of one kind, for legends and tooltips.</summary>
        /// <param name="kind">One kind.</param>
        /// <returns>The name.</returns>
        public static string NameOf(BusActivityKind kind)
        {
            switch (kind)
            {
                case BusActivityKind.Read: return "read";
                case BusActivityKind.Write: return "write";
                case BusActivityKind.Execute: return "fetch";
                case BusActivityKind.IoRead: return "I/O read";
                case BusActivityKind.IoWrite: return "I/O write";
                case BusActivityKind.Dma: return "DMA";
                case BusActivityKind.Control: return "control";
                case BusActivityKind.Data: return "data";
                case BusActivityKind.Command: return "command";
                default: return kind.ToString();
            }
        }
    }
}
