//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common.SoftFloat;

namespace RetroCore.CPU.Intelx86.MathUnit
{
    /// <summary>
    /// Called when the math unit's FERR# output changes.
    /// </summary>
    /// <param name="asserted">
    /// True when FERR# goes active (an unmasked floating-point error is pending), false when it
    /// goes inactive again (FNINIT, FNCLEX, or a load of a status word without the error).
    /// </param>
    public delegate void MathErrorLineHandler(bool asserted);

    /// <summary>
    /// The x87 floating-point unit of an i486 DX: eight 80-bit registers used as a stack, the
    /// control, status and tag words, and the pointers to the last instruction and operand.
    /// </summary>
    /// <remarks>
    /// <para>The arithmetic runs on the 80-bit extended format through the SoftFloat translation
    /// (<see cref="ExtF80"/>), with SoftFloat's 8086 rules for NaNs, and with the precision
    /// control field passed as SoftFloat's rounding precision. No host floating-point type is used:
    /// a host double holds a 53-bit significand, the extended format 64.</para>
    /// <para>A processor without this unit (the 486 SX, the 386 without an 80387) has none: the
    /// CPU state then holds null and ESC instructions behave as before
    /// (<see cref="Cpu8086.FitMathUnit"/>).</para>
    /// <para>The registers are kept by physical number (R0 to R7); ST(i) is register
    /// (TOP + i) mod 8. The tag of each register is kept in the 2-bit form the tag word shows
    /// (00 valid, 01 zero, 10 special, 11 empty) and is set from the value on every write.</para>
    /// </remarks>
    public sealed class X87MathUnit
    {
        /// <summary>
        /// Tag value: the register holds a normal finite number.
        /// </summary>
        internal const int TagValid = 0;

        /// <summary>
        /// Tag value: the register holds a zero.
        /// </summary>
        internal const int TagZero = 1;

        /// <summary>
        /// Tag value: the register holds a NaN, an infinity, a denormal or an unsupported format.
        /// </summary>
        internal const int TagSpecial = 2;

        /// <summary>
        /// Tag value: the register is empty.
        /// </summary>
        internal const int TagEmpty = 3;

        /// <summary>
        /// Status word: invalid operation (IE).
        /// </summary>
        internal const ushort SwInvalid = 0x0001;

        /// <summary>
        /// Status word: denormal operand (DE).
        /// </summary>
        internal const ushort SwDenormal = 0x0002;

        /// <summary>
        /// Status word: zero divide (ZE).
        /// </summary>
        internal const ushort SwZeroDivide = 0x0004;

        /// <summary>
        /// Status word: overflow (OE).
        /// </summary>
        internal const ushort SwOverflow = 0x0008;

        /// <summary>
        /// Status word: underflow (UE).
        /// </summary>
        internal const ushort SwUnderflow = 0x0010;

        /// <summary>
        /// Status word: precision, the result was rounded (PE).
        /// </summary>
        internal const ushort SwPrecision = 0x0020;

        /// <summary>
        /// Status word: stack fault (SF), set with IE on a stack overflow or underflow.
        /// </summary>
        internal const ushort SwStackFault = 0x0040;

        /// <summary>
        /// Status word: error summary (ES), set while an unmasked exception flag is set.
        /// </summary>
        internal const ushort SwErrorSummary = 0x0080;

        /// <summary>
        /// Status word: condition code C0.
        /// </summary>
        internal const ushort SwC0 = 0x0100;

        /// <summary>
        /// Status word: condition code C1.
        /// </summary>
        internal const ushort SwC1 = 0x0200;

        /// <summary>
        /// Status word: condition code C2.
        /// </summary>
        internal const ushort SwC2 = 0x0400;

        /// <summary>
        /// Status word: condition code C3.
        /// </summary>
        internal const ushort SwC3 = 0x4000;

        /// <summary>
        /// Status word: busy (B), a copy of ES on the 387 and later.
        /// </summary>
        internal const ushort SwBusy = 0x8000;

