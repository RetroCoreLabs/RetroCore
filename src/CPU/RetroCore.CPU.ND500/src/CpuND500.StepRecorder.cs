//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Writes single instructions of a running program to a file: the registers before and after, the bytes of the instruction, and every data read and write with its value.
    /// </summary>
    /// <remarks>
    /// Off unless the environment variable <c>ND500_STEP_RECORD</c> names a file. The test <c>RecordedStepsTests</c> of the microcode processor runs each
    /// instruction again on the microprogram and compares, so a program that goes wrong here shows which instruction does.
    /// An instruction at one address is written the first 16 times it runs, and then the 32nd, the 64th and so on: a long run gives a small file with different values in it.
    /// </remarks>
    public partial class CpuND500
    {
        /// <summary>
        /// The number of registers written before and after the instruction.
        /// </summary>
        public const int RecordedRegisters = 25;

        /// <summary>
        /// The first word of each instruction in the file.
        /// </summary>
        public const uint RecordedStepMark = 0x53544550;

        /// <summary>
        /// The first word of an instruction that a page fault broke off after it had changed a register. Only the registers follow.
        /// </summary>
        public const uint BrokenOffStepMark = 0x46415354;

        private const int MostAccesses = 4096;

        private readonly BinaryWriter _steps = OpenStepRecorder();
        private readonly Dictionary<ulong, uint> _stepCounts = new Dictionary<ulong, uint>();
        private readonly uint[] _stepBefore = new uint[RecordedRegisters];
        private readonly uint[] _stepAfter = new uint[RecordedRegisters];
        private readonly (uint Address, uint Value, byte Width)[] _stepAccesses = new (uint, uint, byte)[MostAccesses];
        private int _stepAccessCount;
        private bool _stepWanted;

        private static BinaryWriter OpenStepRecorder()
        {
            string path = Environment.GetEnvironmentVariable("ND500_STEP_RECORD");
            return string.IsNullOrWhiteSpace(path) ? null : new BinaryWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16));
        }

        private void ReadStepRegisters(uint[] to)
        {
            Registers r = regs;
            ReadOnlySpan<uint> all =
            [
                r.I1, r.I2, r.I3, r.I4, r.A1, r.A2, r.A3, r.A4, r.E1, r.E2, r.E3, r.E4, r.PC, r.L, r.B, r.R,
                r.TOS, r.LL, r.HL, r.THA, r.CED, r.CAD, r.PS, r.OTE1, r.ST1,
            ];
            all.CopyTo(to);
        }

        // Before the fetch: the operands are worked out, and partly read, while the instruction is fetched.
        private void BeginRecordedStep()
        {
            ulong key = ((ulong)(regs.PS << 8 | regs.CED & 0xFF) << 32) | regs.PC;
            _stepCounts.TryGetValue(key, out uint count);
            _stepCounts[key] = ++count;
            _stepWanted = count <= 16 || BitOperations.IsPow2(count);
            _stepAccessCount = 0;
            ReadStepRegisters(_stepBefore);
        }

        private void NoteStepAccess(uint address, int width, uint value, bool isWrite)
        {
            if (_stepWanted && _stepAccessCount < MostAccesses)
            {
                _stepAccesses[_stepAccessCount++] = (address, value, (byte)(isWrite ? width | 0x80 : width));
            }
        }

        // An instruction that was broken off by a page fault runs again from the start, so it must not have changed a register.
        private void EndRecordedStep()
        {
            if (InstructionAborted)
            {
                _stepWanted = false;
                WriteIfChanged();
                return;
            }

            FetchedInstruction instruction = regs.fetchedInstruction;
            if (!_stepWanted || instruction == null || _stepAccessCount == MostAccesses || instruction.StartAddress != _stepBefore[12])
            {
                _stepWanted = false;
                return;
            }

            int accesses = _stepAccessCount;
            _stepWanted = false;
            ReadStepRegisters(_stepAfter);
            if (_stepAfter[20] != _stepBefore[20] || _stepAfter[22] != _stepBefore[22])
            {
                return; // another domain or process: the bytes of the instruction cannot be read from here
            }

            _steps.Write(RecordedStepMark);
            for (int i = 0; i < RecordedRegisters; i++)
            {
                _steps.Write(_stepBefore[i]);
                _steps.Write(_stepAfter[i]);
            }

            _steps.Write((int)instruction.TotalLength);
            for (uint i = 0; i < instruction.TotalLength; i++)
            {
                _steps.Write((byte)FetchVirtualMemory(instruction.StartAddress + i));
            }

            _steps.Write(accesses);
            for (int i = 0; i < accesses; i++)
            {
                _steps.Write(_stepAccesses[i].Address);
                _steps.Write(_stepAccesses[i].Value);
                _steps.Write(_stepAccesses[i].Width);
            }

            _steps.Flush();
        }

        private void WriteIfChanged()
        {
            ReadStepRegisters(_stepAfter);
            int changed = 0;
            while (changed < RecordedRegisters && _stepAfter[changed] == _stepBefore[changed])
            {
                changed++;
            }

            if (changed == RecordedRegisters)
            {
                return;
            }

            _steps.Write(BrokenOffStepMark);
            for (int i = 0; i < RecordedRegisters; i++)
            {
                _steps.Write(_stepBefore[i]);
                _steps.Write(_stepAfter[i]);
            }

            _steps.Flush();
        }
    }
}
