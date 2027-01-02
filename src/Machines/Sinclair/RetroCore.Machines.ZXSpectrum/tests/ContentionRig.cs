//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.Z80;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// Runs one instruction on a ZX Spectrum at a chosen T-state of the frame, with the program and the registers in
    /// memory the ULA shares or in memory it does not, and says how long the documents make it take.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The rules written out here are those of the documents, not a copy of the machine's code:
    /// </para>
    /// <para>
    /// The waits. comp.sys.sinclair FAQ, "48K ZX Spectrum", section "Contended Memory",
    /// https://worldofspectrum.org/faq/reference/48kreference.htm: "At cycle 14335 ... the delay is 6 cycles. At cycle
    /// 14336 the delay is 5 cycles", then 4, 3, 2, 1, no delay, no delay, and again from 14343, "until the cycle
    /// 14463 ... At cycle 14559 the same situation repeats. This is valid for all 192 lines of screen data." The
    /// 128K, same FAQ, "128K ZX Spectrum", https://worldofspectrum.org/faq/reference/128kreference.htm: "the
    /// 6,5,4,3,2,1,0,0 pattern starts at 14361 T states after the interrupt as opposed to 14335, and repeats every
    /// 228 T states, as opposed to 224."
    /// </para>
    /// <para>
    /// Where an instruction can be held. Sinclair Wiki, "Contended memory", section "Instruction breakdown", column
    /// "ULA", https://sinclair.wiki.zxnet.co.uk/wiki/Contended_memory: each entry "address:T-states" is held at its
    /// start when the address is in shared memory, then runs for its T-states.
    /// </para>
    /// <para>
    /// Port cycles. Sinclair Wiki, "Contended I/O", https://sinclair.wiki.zxnet.co.uk/wiki/Contended_I/O: N:1, C:3
    /// for an even port, N:4 for an odd one, C:1, C:3 for an even one with its address in shared memory, and
    /// C:1, C:1, C:1, C:1 for an odd one there.
    /// </para>
    /// </remarks>
    internal sealed class ContentionRig
    {
        /// <summary>
        /// Layout bit: the program is in shared memory.
        /// </summary>
        public const int CodeShared = 1;

        /// <summary>
        /// Layout bit: HL, and an address given in the instruction, are in shared memory.
        /// </summary>
        public const int HlShared = 2;

        /// <summary>
        /// Layout bit: DE is in shared memory.
        /// </summary>
        public const int DeShared = 4;

        /// <summary>
        /// Layout bit: the stack is in shared memory.
        /// </summary>
        public const int SpShared = 8;

        /// <summary>
        /// Layout bit: IX and IY are in shared memory.
        /// </summary>
        public const int IndexShared = 16;

        /// <summary>
        /// Layout bit: I has the high byte of an address in shared memory.
        /// </summary>
        public const int IShared = 32;

        /// <summary>
        /// Layout bit: B and A, the high byte of a port address, are that of an address in shared memory.
        /// </summary>
        public const int PortHighShared = 64;

        /// <summary>
        /// Layout bit: C is an odd port number; else it is $FE.
        /// </summary>
        public const int PortOdd = 128;

        private const int Most = 32;
        private const int PictureLines = 192;
        private const int PictureTStates = 128;

        // Where in a line an instruction starts, counted from the first T-state that waits: before the pattern,
        // every step of it, and across its end.
        private static readonly int[] s_offsets = { -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 122, 123, 124, 125, 126, 127, 128 };
        private static readonly int[] s_waits = { 6, 5, 4, 3, 2, 1, 0, 0 };

        private readonly ZXSpectrumMachine _machine;
        private readonly int _mask;
        private readonly int _firstWait;
        private readonly int _lineTStates;
        private readonly int[] _addresses = new int[Most];
        private readonly int[] _tStates = new int[Most];
        private readonly bool[] _isPort = new bool[Most];
        private int _count;
        private int _layout = -1;
        private int _offset;
        private int _line;
        private int _codeLength;

        /// <summary>
        /// Makes a machine and the list of starts for it.
        /// </summary>
        /// <param name="model">
        /// "48k" or "128k".
        /// </param>
        /// <param name="layoutMask">
        /// The layout bits the test goes through; the others stay 0.
        /// </param>
        public ContentionRig(string model, int layoutMask)
        {
            _machine = new ZXSpectrumMachine(model);
            _machine.Reset();
            _mask = layoutMask;
            Is128K = model == "128k";
            _firstWait = Is128K ? 14361 : 14335;
            _lineTStates = Is128K ? 228 : 224;
        }

        /// <summary>
        /// Gets the machine.
        /// </summary>
        public ZXSpectrumMachine Machine => _machine;

        /// <summary>
        /// Gets whether the machine is a 128K.
        /// </summary>
        public bool Is128K { get; }

        /// <summary>
        /// Gets the first T-state of the frame in which a cycle waits: 14335 on the 48K, 14361 on the 128K.
        /// </summary>
        public int FirstWait => _firstWait;

        /// <summary>
        /// Gets the T-states of a line: 224 on the 48K, 228 on the 128K.
        /// </summary>
        public int LineTStates => _lineTStates;

        /// <summary>
        /// Gets the number of instructions run and compared.
        /// </summary>
        public int Runs { get; private set; }

        /// <summary>
        /// Gets the address of the instruction.
        /// </summary>
        public int Pc { get; private set; }

        /// <summary>
        /// Gets HL at the start of the instruction.
        /// </summary>
        public int Hl { get; private set; }

        /// <summary>
        /// Gets DE at the start of the instruction.
        /// </summary>
        public int De { get; private set; }

        /// <summary>
        /// Gets BC at the start of the instruction.
        /// </summary>
        public int Bc { get; private set; }

        /// <summary>
        /// Gets SP at the start of the instruction.
        /// </summary>
        public int Sp { get; private set; }

        /// <summary>
        /// Gets IX at the start of the instruction; IY is $100 more.
        /// </summary>
        public int Ix { get; private set; }

        /// <summary>
        /// Gets an address for an instruction that has one in its bytes.
        /// </summary>
        public int Nn { get; private set; }

        /// <summary>
        /// Gets the address with I in its high byte and R in its low one, after the fetches of the instruction.
        /// </summary>
        public int Ir { get; private set; }

        /// <summary>
        /// Gets A at the start, which is also the high byte of the port address of IN A,(n) and OUT (n),A.
        /// </summary>
        public int A { get; private set; }

        /// <summary>
        /// Gets the registers of the Z80, for a test that needs a flag or a counter set.
        /// </summary>
        public Z80Registers Registers => _machine.Z80.Registers;

        /// <summary>
        /// Goes to the next layout and start, sets the registers for it and forgets the expected cycles.
        /// </summary>
        /// <returns>
        /// False when all have been done.
        /// </returns>
        public bool Next()
        {
            if (_layout < 0)
            {
                _layout = 0;
                _offset = 0;
            }
            else if (++_offset == s_offsets.Length)
            {
                _offset = 0;
                do
                {
                    _layout++;
                }
                while (_layout < 256 && (_layout & ~_mask) != 0);
            }
            if (_layout >= 256) return false;

            Pc = (_layout & CodeShared) != 0 ? 0x6000 : 0x8000;
            Hl = (_layout & HlShared) != 0 ? 0x5010 : 0x9010;
            Nn = (_layout & HlShared) != 0 ? 0x5540 : 0x9540;
            De = (_layout & DeShared) != 0 ? 0x5A20 : 0xA020;
            Sp = (_layout & SpShared) != 0 ? 0x7000 : 0xB000;
            Ix = (_layout & IndexShared) != 0 ? 0x4800 : 0xA800;
            int high = (_layout & PortHighShared) != 0 ? 0x41 : 0x81;
            Bc = (high << 8) | ((_layout & PortOdd) != 0 ? 0xFF : 0xFE);
            A = high;

            Z80Registers r = _machine.Z80.Registers;
            _machine.Z80.Reset();
            r.PC = (uint)Pc;
            r.SP = (ushort)Sp;
            r.H = (byte)(Hl >> 8);
            r.L = (byte)Hl;
            r.D = (byte)(De >> 8);
            r.E = (byte)De;
            r.B = (byte)(Bc >> 8);
            r.C = (byte)Bc;
            r.IX = (ushort)Ix;
            r.IY = (ushort)(Ix + 0x100);
            r.A = (byte)A;
            r.F = Z80Flags.None;
            r.I = (byte)((_layout & IShared) != 0 ? 0x40 : 0x3F);
            r.R = 0;
            _count = 0;
            _codeLength = 0;
            return true;
        }

        /// <summary>
        /// Writes the instruction at <see cref="Pc"/>.
        /// </summary>
        /// <param name="bytes">
        /// Its bytes.
        /// </param>
        /// <returns>
        /// This rig.
        /// </returns>
        public ContentionRig Code(params byte[] bytes)
        {
            for (int n = 0; n < bytes.Length; n++) _machine.Bus.WriteMemory((uint)(Pc + n), bytes[n]);
            _codeLength = bytes.Length;

            // R counts once for each opcode fetch; the tests say how many fetches there are with Fetches().
            return this;
        }

        /// <summary>
        /// Says how many opcode fetches the instruction has, so <see cref="Ir"/> is what stands on the bus after them.
        /// </summary>
        /// <param name="fetches">
        /// 1, or 2 with a prefix.
        /// </param>
        /// <returns>
        /// This rig.
        /// </returns>
        public ContentionRig Fetches(int fetches)
        {
            Ir = (_machine.Z80.Registers.I << 8) | fetches;
            return this;
        }

        /// <summary>
        /// Expects a cycle that is held at its start when the address is in shared memory: "address:T-states".
        /// </summary>
        /// <param name="address">
        /// The address on the bus.
        /// </param>
        /// <param name="tStates">
        /// The T-states of the cycle.
        /// </param>
        /// <returns>
        /// This rig.
        /// </returns>
        public ContentionRig At(int address, int tStates)
        {
            _addresses[_count] = address & 0xFFFF;
            _tStates[_count] = tStates;
            _isPort[_count] = false;
            _count++;
            return this;
        }

        /// <summary>
        /// Expects single T-states that can each be held: "address:1 x count".
        /// </summary>
        /// <param name="address">
        /// The address on the bus.
        /// </param>
        /// <param name="count">
        /// How many.
        /// </param>
        /// <returns>
        /// This rig.
        /// </returns>
        public ContentionRig Each(int address, int count)
        {
            for (int n = 0; n < count; n++) At(address, 1);
            return this;
        }

        /// <summary>
        /// Expects a port cycle: "I/O".
        /// </summary>
        /// <param name="port">
        /// The port address.
        /// </param>
        /// <returns>
        /// This rig.
        /// </returns>
        public ContentionRig Port(int port)
        {
            _addresses[_count] = port & 0xFFFF;
            _tStates[_count] = 4;
            _isPort[_count] = true;
            _count++;
            return this;
        }

        /// <summary>
        /// Says whether an address is in memory the ULA shares: $4000 to $7FFF.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// True when it is.
        /// </returns>
        public static bool IsShared(int address) => (address & 0xC000) == 0x4000;

        /// <summary>
        /// Gives the wait of a cycle that wants to start at a T-state of the frame, as the FAQ has it.
        /// </summary>
        /// <param name="frameTState">
        /// T-states since the interrupt.
        /// </param>
        /// <returns>
        /// The wait, 0 to 6.
        /// </returns>
        public int Wait(int frameTState)
        {
            int since = frameTState - _firstWait;
            if (since < 0) return 0;
            int line = since / _lineTStates;
            int inLine = since % _lineTStates;
            if (line >= PictureLines || inLine >= PictureTStates) return 0;
            return s_waits[inLine & 7];
        }

        /// <summary>
        /// Gives the T-state at which the expected cycles end.
        /// </summary>
        /// <param name="start">
        /// T-state of the frame at which the first one starts.
        /// </param>
        /// <returns>
        /// T-state of the frame after the last one.
        /// </returns>
        public int ExpectedEnd(int start)
        {
            int t = start;
            for (int n = 0; n < _count; n++)
            {
                int address = _addresses[n];
                if (!_isPort[n])
                {
                    if (IsShared(address)) t += Wait(t);
                    t += _tStates[n];
                    continue;
                }

                bool even = (address & 1) == 0;
                if (IsShared(address)) t += Wait(t);   // C:1 in place of N:1
                t++;
                if (even)
                {
                    t += Wait(t) + 3;                  // C:3
                }
                else if (IsShared(address))
                {
                    for (int part = 0; part < 3; part++) t += Wait(t) + 1;   // C:1, C:1, C:1
                }
                else
                {
                    t += 3;                            // the rest of N:4
                }
            }
            return t;
        }

        /// <summary>
        /// Moves the chips, and not the processor, forward to a T-state of the frame.
        /// </summary>
        /// <param name="frameTState">
        /// The T-state the ULA does next.
        /// </param>
        public void MoveTo(int frameTState)
        {
            int frame = _machine.Ula.TStatesPerFrame;
            int ahead = (frameTState - _machine.Ula.FrameTState + frame) % frame;
            _machine.DeviceScheduler!.ProcessTicks(ahead);
            Assert.That(_machine.Ula.FrameTState, Is.EqualTo(frameTState), "the ULA stands where the instruction starts");
        }

        /// <summary>
        /// Runs the instruction at the start this round has, and compares the T-state at which it ends, and the
        /// T-states the processor counted, with the expected cycles.
        /// </summary>
        /// <param name="what">
        /// Name of the instruction, for the message.
        /// </param>
        public void AssertRuns(string what)
        {
            Assert.That(_codeLength, Is.GreaterThan(0), "Code was called");

            // Each run in a picture line of its own, so the chips have little to catch up.
            _line = (_line + 1) % (PictureLines - 2);
            int start = _firstWait + (_line * _lineTStates) + s_offsets[_offset];
            MoveTo(start);
            int expectedEnd = ExpectedEnd(start);
            long before = _machine.Z80.TotalCycles;

            long ran = _machine.Run(1);

            string where = what + ", layout " + _layout + ", " + s_offsets[_offset] + " T-states after the first wait of a line";
            Assert.That(ran, Is.EqualTo(1), where);
            Assert.That(_machine.Ula.FrameTState, Is.EqualTo(expectedEnd), "T-state of the frame at the end of " + where);
            Assert.That(_machine.Z80.TotalCycles - before, Is.EqualTo(expectedEnd - start), "T-states the processor counted for " + where);
            Runs++;
        }

        /// <summary>
        /// Checks that every layout and start was run.
        /// </summary>
        public void AssertAllRan()
        {
            int layouts = 0;
            for (int layout = 0; layout < 256; layout++)
            {
                if ((layout & ~_mask) == 0) layouts++;
            }
            Assert.That(Runs, Is.EqualTo(layouts * s_offsets.Length), "number of runs");
        }
    }
}