        /// <summary>
        /// The six exception flag bits of the status word, and the six mask bits of the control
        /// word, which sit at the same positions.
        /// </summary>
        internal const ushort ExceptionBits = 0x003F;

        /// <summary>
        /// The physical registers' sign and biased exponent (bit 15 sign, bits 14-0 exponent).
        /// </summary>
        private readonly ushort[] _signExp = new ushort[8];

        /// <summary>
        /// The physical registers' 64-bit significands, integer bit included.
        /// </summary>
        private readonly ulong[] _significand = new ulong[8];

        /// <summary>
        /// The 2-bit tag of each physical register.
        /// </summary>
        private readonly byte[] _tag = new byte[8];

        /// <summary>
        /// The FERR# output, as last reported.
        /// </summary>
        private bool _ferr;

        /// <summary>
        /// Called when FERR# changes; the board wires it to its error interrupt (IRQ 13 on the
        /// PC/AT). Null when nothing is wired.
        /// </summary>
        public MathErrorLineHandler? OnMathErrorLineChanged { get; set; }

        /// <summary>
        /// Gets or sets the control word. Bits 0-5 mask the six exceptions, bits 8-9 are the
        /// precision control, bits 10-11 the rounding control, bit 12 the infinity control (kept,
        /// with no effect on the 387 and later).
        /// </summary>
        public ushort ControlWord { get; set; }

        /// <summary>
        /// Gets or sets the status word without the TOP field (bits 11-13 read as 0 here; see
        /// <see cref="StatusWordWithTop"/>).
        /// </summary>
        internal ushort Status { get; set; }

        /// <summary>
        /// Gets or sets the stack top, 0 to 7.
        /// </summary>
        public int Top { get; set; }

        /// <summary>
        /// Gets or sets the IGNNE# input: while it is active, a pending unmasked error does not
        /// stop the next waiting floating-point instruction (CR0.NE = 0 only). The PC/AT board
        /// drives it from a write to port F0h.
        /// </summary>
        public bool IgnoreNumericError { get; set; }

        /// <summary>
        /// Gets or sets the exception bits raised by the instruction now running, so the
        /// instruction can decide at its end whether FERR# goes active at once.
        /// </summary>
        internal ushort RaisedThisInstruction { get; set; }

        /// <summary>
        /// Gets the status word as FSTSW stores it, with TOP in bits 11-13.
        /// </summary>
        public ushort StatusWordWithTop => (ushort)((Status & 0xC7FF) | ((Top & 7) << 11));

        /// <summary>
        /// Gets the tag word as FSTENV stores it, two bits per physical register.
        /// </summary>
        public ushort TagWord
        {
            get
            {
                int word = 0;
                for (int i = 0; i < 8; i++)
                {
                    word |= (_tag[i] & 3) << (i * 2);
                }
                return (ushort)word;
            }
        }

        /// <summary>
        /// Gets or sets the offset of the last non-control floating-point instruction (FIP).
        /// </summary>
        public uint LastInstructionOffset { get; set; }

        /// <summary>
        /// Gets or sets the code segment selector of the last non-control instruction (FCS).
        /// </summary>
        public ushort LastInstructionSelector { get; set; }

        /// <summary>
        /// Gets or sets the 11-bit opcode of the last non-control instruction: the low three bits
        /// of the ESC byte in bits 8-10 and the ModR/M byte in bits 0-7.
        /// </summary>
        public ushort LastOpcode { get; set; }

        /// <summary>
        /// Gets or sets the offset of the last memory operand (FDP).
        /// </summary>
        public uint LastOperandOffset { get; set; }

        /// <summary>
        /// Gets or sets the data segment selector of the last memory operand (FDS).
        /// </summary>
        public ushort LastOperandSelector { get; set; }

        /// <summary>
        /// Gets a value indicating whether FERR# is active.
        /// </summary>
        public bool MathErrorLine => _ferr;

