//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// Runs of instructions decoded once, kept by the physical address of their first byte, so
    /// <see cref="CpuRiscV.ExecuteBlock"/> can run them again without fetching, expanding and
    /// looking each one up again.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A run lies in one 4 KiB page of RAM and ends after a branch, a jump, a SYSTEM or MISC-MEM
    /// instruction, an illegal one, or <see cref="MaxOps"/> instructions. Each run keeps a copy
    /// of its own bytes, and a run is used only while RAM still holds exactly those bytes. So
    /// nothing that writes memory has to tell the cache: the hart's own stores, a device writing
    /// the RAM array by DMA, the debugger and a program loader all look the same.
    /// </para>
    /// <para>
    /// Everything lives in a few flat arrays, filled from the front. When they are full, the
    /// whole cache is emptied and filled again; a run that another run's slot pushed out leaves
    /// its space behind until then. Nothing is allocated per run, so the garbage collector never
    /// sees the cache grow.
    /// </para>
    /// </remarks>
    internal sealed class DecodedBlockCache
    {
        /// <summary>
        /// Slots in the run table, picked by the run's physical address.
        /// </summary>
        public const int Sets = 1 << 16;

        /// <summary>
        /// The most instructions one run holds.
        /// </summary>
        public const int MaxOps = 32;

        /// <summary>
        /// Instructions all runs together can hold before the cache is emptied.
        /// </summary>
        public const int OpCapacity = 1 << 19;

        /// <summary>
        /// Instruction bytes all runs together can hold before the cache is emptied.
        /// </summary>
        public const int ByteCapacity = OpCapacity * 4;

        /// <summary>
        /// The run table, one slot per <see cref="SetOf"/> value.
        /// </summary>
        public readonly Block[] Blocks = new Block[Sets];

        /// <summary>
        /// The decoded instructions of every run, each run's in order.
        /// </summary>
        public readonly DecodedOp[] Ops = new DecodedOp[OpCapacity];

        /// <summary>
        /// The bytes every run was decoded from, each run's in order.
        /// </summary>
        public readonly byte[] Bytes = new byte[ByteCapacity];

        /// <summary>
        /// Entries of <see cref="Ops"/> in use.
        /// </summary>
        public int OpsUsed;

        /// <summary>
        /// Entries of <see cref="Bytes"/> in use.
        /// </summary>
        public int BytesUsed;

        /// <summary>
        /// How many times the cache was emptied because it was full.
        /// </summary>
        public long Refills;

        /// <summary>
        /// Runs decoded: a first use, a run pushed out of its slot coming back, or a run whose
        /// bytes had changed.
        /// </summary>
        public long Decodes;

        /// <summary>
        /// Runs entered, each counted once however many of its instructions ran.
        /// </summary>
        public long Entries;

        /// <summary>
        /// Steps taken inside runs (the interrupt step taken before a run is not one).
        /// </summary>
        public long Steps;

        /// <summary>
        /// The table slot for a run starting at <paramref name="pa"/>. Instructions start at
        /// even addresses, so bit 0 carries nothing.
        /// </summary>
        public static int SetOf(uint pa) => (int)((pa >> 1) & (Sets - 1));

        /// <summary>
        /// Makes room for one more run, emptying the whole cache when it is full.
        /// </summary>
        public void Reserve()
        {
            if (OpsUsed + MaxOps <= OpCapacity && BytesUsed + MaxOps * 4 <= ByteCapacity) return;
            Clear();
            Refills++;
        }

        /// <summary>
        /// Forgets every run.
        /// </summary>
        public void Clear()
        {
            Array.Clear(Blocks);
            OpsUsed = 0;
            BytesUsed = 0;
        }

        /// <summary>
        /// One run in the table.
        /// </summary>
        public struct Block
        {
            /// <summary>
            /// Physical address of the run's first byte with bit 0 set; 0 for an empty slot.
            /// </summary>
            public uint Key;

            /// <summary>
            /// Index of the run's first instruction in <see cref="Ops"/>.
            /// </summary>
            public int FirstOp;

            /// <summary>
            /// Index of the run's first byte in <see cref="Bytes"/>.
            /// </summary>
            public int FirstByte;

            /// <summary>
            /// Length of the run in bytes.
            /// </summary>
            public ushort ByteCount;

            /// <summary>
            /// Instructions in the run, 1 to <see cref="MaxOps"/>.
            /// </summary>
            public byte OpCount;

            /// <summary>
            /// Times the run was entered since it was decoded, held at uint.MaxValue: how hot
            /// it is.
            /// </summary>
            public uint Entries;
        }
    }

    /// <summary>
    /// One instruction of a run, decoded: what <see cref="CpuRiscV.ExecuteOne"/> would work out
    /// from the same bytes.
    /// </summary>
    internal unsafe struct DecodedOp
    {
        /// <summary>
        /// The handler: the decode table's leaf, or OpILLEGAL when the leaf check fails.
        /// </summary>
        public delegate*<ref CpuStateRiscV, uint, void> Exec;

        /// <summary>
        /// What the handler is given: the 32-bit instruction (a C instruction expanded), or the
        /// fetched bits for OpILLEGAL.
        /// </summary>
        public uint Word;

        /// <summary>
        /// The bits as fetched, for <see cref="CpuStateRiscV.IR"/>: 16 for a C instruction.
        /// </summary>
        public uint Ir;

        /// <summary>
        /// 2 or 4.
        /// </summary>
        public byte Length;
    }
}
