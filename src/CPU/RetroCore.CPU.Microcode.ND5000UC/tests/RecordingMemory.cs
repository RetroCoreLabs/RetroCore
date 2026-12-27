//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>Memory wrapper recording every write with the issuing CS address.</summary>
    internal sealed class RecordingMemory : IMicroMemory
    {
        private readonly ArrayMicroMemory _inner;
        private readonly CpuND5000UC _cpu;
        private readonly List<string> _writes;

        public RecordingMemory(ArrayMicroMemory inner, CpuND5000UC cpu, List<string> writes)
        {
            _inner = inner;
            _cpu = cpu;
            _writes = writes;
        }

        /// <summary>
        /// Read log, always allocated. Collection is off until <see cref="RecordReads"/>
        /// is set, so the write-only tests are unaffected in behaviour and cost.
        /// </summary>
        /// <remarks>
        /// Added for G3: OCB_CLNUP takes its early exit on a value it READS, so the write
        /// trace alone cannot name the deciding cell.
        /// </remarks>
        public List<string> Reads { get; } = new List<string>();

        /// <summary>Whether <see cref="Read"/> appends to <see cref="Reads"/>.</summary>
        public bool RecordReads { get; set; }

        public uint Read(uint byteAddress, int byteWidth)
        {
            uint value = _inner.Read(byteAddress, byteWidth);
            if (RecordReads)
            {
                Reads.Add(
                    $"CS {Convert.ToString(_cpu.State.Mpc, 8)}: [{byteAddress:X8}] r{byteWidth} = {value:X8}");
            }
            return value;
        }

        public void Write(uint byteAddress, int byteWidth, uint value)
        {
            _writes.Add(
                $"CS {Convert.ToString(_cpu.State.Mpc, 8)}: [{byteAddress:X8}] w{byteWidth} := {value:X8}");
            _inner.Write(byteAddress, byteWidth, value);
        }
    }
}