        /// <summary>
        /// Puts the unit in its state after a hardware RESET: the state FINIT gives.
        /// </summary>
        /// <remarks>
        /// i486 DX data sheet (October 1992), section 6.5 and Table 6.2, and the i486
        /// Programmer's Reference Manual (1992) Table 10-1: after RESET with the built-in self-test
        /// the math unit holds what FINIT gives (control word 037Fh, status word 0, tag word
        /// FFFFh, pointers 0) and the register contents are undefined; without the self-test its
        /// registers are "unchanged" and the status bits undefined until the first FINIT (Table
        /// 6-4). A power-on has no earlier state to keep, so the unit starts here as after the
        /// self-test, with the registers +0.0; a later RESET keeps the registers.
        /// </remarks>
        public void Reset()
        {
            Initialize();
        }

        /// <summary>
        /// Clears the eight registers to +0.0, as a power-on finds them here (see
        /// <see cref="Reset"/>).
        /// </summary>
        public void ClearRegisters()
        {
            for (int i = 0; i < 8; i++)
            {
                _signExp[i] = 0;
                _significand[i] = 0;
            }
        }

        /// <summary>
        /// FNINIT: control word 037Fh (every exception masked, 64-bit precision, round to
        /// nearest), status word 0, every register empty, the pointers cleared. The register
        /// contents are left as they are.
        /// </summary>
        public void Initialize()
        {
            ControlWord = 0x037F;
            Status = 0;
            Top = 0;
            for (int i = 0; i < 8; i++)
            {
                _tag[i] = TagEmpty;
            }
            ClearPointers();
            UpdateErrorLine();
        }

        /// <summary>
        /// Reads physical register <paramref name="index"/>.
        /// </summary>
        /// <param name="index">
        /// The physical register number, 0 to 7.
        /// </param>
        /// <returns>
        /// The register's 80-bit value, whatever its tag.
        /// </returns>
        public Float80 ReadPhysical(int index)
        {
            return new Float80(_signExp[index & 7], _significand[index & 7]);
        }

        /// <summary>
        /// Gets the tag of physical register <paramref name="index"/>: 0 valid, 1 zero,
        /// 2 special, 3 empty.
        /// </summary>
        /// <param name="index">
        /// The physical register number, 0 to 7.
        /// </param>
        /// <returns>
        /// The 2-bit tag.
        /// </returns>
        public int GetTag(int index)
        {
            return _tag[index & 7];
        }

        /// <summary>
        /// Reads ST(<paramref name="i"/>) without any stack check.
        /// </summary>
        /// <param name="i">
        /// The stack position, 0 to 7.
        /// </param>
        /// <returns>
        /// The value in that register.
        /// </returns>
        public Float80 ReadStack(int i)
        {
            return ReadPhysical((Top + i) & 7);
        }

        /// <summary>
        /// Gets a value indicating whether ST(<paramref name="i"/>) is empty.
        /// </summary>
        /// <param name="i">
        /// The stack position, 0 to 7.
        /// </param>
        /// <returns>
        /// True when the register's tag is empty.
        /// </returns>
        public bool IsEmpty(int i)
        {
            return _tag[(Top + i) & 7] == TagEmpty;
        }

        /// <summary>
        /// Writes ST(<paramref name="i"/>) and sets its tag from the value.
        /// </summary>
        /// <param name="i">
        /// The stack position, 0 to 7.
        /// </param>
        /// <param name="value">
        /// The value to write.
        /// </param>
        public void WriteStack(int i, Float80 value)
        {
            WritePhysical((Top + i) & 7, value);
        }

        /// <summary>
        /// Writes physical register <paramref name="index"/> and sets its tag from the value.
        /// </summary>
        /// <param name="index">
        /// The physical register number, 0 to 7.
        /// </param>
        /// <param name="value">
        /// The value to write.
        /// </param>
        public void WritePhysical(int index, Float80 value)
        {
            index &= 7;
            _signExp[index] = value.SignExp;
            _significand[index] = value.Significand;
            _tag[index] = (byte)Classify(value);
        }

