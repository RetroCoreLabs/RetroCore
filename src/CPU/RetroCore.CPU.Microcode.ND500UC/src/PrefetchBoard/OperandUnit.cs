//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC.PrefetchBoard
{
    /// <summary>What the operand unit reaches outside its own board.</summary>
    public interface IOperandPorts
    {
        /// <summary>Reads instruction bytes, most significant first.</summary>
        /// <param name="address">Program address of the first byte.</param>
        /// <param name="bytes">1, 2 or 4.</param>
        /// <param name="value">The bytes, right-aligned.</param>
        /// <returns>False when the read faulted.</returns>
        bool ReadInstruction(uint address, int bytes, out uint value);

        /// <summary>
        /// Reads the address word of an indirect operand. Always from the current domain,
        /// also under an ALT prefix (ND-05.009.4, 8.14).
        /// </summary>
        /// <param name="address">Data address of the word.</param>
        /// <param name="value">The word.</param>
        /// <returns>False when the read faulted.</returns>
        bool ReadAddressWord(uint address, out uint value);

        /// <summary>
        /// The clock of next P (NPCK): bytes of the program from this address on have been used.
        /// </summary>
        /// <param name="address">
        /// Next P before the clock.
        /// </param>
        void ProgramBytesUsed(uint address);

        /// <summary>The B register as it is now.</summary>
        uint B { get; }

        /// <summary>The R register as it is now.</summary>
        uint R { get; }

        /// <summary>An index register as it is now.</summary>
        /// <param name="number">0 to 3 for R1 to R4.</param>
        /// <returns>The register.</returns>
        uint Index(int number);
    }

    /// <summary>The next thing the operand unit has to do.</summary>
    public enum OperandStep : byte
    {
        /// <summary>No operand started.</summary>
        Idle = 0,

        /// <summary>Take an address code or a prefix.</summary>
        AddressCode = 1,

        /// <summary>Take the data part that follows the address code.</summary>
        DataPart = 2,

        /// <summary>Take the second word of an 8-byte constant.</summary>
        DataPartLeast = 3,

        /// <summary>Address arithmetic: base plus displacement.</summary>
        AddBase = 4,

        /// <summary>Read the address word of an indirect operand.</summary>
        ReadAddressWord = 5,

        /// <summary>Address arithmetic: plus the scaled index.</summary>
        AddIndex = 6,

        /// <summary>The operand is ready.</summary>
        Done = 7,

        /// <summary>The specifier is not legal.</summary>
        IllegalOperand = 8,
    }

    /// <summary>
    /// Works out ONE operand of an instruction, one operation at a time.
    /// </summary>
    /// <remarks>
    /// <para>Registers are read in the step that uses them, never earlier. A step whose
    /// memory read faults changes nothing, so the same step can be run again.</para>
    /// <para>A descriptor operand ends with the address of the DESCRIPTOR and the
    /// <see cref="Descriptor"/> signal. The board does no more than that: the K flag and the
    /// descriptor range trap are commands of the main microprogram (ND-05.012.01,
    /// flag (K) and descriptor range (DR) control).</para>
    /// <para>The steps are operations, not clock cycles. How many cycles the board used for
    /// each is not known.</para>
    /// </remarks>
    public sealed class OperandUnit
    {
        private readonly IOperandPorts _ports;
        private OperandSpecifier _specifier;
        private bool _noAlternative;

        /// <summary>Creates the unit.</summary>
        /// <param name="ports">Memory and registers.</param>
        public OperandUnit(IOperandPorts ports)
        {
            _ports = ports;
        }

        /// <summary>The step that runs next.</summary>
        public OperandStep Next { get; private set; }

        /// <summary>Program address of the next byte to take.</summary>
        public uint NextByte { get; private set; }

        /// <summary>The type the instruction gives this operand (OPTYP of PSTAT).</summary>
        public OperandType Type { get; private set; }

        /// <summary>The operand is a register (REGOP of PSTAT).</summary>
        public bool RegisterOperand => _specifier.Class == OperandClass.Register;

        /// <summary>The operand is a constant (CONOP of PSTAT).</summary>
        public bool ConstantOperand => _specifier.Class == OperandClass.Constant;

        /// <summary>The operand has a descriptor prefix (DESC of PSTAT).</summary>
        public bool Descriptor { get; private set; }

        /// <summary>
        /// The operand of a string instruction: "the descriptor addressing format is implicit" (ND-05.009.4, 14.1). It is
        /// worked out as after a DESC prefix: it ends with the address of the descriptor, and its index counts in descriptors.
        /// There is no index register to take the element with; the microprogram uses I1 and I2.
        /// </summary>
        public bool ImplicitDescriptor { get; private set; }

        /// <summary>Index register of the descriptor prefix, 0 to 3 (DX of PSTAT).</summary>
        public int DescriptorRegister { get; private set; }

        /// <summary>The operand is on the alternative domain.</summary>
        public bool Alternative { get; private set; }

        /// <summary>Register number 0 to 3 of a register operand.</summary>
        public int RegisterNumber => _specifier.RegisterIndex;

        /// <summary>The address: of the operand, or of its descriptor.</summary>
        public uint Address { get; private set; }

        /// <summary>
        /// Bit number of a bit operand inside its byte. Without an index it is 0, the rightmost
        /// bit (ND-05.009.4, 7.2.1). An index counts from the left: 7 - REM(index/8) (chapter 10).
        /// </summary>
        public int BitNumber { get; private set; }

        /// <summary>
        /// The data part. For a constant shorter than a word this is the sign-extended
        /// value; for an 8-byte constant it is the most significant word.
        /// </summary>
        public uint Data { get; private set; }

        /// <summary>The least significant word of an 8-byte constant.</summary>
        public uint DataLeast { get; private set; }

        /// <summary>What Table 13 of ND-05.009.4 asks for this constant.</summary>
        public ConstantTreatment Treatment { get; private set; }

        /// <summary>The scaled index did not fit in 32 bits (trap condition XSE).</summary>
        public bool IndexScalingError { get; private set; }

        /// <summary>Starts on the operand whose specifier is at an address.</summary>
        /// <param name="at">Program address of the address code.</param>
        /// <param name="type">Operand type from the instruction.</param>
        /// <param name="implicitDescriptor">The operand of a string instruction.</param>
        /// <param name="noAlternative">The prefix ALT is illegal for this operand.</param>
        public void Start(uint at, OperandType type, bool implicitDescriptor = false, bool noAlternative = false)
        {
            _noAlternative = noAlternative;
            _specifier = default;
            NextByte = at;
            Type = type;
            Descriptor = false;
            ImplicitDescriptor = implicitDescriptor;
            DescriptorRegister = 0;
            Alternative = false;
            Address = 0;
            BitNumber = 0;
            Data = 0;
            DataLeast = 0;
            Treatment = ConstantTreatment.None;
            IndexScalingError = false;
            Next = OperandStep.AddressCode;
        }

        /// <summary>Runs the step in <see cref="Next"/>.</summary>
        /// <returns>
        /// False when a memory read faulted; nothing has changed and the step is still
        /// the next one.
        /// </returns>
        public bool Step()
        {
            switch (Next)
            {
                case OperandStep.AddressCode:
                    return TakeAddressCode();
                case OperandStep.DataPart:
                    return TakeDataPart();
                case OperandStep.DataPartLeast:
                    if (!_ports.ReadInstruction(NextByte, 4, out uint least))
                    {
                        return false;
                    }

                    DataLeast = least;
                    NextByte += 4;
                    Next = OperandStep.Done;
                    return true;
                case OperandStep.AddBase:
                    Address = BaseValue() + Data;
                    Next = _specifier.Indirect ? OperandStep.ReadAddressWord : AfterAddress();
                    return true;
                case OperandStep.ReadAddressWord:
                    if (!_ports.ReadAddressWord(Address, out uint word))
                    {
                        return false;
                    }

                    Address = word;
                    Next = AfterAddress();
                    return true;
                case OperandStep.AddIndex:
                    AddIndex();
                    Next = OperandStep.Done;
                    return true;
                default:
                    return true;
            }
        }

        private bool TakeAddressCode()
        {
            if (!_ports.ReadInstruction(NextByte, 1, out uint code))
            {
                return false;
            }

            NextByte++;
            OperandSpecifier s = OperandSpecifier.Decode((byte)code);
            switch (s.Class)
            {
                case OperandClass.AlternativePrefix:
                    // The only legal pair of prefixes is ALT(DESC(...)), in that order.
                    if (Alternative || Descriptor || _noAlternative)
                    {
                        Next = OperandStep.IllegalOperand;
                    }

                    Alternative = true;
                    return true;
                case OperandClass.DescriptorPrefix:
                    // "A DESC prefix is not allowed" on a string (14.1).
                    if (Descriptor || ImplicitDescriptor)
                    {
                        Next = OperandStep.IllegalOperand;
                        return true;
                    }

                    Descriptor = true;
                    DescriptorRegister = s.RegisterIndex;
                    return true;
                case OperandClass.Illegal:
                    Next = OperandStep.IllegalOperand;
                    return true;
                default:
                    break;
            }

            _specifier = s;
            if (s.Class != OperandClass.Memory && (Alternative || Descriptor || ImplicitDescriptor))
            {
                // A register or a constant takes no prefix. For a string this is INFERRED: a descriptor is 8 bytes in memory, and
                // the string microprograms use its address without asking what the operand is.
                Next = OperandStep.IllegalOperand;
            }
            else if (s.Class == OperandClass.Register)
            {
                Next = OperandStep.Done;
            }
            else if (s.Class == OperandClass.Constant)
            {
                Treatment = OperandSpecifier.TreatConstant(Type, s.DataBytes);
                if (s.DataBytes != 0)
                {
                    // The data part of a constant that is illegal for the type is still
                    // part of the instruction; the caller looks at Treatment.
                    Next = OperandStep.DataPart;
                }
                else
                {
                    Data = (uint)((s.Short << 26) >> 26);
                    Next = OperandStep.Done;
                }
            }
            else if (s.DataBytes != 0)
            {
                Next = OperandStep.DataPart;
            }
            else
            {
                // A short displacement counts words.
                Data = (uint)s.Short * 4;
                Next = OperandStep.AddBase;
            }

            return true;
        }

        private bool TakeDataPart()
        {
            int bytes = _specifier.DataBytes == 8 ? 4 : _specifier.DataBytes;
            if (!_ports.ReadInstruction(NextByte, bytes, out uint value))
            {
                return false;
            }

            NextByte += (uint)bytes;
            if (_specifier.Class == OperandClass.Constant)
            {
                Data = bytes == 1 ? (uint)(sbyte)value : bytes == 2 ? (uint)(short)value : value;
                Next = _specifier.DataBytes == 8 ? OperandStep.DataPartLeast : OperandStep.Done;
            }
            else
            {
                // Displacements are unsigned.
                Data = value;
                Next = OperandStep.AddBase;
            }

            return true;
        }

        private uint BaseValue()
        {
            return _specifier.Base switch
            {
                OperandBase.B => _ports.B,
                OperandBase.R => _ports.R,
                OperandBase.Index => _ports.Index(_specifier.RegisterIndex),
                _ => 0,
            };
        }

        private OperandStep AfterAddress()
        {
            return _specifier.PostIndexed ? OperandStep.AddIndex : OperandStep.Done;
        }

        private void AddIndex()
        {
            int index = (int)_ports.Index(_specifier.RegisterIndex);

            // Inside a descriptor prefix the elements are descriptors, 8 bytes each,
            // whatever the type of the instruction.
            bool descriptor = Descriptor || ImplicitDescriptor;
            if (Type == OperandType.Bit && !descriptor)
            {
                BitNumber = 7 - (index & 7);
                Address += (uint)(index >> 3);
                return;
            }

            long scaled = (long)index * (descriptor ? 8 : BytesOf(Type));

            // XSE: "the index exceeds 32 bits after post-index scaling". The index is
            // signed (8.2.2), and so is the test: the PROM for it (5109 sheet 6, 19B) sees index bits 28 to 31, and times 8, the largest
            // factor, loses only bits 29 to 31. Bit 28 is needed for nothing but the sign. INFERRED from the ND-500/2.
            IndexScalingError = scaled != (int)scaled;
            Address += (uint)scaled;
        }

        private static int BytesOf(OperandType type)
        {
            return type switch
            {
                OperandType.Byte => 1,
                OperandType.Halfword => 2,
                OperandType.Double => 8,
                _ => 4,
            };
        }
    }
}
