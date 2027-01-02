//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Counts the clocks of a stream of instructions through the pipeline of the MC68040.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> M68040 User's Manual, sections 10.1 and 10.2 with figures 10-1 to 10-3 for the integer unit,
    /// and sections 9.1 and 10.7.3 for the floating point unit.</para>
    /// <para><b>The integer unit</b></para>
    /// An instruction goes through three stages, one clock after the other at best:
    ///  - calculate its address, for the clocks in the table,
    ///  - fetch its operand, one clock,
    ///  - execute: a lead time, in which it may just as well wait for the one before, and then its clocks.
    /// So an instruction that is long in the first stage hides behind one that is long in the last. An instruction with
    /// locked stages keeps the first stage when it has to wait longer than its lead time.
    /// <para><b>The clocks of an instruction</b> are those from the end of the one before to its own end, in the last
    /// stage. Waits for the bus are counted outside, and hold all stages.</para>
    /// <para><b>The floating point unit</b></para>
    /// It has three stages of its own, and works while the integer unit goes on:
    ///  - A new instruction waits until the conversion stage is free.
    ///  - One that needs the result of the last one waits until that is written. The manual says that instructions wait
    ///    for registers, not for how long; the end of the last stage is an ASSUMPTION.
    ///  - FBcc, FScc, FDBcc, FTRAPcc, FMOVEM, FSAVE and the control registers wait until the unit has nothing to do. The
    ///    manual says so for FMOVEM (section 10.7); for the others it is an ASSUMPTION, as they need its flags or state.
    /// The times are those for normal numbers, and for results in extended precision.
    /// </remarks>
    internal sealed class Mc68040Pipeline : Mc68KPipeline
    {
        private readonly Mc68040Clocks.Line[] _lines = Mc68040Clocks.Lines;

        // All times are clocks from the end of the last instruction in the last stage; those before it are negative.
        private int _calculateFree;
        private int _fetchFree;
        private int _convertFree;
        private int _floatExecuteFree;
        private int _normalizeFree;

        // The floating point register the last instruction writes, and when it is there.
        private int _floatResult = -1;
        private int _floatResultReady;

        // The last instruction was a MOVE16.
        private bool _isAfterMove16;

        /// <summary>
        /// Makes a pipeline that is full of instructions of one clock.
        /// </summary>
        public Mc68040Pipeline()
        {
            Clear();
        }

        /// <summary>
        /// Forgets what the last instructions left in the integer unit: after an exception nothing overlaps.
        /// </summary>
        public void Clear()
        {
            _calculateFree = -2;
            _fetchFree = -1;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            Clear();
            _convertFree = 0;
            _floatExecuteFree = 0;
            _normalizeFree = 0;
            _floatResult = -1;
            _floatResultReady = 0;
            _isAfterMove16 = false;
        }

        /// <inheritdoc/>
        public override int CountException(TrapVector vector)
        {
            int clocks = Mc68040Clocks.Exception(vector);
            _isAfterMove16 = false;
            Clear();
            MoveOn(clocks);
            Clear();
            return clocks;
        }

        /// <inheritdoc/>
        public override int Count(ref CpuState cpu, ushort opcode)
        {
            uint detail = cpu.InstructionDetail;
            Mc68040Clocks.Line line = _lines[opcode];
            bool hasFullFormat = (cpu.IndexWords & 0x01000100) != 0;
            if (line.Varies != Mc68030Clocks.Varies.No || hasFullFormat)
            {
                line = Mc68040Clocks.Find(opcode, cpu.IndexWords, detail, cpu.FlowChangeFlag != 0);
            }

            bool isMove16 = (opcode & 0xFFC0) == 0xF600;
            if (isMove16 && _isAfterMove16)
            {
                const int More = Mc68040Clocks.MoreForNextMove16;
                line = new Mc68040Clocks.Line(line.Calculate + More, line.Lead, line.Execute + More, line.IsLocked, line.Varies);
            }
            _isAfterMove16 = isMove16;

            int start = _calculateFree;
            // It cannot go to the second stage while the one before it waits there.
            int calculated = Math.Max(start + line.Calculate, _fetchFree);
            int ready = start + 2 + line.Lead;
            int execute = Math.Max(ready, 0);

            bool isFloatingPoint = (opcode & 0xFE00) == 0xF200;
            if (isFloatingPoint)
            {
                // A number is handed to the floating point unit in the last clock, and asked from it in the first.
                int floatReady = FloatReady(opcode, detail);
                execute = Math.Max(execute, IsArithmetic(opcode, detail) ? floatReady - line.Execute : floatReady);
            }

            if (line.IsLocked)
            {
                calculated += Math.Max(execute - ready, 0);
                _fetchFree = calculated + 1;
            }
            else
            {
                _fetchFree = Math.Max(execute, calculated + 1);
            }
            _calculateFree = calculated;

            int end = Math.Max(execute + line.Execute, 1);
            if (isFloatingPoint)
            {
                if (IsArithmetic(opcode, detail)) StartFloat(detail, end);
                else if (IsMoveOut(opcode, detail)) end = Math.Max(end, ConvertForMemory(detail, execute));
            }
            MoveOn(end);
            return end;
        }

        // Counts all times from the end of this instruction.
        private void MoveOn(int clocks)
        {
            _calculateFree -= clocks;
            _fetchFree -= clocks;
            // The floating point unit was free long ago: kept from running out of the range of an int.
            _convertFree = Math.Max(_convertFree - clocks, 0);
            _floatExecuteFree = Math.Max(_floatExecuteFree - clocks, 0);
            _normalizeFree = Math.Max(_normalizeFree - clocks, 0);
            _floatResultReady = Math.Max(_floatResultReady - clocks, 0);
        }

        private static bool IsArithmetic(ushort opcode, uint detail)
        {
            return (opcode & 0xFFC0) == 0xF200 && ((detail >> 13) & 7) is 0 or 2;
        }

        private static bool IsMoveOut(ushort opcode, uint detail)
        {
            return (opcode & 0xFFC0) == 0xF200 && ((detail >> 13) & 7) == 3;
        }

        // When the floating point unit can take an instruction.
        private int FloatReady(ushort opcode, uint detail)
        {
            bool isArithmetic = IsArithmetic(opcode, detail);
            if (!isArithmetic && !IsMoveOut(opcode, detail)) return Math.Max(_normalizeFree, _convertFree);

            int ready = _convertFree;
            if (_floatResult < 0) return ready;
            // Bits 9-7 are the register written, or read by FMOVE to memory. An arithmetic instruction reads it as well,
            // but FMOVE, FABS, FNEG and FSQRT only write it. Bits 12-10 are the other register of class 0.
            int first = (int)(detail >> 7) & 7;
            int second = (int)(detail >> 10) & 7;
            bool usesFirst = !isArithmetic || ReadsBoth(detail);
            bool usesSecond = isArithmetic && ((detail >> 13) & 7) == 0;
            bool isWaiting = (usesFirst && first == _floatResult) || (usesSecond && second == _floatResult);
            return isWaiting ? Math.Max(ready, _floatResultReady) : ready;
        }

        // Bits 6-0 of the second word. $40 and $44 are FSxxx and FDxxx, which round to single and double.
        private static uint Operation(uint detail)
        {
            uint operation = detail & 0x7F;
            return (operation & 0x40) != 0 ? operation & 0x3B : operation;
        }

        private static bool IsMove(uint operation) => operation is 0x00 or 0x18 or 0x1A;     // FMOVE, FABS, FNEG

        private static bool ReadsBoth(uint detail)
        {
            uint operation = Operation(detail);
            return !IsMove(operation) && operation is not (0x04 or 0x01 or 0x3A);            // FSQRT, FSSQRT, FTST
        }

        // FMOVE to memory: the conversion stage makes the number, and the integer unit waits for it (section 9.1). Gives
        // when it is there. An integer needs all three stages; the long lead time of its line has that.
        private int ConvertForMemory(uint detail, int begin)
        {
            bool isExtended = ((detail >> 10) & 7) is 2 or 3 or 7;
            _convertFree = begin + (isExtended ? 4 : 3);
            return _convertFree;
        }

        // Puts an arithmetic instruction in the stages of the floating point unit (section 10.7.3).
        private void StartFloat(uint detail, int start)
        {
            bool isFromMemory = ((detail >> 13) & 7) == 2;
            uint source = (detail >> 10) & 7;
            bool isExtended = isFromMemory && source is 2 or 3;
            bool isInteger = isFromMemory && source is 0 or 4 or 6;
            uint operation = Operation(detail);

            int begin = Math.Max(start, _convertFree);
            if (isInteger)
            {
                // A first pass turns the integer into a number: 1.5(11), 4.5 and 2 clocks. FMOVE is done with that.
                int converted = Math.Max(begin + 2, _floatExecuteFree) + 4;
                _floatExecuteFree = converted;
                _normalizeFree = Math.Max(converted, _normalizeFree) + 2;
                _convertFree = begin + 11;
                if (IsMove(operation))
                {
                    _floatResult = (int)(detail >> 7) & 7;
                    _floatResultReady = _normalizeFree;
                    return;
                }
                begin = _normalizeFree;
            }

            int more = isExtended ? 1 : 0;
            if (IsMove(operation))
            {
                _convertFree = begin + (isFromMemory ? 3 : 2) + more;
                _floatResultReady = _convertFree;
                _normalizeFree = Math.Max(_normalizeFree, _convertFree);
            }
            else
            {
                int clocks = operation switch
                {
                    0x04 or 0x01 => 103,                                     // FSQRT
                    0x20 or 0x24 => 38,                                      // FDIV 37.5, and FSGLDIV as it
                    0x23 or 0x27 => 5,                                       // FMUL, and FSGLMUL as it
                    _ => 3,                                                  // FADD, FSUB, FCMP, FTST
                };
                int first = Math.Max(begin + 2 + more, _floatExecuteFree);
                int executed = first + clocks;
                int last = Math.Max(executed, _normalizeFree);
                _convertFree = Math.Max(begin + 3 + more, first);
                _floatExecuteFree = last;
                _normalizeFree = last + 3;
                _floatResultReady = last + 2;
            }
            bool isCompare = operation is 0x38 or 0x3A;
            _floatResult = isCompare ? -1 : (int)(detail >> 7) & 7;
        }
    }
}
