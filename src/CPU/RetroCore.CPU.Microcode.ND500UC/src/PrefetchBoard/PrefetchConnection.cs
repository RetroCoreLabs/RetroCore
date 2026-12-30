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
    /// Connects <see cref="PrefetchUnit"/> to the engine while the old fetch code
    /// (<see cref="Prefetch500"/>) is still there. An instruction runs wholly on one of the two.
    /// </summary>
    /// <remarks>
    /// <para>What the OR bits of a microword select follows from the manual's operand list alone
    /// (access letter and type), never from the instruction:</para>
    /// <list type="bullet">
    /// <item><description>ORA: the register named in the code.</description></item>
    /// <item><description>ORB: the operand; for "Rn =: destination" the register named in the code.</description></item>
    /// <item><description>ORD: the operand when it is written and is a register, or else the register
    /// named in the code. A destination in memory is written by the memory request of the
    /// microword, and a register destination makes no memory request.</description></item>
    /// </list>
    /// <para>The unit is not finished. An instruction with something that is not built yet is refused
    /// before anything in the engine has changed, and then the old code runs it: see
    /// <see cref="CanRun"/> and <see cref="OperandIsBuilt"/>.</para>
    /// </remarks>
    public sealed class PrefetchConnection : IOperandPorts
    {
        private readonly Registers _regs;
        private readonly CpuND500UC _engine;
        private readonly PrefetchUnit _unit;
        private uint _data;
        private bool _toPresent;

        /// <summary>Creates the connection.</summary>
        /// <param name="regs">The registers of the engine.</param>
        /// <param name="engine">The engine, for its memory channels.</param>
        public PrefetchConnection(Registers regs, CpuND500UC engine)
        {
            _regs = regs;
            _engine = engine;
            _unit = new PrefetchUnit(this);
        }

        /// <summary>False sends every instruction to the old code; for comparing the two.</summary>
        public bool Enabled = true;

        /// <summary>Instructions the new unit has taken.</summary>
        public long InstructionsTaken;

        /// <summary>Those of them that have an operand.</summary>
        public long OperandInstructionsTaken;

        /// <summary>Jumps the new unit has ended, taken or not.</summary>
        public long JumpsTaken;

        /// <summary>True while the instruction being executed belongs to the new unit.</summary>
        public bool Active { get; private set; }

        /// <summary>The operand is in memory (COND,DATOP).</summary>
        public bool OperandInMemory => _unit.HasOperand && !_unit.Operand.RegisterOperand && !_unit.Operand.ConstantOperand;

        /// <summary>The operand is a constant (COND,CONOP).</summary>
        public bool OperandIsConstant => _unit.HasOperand && _unit.Operand.ConstantOperand;

        /// <summary>Next P: the first byte not used yet, or where a jump goes.</summary>
        public uint Next => _unit.Counters.Next;

        /// <summary>The address after the instruction, with the displacement of a jump.</summary>
        public uint End { get; private set; }

        /// <summary>True until the microprogram of a jump has given PRF,CEOPT or PRF,CEOPF.</summary>
        public bool JumpWanted { get; private set; }

        /// <summary>True when the result goes to a register, so that no memory request is made.</summary>
        public bool ResultGoesToRegister => !OperandIsWritten || _unit.Operand.RegisterOperand;

        private bool OperandIsWritten => _unit.HasOperand
            && _unit.Format.Operands[0].Access is OperandAccess.Write or OperandAccess.ReadWrite;

        /// <summary>The old code has the instruction.</summary>
        public void Release()
        {
            Active = false;
            _toPresent = false;
            JumpWanted = false;
        }

        /// <summary>
        /// Takes the instruction at an address if the new unit can run it.
        /// </summary>
        /// <param name="address">Program address of the operation code.</param>
        /// <param name="operationCode">The code there, already read by the engine.</param>
        /// <param name="faulted">True when a program or address word read faulted.</param>
        /// <returns>True when the new unit has it.</returns>
        public bool TryTake(uint address, int operationCode, out bool faulted)
        {
            Release();
            faulted = false;
            if (!Enabled || !CanRun(InstructionFormat.Find(InstructionFormat.OperationCode(operationCode))))
            {
                return false;
            }

            _unit.Start(address);
            if (!_unit.TakeNext(false))
            {
                faulted = true;
                return false;
            }

            if (_unit.HasOperand && !OperandIsBuilt())
            {
                return false;
            }

            Active = true;
            JumpWanted = _unit.Format.DisplacementBytes != 0;
            End = _unit.Counters.Next + (uint)_unit.Format.DisplacementBytes;
            InstructionsTaken++;
            if (_unit.HasOperand)
            {
                OperandInstructionsTaken++;
            }

            if (_unit.HasOperand && _unit.Operand.Type == OperandType.Bit)
            {
                // The first words of the bit instructions use A,BMR (000001B, 000033B, 000141B) and no
                // microword has loaded it, so the prefetch does.
                _regs.Bmr = (uint)_unit.Operand.BitNumber;
            }

            if (OperandInMemory)
            {
                FetchOperand();
            }

            _toPresent = true;
            return true;
        }

        /// <summary>
        /// The word that takes the prefetch to its next step makes the operand of that step the current
        /// one: a constant goes to the data-in and constant registers.
        /// </summary>
        /// <param name="entry">The first microword for the operand, when it needs any.</param>
        /// <returns>True when the hardware branch is taken.</returns>
        /// <remarks>
        /// PRF,START only starts the prefetch. The first PCONT or EOP after it presents the operand, so
        /// the data-in register still belongs to the words in between.
        /// </remarks>
        public bool Present(out ushort entry)
        {
            entry = 0;
            if (!Active || !_toPresent)
            {
                return false;
            }

            _toPresent = false;
            if (!OperandIsConstant)
            {
                return false;
            }

            OperandUnit operand = _unit.Operand;
            _regs.StageMemData(operand.Data);
            _regs.Constant = operand.DataLeast;
            if (!HardwareBranch.IsWantedForConstant(operand.Type, operand.Treatment))
            {
                return false;
            }

            // One operand is all that is built, so it is always the one of the first step.
            entry = HardwareBranch.EntryForConstant(operand.Treatment, true);
            return true;
        }

        /// <summary>PRF,PCONT inside an instruction: the next step.</summary>
        public void NextStep()
        {
            if (!_unit.NextStep())
            {
                throw new InvalidOperationException("a second operand has met a memory fault, and that is not built yet");
            }

            if (OperandInMemory)
            {
                // Store bit, 001116B: the old byte, to change one bit of it. The page was checked for
                // writing in the first step.
                _engine.Mem.ChannelRead(_regs.Dmm, _unit.Operand.Address, Bytes(), out _data, _engine.Mem.DataAltDefault);
            }
        }

        /// <summary>PRF,CEOPT and PRF,CEOPF: takes the displacement of the jump.</summary>
        /// <param name="branch">True when the jump is taken.</param>
        /// <returns>False on a memory fault; the instruction is then started again.</returns>
        public bool EndWithBranch(bool branch)
        {
            if (!_unit.TakeJump(branch))
            {
                return false;
            }

            JumpWanted = false;
            JumpsTaken++;
            return true;
        }

        /// <summary>ORA.</summary>
        /// <returns>The register named in the code.</returns>
        public uint ReadA()
        {
            RequireRegister("ORA");
            return ReadRegister(_unit.Register, _unit.Format.Type);
        }

        /// <summary>ORB.</summary>
        /// <returns>The operand, or the source register of a store.</returns>
        public uint ReadB()
        {
            if (!_unit.HasOperand)
            {
                throw new InvalidOperationException($"ORB without an operand, operation code {Convert.ToString(_unit.OperationCode, 8)}B");
            }

            if (_unit.Format.Operands[0].Access == OperandAccess.Write && !_unit.SecondStep)
            {
                RequireRegister("ORB in a store");
                return ReadRegister(_unit.Register, _unit.Format.Type);
            }

            OperandUnit operand = _unit.Operand;
            return operand.RegisterOperand ? ReadRegister(operand.RegisterNumber, operand.Type)
                : operand.ConstantOperand ? ReadConstant()
                : _data;
        }

        /// <summary>ORD.</summary>
        /// <param name="value">The result.</param>
        public void WriteD(uint value)
        {
            if (!OperandIsWritten)
            {
                RequireRegister("ORD");
                // An address is an integer whatever the type of the operand it points at.
                bool address = _unit.HasOperand && _unit.Format.Operands[0].Access == OperandAccess.Address;
                WriteRegister(_unit.Register, address ? OperandType.Word : _unit.Format.Type, value);
            }
            else if (_unit.Operand.RegisterOperand)
            {
                WriteRegister(_unit.Operand.RegisterNumber, _unit.Operand.Type, value);
            }
        }

        /// <summary>True when the parts an instruction needs are built.</summary>
        /// <param name="format">The format.</param>
        /// <returns>False for what still belongs to the old code.</returns>
        private static bool CanRun(InstructionFormat format)
        {
            // Not built: both halves of a double, more than one operand.
            return format.Known && format.Operands.Length <= 1 && format.Type != OperandType.Double;
        }

        /// <summary>True when this kind of operand is built.</summary>
        /// <returns>False for what still belongs to the old code.</returns>
        private bool OperandIsBuilt()
        {
            // Not built: descriptors, the alternative domain, the illegal operand and index
            // scaling traps.
            OperandUnit o = _unit.Operand;
            if (o.Next == OperandStep.IllegalOperand || o.Descriptor || o.Alternative || o.IndexScalingError)
            {
                return false;
            }

            return !o.ConstantOperand
                || (!OperandIsWritten && o.Treatment != ConstantTreatment.IllegalOperand);
        }

        private void FetchOperand()
        {
            uint address = _unit.Operand.Address;
            _regs.Ea1 = address;
            _regs.Ea2 = address;
            switch (_unit.Format.Operands[0].Access)
            {
                case OperandAccess.Address:
                    _engine.Mem.PresentDataAddress(address);
                    break;
                case OperandAccess.Read:
                    // A fault raises the memory trap; the instruction is then started again.
                    _engine.Mem.ChannelRead(_regs.Dmm, address, Bytes(), out _data, _engine.Mem.DataAltDefault);
                    break;
                default:
                    // The engine sees a write fault in the word that also ends the
                    // instruction, too late to start it again, so the page is checked here.
                    _engine.Mem.ProbeData(address, true, false);
                    if (_unit.Format.Operands[0].Access == OperandAccess.ReadWrite)
                    {
                        _engine.Mem.ChannelRead(_regs.Dmm, address, Bytes(), out _data, _engine.Mem.DataAltDefault);
                    }

                    break;
            }
        }

        private uint ReadConstant()
        {
            if (_toPresent)
            {
                throw new InvalidOperationException("a constant is read before the prefetch command that presents it");
            }

            return _regs.MemData;
        }

        private int Bytes()
        {
            return _unit.Operand.Type switch
            {
                OperandType.Bit or OperandType.Byte => 1,
                OperandType.Halfword => 2,
                _ => 4,
            };
        }

        private uint ReadRegister(int number, OperandType type)
        {
            return type == OperandType.Float ? _regs.Am[number] : _regs.X[number];
        }

        private void WriteRegister(int number, OperandType type, uint value)
        {
            if (type == OperandType.Float)
            {
                _regs.Am[number] = value;
            }
            else
            {
                _regs.X[number] = value;
            }
        }

        private void RequireRegister(string what)
        {
            if (!_unit.Format.HasRegister)
            {
                throw new InvalidOperationException($"{what}: operation code {Convert.ToString(_unit.OperationCode, 8)}B names no register");
            }
        }

        bool IOperandPorts.ReadInstruction(uint address, int bytes, out uint value)
        {
            return _engine.Mem.InstrRead(address, bytes, out value);
        }

        bool IOperandPorts.ReadAddressWord(uint address, out uint value)
        {
            return _engine.Mem.ChannelRead(_regs.Dmm, address, 4, out value, _engine.Mem.DataAltDefault);
        }

        uint IOperandPorts.B => _regs.B;

        uint IOperandPorts.R => _regs.R;

        uint IOperandPorts.Index(int number)
        {
            return _regs.X[number];
        }
    }
}