        /// <summary>
        /// Marks ST(<paramref name="i"/>) empty (FFREE).
        /// </summary>
        /// <param name="i">
        /// The stack position, 0 to 7.
        /// </param>
        public void Free(int i)
        {
            _tag[(Top + i) & 7] = TagEmpty;
        }

        /// <summary>
        /// Loads a whole tag word (FLDENV, FRSTOR): the tags are taken as they are written.
        /// </summary>
        /// <param name="tagWord">
        /// Two bits per physical register.
        /// </param>
        public void LoadTagWord(ushort tagWord)
        {
            for (int i = 0; i < 8; i++)
            {
                _tag[i] = (byte)((tagWord >> (i * 2)) & 3);
            }
        }

        /// <summary>
        /// Writes physical register <paramref name="index"/> without touching its tag (FRSTOR,
        /// which loads the tag word separately).
        /// </summary>
        /// <param name="index">
        /// The physical register number, 0 to 7.
        /// </param>
        /// <param name="value">
        /// The value to write.
        /// </param>
        public void LoadPhysicalKeepTag(int index, Float80 value)
        {
            index &= 7;
            _signExp[index] = value.SignExp;
            _significand[index] = value.Significand;
        }

        /// <summary>
        /// Loads a status word (FLDENV, FRSTOR): the flags, condition codes and TOP.
        /// </summary>
        /// <param name="statusWord">
        /// The status word as stored, TOP included.
        /// </param>
        public void LoadStatusWord(ushort statusWord)
        {
            Top = (statusWord >> 11) & 7;
            Status = (ushort)(statusWord & 0xC7FF);
            RecomputeErrorSummary();
        }

        /// <summary>
        /// Sets ES and B from the flags and the masks, and drives FERR# to match: an unmasked
        /// exception flag that is set makes ES (and B) 1. Used after a load of the control word
        /// or the status word.
        /// </summary>
        public void RecomputeErrorSummary()
        {
            ushort unmasked = (ushort)(Status & ~ControlWord & ExceptionBits);
            if (unmasked != 0)
            {
                Status |= SwErrorSummary | SwBusy;
            }
            else
            {
                Status &= unchecked((ushort)~(SwErrorSummary | SwBusy));
            }
            UpdateErrorLine();
        }

        /// <summary>
        /// FNCLEX: clears the six exception flags, SF, ES and B.
        /// </summary>
        public void ClearExceptions()
        {
            Status &= 0x7F00;
            UpdateErrorLine();
        }

        /// <summary>
        /// Classifies an 80-bit value into its tag.
        /// </summary>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <returns>
        /// <see cref="TagZero"/>, <see cref="TagValid"/> or <see cref="TagSpecial"/>.
        /// </returns>
        internal static int Classify(Float80 value)
        {
            int exponent = value.SignExp & 0x7FFF;
            if (exponent == 0)
            {
                return value.Significand == 0 ? TagZero : TagSpecial;   // denormal or pseudo-denormal
            }
            if (exponent == 0x7FFF)
            {
                return TagSpecial;   // infinity, NaN, pseudo-NaN, pseudo-infinity
            }
            // Bit 63 clear with a non-zero exponent is an unnormal, an unsupported format.
            return (value.Significand & 0x8000000000000000UL) != 0 ? TagValid : TagSpecial;
        }

        /// <summary>
        /// Drives FERR# from ES and reports a change.
        /// </summary>
        internal void UpdateErrorLine()
        {
            bool asserted = (Status & SwErrorSummary) != 0;
            if (asserted == _ferr)
            {
                return;
            }
            _ferr = asserted;
            OnMathErrorLineChanged?.Invoke(asserted);
        }

        /// <summary>
        /// Clears the instruction and operand pointers and the last opcode.
        /// </summary>
        private void ClearPointers()
        {
            LastInstructionOffset = 0;
            LastInstructionSelector = 0;
            LastOpcode = 0;
            LastOperandOffset = 0;
            LastOperandSelector = 0;
        }
    }
}
