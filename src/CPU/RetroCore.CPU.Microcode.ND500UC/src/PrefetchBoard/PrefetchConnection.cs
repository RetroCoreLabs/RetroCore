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
    /// Connects <see cref="PrefetchUnit"/> to the registers and the memory of the processor.
    /// </summary>
    /// <remarks>
    /// <para>What the OR bits of a microword select follows from the manual's operand list alone
    /// (access letter and type), never from the instruction:</para>
    /// <list type="bullet">
    /// <item><description>ORA: the register named in the code.</description></item>
    /// <item><description>ORB: the operand; for "Rn =: destination" the register named in the code.</description></item>
    /// <item><description>ORD: what the step chooses (<see cref="ResultPlace"/>): the register named in the code, the operand
    /// of the step, or the first operand. A destination in memory is written by the memory request of the
    /// microword, and a register destination makes no memory request.</description></item>
    /// </list>
    /// <para>In a step with the first operand as destination the signals for register, constant and ALT are also
    /// those of the first operand (multiplexer 6A, 5104 sheet 5). The source on the B bus is always the
    /// operand of the step (2A, and BREG on 5111 sheet 2). So W ADD2 reads one and writes the other in
    /// the same word, 001150B.</para>
    /// </remarks>
    public sealed class PrefetchConnection : IOperandPorts
    {
        private readonly Registers _regs;
        private readonly CpuND500UC _engine;
        private readonly PrefetchUnit _unit;
        private uint _data;

        // The request of the prefetch has given data. After a memory fault there is none, and the data-in register keeps what it has.
        private bool _dataArrived;
        private bool _toPresent;
        private bool _descriptorToFinish;
        private bool _operandMissing;

        // Flip-flops BLEAST and DLEAST (5111 sheet 2, 10F): the next ORB or ORD of a 64-bit operand is for the
        // least significant half. End of operation and a new operand clear them: ORCLR, gates 28G, where ORP
        // is only a pulse of the clock (5111 sheet 3).
        private bool _sourceLeast;
        private bool _resultLeast;

        // The operand of this step has been presented, and no PRF,CLEAR or trap has come after it.
        private bool _presented;

        // The operand of this step, and the first operand (register 4A, 5104 sheet 5).
        private Kept _this;
        private Kept _first;

        // What is kept about an operand.
        private struct Kept
        {
            internal bool Register;
            internal bool Constant;
            internal bool Alternative;
            internal int Number;
            internal OperandType Type;

            // Where the data is: the address, or with a descriptor the address of the element.
            internal uint Address;
            internal bool AddressIsKnown;

            internal readonly bool Memory => !Register && !Constant;

            internal readonly bool Holds(uint address)
            {
                return AddressIsKnown && address - Address < (Type == OperandType.Double ? 8u : (uint)BytesOf(Type));
            }
        }

        // A count and an address.
        private const uint DescriptorBytes = 8;

        /// <summary>Creates the connection.</summary>
        /// <param name="regs">The registers of the engine.</param>
        /// <param name="engine">The engine, for its memory channels.</param>
        public PrefetchConnection(Registers regs, CpuND500UC engine)
        {
            _regs = regs;
            _engine = engine;
            _unit = new PrefetchUnit(this);
        }

        /// <summary>
        /// Instructions the prefetch has taken.
        /// </summary>
        public long InstructionsTaken;

        /// <summary>Those of them that have an operand.</summary>
        public long OperandInstructionsTaken;

        /// <summary>
        /// Jumps that have ended, taken or not.
        /// </summary>
        public long JumpsTaken;

        /// <summary>
        /// The prefetch has an instruction with its operands. Not after a page fault in its code, and not before the word that takes it.
        /// </summary>
        public bool Active { get; private set; }

        /// <summary>
        /// The operand is in memory (COND,DATOP). In a step with the first operand as destination it is that one: BI SWAP tests
        /// its second operand in 002003B and its first in 002007B and 002012B.
        /// </summary>
        public bool OperandInMemory => _unit.HasOperand && Selected.Memory;

        /// <summary>
        /// The first operand is a register (ROP, 5104 sheet 1). It chooses the half of the opcode map where the instruction starts.
        /// </summary>
        public bool StartsWithRegister => _unit.HasOperand && _unit.Operand.RegisterOperand;

        // Multiplexer 6A. While the descriptor of this operand is worked on it must be this operand that counts, or
        // W ADD2 with a register first and a descriptor after it could not read the descriptor (000565B). The
        // drawing has no gate for that; the control memory has steps of its own for descriptors. INFERRED.
        private ref Kept Selected => ref ResultToFirst ? ref _first : ref _this;

        private bool ResultToFirst => _unit.HasOperand && _unit.Step.Result == ResultPlace.FirstOperand
            && !DescriptorSelected && !_descriptorToFinish;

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
                || (_unit.Operand.ConstantOperand && _unit.Operand.Treatment == ConstantTreatment.IllegalOperand)
                || ConstantIsWritten);

        /// <summary>
        /// The result of this step would go to a constant.
        /// </summary>
        /// <remarks>
        /// This is the gate 10C on sheet 4 of our trap board 5019: ADACT, CONOP and PWR. PWR is the bit WR of the step in the control memory (5018 sheet 5), and CONOP comes through the
        /// multiplexer 13A (5018 sheet 4), which takes the first operand when that is the destination. So an instruction that stores into its first operand in a step of its own
        /// traps in that step, when the microprogram has looked at the other operands: H SHA 2,24B and D LOOP 0,0,0 have set IOV by then. Norsk Data's test program expects it so for the
        /// ND-500/I (DESMODUR, TRAP-N-4), and without IOV for the later machines. An operand that the microprogram writes with its own requests has no such step.
        /// </remarks>
        private bool ConstantIsWritten => _unit.Step.Result != ResultPlace.CodeRegister ? Selected.Constant
            : _unit.Operand.ConstantOperand && Access is OperandAccess.Write or OperandAccess.ReadWrite && _unit.Format.Operands[_unit.Step.Operand].OwnRequests;

        /// <summary>
        /// The index does not fit after scaling (XSE, 5109 sheet 6). Only the index that the prefetch adds is tested: the flip-flop 19C is
        /// clocked by the prefetch's address latch, PSADL. The index of a descriptor is added by the microprogram (AB,ORAB).
        /// </summary>
        /// <remarks>
        /// On the board the prefetch works ahead, and this trap does not wait for the command that presents the operand, as the
        /// illegal operand does (IBUF2, 5109 sheet 4). Here each step is worked out in the word that asks for it, so the two come at the same time.
        /// </remarks>
        private bool IndexDoesNotFit => _unit.HasOperand && _unit.Operand.IndexScalingError;

        /// <summary>
        /// The trap raised by the presented operand stops the word after it, not the word that presented it.
        /// </summary>
        public bool TrapsNextWord { get; private set; }

        /// <summary>
        /// No memory request is made: the operand is a register or a constant (REGCON at gate 13A, 5109
        /// sheet 2). The words for 64-bit operands ask for the least half without knowing the kind of operand.
        /// </summary>
        public bool StopsMemoryRequest => _presented && _unit.HasOperand && !_unit.Step.Empty && !Selected.Memory;

        /// <summary>The operand is 64 bits.</summary>
        public bool OperandIsDouble => _unit.HasOperand && _unit.Operand.Type == OperandType.Double;

        /// <summary>The result of the instruction is 64 bits.</summary>
        public bool ResultIsDouble => ResultType == OperandType.Double;

        // An address is a whole number whatever the type of the operand it points at.
        private OperandType ResultType => ResultToOperand ? Selected.Type
            : _unit.HasOperand && Access == OperandAccess.Address ? OperandType.Word
            : _unit.Format.Type;

        /// <summary>
        /// The operand is on the alternative domain (ALTO). A microword that takes the memory type from the
        /// instruction (ORMEM) makes its request there: gate 26B, 5109 sheet 2.
        /// </summary>
        public bool OperandIsAlternative => _unit.HasOperand && Selected.Alternative;

        /// <summary>
        /// A request of the microprogram without ORMEM goes to the alternative domain: the prefix that the prefetch has kept (ALTS), and the
        /// bit IDSW of its step (5018 sheet 5, gates 10A).
        /// </summary>
        /// <param name="stepEnds">
        /// The word has PRF,PCONT or PRF,EOP.
        /// </param>
        /// <returns>
        /// True when the request goes to the alternative domain.
        /// </returns>
        public bool RequestIsAlternative(bool stepEnds)
        {
            return _this.Alternative && _unit.RequestsFollowPrefix(stepEnds);
        }

        /// <summary>
        /// True for an address inside the data of an operand with the ALT prefix.
        /// </summary>
        /// <remarks>
        /// The prefetch does not know how long a string or a decimal field is. Its microprogram reads the second word of the descriptor and the data, and
        /// nothing else, so everything outside the two words of the descriptor is data.
        /// </remarks>
        /// <param name="address">
        /// Logical data address.
        /// </param>
        /// <returns>
        /// False for its descriptor and for everything else.
        /// </returns>
        public bool IsAlternativeData(uint address)
        {
            if (_unit.HasOperand && _unit.Operand.ImplicitDescriptor && _this.Alternative)
            {
                return address - _unit.Operand.Address >= DescriptorBytes;
            }

            return _unit.HasOperand && ((_this.Alternative && _this.Holds(address)) || (_first.Alternative && _first.Holds(address)));
        }

        /// <summary>The operand is a constant (COND,CONOP).</summary>
        public bool OperandIsConstant => _unit.HasOperand && Selected.Constant;

        /// <summary>
        /// The bytes of the operation code that <see cref="Take"/> read: one byte, or two with the first in the upper byte.
        /// </summary>
        public int CodeBytes => _unit.CodeBytes;

        /// <summary>
        /// <see cref="Take"/> read the operation code whole. False after a page fault in it.
        /// </summary>
        public bool CodeIsRead => _unit.CodeIsRead;

        /// <summary>
        /// PRF,START: the prefetch begins at an address and reads the operation code. <see cref="Take"/> goes on with the rest.
        /// </summary>
        /// <param name="address">
        /// The address of the instruction.
        /// </param>
        /// <returns>
        /// False when the page is missing.
        /// </returns>
        public bool StartCode(uint address)
        {
            Release();
            _unit.Start(address);
            return _unit.ReadCode();
        }

        /// <summary>Next P: the first byte not used yet, or where a jump goes.</summary>
        public uint Next => _unit.Counters.Next;

        /// <summary>The address after the part of the instruction that is read; after the last step, the end of it.</summary>
        public uint End { get; private set; }

        /// <summary>A,XD,DISP: the direct address of a call or an entry point.</summary>
        /// <returns>The four bytes after the operation code.</returns>
        public uint ReadDirectAddress()
        {
            if (!_unit.Format.DirectAddress)
            {
                throw new InvalidOperationException($"A,XD,DISP: operation code {Convert.ToString(_unit.OperationCode, 8)}B has no direct address");
            }

            return _unit.DirectAddress;
        }

        /// <summary>True until the microprogram of a jump has given PRF,CEOPT or PRF,CEOPF.</summary>
        public bool JumpWanted { get; private set; }

        /// <summary>
        /// The microprogram of a jump has given PRF,CEOPT or PRF,CEOPF: the prefetch goes on with the next instruction.
        /// </summary>
        public bool JumpEnded { get; private set; }

        /// <summary>
        /// The instruction is a loop that has ended with PRF,CEOPT or PRF,CEOPF, so P has moved and the index is still to be stored: LOOP, bit 57 of
        /// the control memory of the prefetch (5104 sheet 5). That memory has not been read out. That the bit is on in the step that moves P,
        /// and not before, follows from the trap routine: it takes saved P for every data fault with this bit (011102B, 011107B), also
        /// for one on a read, and a loop that meets a fault when it reads its index has to start again at P.
        /// </summary>
        public bool LoopEnded => Active && JumpEnded && _unit.Format.IsLoop;

        /// <summary>True when the result goes to a register, so that no memory request is made.</summary>
        public bool ResultGoesToRegister => !ResultToOperand || Selected.Register;

        private bool ResultToOperand => _unit.HasOperand && _unit.Step.Result != ResultPlace.CodeRegister;

        // What the instruction does with the operand of this step.
        private OperandAccess Access => _unit.Format.Operands[_unit.Step.Operand].Access;

        /// <summary>
        /// The prefetch lets go of the instruction.
        /// </summary>
        public void Release()
        {
            Active = false;
            _this = default;
            _first = default;
            _toPresent = false;
            _operandMissing = false;
            _descriptorToFinish = false;
            DescriptorSelected = false;
            TrapsNextWord = false;
            _presented = false;
            _sourceLeast = false;
            _resultLeast = false;
            JumpWanted = false;
            JumpEnded = false;
        }

        /// <summary>PRF,CLEAR: no operand is presented any more.</summary>
        public void Cleared()
        {
            _presented = false;
        }

        /// <summary>A trap clears the descriptor select (STRAP, 5111 sheet 2).</summary>
        public void Trapped()
        {
            TrapsNextWord = false;
            _presented = false;
            DescriptorSelected = false;
        }

        /// <summary>
        /// Takes the instruction at an address.
        /// </summary>
        /// <param name="address">
        /// Program address of the operation code.
        /// </param>
        /// <returns>
        /// <c>false</c> when a page with the instruction or with an address is missing.
        /// </returns>
        public bool Take(uint address)
        {
            Release();
            if (!_unit.HoldsCodeAt(address))
            {
                _unit.Start(address);
            }

            if (!_unit.TakeNext(false))
            {
                return false;
            }

            Active = true;
            JumpWanted = _unit.Format.DisplacementBytes != 0 && !_unit.Format.JumpsAlone;
            End = _unit.Format.JumpsAlone ? _unit.AfterDisplacement : _unit.Counters.Next;
            InstructionsTaken++;
            if (_unit.HasOperand)
            {
                OperandInstructionsTaken++;
                BringOperand(false);
            }

            _toPresent = true;
            return true;
        }

        // The prefetch has worked out an operand: its data is fetched. The address goes to EA2, and to EA1 unless the word has EA1INH.
        // That is how the address of a destination that comes first stays in EA1 (000071B, 000073B and 001154B).
        private void BringOperand(bool ea1Inhibited)
        {
            OperandUnit operand = _unit.Operand;
            _dataArrived = false;
            _this = new Kept
            {
                Register = operand.RegisterOperand,
                Constant = operand.ConstantOperand,
                Alternative = operand.Alternative,
                Number = operand.RegisterNumber,
                Type = operand.Type,
            };
            if (operand.Type == OperandType.Bit && !operand.Descriptor)
            {
                // The first words of the bit instructions use A,BMR (000001B, 000033B, 000141B) and no
                // microword has loaded it, so the prefetch does.
                _regs.Bmr = (uint)operand.BitNumber;
            }

            // SCE stops the request of the prefetch (DRQSTP, 13G on 5109 sheet 5).
            if (_this.Memory && !OperandIsIllegal && !IndexDoesNotFit)
            {
                FetchOperand(ea1Inhibited);
            }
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
            _presented = _unit.HasOperand;

            // PFIRST: the operand of the first step is there before the jump through the map. INIT, CALL and the entry points begin with steps without
            // an operand, and their first operand comes to a microprogram that is running.
            bool first = !_unit.HasOperand || (_unit.Step.Operand == 0 && _unit.Format.OwnOperands != 0 && !_unit.Format.Steps[0].Empty);
            if (OperandIsIllegal || IndexDoesNotFit)
            {
                // The trap comes when the next word is loaded: STRAP stops its destination clocks (5107
                // sheet 4) and WARN its memory request (5109 sheet 5), so nothing is stored. The index scaling error goes
                // through the same gate (XSE and IOS at 26H, 5109 sheet 5).
                _regs.S2 |= (uint)(OperandIsIllegal ? S2TrapStatus.IllegalOperandSpecifier : S2TrapStatus.IndexScalingError);
                TrapsNextWord = true;
                return false;
            }

            if (_unit.HasOperand && operand.Descriptor)
            {
                // The prefetch has read the first word of the descriptor, the length. The microprogram
                // reads the address and does the rest.
                _regs.StageMemData(_data);
                DescriptorSelected = true;

                // An argument of a call takes the words for an operand that is read: they work with EA2 and leave EA1, which points
                // into the new frame then (002441B). Those for an address read the descriptor at EA1 (000575B).
                bool argument = _unit.Step.Operand >= _unit.Format.OwnOperands;
                entry = HardwareBranch.EntryForDescriptor(argument ? OperandAccess.Read : Access, first);
                return true;
            }

            if (!_unit.HasOperand || !operand.ConstantOperand)
            {
                if (_unit.HasOperand && _dataArrived && _unit.Format.Operands[_unit.Step.Operand].OwnRequests)
                {
                    // The same, but the microprogram does not use it.
                    _regs.MemData = _data;
                }
                else if (_unit.HasOperand && _dataArrived)
                {
                    // The data of the prefetch's own request comes to the data-in register, like that of a microword. W,PMEM waits for it.
                    _regs.StageMemData(_data);
                }

                return false;
            }

            _regs.StageMemData(operand.Data);
            _regs.Constant = operand.DataLeast;
            if (!HardwareBranch.IsWantedForConstant(operand.Type, operand.Treatment))
            {
                return false;
            }

            entry = HardwareBranch.EntryForConstant(operand.Treatment, first);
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

        /// <summary>
        /// The last word for a descriptor operand: the address of the element is in EA2. It is in EA1 too, except for a later
        /// operand that is read (EA1INH in 000566B), where EA1 may hold the address of the destination.
        /// </summary>
        public void DescriptorReady()
        {
            if (!_descriptorToFinish)
            {
                return;
            }

            _descriptorToFinish = false;
            _this.Address = _regs.Ea2;
            _this.AddressIsKnown = true;
            _data = _regs.MemData;                      // the element, or its most significant half
            if (Access == OperandAccess.Address)
            {
                _engine.Mem.PresentDataAddress(_regs.Ea2);
            }
        }

        /// <summary>The number of bytes of a memory request with the type from the prefetch.</summary>
        /// <param name="type">The type of the microword, for an instruction without an operand.</param>
        /// <returns>1, 2 or 4.</returns>
        public int OperandBytes(int type)
        {
            return BytesOf(_unit.HasOperand ? Selected.Type : (OperandType)type);
        }

        /// <summary>PRF,PCONT or PRF,FADC inside an instruction: the next step.</summary>
        /// <param name="ea1Inhibited">The word has EA1INH.</param>
        /// <param name="anotherFollows">PRF,FADC: one more operand follows.</param>
        public void NextStep(bool ea1Inhibited, bool anotherFollows = false)
        {
            Kept before = _this;
            bool beforeIsFirst = _unit.HasOperand && _unit.Step.Operand == 0;
            bool finished = _unit.NextStep(anotherFollows);
            End = _unit.Counters.Next;
            if (_unit.Step.BringsOperand)
            {
                if (beforeIsFirst)
                {
                    _first = before;
                }

                _sourceLeast = false;
                _resultLeast = false;
                if (!finished)
                {
                    // A memory fault while the operand was worked out. The trap is forced before the next word, and
                    // the instruction is then started again.
                    _operandMissing = true;
                    return;
                }

                BringOperand(ea1Inhibited);
                _toPresent = true;
                return;
            }

            // A step that only stores brings nothing, but its trap comes in the same way.
            _toPresent = _unit.HasOperand && ConstantIsWritten;
            if (_unit.HasOperand && _unit.Operand.Type == OperandType.Bit && Access == OperandAccess.Write && _this.Memory)
            {
                // Store bit, 001116B: the old byte, to change one bit of it.
                Request(_this.Address, 1, DataIsAlternative);
                if (_dataArrived)
                {
                    _regs.StageMemData(_data);
                }
            }
        }

        /// <summary>PRF,CEOPT and PRF,CEOPF: next P is the address to jump to, or the one after the jump.</summary>
        /// <param name="branch">True when the jump is taken.</param>
        /// <remarks>In an entry point it is the way to the arguments of the call, at the address in DP, or past them.</remarks>
        public void EndWithBranch(bool branch)
        {
            if (_unit.Format.Arguments == ArgumentPlace.InTheCaller)
            {
                if (branch)
                {
                    _unit.TakeArguments(_regs.Dp);
                }
                else
                {
                    _unit.EndWithoutArguments();
                }

                return;
            }

            if (_unit.Format.DisplacementBytes == 0)
            {
                _unit.EndWithoutDisplacement(branch);
                return;
            }

            _unit.TakeJump(branch);
            JumpWanted = false;
            JumpEnded = true;
            JumpsTaken++;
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
            if (Access == OperandAccess.Write)
            {
                // A store: the register named in the code, as in ReadB (000014B).
                RequireRegister("ORB in a store");
                return _regs.Al[_unit.Register];
            }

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

            if (_operandMissing)
            {
                throw new InvalidOperationException("an operand is used that met a memory fault: the trap system was off");
            }

            if (OperandIsIllegal || IndexDoesNotFit)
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
            if (Access == OperandAccess.Write && (operand.Type == OperandType.Double || !_unit.SecondStep))
            {
                RequireRegister("ORB in a store");
                return ReadRegister(_unit.Register, _unit.Format.Type, least);
            }

            return operand.RegisterOperand ? ReadRegister(operand.RegisterNumber, operand.Type, least)
                : operand.ConstantOperand ? ReadConstant(least)
                : ReadMemory();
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

            // DLEAST turns round at each word: D SWAP stores most, least, most, least with no new operand between
            // (002023B to 002026B).
            bool least = _resultLeast;
            _resultLeast = ResultIsDouble && !least;
            if (!ResultToOperand)
            {
                RequireRegister("ORD");
                WriteRegister(_unit.Register, ResultType, value, least);
            }
            else if (Selected.Register)
            {
                WriteRegister(Selected.Number, Selected.Type, value, least);
            }
        }

        /// <summary>ORD in a word that takes a 64-bit result from the float unit: both halves at once.</summary>
        /// <param name="most">The most significant half.</param>
        /// <param name="least">The least significant half.</param>
        public void WriteDPair(uint most, uint least)
        {
            if (!ResultGoesToRegister)
            {
                throw new InvalidOperationException("a 64-bit result for memory in one word: a word writes only 32 bits");
            }

            int number = ResultToOperand ? Selected.Number : _unit.Register;
            _regs.Am[number] = most;
            _regs.Al[number] = least;
            _resultLeast = true;
        }

        private void FetchOperand(bool ea1Inhibited)
        {
            uint address = _unit.Operand.Address;
            if (!ea1Inhibited)
            {
                _regs.Ea1 = address;
            }

            _regs.Ea2 = address;
            if (_unit.Operand.ImplicitDescriptor && _unit.Operand.Alternative && _unit.Format.Operands.Length != 1)
            {
                // "Only the byte string is found in the alternative domain" (14.1). The words that read and write the strings have no
                // ORMEM. The prefetch keeps one prefix for such requests (12A, 5018 sheet 5), and with two operands it is not known which.
                throw new NotImplementedException($"a string or a decimal number with the ALT prefix and another operand at P {Convert.ToString(_regs.P, 8)}B: the microprogram moves it with requests without ORMEM, and which of the prefixes they follow is not known");
            }

            if (_unit.Operand.Descriptor || _unit.Operand.ImplicitDescriptor)
            {
                // The length of the array. A descriptor comes from the current domain: DSCAD stops ALT at
                // gate 22D (5104 sheet 4).
                Request(address, 4, _engine.Mem.DataAltDefault);
                return;
            }

            _this.Address = address;
            _this.AddressIsKnown = true;
            switch (Access)
            {
                case OperandAccess.Address:
                    _engine.Mem.PresentDataAddress(address);
                    break;
                case OperandAccess.Read:
                    // A fault raises the memory trap; the instruction is then started again.
                    Request(address, BytesOf(_this.Type), DataIsAlternative);
                    break;
                case OperandAccess.ReadWrite:
                    Request(address, BytesOf(_this.Type), DataIsAlternative);
                    break;
                default:
                    // The operand is only written, so the prefetch makes no request. The word that stores it meets the fault, and the
                    // microprogram starts the instruction again at saved P (011103B).
                    break;
            }
        }

        private void Request(uint address, int bytes, bool alternative)
        {
            if (_engine.Trap.PrefetchDataWaits)
            {
                // The trap comes in the next word, and the microprogram starts this instruction from the beginning.
                _dataArrived = false;
                _data = 0;
                return;
            }

            NoteRequest();
            _dataArrived = _engine.Mem.ChannelRead(_regs.Dmm, address, bytes, out _data, alternative);
        }

        // The clock of ATDLY (6F, 5019 sheet 6). A fault that is latched stops the requests (EPSTOP).
        private void NoteRequest()
        {
            if (!_regs.Dmm.Locked)
            {
                _regs.RequestWasForNext = _regs.WordHasEop;
            }
        }

        // The prefetch's own request for the data, and the default of the memory modus register (5109 sheet 2).
        private bool DataIsAlternative => _engine.Mem.DataAltDefault || _this.Alternative;

        // ORB for an operand in memory is the data-in register, also when the microprogram has read something itself since the
        // operand came: the least half of a double (000003B), and the start of a string, which 004213B takes with B,DATA and
        // 004243B with ORB.
        private uint ReadMemory()
        {
            if (_toPresent)
            {
                throw new InvalidOperationException("an operand is read before the prefetch command that presents it");
            }

            return _regs.MemData;
        }

        private uint ReadConstant(bool least)
        {
            if (_toPresent)
            {
                throw new InvalidOperationException("a constant is read before the prefetch command that presents it");
            }

            return least ? _regs.Constant : _regs.MemData;
        }

        private static int BytesOf(OperandType type)
        {
            return type switch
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
            if (_engine.Trap.PrefetchDataWaits)
            {
                value = 0;
                return false;
            }

            NoteRequest();
            return _engine.Mem.ChannelRead(_regs.Dmm, address, 4, out value, _engine.Mem.DataAltDefault);
        }

        void IOperandPorts.InstructionBegins(uint address)
        {
            _engine.Trap.InstructionBegins(address);
        }

        uint IOperandPorts.B => _regs.B;

        uint IOperandPorts.R => _regs.R;

        uint IOperandPorts.Index(int number)
        {
            return _regs.X[number];
        }
    }
}
