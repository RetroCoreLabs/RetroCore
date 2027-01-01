//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.CPU.Microcode.ND500UC.PrefetchBoard
{
    // For finding faults only: which instructions ran. Nothing in the processor reads it.
    public sealed partial class PrefetchControl
    {
        private const int UserTrailLength = 900;

        // A ring of the last instructions: address, B, R, W1 and the operation code of each. B because the frame of a return is found through it.
        private uint[] _macroTrail = new uint[256];
        private uint[] _macroTrailB = new uint[256];
        private uint[] _macroTrailR = new uint[256];
        private uint[] _macroTrailW1 = new uint[256];
        private ushort[] _macroTrailOp = new ushort[256];
        private long _macroTrailCount;
        private int _macroTrailNext;            // where the next row goes: _macroTrailCount modulo the depth
        private bool _macroTrailFrozen;
        private bool _macroTrailTook;           // the instruction being read has a row

        private readonly List<string> _userTrail = new List<string>();

        /// <summary>
        /// The trail stops after the instruction at this address, so it holds what led to it. FFFFFFFF hexadecimal is never.
        /// </summary>
        public uint MacroTrailFreezeAt = 0xFFFFFFFF;

        /// <summary>
        /// The trail stops when W1 has the value in <see cref="MacroTrailFreezeOnW1Value"/>. That finds where a wrong address came
        /// from, when the instruction that made it is not known.
        /// </summary>
        public bool MacroTrailFreezeOnW1Enabled;

        /// <summary>
        /// The value of W1 that stops the trail when <see cref="MacroTrailFreezeOnW1Enabled"/> is set.
        /// </summary>
        public uint MacroTrailFreezeOnW1Value;

        /// <summary>
        /// Lowest address that goes into the trail. With a low address above the high one every instruction goes in.
        /// </summary>
        public uint MacroTrailWindowLow = 0xFFFFFFFF;

        /// <summary>
        /// Highest address that goes into the trail, see <see cref="MacroTrailWindowLow"/>.
        /// </summary>
        public uint MacroTrailWindowHigh;

        /// <summary>
        /// The process whose instructions are kept from the start of the run in <see cref="UserTrail"/>; -1 is none.
        /// </summary>
        public int UserTrailProcess = -1;

        /// <summary>
        /// The first instructions of the process in <see cref="UserTrailProcess"/>, oldest first.
        /// </summary>
        public IReadOnlyList<string> UserTrail => _userTrail;

        /// <summary>
        /// The trail of one process is on, that process runs, and there is room. Asked before a text is made.
        /// </summary>
        /// <remarks>
        /// AM#10 is the process whose context is loaded: 011500B sets it at the end of every switch.
        /// </remarks>
        internal bool UserTrailWanted => UserTrailProcess >= 0 && _regs.Am[8] == (uint)UserTrailProcess && _userTrail.Count < UserTrailLength;

        /// <summary>
        /// Makes the trail longer or shorter, and empties it.
        /// </summary>
        /// <param name="depth">
        /// The number of instructions, at least 1.
        /// </param>
        public void SetMacroTrailDepth(int depth)
        {
            int rows = depth < 1 ? 1 : depth;
            _macroTrail = new uint[rows];
            _macroTrailB = new uint[rows];
            _macroTrailR = new uint[rows];
            _macroTrailW1 = new uint[rows];
            _macroTrailOp = new ushort[rows];
            _macroTrailCount = 0;
            _macroTrailNext = 0;
            _macroTrailFrozen = false;
            _macroTrailTook = false;
        }

        /// <summary>
        /// Adds a line to <see cref="UserTrail"/> while the process it follows is the one that runs.
        /// </summary>
        /// <param name="note">
        /// The line.
        /// </param>
        public void UserNote(string note)
        {
            if (UserTrailWanted)
            {
                _userTrail.Add(note);
            }
        }

        /// <summary>
        /// The addresses of the last instructions.
        /// </summary>
        /// <returns>
        /// The addresses, oldest first.
        /// </returns>
        public uint[] MacroTrail()
        {
            return MacroTrail(out _, out _, out _, out _);
        }

        /// <summary>
        /// The last instructions with the registers they started with.
        /// </summary>
        /// <param name="baseRegisters">
        /// B at each.
        /// </param>
        /// <param name="opcodes">
        /// The operation code of each, 0 when it could not be read.
        /// </param>
        /// <param name="recordRegisters">
        /// R at each.
        /// </param>
        /// <param name="w1">
        /// W1 at each.
        /// </param>
        /// <returns>
        /// The addresses, oldest first.
        /// </returns>
        public uint[] MacroTrail(out uint[] baseRegisters, out ushort[] opcodes, out uint[] recordRegisters, out uint[] w1)
        {
            int rows = (int)Math.Min(_macroTrailCount, _macroTrail.Length);
            uint[] addresses = new uint[rows];
            baseRegisters = new uint[rows];
            opcodes = new ushort[rows];
            recordRegisters = new uint[rows];
            w1 = new uint[rows];
            long first = _macroTrailCount - rows;
            for (int i = 0; i < rows; i++)
            {
                int place = (int)((first + i) % _macroTrail.Length);
                addresses[i] = _macroTrail[place];
                baseRegisters[i] = _macroTrailB[place];
                opcodes[i] = _macroTrailOp[place];
                recordRegisters[i] = _macroTrailR[place];
                w1[i] = _macroTrailW1[place];
            }

            return addresses;
        }

        // An instruction begins at an address.
        private void NoteInstruction(uint address)
        {
            _macroTrailTook = !_macroTrailFrozen
                && (MacroTrailWindowLow > MacroTrailWindowHigh || (address >= MacroTrailWindowLow && address <= MacroTrailWindowHigh));
            if (_macroTrailTook)
            {
                int place = _macroTrailNext;
                _macroTrailNext = place + 1 == _macroTrail.Length ? 0 : place + 1;
                _macroTrail[place] = address;
                _macroTrailB[place] = _regs.B;
                _macroTrailR[place] = _regs.R;
                _macroTrailW1[place] = _regs.X[0];
                _macroTrailOp[place] = 0;
                _macroTrailCount++;
            }

            if (UserTrailWanted)
            {
                _userTrail.Add($"{address:X8} B={_regs.B:X8} L={_regs.L:X8}");
            }
        }

        // Its operation code is read.
        private void NoteOperationCode(uint address)
        {
            if (_macroTrailTook)
            {
                _macroTrailOp[(_macroTrailNext == 0 ? _macroTrail.Length : _macroTrailNext) - 1] = (ushort)Opcode;
            }

            _macroTrailFrozen |= address == MacroTrailFreezeAt || (MacroTrailFreezeOnW1Enabled && _regs.X[0] == MacroTrailFreezeOnW1Value);
        }
    }
}
