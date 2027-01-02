//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.MOS6502;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// Loads a program and starts it, whatever the C64 is doing: RUN is only read by a BASIC that waits for a line.
    /// </summary>
    /// <remarks>
    /// When BASIC does not wait - another program runs, or the machine is still starting up - the C64 is switched off
    /// and on, as its user would do, and the program is put into memory when the start-up is over and the KERNAL waits
    /// for the first key. Earlier is no use: the start-up tests the memory and clears the pointers of BASIC.
    /// </remarks>
    internal sealed class C64ProgramStart
    {
        /// <summary>Switches the machine off and on.</summary>
        internal delegate void PowerCycle();

        // The KERNAL waits for a key here: LDA $C6, STA $CC, STA $0292, BEQ back to the start.
        private const ushort KeyWait = 0xE5CD;
        private const int KernalStart = 0xE000;
        private static readonly byte[] KeyWaitCode = { 0xA5, 0xC6, 0x85, 0xCC, 0x8D, 0x92, 0x02, 0xF0, 0xF7 };

        // What BASIC sets with READY.
        private const byte DirectMode = 0x80;

        private readonly C64Board _board;
        private readonly CpuMOS6502 _cpu;
        private readonly PowerCycle _powerCycle;
        private readonly bool _knowsKernal;
        private byte[]? _program;

        internal C64ProgramStart(C64Board board, byte[]? kernal, PowerCycle powerCycle)
        {
            _board = board;
            _cpu = board.Cpu;
            _powerCycle = powerCycle;
            int at = KeyWait - KernalStart;
            _knowsKernal = kernal != null && kernal.Length >= at + KeyWaitCode.Length
                && kernal.AsSpan(at, KeyWaitCode.Length).SequenceEqual(KeyWaitCode);
        }

        /// <summary>
        /// Loads a program, see <see cref="C64ProgramLoader.Load"/>.
        /// </summary>
        /// <param name="data">The file.</param>
        /// <param name="autoRun">Whether to start a BASIC program.</param>
        /// <returns><see langword="false"/> when the file is too short to be a program.</returns>
        internal bool Load(byte[]? data, bool autoRun)
        {
            Forget();
            // A cartridge may never reach BASIC, and without the KERNAL's own code there is no place to wait for.
            if (!autoRun || !C64ProgramLoader.IsBasicProgram(data) || BasicWaits() || !_knowsKernal || _board.Cartridge.Name != null)
            {
                return C64ProgramLoader.Load(_board.Bus, data, autoRun);
            }
            _powerCycle();
            _program = data;
            _cpu.RegisterPcTrap(KeyWait, Start);
            return true;
        }

        /// <summary>
        /// Finds the first instruction of a program this C64 would start, see <see cref="C64ProgramLoader.TryFindStart"/>.
        /// </summary>
        /// <param name="data">The file.</param>
        /// <param name="address">The address.</param>
        /// <returns><see langword="false"/> when it is not known, or when this C64 may never get there.</returns>
        internal bool TryFindStart(byte[]? data, out uint address)
        {
            address = 0;
            return _knowsKernal && _board.Cartridge.Name == null && C64ProgramLoader.TryFindStart(data, out address);
        }

        /// <summary>Forgets a program that waits for the end of the start-up.</summary>
        internal void Forget()
        {
            if (_program == null)
            {
                return;
            }
            _program = null;
            _cpu.ClearPcTrap(KeyWait);
        }

        private bool Start()
        {
            byte[]? program = _program;
            Forget();
            C64ProgramLoader.Load(_board.Bus, program, autoRun: true);
            return false;       // the KERNAL goes on, and finds RUN
        }

        // The cursor blinks also for the INPUT of a program; then BASIC is not in direct mode.
        private bool BasicWaits()
            => _board.Bus.ReadMemory(C64KernalZeroPage.CursorOff) == 0
            && _board.Bus.ReadMemory(C64KernalZeroPage.MessageFlag) == DirectMode;
    }
}
