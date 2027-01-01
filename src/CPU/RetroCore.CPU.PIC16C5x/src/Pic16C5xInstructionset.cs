//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// The 33 instructions of the family (DS30453D, Table 10-2, page 50, and pages 51 to 60). The NMOS parts have
    /// 29 of them (1983 data manual, page 48; DS33013A, pages 4-39 and 4-40).
    /// </summary>
    public class Pic16C5xInstructionset : IInstructionset
    {
        private const int WordCount = 4096;
        private const int FileMask = 0x1F;
        private const int ToFile = 0x20;
        private const int LiteralMask = 0xFF;
        private const int LongLiteralMask = 0x1FF;

        private const InstructionFlags Alu = InstructionFlags.AffectsFlags;
        private const InstructionFlags Skip = InstructionFlags.IsConditionalBranch;

        private readonly Pic16C5xCpu _cpu;
        private readonly Pic16C5xRegisters _regs;
        private readonly Pic16C5xInstruction[] _instructions;
        private readonly Pic16C5xInstruction _unlisted;

        // The instruction of each of the 4096 words.
        private readonly Pic16C5xInstruction[] _byWord = new Pic16C5xInstruction[WordCount];

        /// <summary>
        /// Makes the instructions of a CPU.
        /// </summary>
        /// <param name="cpu">
        /// The CPU.
        /// </param>
        /// <param name="regs">
        /// Its registers.
        /// </param>
        public Pic16C5xInstructionset(Pic16C5xCpu cpu, Pic16C5xRegisters regs)
        {
            _cpu = cpu;
            _regs = regs;
            _instructions = new Pic16C5xInstruction[]
            {
                new Pic16C5xInstruction("ADDWF", "0001 11df ffff", 1, OpADDWF, Alu),
                new Pic16C5xInstruction("ANDWF", "0001 01df ffff", 1, OpANDWF, Alu),
                new Pic16C5xInstruction("CLRF", "0000 011f ffff", 1, OpCLRF, Alu),
                new Pic16C5xInstruction("CLRW", "0000 0100 0000", 1, OpCLRW, Alu),
                new Pic16C5xInstruction("COMF", "0010 01df ffff", 1, OpCOMF, Alu),
                new Pic16C5xInstruction("DECF", "0000 11df ffff", 1, OpDECF, Alu),
                new Pic16C5xInstruction("DECFSZ", "0010 11df ffff", 1, OpDECFSZ, Skip),
                new Pic16C5xInstruction("INCF", "0010 10df ffff", 1, OpINCF, Alu),
                new Pic16C5xInstruction("INCFSZ", "0011 11df ffff", 1, OpINCFSZ, Skip),
                new Pic16C5xInstruction("IORWF", "0001 00df ffff", 1, OpIORWF, Alu),
                new Pic16C5xInstruction("MOVF", "0010 00df ffff", 1, OpMOVF, Alu),
                new Pic16C5xInstruction("MOVWF", "0000 001f ffff", 1, OpMOVWF),
                new Pic16C5xInstruction("NOP", "0000 0000 0000", 1, OpNOP),
                new Pic16C5xInstruction("RLF", "0011 01df ffff", 1, OpRLF, Alu),
                new Pic16C5xInstruction("RRF", "0011 00df ffff", 1, OpRRF, Alu),
                new Pic16C5xInstruction("SUBWF", "0000 10df ffff", 1, OpSUBWF, Alu),
                new Pic16C5xInstruction("SWAPF", "0011 10df ffff", 1, OpSWAPF),
                new Pic16C5xInstruction("XORWF", "0001 10df ffff", 1, OpXORWF, Alu),

                new Pic16C5xInstruction("BCF", "0100 bbbf ffff", 1, OpBCF),
                new Pic16C5xInstruction("BSF", "0101 bbbf ffff", 1, OpBSF),
                new Pic16C5xInstruction("BTFSC", "0110 bbbf ffff", 1, OpBTFSC, Skip),
                new Pic16C5xInstruction("BTFSS", "0111 bbbf ffff", 1, OpBTFSS, Skip),

                new Pic16C5xInstruction("ANDLW", "1110 kkkk kkkk", 1, OpANDLW, Alu | InstructionFlags.UsesImmediate),
                new Pic16C5xInstruction("CALL", "1001 kkkk kkkk", 2, OpCALL,
                    InstructionFlags.IsCallInstruction | InstructionFlags.IsStackInstruction | InstructionFlags.UsesImmediate),
                new Pic16C5xInstruction("CLRWDT", "0000 0000 0100", 1, OpCLRWDT),
                new Pic16C5xInstruction("GOTO", "101k kkkk kkkk", 2, OpGOTO,
                    InstructionFlags.IsControlInstruction | InstructionFlags.UsesImmediate),
                new Pic16C5xInstruction("IORLW", "1101 kkkk kkkk", 1, OpIORLW, Alu | InstructionFlags.UsesImmediate),
                new Pic16C5xInstruction("MOVLW", "1100 kkkk kkkk", 1, OpMOVLW, InstructionFlags.UsesImmediate),
                new Pic16C5xInstruction("OPTION", "0000 0000 0010", 1, OpOPTION),
                new Pic16C5xInstruction("RETLW", "1000 kkkk kkkk", 2, OpRETLW,
                    InstructionFlags.IsReturnInstruction | InstructionFlags.IsStackInstruction | InstructionFlags.UsesImmediate),
                new Pic16C5xInstruction("SLEEP", "0000 0000 0011", 1, OpSLEEP),
                // "0000 0000 0fff" with f = 5, 6 or 7; the other values are other instructions or none.
                new Pic16C5xInstruction("TRIS", "0000 0000 01ff", 1, OpTRIS),
                new Pic16C5xInstruction("XORLW", "1111 kkkk kkkk", 1, OpXORLW, Alu | InstructionFlags.UsesImmediate),
            };
            _unlisted = new Pic16C5xInstruction("DW", "0000 0000 0001", 1, OpUnlisted);

            for (uint word = 0; word < WordCount; word++) _byWord[word] = Find(word);
        }

        /// <inheritdoc/>
        public int InstructionCount => _instructions.Length;

        /// <summary>
        /// Gives the instruction of a word.
        /// </summary>
        /// <param name="word">
        /// The 12-bit word.
        /// </param>
        /// <returns>
        /// The instruction, or null when the data sheets list none for it.
        /// </returns>
        public Pic16C5xInstruction? Lookup(ushort word)
        {
            Pic16C5xInstruction found = Decode((ushort)(word & (WordCount - 1)));
            return ReferenceEquals(found, _unlisted) ? null : found;
        }

        /// <summary>
        /// Gives the instruction of one of the words 000h to 0FFh. <see cref="Lookup"/> takes every word.
        /// </summary>
        /// <param name="opcode">
        /// The word.
        /// </param>
        /// <returns>
        /// The instruction, or null when the data sheets list none for it.
        /// </returns>
        public InstructionBase? LookupInstruction(byte opcode) => Lookup(opcode);

        /// <inheritdoc/>
        public IReadOnlyList<string> DumpOpCodes()
        {
            List<string> lines = new List<string>(_instructions.Length);
            for (int i = 0; i < _instructions.Length; i++)
            {
                Pic16C5xInstruction instruction = _instructions[i];
                lines.Add($"{instruction.Pattern}  {instruction.OpCodeName,-6}  cycles={instruction.Cycles}  flags={instruction.Flags}");
            }
            return lines;
        }

        /// <summary>
        /// Gives what runs for a word.
        /// </summary>
        /// <param name="word">
        /// The 12-bit word.
        /// </param>
        /// <returns>
        /// The instruction; for a word without one, an instruction that does nothing.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Pic16C5xInstruction Decode(ushort word) => _byWord[word];

        private Pic16C5xInstruction Find(uint word)
        {
            for (int i = 0; i < _instructions.Length; i++)
            {
                // CLRWDT stands before TRIS in the table, so 004h is not taken for TRIS.
                if (_instructions[i].Matches(word)) return _instructions[i];
            }
            return _unlisted;
        }

        // ── Parts that several instructions share ────────────────────────────

        // The register the instruction names.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int File() => _cpu.FindFile(_regs.State.Opcode & FileMask);

        // The bit the instruction names.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int Bit() => 1 << ((_regs.State.Opcode >> 5) & 7);

        // Puts the result of an instruction that sets flags in the register or, with d = 0, in W.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void StoreFlagResult(int file, byte result)
        {
            if ((_regs.State.Opcode & ToFile) != 0) _cpu.WriteFileOfFlagInstruction(file, result);
            else _regs.State.W = result;
        }

        // The same for an instruction that sets no flags.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void StoreResult(int file, byte result)
        {
            if ((_regs.State.Opcode & ToFile) != 0) _cpu.WriteFile(file, result);
            else _regs.State.W = result;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetZero(byte result)
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            s.STATUS = result == 0 ? s.STATUS | StatusBits.Z : s.STATUS & ~StatusBits.Z;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetCarry(bool carry)
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            s.STATUS = carry ? s.STATUS | StatusBits.C : s.STATUS & ~StatusBits.C;
        }

        // f + other + carry. SUBWF is an addition too: "f + W inverted + 1" (1983 data manual, page 48), which is
        // why its carries mean "no borrow".
        private void AddToFile(byte other, int carry)
        {
            int file = File();
            byte value = _cpu.ReadFile(file);
            int sum = value + other + carry;
            int lowSum = (value & 0x0F) + (other & 0x0F) + carry;
            byte result = (byte)sum;
            StoreFlagResult(file, result);
            SetZero(result);
            SetCarry(sum > 0xFF);
            ref CpuStatePic16C5x s = ref _regs.State;
            s.STATUS = lowSum > 0x0F ? s.STATUS | StatusBits.DC : s.STATUS & ~StatusBits.DC;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void StoreAndSetZero(int file, byte result)
        {
            StoreFlagResult(file, result);
            SetZero(result);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetWAndZero(int result)
        {
            _regs.State.W = (byte)result;
            SetZero((byte)result);
        }

        // The instruction after this one is fetched, but a NOP runs in its place.
        private void SkipNext()
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            s.PC = (ushort)((s.PC + 1) & _cpu.Profile.ProgramMask);
            _cpu.TakeSecondCycle();
        }

        // OPTION, SLEEP, CLRWDT and TRIS are not in the instruction lists of the NMOS parts. What these words do
        // there is not documented; here they do nothing.
        private bool IsMissingOnNmos()
        {
            if (!_cpu.Profile.IsNmos) return false;
            _cpu.LogNoEffect("the NMOS parts do not have this instruction");
            return true;
        }

        // ── Byte-oriented instructions ───────────────────────────────────────

        private void OpADDWF() => AddToFile(_regs.State.W, 0);

        private void OpSUBWF() => AddToFile((byte)~_regs.State.W, 1);

        private void OpANDWF()
        {
            int file = File();
            StoreAndSetZero(file, (byte)(_cpu.ReadFile(file) & _regs.State.W));
        }

        private void OpIORWF()
        {
            int file = File();
            StoreAndSetZero(file, (byte)(_cpu.ReadFile(file) | _regs.State.W));
        }

        private void OpXORWF()
        {
            int file = File();
            StoreAndSetZero(file, (byte)(_cpu.ReadFile(file) ^ _regs.State.W));
        }

        private void OpCOMF()
        {
            int file = File();
            StoreAndSetZero(file, (byte)~_cpu.ReadFile(file));
        }

        private void OpDECF()
        {
            int file = File();
            StoreAndSetZero(file, (byte)(_cpu.ReadFile(file) - 1));
        }

        private void OpINCF()
        {
            int file = File();
            StoreAndSetZero(file, (byte)(_cpu.ReadFile(file) + 1));
        }

        private void OpMOVF()
        {
            int file = File();
            StoreAndSetZero(file, _cpu.ReadFile(file));
        }

        // Writes without a read, which matters for a port.
        private void OpCLRF()
        {
            _cpu.WriteFileOfFlagInstruction(File(), 0);
            SetZero(0);
        }

        private void OpCLRW() => SetWAndZero(0);

        private void OpMOVWF() => _cpu.WriteFile(File(), _regs.State.W);

        private static void OpNOP()
        {
        }

        private void OpDECFSZ()
        {
            int file = File();
            byte result = (byte)(_cpu.ReadFile(file) - 1);
            StoreResult(file, result);
            if (result == 0) SkipNext();
        }

        private void OpINCFSZ()
        {
            int file = File();
            byte result = (byte)(_cpu.ReadFile(file) + 1);
            StoreResult(file, result);
            if (result == 0) SkipNext();
        }

        private void OpRLF()
        {
            int file = File();
            byte value = _cpu.ReadFile(file);
            int carryIn = (int)(_regs.State.STATUS & StatusBits.C);
            StoreFlagResult(file, (byte)((value << 1) | carryIn));
            SetCarry((value & 0x80) != 0);
        }

        private void OpRRF()
        {
            int file = File();
            byte value = _cpu.ReadFile(file);
            int carryIn = (int)(_regs.State.STATUS & StatusBits.C);
            StoreFlagResult(file, (byte)((value >> 1) | (carryIn << 7)));
            SetCarry((value & 0x01) != 0);
        }

        private void OpSWAPF()
        {
            int file = File();
            byte value = _cpu.ReadFile(file);
            StoreResult(file, (byte)((value << 4) | (value >> 4)));
        }

        // ── Bit-oriented instructions ────────────────────────────────────────

        // BCF and BSF read the whole register and write it back. On a port that reads the pins, so an input pin
        // that is low leaves a 0 in its latch (DS30453D, 7.6.1, page 36; DS33013A, page 4-42).
        private void OpBCF()
        {
            int file = File();
            _cpu.WriteFile(file, (byte)(_cpu.ReadFile(file) & ~Bit()));
        }

        private void OpBSF()
        {
            int file = File();
            _cpu.WriteFile(file, (byte)(_cpu.ReadFile(file) | Bit()));
        }

        private void OpBTFSC()
        {
            if ((_cpu.ReadFile(File()) & Bit()) == 0) SkipNext();
        }

        private void OpBTFSS()
        {
            if ((_cpu.ReadFile(File()) & Bit()) != 0) SkipNext();
        }

        // ── Literal and control instructions ─────────────────────────────────

        private void OpMOVLW() => _regs.State.W = (byte)_regs.State.Opcode;

        private void OpANDLW() => SetWAndZero(_regs.State.W & _regs.State.Opcode & LiteralMask);

        private void OpIORLW() => SetWAndZero(_regs.State.W | (_regs.State.Opcode & LiteralMask));

        private void OpXORLW() => SetWAndZero(_regs.State.W ^ (_regs.State.Opcode & LiteralMask));

        // The page comes from STATUS (DS30453D, page 55).
        private void OpGOTO() => _cpu.JumpInPage(_regs.State.Opcode & LongLiteralMask);

        // Level 1 moves to level 2 and the return address goes to level 1; bit 8 of the address becomes 0, so a
        // subroutine starts in the first half of a page (DS30453D, 6.5 and 6.6, pages 31 and 32).
        private void OpCALL()
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            uint returnAddress = s.PC;
            s.StackLevel2 = s.StackLevel1;
            s.StackLevel1 = s.PC;
            _cpu.JumpInPage(s.Opcode & LiteralMask);
            if (_cpu.CallStack != null) _cpu.CallStack.OnCall((returnAddress - 1) & _cpu.Profile.ProgramMask, s.PC, returnAddress);
        }

        // Level 2 is copied to level 1 and keeps its value, so more returns than calls go on giving the address
        // from level 2 (DS30453D, 6.6, page 32).
        private void OpRETLW()
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            s.W = (byte)s.Opcode;
            s.PC = (ushort)(s.StackLevel1 & _cpu.Profile.ProgramMask);
            s.StackLevel1 = s.StackLevel2;
            if (_cpu.CallStack != null) _cpu.CallStack.OnReturn(s.PC);
        }

        private void OpOPTION()
        {
            if (IsMissingOnNmos()) return;
            _regs.State.OPTION = (OptionBits)_regs.State.W & OptionBits.Defined;
        }

        private void OpCLRWDT()
        {
            if (IsMissingOnNmos()) return;
            _cpu.ClearWatchdog();
            _regs.State.STATUS |= StatusBits.TO | StatusBits.PD;
        }

        private void OpSLEEP()
        {
            if (IsMissingOnNmos()) return;
            _cpu.ClearWatchdog();
            ref CpuStatePic16C5x s = ref _regs.State;
            s.STATUS = (s.STATUS | StatusBits.TO) & ~StatusBits.PD;
            s.stopMode = StopMode.WAIT;
        }

        private void OpTRIS()
        {
            if (IsMissingOnNmos()) return;
            Pic16C5xPort port = (Pic16C5xPort)((_regs.State.Opcode & 7) - 5);
            if ((int)port >= _cpu.Profile.PortCount)
            {
                _cpu.LogNoEffect("the device has no port C");
                return;
            }
            _cpu.SetTris(port, _regs.State.W);
        }

        // What such a word does is not documented; here it takes one cycle and does nothing.
        private void OpUnlisted() => _cpu.LogNoEffect("the data sheets list no instruction for it");
    }
}
