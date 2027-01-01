//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Microcode.ND500UC.PrefetchBoard
{
    /// <summary>Where the prefetch is in the stream of instructions.</summary>
    public enum PrefetchState : byte
    {
        /// <summary>Cleared: nothing is fetched until PRF,START.</summary>
        Cleared = 0,

        /// <summary>The next instruction is wanted but its first step is not finished.</summary>
        Fetching = 1,

        /// <summary>The first step is finished; no microword has taken the instruction yet.</summary>
        Ready = 2,

        /// <summary>The microprogram of the instruction runs.</summary>
        Executing = 3,
    }

    /// <summary>
    /// The prefetch: takes instructions from program memory and gives the microprogram one step at a
    /// time, as the PRF field of the microword asks.
    /// </summary>
    /// <remarks>
    /// <para>The commands are those of ND-05.012.01. What each does here comes from how the
    /// microcode uses it:</para>
    /// <list type="bullet">
    /// <item><description>PRF,EOP ends the instruction. The map jump in the same word needs the next one,
    /// so its first step is done before the word ends.</description></item>
    /// <item><description>PRF,PCONT goes to the next step. With a map jump (002347B) there is no step to go to: the
    /// word takes the instruction that PRF,START asked for.</description></item>
    /// <item><description>The displacement of a jump is read in the last step, before PRF,CEOPT or PRF,CEOPF.</description></item>
    /// <item><description>PRF,CEOPT and PRF,CEOPF take the branch or not and start on the next instruction at once. The word
    /// after an IF has PRF,EOP (000266B), and the loops read the new P without any EOP (002253B,
    /// 002255B).</description></item>
    /// <item><description>In an entry point PRF,CEOPF does not jump: it sends the prefetch to the arguments of the call, at the
    /// address in DP.</description></item>
    /// <item><description>PRF,START fetches from an address, but P changes first in a word that waits for the
    /// instruction. That is why the words that hold saved P (bit 142) are the map jumps after a START
    /// (002325B, 002347B, 002450B, 002666B) and not the START words.</description></item>
    /// </list>
    /// <para>A method that returns false met a memory fault. Nothing is lost: <see cref="Run"/>
    /// goes on with the same step.</para>
    /// </remarks>
    public sealed class PrefetchUnit
    {
        private readonly IOperandPorts _ports;
        private bool _codeTaken;

        // P has the address of the instruction that is wanted; its code may still be missing.
        private bool _programCounterClocked;
        private int _step;                              // of the instruction, from 0
        private bool _operandRunning;
        private bool _displacementTaken;
        private uint _displacement;
        private bool _keepSaved;
        private uint _at;
        private bool _anotherFollows;

        /// <summary>Creates the unit.</summary>
        /// <param name="ports">Memory and registers.</param>
        public PrefetchUnit(IOperandPorts ports)
        {
            _ports = ports;
            Operand = new OperandUnit(ports);
        }

        /// <summary>Next P, P and saved P.</summary>
        public ProgramCounters Counters { get; } = new ProgramCounters();

        /// <summary>The operand of the current step.</summary>
        public OperandUnit Operand { get; }

        /// <summary>Where the prefetch is.</summary>
        public PrefetchState State { get; private set; }

        /// <summary>The 11-bit operation code (EP of PSTAT, not complemented).</summary>
        public int OperationCode { get; private set; }

        /// <summary>
        /// The bytes of the operation code as they came from memory: one byte, or two with the first in the upper byte. After a page fault in
        /// the code, what was read before it.
        /// </summary>
        public int CodeBytes { get; private set; }

        /// <summary>
        /// The operation code is read whole.
        /// </summary>
        public bool CodeIsRead { get; private set; }

        /// <summary>The direct address of a call or an entry point: the displacement register.</summary>
        public uint DirectAddress { get; private set; }

        /// <summary>The address after the displacement of a jump. For GO next P is the target by then.</summary>
        public uint AfterDisplacement { get; private set; }

        /// <summary>The format of the instruction.</summary>
        public InstructionFormat Format { get; private set; } = InstructionFormat.Find(0);

        /// <summary>Register number 0 to 3 from the code.</summary>
        public int Register => OperationCode & 3;

        /// <summary>
        /// True when this step has a general operand; false in an instruction without one.
        /// </summary>
        public bool HasOperand { get; private set; }

        /// <summary>The step this is.</summary>
        public PrefetchStep Step => Format.Steps[_step];

        /// <summary>
        /// The step goes on with the operand of the step before: the least significant half of a double, the
        /// second of BI store, or a step that only takes a result.
        /// </summary>
        public bool SecondStep => HasOperand && !Step.BringsOperand;

        /// <summary>
        /// The bit IDSW of a step: while it is on, a memory request of the microprogram without ORMEM goes to the domain that the prefix of the
        /// operand says (5018 sheet 5, gates 10A).
        /// </summary>
        /// <param name="stepEnds">
        /// The word that makes the request has PRF,PCONT or PRF,EOP. The clock that takes the prefetch to its next step changes the bit, and it
        /// comes before the request.
        /// </param>
        /// <returns>
        /// True when the request follows the prefix.
        /// </returns>
        /// <remarks>
        /// <para>The bit is in the control memory of the prefetch, bit 43, which has not been read out. INFERRED from what the instructions
        /// have to do. Off in the step that brings the operand: there the descriptor words read the address of the array, which is in the
        /// current domain (ND-05.009.4, 8.14), and the prefix is not kept before that step ends (flip-flop 12A). On in the steps after it. Off in
        /// a step without an operand, where the microprogram uses the heap (GETB) or the table of the process. The step without an
        /// operand after a string is the one where the string is read or written, so there it is on (14.1).</para>
        /// <para>Only for instructions with one operand. With two it is not known which prefix 12A keeps.</para>
        /// </remarks>
        public bool RequestsFollowPrefix(bool stepEnds)
        {
            if (!HasOperand || Format.Operands.Length != 1)
            {
                return false;
            }

            int step = stepEnds && _step + 1 < Format.Steps.Length ? _step + 1 : _step;
            if (Format.Steps[step].Empty)
            {
                return Format.Operands[0].ImplicitDescriptor;
            }

            return stepEnds || !Format.Steps[step].BringsOperand;
        }

        /// <summary>PRF,CLEAR: forgets the instruction and anything half fetched.</summary>
        public void Clear()
        {
            State = PrefetchState.Cleared;
            _codeTaken = false;
            CodeIsRead = false;
            CodeBytes = 0;
            _programCounterClocked = false;
            _operandRunning = false;
            _displacementTaken = false;
            _anotherFollows = false;
            HasOperand = false;
            _step = 0;
        }

        /// <summary>PRF,START: the next instruction is at an address.</summary>
        /// <param name="address">The sum of the address unit.</param>
        public void Start(uint address)
        {
            Clear();
            Counters.LoadNext(address);
            State = PrefetchState.Fetching;
        }

        /// <summary>
        /// The prefetch was started at an address and has read the operation code there, and the instruction is not taken yet.
        /// </summary>
        /// <param name="address">
        /// The address of the instruction.
        /// </param>
        /// <returns>
        /// True when the code at that address waits to be taken.
        /// </returns>
        public bool HoldsCodeAt(uint address)
        {
            return State == PrefetchState.Fetching && CodeIsRead && !_codeTaken && Counters.Next == address;
        }

        /// <summary>
        /// A word with a map jump (PRF,EOP, or PRF,PCONT after a START): ends the running
        /// instruction, if there is one, and takes the next.
        /// </summary>
        /// <param name="keepSaved">Microword bit 142.</param>
        /// <returns>False on a memory fault.</returns>
        public bool TakeNext(bool keepSaved)
        {
            if (State == PrefetchState.Executing)
            {
                EndInstruction();
            }

            _keepSaved = keepSaved;
            if (!Run())
            {
                return false;
            }

            State = PrefetchState.Executing;
            return true;
        }

        /// <summary>PRF,CEOPT and PRF,CEOPF, after the condition is known.</summary>
        /// <param name="branch">True when the jump is taken.</param>
        /// <param name="keepSaved">Microword bit 142.</param>
        /// <returns>False on a memory fault.</returns>
        public bool EndWithBranch(bool branch, bool keepSaved)
        {
            _keepSaved = keepSaved;
            TakeJump(branch);
            return Run();
        }

        /// <summary>
        /// The first half of <see cref="EndWithBranch"/>: sets next P. The engine
        /// starts the next instruction in the word with PRF,EOP.
        /// </summary>
        /// <param name="branch">True when the jump is taken.</param>
        public void TakeJump(bool branch)
        {
            if (State != PrefetchState.Executing || !_displacementTaken)
            {
                throw new InvalidOperationException(Name() + " has no jump displacement to use");
            }

            if (branch)
            {
                // "P + displacement -> P" (13.1, 13.3); P is the address of the jump itself.
                Counters.LoadNext(Counters.P + _displacement);
            }

            FetchNext();
        }

        /// <summary>
        /// PRF,CEOPT or PRF,CEOPF in an entry point, with the jump taken: the prefetch goes to the arguments of the call.
        /// </summary>
        /// <param name="address">
        /// What DP gets in the same word (002435B: the address after the number of arguments). The word after has no command, and the one
        /// after that waits for the prefetch, 002436B and 002437B.
        /// </param>
        public void TakeArguments(uint address)
        {
            RequireEntryPoint();
            Counters.LoadNext(address);
            _anotherFollows = true;
        }

        /// <summary>The same with the jump not taken: there are no arguments, and the next instruction is wanted (002412B, 002451B).</summary>
        public void EndWithoutArguments()
        {
            RequireEntryPoint();
            EndInstruction();
        }

        /// <summary>
        /// PRF,CEOPT in IF K RET (002540B), which has no displacement. Not taken: the end of the instruction, and 000266B takes the next.
        /// </summary>
        /// <param name="branch">
        /// True when the return is made. The microprogram then clears the prefetch (002545B) and starts it at the return
        /// address (002546B). It uses nothing of the prefetch before that, so the unit is cleared here, and stops with a message if something does.
        /// </param>
        public void EndWithoutDisplacement(bool branch)
        {
            if (State != PrefetchState.Executing || Format.DisplacementBytes != 0 || Format.Steps.Length != 0)
            {
                throw new InvalidOperationException(Name() + " does not end on a condition without a displacement");
            }

            if (branch)
            {
                Clear();
            }
            else
            {
                EndInstruction();
            }
        }

        private void RequireEntryPoint()
        {
            if (State != PrefetchState.Executing || Format.Arguments != ArgumentPlace.InTheCaller)
            {
                throw new InvalidOperationException(Name() + " takes no arguments");
            }
        }

        /// <summary>PRF,PCONT or PRF,FADC inside an instruction: the next step.</summary>
        /// <param name="anotherFollows">
        /// PRF,FADC, "start fetch of a general operand" (guide, chapter 10). It takes the next step like PCONT, and the prefetch,
        /// which works one step ahead, then goes on with one more operand. POLY shows it: with a degree of 0 the only
        /// coefficient comes with a PCONT (002040B), otherwise each but the last comes with FADC (002034B). For D
        /// it is the second step of a coefficient (002057B), and the next one comes with the PCONT in 002056B.
        /// </param>
        /// <returns>False on a memory fault.</returns>
        public bool NextStep(bool anotherFollows = false)
        {
            if (State != PrefetchState.Executing || Format.Steps.Length == 0)
            {
                throw new InvalidOperationException(Name() + " has no next step");
            }

            if (_anotherFollows)
            {
                _step = Format.Steps.Length - Format.Operands[^1].Steps;
            }
            else if (_step + 1 < Format.Steps.Length && !ArgumentIsNext)
            {
                _step++;
            }
            else
            {
                throw new InvalidOperationException(Name() + " has no step after its last");
            }

            if (anotherFollows && (_step + 1 != Format.Steps.Length || !Format.Operands[^1].Repeats))
            {
                throw new InvalidOperationException(Name() + " cannot have one more operand after this step");
            }

            // After the last step of a call come its arguments, without any command that says so.
            _anotherFollows = anotherFollows || (Format.Arguments == ArgumentPlace.AfterOperands && ArgumentIsNext);
            if (Step.BringsOperand)
            {
                StartOperand();
            }

            return Run();
        }

        /// <summary>Goes on with what is not finished; PRF,WFIN waits for this.</summary>
        /// <returns>False on a memory fault; the same step is still the next one.</returns>
        public bool Run()
        {
            if (State == PrefetchState.Cleared)
            {
                throw new InvalidOperationException("an instruction is wanted but the prefetch is cleared");
            }

            if (State == PrefetchState.Fetching && !_codeTaken && !TakeCode())
            {
                return false;
            }

            if (_operandRunning && !FinishOperand())
            {
                return false;
            }

            if (DisplacementIsNext && !TakeDisplacement())
            {
                return false;
            }

            if (State == PrefetchState.Fetching)
            {
                State = PrefetchState.Ready;
            }

            return true;
        }

        // The step after this one is that of the arguments.
        private bool ArgumentIsNext => Format.Arguments != ArgumentPlace.None && _step + 2 == Format.Steps.Length;

        private void EndInstruction()
        {
            // An instruction that leaves an operand in the program would run it as code.
            if (_anotherFollows || (Format.DisplacementBytes != 0 && !Format.JumpsAlone) || (HasOperand ? Step.Operand + 1 : 0) < Format.OwnOperands)
            {
                throw new InvalidOperationException(Name() + " ended before its last operand or jump");
            }

            FetchNext();
        }

        private void FetchNext()
        {
            // The step stays until the next operation code is taken. The loops store their index after PRF,CEOPT (002323B),
            // and the registers that say where it goes (4A and 1A, 5104 sheet 5) are clocked by PCONT and EOP only (AMCONT).
            State = PrefetchState.Fetching;
            _codeTaken = false;
            CodeIsRead = false;
            _programCounterClocked = false;
            _displacementTaken = false;
        }

        /// <summary>
        /// Reads the operation code at next P, and nothing more. PRF,START does this: the word that takes the instruction goes on from here.
        /// </summary>
        /// <returns>
        /// False when the page is missing.
        /// </returns>
        public bool ReadCode()
        {
            if (CodeIsRead)
            {
                return true;
            }

            uint at = Counters.Next;
            CodeBytes = 0;
            if (!_ports.ReadInstruction(at, 1, out uint first))
            {
                return false;
            }

            int code = (int)first;
            if (InstructionFormat.IsLongCode((byte)first))
            {
                CodeBytes = code << 8;
                if (!_ports.ReadInstruction(at + 1, 1, out uint second))
                {
                    return false;
                }

                code = (code << 8) | (int)second;
            }

            CodeBytes = code;
            CodeIsRead = true;
            return true;
        }

        private bool TakeCode()
        {
            uint at = Counters.Next;
            if (!_programCounterClocked)
            {
                // Not with the code: a program page that is missing is looked up and P is where the program goes on (012207B and on).
                Counters.PrefetchClock(0, true, _keepSaved);
                _programCounterClocked = true;
            }

            if (!ReadCode())
            {
                return false;
            }

            int code = CodeBytes;
            uint length = code > 0xFF ? 2u : 1u;
            OperationCode = InstructionFormat.OperationCode(code);
            Format = InstructionFormat.Find(OperationCode);
            if (!Format.Known)
            {
                throw new NotSupportedException(Name() + " has no format in the prefetch yet");
            }

            if (Format.DirectAddress)
            {
                if (!_ports.ReadInstruction(at + length, 4, out uint direct))
                {
                    return false;
                }

                DirectAddress = direct;
                length += 4;
            }

            // The trap board looks at next P when an instruction begins, and not again at its operands (5019 sheet 4, 7F: LIMCK comes with the clock of P).
            if (!Counters.PrefetchClocksStopped)
            {
                _ports.InstructionBegins(Counters.Next);
            }

            Counters.PrefetchClock(length, false, _keepSaved);
            _codeTaken = true;
            HasOperand = false;
            _step = 0;
            if (Format.Steps.Length != 0 && Step.BringsOperand)
            {
                StartOperand();
            }

            return true;
        }

        private void StartOperand()
        {
            HasOperand = true;
            _operandRunning = true;
            _at = Counters.Next;
            OperandFormat format = Format.Operands[Step.Operand];
            Operand.Start(_at, format.Type, format.ImplicitDescriptor, format.NoAlternative);
        }

        private bool FinishOperand()
        {
            while (Operand.Next != OperandStep.Done && Operand.Next != OperandStep.IllegalOperand)
            {
                if (!Operand.Step())
                {
                    return false;
                }
            }

            _operandRunning = false;
            Counters.PrefetchClock(Operand.NextByte - _at, false, false);
            return true;
        }

        // The displacement comes with the last step. The microcode of the loops shows it: they give a PRF,PCONT after the last
        // operand also when no result is stored (002331B, 002334B), and a page that is missing then traps in the word
        // after that PCONT, before the index is stored (002254B; 5109 sheet 4, 14C and 28H).
        private bool DisplacementIsNext => _codeTaken && !_displacementTaken && Format.DisplacementBytes != 0
            && _step + 1 >= Format.Steps.Length;

        private bool TakeDisplacement()
        {
            int bytes = Format.DisplacementBytes;
            if (!_ports.ReadInstruction(Counters.Next, bytes, out uint value))
            {
                return false;
            }

            _displacementTaken = true;
            _displacement = bytes == 1 ? (uint)(sbyte)value : bytes == 2 ? (uint)(short)value : value;
            Counters.PrefetchClock((uint)bytes, false, false);
            AfterDisplacement = Counters.Next;
            if (Format.JumpsAlone)
            {
                // "P + displacement -> P" (13.1); P is the address of the GO.
                Counters.LoadNext(Counters.P + _displacement);
            }

            return true;
        }

        private string Name()
        {
            return $"operation code {Convert.ToString(OperationCode, 8)}B at P {Convert.ToString(Counters.P, 8)}B";
        }
    }
}
