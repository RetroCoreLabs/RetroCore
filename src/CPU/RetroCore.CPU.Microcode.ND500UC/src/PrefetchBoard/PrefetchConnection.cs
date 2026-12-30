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
        private bool _descriptorToFinish;

        // Flip-flops BLEAST and DLEAST (5111 sheet 2, 10F): the next ORB or ORD of a 64-bit operand is for the
        // least significant half. End of operation and a new operand clear them: ORCLR, gates 28G, where ORP
        // is only a pulse of the clock (5111 sheet 3).
        private bool _sourceLeast;
        private bool _resultLeast;

        // REGCON (5109 sheet 4): the operand presented is a register or a constant.
        private bool _registerOrConstant;

        // Where the data of the operand is: the address, or with a descriptor the address of the element.
        private uint _dataAddress;
        private bool _dataIsKnown;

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

        /// <summary>
        /// The register selects go to the index register of a descriptor (flip-flop ORDESC, 5111 sheet 2). The
        /// prefetch command that presents the operand sets it. AB,ORAB and a trap clear it.
        /// </summary>
        public bool DescriptorSelected { get; private set; }

        /// <summary>
        /// The operand specifier is illegal. The terms are the gates 17B and 16B on sheet 4 of the trap board 5109: an
        /// unused address code, a constant that is written, a constant too long for the type, DESC in DESC, and a
        /// register or a constant after DESC or ALT.
        /// </summary>
        /// <remarks>
        /// The drawing, for the ND-500/2, has one more: the address of a register or a constant. This microprogram
        /// tests that itself (000442B to 000450B, then 003023B).
        /// </remarks>
        private bool OperandIsIllegal => _unit.HasOperand
            && (_unit.Operand.Next == OperandStep.IllegalOperand
                || (_unit.Operand.ConstantOperand
                    && (OperandIsWritten || _unit.Operand.Treatment == ConstantTreatment.IllegalOperand)));

        /// <summary>
        /// The trap raised by the presented operand stops the word after it, not the word that presented it.
        /// </summary>
        public bool TrapsNextWord { get; private set; }

        /// <summary>
        /// No memory request is made: the operand is a register or a constant (REGCON at gate 13A, 5109
        /// sheet 2). The words for 64-bit operands ask for the least half without knowing the kind of operand.
        /// </summary>
        public bool StopsMemoryRequest => _registerOrConstant;

        /// <summary>The operand is 64 bits.</summary>
        public bool OperandIsDouble => _unit.HasOperand && _unit.Operand.Type == OperandType.Double;

        /// <summary>The result of the instruction is 64 bits.</summary>
        public bool ResultIsDouble => OperandIsWritten ? OperandIsDouble
            : _unit.Format.Type == OperandType.Double
                && !(_unit.HasOperand && _unit.Format.Operands[0].Access == OperandAccess.Address);

        /// <summary>
        /// The operand is on the alternative domain (ALTO). A microword that takes the memory type from the
        /// instruction (ORMEM) makes its request there: gate 26B, 5109 sheet 2.
        /// </summary>
        public bool OperandIsAlternative => _unit.HasOperand && _unit.Operand.Alternative;

        /// <summary>True for an address inside the data of an operand with the ALT prefix.</summary>
        /// <param name="address">Logical data address.</param>
        /// <returns>False for its descriptor and for everything else.</returns>
        public bool IsAlternativeData(uint address)
        {
            return OperandIsAlternative && _dataIsKnown && address - _dataAddress < (OperandIsDouble ? 8u : (uint)Bytes());
        }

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
            _dataIsKnown = false;
            _toPresent = false;
            _descriptorToFinish = false;
            DescriptorSelected = false;
            TrapsNextWord = false;
            _registerOrConstant = false;
            _sourceLeast = false;
            _resultLeast = false;
            JumpWanted = false;
        }

        /// <summary>PRF,CLEAR: no operand is presented any more.</summary>
        public void Cleared()
        {
            _registerOrConstant = false;
        }

        /// <summary>A trap clears the descriptor select (STRAP, 5111 sheet 2).</summary>
        public void Trapped()
        {
            TrapsNextWord = false;
            _registerOrConstant = false;
            DescriptorSelected = false;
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

            if (_unit.HasOperand && _unit.Operand.Type == OperandType.Bit && !_unit.Operand.Descriptor)
            {
                // The first words of the bit instructions use A,BMR (000001B, 000033B, 000141B) and no
                // microword has loaded it, so the prefetch does.
                _regs.Bmr = (uint)_unit.Operand.BitNumber;
            }

            if (OperandInMemory && !OperandIsIllegal)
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
            OperandUnit operand = _unit.Operand;
            _registerOrConstant = _unit.HasOperand && !OperandInMemory;
            if (OperandIsIllegal)
            {
                // The trap comes when the next word is loaded: STRAP stops its destination clocks (5107
                // sheet 4) and WARN its memory request (5109 sheet 5), so nothing is stored.
                _regs.S2 |= (uint)S2TrapStatus.IllegalOperandSpecifier;
                TrapsNextWord = true;
                return false;
            }

            if (_unit.HasOperand && operand.Descriptor)
            {
                // The prefetch has read the first word of the descriptor, the length. The microprogram
                // reads the address and does the rest.
                _regs.StageMemData(_data);
                DescriptorSelected = true;
                entry = HardwareBranch.EntryForDescriptor(_unit.Format.Operands[0].Access, true);
                return true;
            }

            if (!OperandIsConstant)
            {
                return false;
            }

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

        /// <summary>The index register of the descriptor times the size of an element (AB,ORAB).</summary>
        /// <returns>What is added to the start of the array.</returns>
        public uint ScaledDescriptorIndex()
        {
            uint index = _regs.X[_unit.Operand.DescriptorRegister];
            return _unit.Operand.Type switch
            {
                OperandType.Bit => (uint)((int)index >> 3),
                OperandType.Byte => index,
                OperandType.Halfword => index << 1,
                OperandType.Double => index << 3,
                _ => index << 2,
            };
        }

        /// <summary>The end of a word with AB,ORAB.</summary>
        /// <param name="count">The word has IADJ: the index register was stepped, and the counter keeps that.</param>
        public void DescriptorIndexUsed(bool count)
        {
            if (!DescriptorSelected)
            {
                throw new InvalidOperationException("AB,ORAB without a descriptor operand");
            }

            int register = _unit.Operand.DescriptorRegister;
            uint index = _regs.X[register];
            if (count)
            {
                // The word has stepped the register; the bit number is that of the index it used.
                _regs.IndexCount[register]++;
                index--;
            }

            if (_unit.Operand.Type == OperandType.Bit)
            {
                // 5106 sheet 5: with a bit operand AB,ORAB loads the inverted low index bits into BMR.
                _regs.Bmr = 7 - (index & 7);
            }

            DescriptorSelected = false;
            _descriptorToFinish = true;
        }

        /// <summary>The last word for a descriptor operand: the address of the element is in EA1.</summary>
        public void DescriptorReady()
        {
            if (!_descriptorToFinish)
            {
                return;
            }

            _descriptorToFinish = false;
            _dataAddress = _regs.Ea1;
            _dataIsKnown = true;
            _data = _regs.MemData;                      // the element, or its most significant half
            if (_unit.Format.Operands[0].Access == OperandAccess.Address)
            {
                _engine.Mem.PresentDataAddress(_regs.Ea1);
            }
            else if (OperandIsWritten)
            {
                // As in FetchOperand: a write fault must come before the word that ends the instruction.
                ProbeForWriting(_regs.Ea1);
            }
        }

        /// <summary>The number of bytes of a memory request with the type from the prefetch.</summary>
        /// <param name="type">The type of the microword, for an instruction without an operand.</param>
        /// <returns>1, 2 or 4.</returns>
        public int OperandBytes(int type)
        {
            return _unit.HasOperand ? Bytes() : Prefetch500.ElementSize(type);
        }

        /// <summary>PRF,PCONT inside an instruction: the next step.</summary>
        public void NextStep()
        {
            if (!_unit.NextStep())
            {
                throw new InvalidOperationException("a second operand has met a memory fault, and that is not built yet");
            }

            if (OperandIsDouble)
            {
                // The words go on with the operand they have: 000003B gives PCONT and 000004B still uses it.
                return;
            }

            if (OperandInMemory)
            {
                // Store bit, 001116B: the old byte, to change one bit of it. The page was checked for
                // writing in the first step.
                uint address = _unit.Operand.Descriptor ? _regs.Ea1 : _unit.Operand.Address;
                _engine.Mem.ChannelRead(_regs.Dmm, address, Bytes(), out _data, DataIsAlternative);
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
            return ReadRegister(_unit.Register, _unit.Format.Type, false);
        }

        /// <summary>The least significant half of the operand, for a word that starts a 64-bit function.</summary>
        /// <returns>What is on the least significant half of the float B bus.</returns>
        public uint ReadBLeast()
        {
            OperandUnit operand = _unit.Operand;
            return operand.RegisterOperand ? _regs.Al[operand.RegisterNumber]
                : operand.ConstantOperand ? _regs.Constant
                : _regs.XblLatch;                       // the word before read it with MV,DTOXBL
        }

        /// <summary>ORA in a word that starts a 64-bit function: both halves.</summary>
        /// <param name="most">The most significant half.</param>
        /// <param name="least">The least significant half.</param>
        public void ReadAPair(out uint most, out uint least)
        {
            RequireRegister("ORA");
            most = _regs.Am[_unit.Register];
            least = _regs.Al[_unit.Register];
        }

        /// <summary>ORB.</summary>
        /// <returns>The operand, or the source register of a store.</returns>
        public uint ReadB()
        {
            if (!_unit.HasOperand)
            {
                throw new InvalidOperationException($"ORB without an operand, operation code {Convert.ToString(_unit.OperationCode, 8)}B");
            }

            if (OperandIsIllegal)
            {
                throw new InvalidOperationException("an illegal operand is used: the trap system was off, and what the hardware does then is not known");
            }

            if (DescriptorSelected)
            {
                return _regs.X[_unit.Operand.DescriptorRegister];
            }

            OperandUnit operand = _unit.Operand;
            bool least = _sourceLeast;
            _sourceLeast = operand.Type == OperandType.Double;
            if (_unit.Format.Operands[0].Access == OperandAccess.Write && (operand.Type == OperandType.Double || !_unit.SecondStep))
            {
                RequireRegister("ORB in a store");
                return ReadRegister(_unit.Register, _unit.Format.Type, least);
            }

            return operand.RegisterOperand ? ReadRegister(operand.RegisterNumber, operand.Type, least)
                : operand.ConstantOperand ? ReadConstant(least)
                : least ? _regs.MemData                 // the microprogram has read it: 000003B, MEM,RD4 at EA1 + 4
                : _data;
        }

        /// <summary>ORD.</summary>
        /// <param name="value">The result.</param>
        public void WriteD(uint value)
        {
            if (DescriptorSelected)
            {
                _regs.X[_unit.Operand.DescriptorRegister] = value;
                return;
            }

            bool least = _resultLeast;
            _resultLeast = ResultIsDouble;
            if (!OperandIsWritten)
            {
                RequireRegister("ORD");
                // An address is an integer whatever the type of the operand it points at.
                bool address = _unit.HasOperand && _unit.Format.Operands[0].Access == OperandAccess.Address;
                WriteRegister(_unit.Register, address ? OperandType.Word : _unit.Format.Type, value, least);
            }
            else if (_unit.Operand.RegisterOperand)
            {
                WriteRegister(_unit.Operand.RegisterNumber, _unit.Operand.Type, value, least);
            }
        }

        /// <summary>ORD in a word that takes a 64-bit result from the float unit: both halves at once.</summary>
        /// <param name="most">The most significant half.</param>
        /// <param name="least">The least significant half.</param>
        public void WriteDPair(uint most, uint least)
        {
            if (OperandIsWritten && !_unit.Operand.RegisterOperand)
            {
                throw new InvalidOperationException("a 64-bit result for memory in one word: a word writes only 32 bits");
            }

            int number = OperandIsWritten ? _unit.Operand.RegisterNumber : _unit.Register;
            _regs.Am[number] = most;
            _regs.Al[number] = least;
            _resultLeast = true;
        }

        /// <summary>True when the parts an instruction needs are built.</summary>
        /// <param name="format">The format.</param>
        /// <returns>False for what still belongs to the old code.</returns>
        private static bool CanRun(InstructionFormat format)
        {
            // Not built: more than one operand.
            return format.Known && format.Operands.Length <= 1;
        }

        /// <summary>True when this kind of operand is built.</summary>
        /// <returns>False for what still belongs to the old code.</returns>
        private bool OperandIsBuilt()
        {
            if (OperandIsIllegal)
            {
                return true;
            }

            // Not built: the index scaling trap.
            OperandUnit o = _unit.Operand;
            if (o.IndexScalingError)
            {
                return false;
            }

            // Not built: a descriptor in a jump. The engine fetches the next instruction in the word with CEOPT or
            // CEOPF, and a fault there would undo the index step of the jump, which is finished.
            if (o.Descriptor && _unit.Format.DisplacementBytes != 0)
            {
                return false;
            }

            return true;
        }

        private void FetchOperand()
        {
            uint address = _unit.Operand.Address;
            _regs.Ea1 = address;
            _regs.Ea2 = address;
            if (_unit.Operand.Descriptor)
            {
                // The length of the array. A descriptor comes from the current domain: DSCAD stops ALT at
                // gate 22D (5104 sheet 4).
                _engine.Mem.ChannelRead(_regs.Dmm, address, 4, out _data, _engine.Mem.DataAltDefault);
                return;
            }

            _dataAddress = address;
            _dataIsKnown = true;
            switch (_unit.Format.Operands[0].Access)
            {
                case OperandAccess.Address:
                    _engine.Mem.PresentDataAddress(address);
                    break;
                case OperandAccess.Read:
                    // A fault raises the memory trap; the instruction is then started again.
                    _engine.Mem.ChannelRead(_regs.Dmm, address, Bytes(), out _data, DataIsAlternative);
                    break;
                default:
                    // The engine sees a write fault in the word that also ends the
                    // instruction, too late to start it again, so the page is checked here.
                    ProbeForWriting(address);
                    if (_unit.Format.Operands[0].Access == OperandAccess.ReadWrite)
                    {
                        _engine.Mem.ChannelRead(_regs.Dmm, address, Bytes(), out _data, DataIsAlternative);
                    }

                    break;
            }
        }

        // The prefetch's own request for the data, and the default of the memory modus register (5109 sheet 2).
        private bool DataIsAlternative => _engine.Mem.DataAltDefault || OperandIsAlternative;

        private void ProbeForWriting(uint address)
        {
            _engine.Mem.ProbeData(address, true, OperandIsAlternative);
            if (OperandIsDouble)
            {
                // The least significant half may be on the next page.
                _engine.Mem.ProbeData(address + 4, true, OperandIsAlternative);
            }
        }

        private uint ReadConstant(bool least)
        {
            if (_toPresent)
            {
                throw new InvalidOperationException("a constant is read before the prefetch command that presents it");
            }

            return least ? _regs.Constant : _regs.MemData;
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

        private uint ReadRegister(int number, OperandType type, bool least)
        {
            return type is not (OperandType.Float or OperandType.Double) ? _regs.X[number]
                : least ? _regs.Al[number]
                : _regs.Am[number];
        }

        private void WriteRegister(int number, OperandType type, uint value, bool least)
        {
            if (type == OperandType.Double)
            {
                // The PROMs that choose the register for ORD (5111 sheet 2) do not see XRES. The first choice
                // is therefore the same whether the float unit gives 64 bits or the ALU gives 32: both halves,
                // like D,AD#n. The second choice is the least significant half alone.
                if (!least)
                {
                    _regs.Am[number] = value;
                }

                _regs.Al[number] = value;
            }
            else if (type == OperandType.Float)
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
