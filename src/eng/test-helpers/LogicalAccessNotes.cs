//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using System.Text;
using RetroCore.Abstractions.Memory;

namespace RetroCore.Testing
{
    /// <summary>
    /// Writes down what <c>CpuBase.WatchLogicalAccesses</c> tells of, for the CPU tests: "R0300=77 W0300=78".
    /// </summary>
    internal sealed class LogicalAccessNotes
    {
        private readonly StringBuilder _text = new StringBuilder();

        /// <summary>
        /// The handler to give to the CPU.
        /// </summary>
        /// <param name="address">
        /// The program's address.
        /// </param>
        /// <param name="space">
        /// Not looked at.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        /// <param name="deviceName">
        /// Not looked at.
        /// </param>
        /// <param name="accessType">
        /// Not looked at.
        /// </param>
        public void Note(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
        {
            if (_text.Length != 0) _text.Append(' ');
            _text.Append(isWrite ? 'W' : 'R').Append(address.ToString("X4")).Append('=').Append(value.ToString("X2"));
        }

        /// <summary>
        /// Gives what was told since the last call, and forgets it.
        /// </summary>
        /// <returns>
        /// The accesses in order, or an empty text.
        /// </returns>
        public string Take()
        {
            string text = _text.ToString();
            _text.Clear();
            return text;
        }
    }
}
