//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Base
{
    // Which registers an instruction read and wrote, for the stops that wait for that. The value of a
    // register, looked at between two instructions, cannot tell: a read leaves no trace, and neither
    // does a write of the value that was there. So the CPU says it, and only while such a stop is set.
    public abstract partial class CpuBase
    {
        private bool _registerUseWanted;
        private uint _registersRead;
        private uint _registersWritten;

        /// <summary>
        /// The bit that stands for a register in what this CPU reports with <see cref="ReportRegisterUse"/>.
        /// </summary>
        /// <param name="registerName">
        /// The register's name; upper and lower case are the same.
        /// </param>
        /// <returns>
        /// The bit, or 0 when this CPU does not report the use of that register. 0 for every register
        /// when the CPU does not override this.
        /// </returns>
        public virtual uint RegisterUseBit(string registerName) => 0;

        /// <summary>
        /// Whether a stop waits for a register being read or written. While it is false the CPU does not
        /// work out what an instruction uses.
        /// </summary>
        protected bool RegisterUseWanted
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _registerUseWanted;
        }

        /// <summary>
        /// Tells which registers the instruction that was just carried out used. The stop comes before
        /// the next instruction.
        /// </summary>
        /// <param name="read">
        /// The bits of the registers it read.
        /// </param>
        /// <param name="written">
        /// The bits of the registers it wrote.
        /// </param>
        protected void ReportRegisterUse(uint read, uint written)
        {
            _registersRead |= read;
            _registersWritten |= written;
        }

        private void RegisterWatchesChanged()
        {
            _registerWatchArmed = _registerWatchCount > 0;
            DebuggerNeedsChanged();
            bool wanted = false;
            for (int i = 0; i < _registerWatchCount; i++)
            {
                wanted |= _registerWatches[i].Access != RegisterWatchAccess.None;
            }
            _registerUseWanted = wanted;
            if (wanted) return;
            _registersRead = 0;
            _registersWritten = 0;
        }
    }
}
