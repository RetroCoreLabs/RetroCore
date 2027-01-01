//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Microcode.ND500UC.PrefetchBoard
{
    /// <summary>
    /// The commands of the microprogram to the prefetch (board 5018): start at an address, next step, end of the instruction.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// Guide ND-05.012.01, chapter 11 for the commands and chapter 4 for the OR-logic; the operation codes are in ND-05.009.4. The word
    /// that ends one instruction (JMPMAP PRF,EOP) also gives the next one to the sequencer.
    /// <para><b>The registers of the program</b></para>
    /// The context tables at 010362B to 010447B hold P, L, B, R, X#0-3, AM#0-3, AL#0-3 and S1 in that order. So I1 to I4 are X#0-3, A1 to A4
    /// are AM#0-3 and E1 to E4 are AL#0-3, as the guide has it in chapter 2: AM#0 and AL#0 together are D1.
    /// <para><b>Time</b></para>
    /// The hardware reads ahead. Here the code is read in the word that asks for it, and the operands in the step that brings them
    /// (<see cref="PrefetchConnection"/>).
    /// </remarks>
    public sealed partial class PrefetchControl
    {
        private readonly Registers _regs;
        private readonly CpuND500UC _engine;

        // The last instruction that went to the sequencer: where it ends, and its operation code.
        private uint _runningEnd = 0xFFFFFFFFu;
        private int _runningOpcode;
        private bool _jumpTaken;

        // P was somewhere else than after the instruction when PRF,START came.
        private bool _startedElsewhere;

        // PRF,START has read an operation code, and no JMPMAP has taken the instruction yet. PRF,EOP then takes this instruction and not the
        // one after it: a return does PRF,START in 002546B and JMPMAP PRF,EOP in 002221B, and the instruction at the return address must run.
        private bool _started;

        // The operands of a started instruction wait for the word that takes it.
        private bool _operandsWait;

        private bool _faulted;

        /// <summary>
        /// PRF,START or PRF,EOP has read an instruction. Without one a JMPMAP means nothing.
        /// </summary>
        public bool HasInstruction;

        /// <summary>
        /// The operation code: one byte, or two when the first is FC hexadecimal or more.
        /// </summary>
        public int Opcode;

        /// <summary>
        /// Address of the instruction.
        /// </summary>
        public uint InstructionStart;

        /// <summary>
        /// Address of the instruction before this one. At an illegal code it says which instruction went there.
        /// </summary>
        public uint PreviousInstructionStart;

        /// <summary>
        /// The address in the control store that the operation code gives to JMPMAP.
        /// </summary>
        public ushort MapEntry;

        /// <summary>
        /// The data type of the instruction for ORT, with the codes of TYP: 0 W, 1 F, 2 HW, 3 BY.
        /// </summary>
        public byte OrTyp;

        /// <summary>
        /// The instruction is an entry point.
        /// </summary>
        public bool IsEnterInstruction;

        /// <summary>
        /// Instructions that have ended.
        /// </summary>
        public long InstructionsCompleted;

        /// <summary>
        /// Words with PRF,EOP while the prefetch was empty, like 012020B in RETT.
        /// </summary>
        public long EopOnClearedPrefetch;

        /// <summary>
        /// Creates the prefetch.
        /// </summary>
        /// <param name="regs">
        /// The registers.
        /// </param>
        /// <param name="engine">
        /// The processor.
        /// </param>
        public PrefetchControl(Registers regs, CpuND500UC engine)
        {
            _regs = regs;
            _engine = engine;
            Board = new PrefetchConnection(regs, engine);
        }

        /// <summary>
        /// The operands of the instruction, and the steps.
        /// </summary>
        public PrefetchConnection Board { get; }

        /// <summary>
        /// The last PRF,EOP has ended an instruction. It does not when the prefetch is empty, or when the displacement of a jump is missing.
        /// </summary>
        internal bool InstructionEnded { get; private set; }

        /// <summary>
        /// The instruction that ended last was a jump that went somewhere.
        /// </summary>
        internal bool EndedWithJump { get; private set; }

        /// <summary>
        /// A page was missing when the instruction was read. A JMPMAP waits then.
        /// </summary>
        public bool DecodeFaulted => _faulted;

        /// <summary>
        /// COND,DATOP: the operand is in data memory.
        /// </summary>
        public bool OperandInMemory => Board.Active && Board.OperandInMemory;

        /// <summary>
        /// COND,CONOP: the operand is a constant.
        /// </summary>
        public bool OperandIsConstant => Board.Active && Board.OperandIsConstant;

        /// <summary>
        /// PRF,CLEAR: the prefetch is empty.
        /// </summary>
        public void Clear()
        {
            Board.Cleared();
            _operandsWait = false;
            HasInstruction = false;
        }

        /// <summary>
        /// PRF,START: reads the operation code at the address in DP.
        /// </summary>
        /// <param name="csAddress">
        /// The microword, for messages.
        /// </param>
        public void Start(int csAddress)
        {
            _startedElsewhere |= _regs.P != _runningEnd;
            _regs.StartProgramCounter(_regs.Dp);
            if (ReadOperationCode(_regs.Dp, csAddress))
            {
                _operandsWait = true;
            }

            _started = true;
        }

        /// <summary>
        /// The sequencer took the entry address of the instruction, which runs now.
        /// </summary>
        public void MarkDispatched()
        {
            _started = false;
            if (HasInstruction)
            {
                _runningEnd = Board.End;
                _runningOpcode = Opcode;
                _jumpTaken = false;
                _startedElsewhere = false;
            }
        }

        /// <summary>
        /// PRF,EOP: the end of the instruction. The next one is read, or the one that PRF,START has read is taken.
        /// </summary>
        /// <param name="csAddress">
        /// The microword, for messages.
        /// </param>
        public void EndOfOperation(int csAddress)
        {
            InstructionEnded = false;

            // 012020B in RETT is between the PRF,CLEAR in 012012B and the PRF,START in 012023B. There is nothing to end.
            if (!HasInstruction && !_started)
            {
                EopOnClearedPrefetch++;
                return;
            }

            RequireInstruction(csAddress);
            if (_started)
            {
                TakeStarted(true);
                _started = false;
                EndInstruction();
                return;
            }

            if (Board.JumpWanted)
            {
                throw new InvalidOperationException(
                    $"PRF,EOP at CS {Convert.ToString(csAddress, 8)}B before the jump of operation code {Convert.ToString(Opcode, 8)}B");
            }

            // After a fault there is no next address. The trap routine starts the prefetch again.
            if (!Board.Active)
            {
                throw NotBuilt.At("PRF,EOP at CS ", csAddress, " after an instruction that could not be read");
            }

            bool keepsP = InstructionFormat.Find(InstructionFormat.OperationCode(_runningOpcode)).KeepsProgramCounter;
            uint next = Board.Next;
            EndInstruction();
            if (!keepsP)
            {
                _regs.ClockProgramCounter(next);
            }

            // The prefetch reads the operation code and goes straight on with the operands. Each byte is read once.
            BeginInstruction(next, csAddress);
            bool taken = Board.Take(next);
            if (TakeOperationCode((uint)Board.CodeBytes, Board.CodeIsRead))
            {
                FinishTake(taken);
            }
        }

        /// <summary>
        /// PRF,CEOPT and PRF,CEOPF: the end of a jump, taken or not. In an entry point they choose the arguments of the call, and there is no jump.
        /// </summary>
        /// <param name="conditionValue">
        /// The condition.
        /// </param>
        /// <param name="branchIfTrue">
        /// <c>true</c> for PRF,CEOPT.
        /// </param>
        /// <param name="csAddress">
        /// The microword, for messages.
        /// </param>
        public void ConditionalEndOfOperation(bool conditionValue, bool branchIfTrue, int csAddress)
        {
            RequireOperands(csAddress);
            bool taken = conditionValue == branchIfTrue;
            _jumpTaken = taken && InstructionFormat.Find(InstructionFormat.OperationCode(_runningOpcode)).DisplacementBytes != 0;
            Board.EndWithBranch(taken);
            _regs.NpcLatch = Board.Next;
            if (Board.LoopEnded)
            {
                // The prefetch clocks P itself for a loop (PCC, 5104 sheet 5). The microprogram shows it: a loop reads the next P before any
                // PRF,EOP (002253B, 002255B) and its last word leaves saved P alone (bit 142 in 002325B), where 000266B, the last
                // word of the other jumps, does not. The trap routine takes saved P for each store of the index (011107B), and the
                // first one of LOOP:D comes before the PRF,WFIN (002251B). So it is not the PRF,WFIN that moves P.
                _regs.ClockProgramCounter(Board.Next);
            }
        }

        /// <summary>
        /// PRF,PCONT: the next step of the instruction, or the first one of an instruction that PRF,START has read.
        /// </summary>
        /// <param name="ea1Inhibited">
        /// The word has EA1INH.
        /// </param>
        public void NextStep(bool ea1Inhibited)
        {
            if (!HasInstruction)
            {
                return;
            }

            if (_started)
            {
                TakeStarted(false);
                _started = !Board.Active;
            }
            else if (Board.Active)
            {
                StepOnBoard(ea1Inhibited, false);
            }
        }

        /// <summary>
        /// PRF,FADC: the next argument of a call, or the next coefficient of a polynomial. Another one follows.
        /// </summary>
        /// <param name="ea1Inhibited">
        /// The word has EA1INH.
        /// </param>
        /// <param name="csAddress">
        /// The microword, for messages.
        /// </param>
        public void NextArgument(bool ea1Inhibited, int csAddress)
        {
            RequireOperands(csAddress);
            StepOnBoard(ea1Inhibited, true);
        }

        /// <summary>
        /// The clock of P in a word with PRF,EOP that a trap has stopped. The trap stops the results of the word, but P stops only for a trap that can
        /// be switched off, for a data fault on a write (PCINH, gate 12G, 5109 sheet 5), and for the conditions that stop the prefetch at once
        /// (<see cref="TrapBoard"/>). For the others P moves on, if the prefetch
        /// has the next instruction, and the trap routine finds this one in saved P (011047B, 011072B).
        /// </summary>
        /// <param name="holdSavedP">
        /// Bit 142 of the stopped word.
        /// </param>
        internal void ClockStoppedEndOfOperation(bool holdSavedP)
        {
            if ((!HasInstruction && !_started) || _faulted || Board.JumpWanted)
            {
                return;
            }

            _regs.HoldSavedP = holdSavedP;
            _regs.ClockProgramCounter(_started ? InstructionStart : Board.Next);
        }

        /// <summary>
        /// Stops when the prefetch has no instruction with its operands.
        /// </summary>
        /// <param name="csAddress">
        /// The microword that asks.
        /// </param>
        internal void RequireOperands(int csAddress)
        {
            if (!Board.Active)
            {
                throw NotBuilt.At("CS ", csAddress, " uses the instruction in the prefetch, and there is none");
            }
        }

        private void StepOnBoard(bool ea1Inhibited, bool anotherFollows)
        {
            Board.NextStep(ea1Inhibited, anotherFollows);
            _regs.NpcLatch = Board.Next;
        }

        // The instruction that runs has ended.
        private void EndInstruction()
        {
            // One whose last word met a data fault has not ended: the trap comes in the next word, and the microprogram starts the instruction again.
            if ((_regs.S2 & (uint)S2TrapStatus.DataFailure) == 0)
            {
                InstructionsCompleted++;
            }

            InstructionFormat format = InstructionFormat.Find(InstructionFormat.OperationCode(_runningOpcode));

            // JUMPG with an index outside its descriptor, and IF K RET without K, go on after the instruction. A jump to that same address is a jump all the same
            // (DESMODUR, TRAP-3: a RET to the next instruction has the branch trap).
            EndedWithJump = _jumpTaken || format.JumpsAlone || (format.JumpsByMicroprogram && _startedElsewhere);
            InstructionEnded = true;
        }

        // Reads the operation code at an address, for PRF,START: the operands are taken by a later word. False when the page is missing.
        private bool ReadOperationCode(uint address, int csAddress)
        {
            BeginInstruction(address, csAddress);
            bool read = Board.StartCode(address);
            return TakeOperationCode((uint)Board.CodeBytes, read);
        }

        // An instruction begins at an address: the prefetch lets go of the one before.
        private void BeginInstruction(uint address, int csAddress)
        {
            if (_engine.Memory == null)
            {
                throw NotBuilt.At("Prefetch at CS ", csAddress, ": no IMicroMemory attached (program memory required)");
            }

            PreviousInstructionStart = InstructionStart;
            InstructionStart = address;
            NoteInstruction(address);

            // AD,PC moves this to P: the address after what the prefetch has used. AD,NPC writes it too (010460B, 010461B).
            _regs.NpcLatch = address;
            _operandsWait = false;
            HasInstruction = true;
            Board.Release();
        }

        // The operation code has come from memory: one byte, or two with the first in the upper byte. False when the page is missing; the
        // code is then what was read before the fault.
        private bool TakeOperationCode(uint code, bool read)
        {
            bool twoBytes = code > 0xFF;
            _faulted = !read;
            Opcode = (int)code;

            // EP, bits 0 to 10 of the prefetch status (NEC-01, 3.17.1): the operation code, complemented. Bit 10 is on for a code of two bytes, which has ten
            // bits here. D SFILL takes its register from it: 004266B to 004271B jump by 3 AND NOT PSTAT. The other fields of the register are not
            // modelled, as no word is known to read them.
            _regs.Pstat = (_regs.Pstat & ~0x7FFu)
                | (twoBytes ? (~code & 0x3FF) | (1u << 10) : ~code & 0x0FF);

            if (_faulted)
            {
                IsEnterInstruction = false;
                return false;
            }

            NoteOperationCode(InstructionStart);
            ref readonly MapRow row = ref DispatchMap500.Lookup(Opcode);
            MapEntry = row.Entry;
            OrTyp = row.Typ;
            IsEnterInstruction = (row.Flags & RowFlags.IsEnter) != 0;
            return true;
        }

        // The first PRF,PCONT or PRF,EOP after PRF,START takes the instruction, and the prefetch gets its operands then. So a data page
        // that is missing is met in that word and not before it: with PRF,EOP it has clocked P, and the microprogram starts the
        // new instruction again at P (011112B). A return (002546B, 002221B) has changed B and L by then and must not run again.
        private void TakeStarted(bool clock)
        {
            _regs.TakeStartedInstruction(clock);
            if (_operandsWait)
            {
                _operandsWait = false;
                TakeInstruction();
            }
        }

        // The prefetch goes on with the instruction whose operation code is read.
        private void TakeInstruction()
        {
            FinishTake(Board.Take(InstructionStart));
        }

        // The prefetch has taken the instruction with its first operand, or met a page fault on the way.
        private void FinishTake(bool taken)
        {
            _faulted = !taken;
            if (_faulted)
            {
                _engine.Trap.InstructionBegins(InstructionStart);
                IsEnterInstruction = false;
                return;
            }

            if (Board.StartsWithRegister)
            {
                MapEntry = DispatchMap500.EntryForRegister(Opcode, in DispatchMap500.Lookup(Opcode));
            }

            _regs.NpcLatch = Board.Next;
        }

        private void RequireInstruction(int csAddress)
        {
            if (!HasInstruction)
            {
                throw NotBuilt.At("Prefetch used at CS ", csAddress, " before PRF,START decoded an instruction");
            }
        }
    }
}
