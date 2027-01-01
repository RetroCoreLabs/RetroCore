//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC.PrefetchBoard
{
    /// <summary>The access codes of the operand lists in ND-05.009.4, chapter 9.</summary>
    public enum OperandAccess : byte
    {
        /// <summary>r: read.</summary>
        Read = 0,

        /// <summary>w: write.</summary>
        Write = 1,

        /// <summary>rw (and rwl): read and write.</summary>
        ReadWrite = 2,

        /// <summary>aa: only the address is wanted.</summary>
        Address = 3,
    }

    /// <summary>Where the result of a microword with ORD goes (DXEN and FDXEN of the prefetch control memory).</summary>
    public enum ResultPlace : byte
    {
        /// <summary>The register named in the operation code.</summary>
        CodeRegister = 0,

        /// <summary>The operand of this step.</summary>
        ThisOperand = 1,

        /// <summary>The first operand, kept in register 4A since the first step.</summary>
        FirstOperand = 2,
    }

    /// <summary>Where the arguments of a call are ("arg/aa/W", ND-05.009.4, 13.7, 13.8 and 13.10).</summary>
    public enum ArgumentPlace : byte
    {
        /// <summary>The instruction has nothing to do with arguments.</summary>
        None = 0,

        /// <summary>They follow the operands: CALL and CALLG.</summary>
        AfterOperands = 1,

        /// <summary>They are in the instruction that called: the entry points. The microprogram gives their address.</summary>
        InTheCaller = 2,
    }

    /// <summary>One step of the prefetch, as its control memory gives it.</summary>
    public readonly struct PrefetchStep
    {
        /// <summary>Index of the operand that the step has.</summary>
        public readonly int Operand;

        /// <summary>The step brings that operand; false when it keeps the operand of the step before.</summary>
        public readonly bool BringsOperand;

        /// <summary>Where a result goes in this step.</summary>
        public readonly ResultPlace Result;

        /// <summary>
        /// The step has no operand of its own. After the last operand, the last operand is then no longer the one that counts: the move
        /// loops make their own memory requests (005206B), also when the number of elements was a constant, and a constant
        /// stops requests (REGCON, 5109 sheet 2). So REGCON must be off in this step. INFERRED from those words.
        /// </summary>
        public readonly bool Empty;

        /// <summary>Creates a step.</summary>
        /// <param name="operand">Index of the operand.</param>
        /// <param name="bringsOperand">The step brings that operand.</param>
        /// <param name="result">Where a result goes.</param>
        /// <param name="empty">The step has no operand.</param>
        public PrefetchStep(int operand, bool bringsOperand, ResultPlace result, bool empty = false)
        {
            Empty = empty;
            Operand = operand;
            BringsOperand = bringsOperand;
            Result = result;
        }
    }

    /// <summary>One general operand as the manual lists it: access and type.</summary>
    public readonly struct OperandFormat
    {
        /// <summary>The access code.</summary>
        public readonly OperandAccess Access;

        /// <summary>The data type.</summary>
        public readonly OperandType Type;

        /// <summary>
        /// Prefetch steps this operand takes: one, or two for a double that is read or
        /// written (most significant half first), or four for a double that is read and then
        /// written: 000156B, 001431B, 001106B and 001107B for D INCR.
        /// </summary>
        public readonly int Steps;

        /// <summary>The operand is the descriptor of a string ("=>" in chapter 14).</summary>
        public readonly bool ImplicitDescriptor;

        /// <summary>
        /// The operand is written, but by the memory requests of the microprogram and not as the result of a step. Or it is read, and
        /// the microprogram reads it once more and does not use what the prefetch got (RDUS).
        /// </summary>
        public readonly bool OwnRequests;

        /// <summary>
        /// The operand can come again and again; the microprogram says with PRF,FADC that one more follows. Only the last one can.
        /// </summary>
        public readonly bool Repeats;

        /// <summary>
        /// The prefix ALT is an illegal operand specifier here: the arguments of a call, the operands of an entry point and the address of JUMPG.
        /// </summary>
        /// <remarks>
        /// ND-05.009.4, 6.5.5 ("ALT prefix on routine argument"), 13.2, 13.7 and 13.10. On the trap board the prefix that was found, LALT, and
        /// the signal ALTILL make IOS (gates 15B, 15C and 16C, 5109 sheet 4; ND-500/2). On the
        /// ND-500/1 it is bit 53 of the control memory of the prefetch (5018 sheet 5), so each step has its own.
        /// </remarks>
        public readonly bool NoAlternative;

        /// <summary>Creates an operand that takes the usual number of steps.</summary>
        /// <param name="access">The access code.</param>
        /// <param name="type">The data type.</param>
        public OperandFormat(OperandAccess access, OperandType type)
            : this(access, type, type != OperandType.Double || access == OperandAccess.Address ? 1
                : access == OperandAccess.ReadWrite ? 4 : 2)
        {
        }

        /// <summary>Creates an operand with its own number of steps.</summary>
        /// <param name="access">The access code.</param>
        /// <param name="type">The data type.</param>
        /// <param name="steps">Prefetch steps.</param>
        /// <param name="implicitDescriptor">The operand is the descriptor of a string.</param>
        /// <param name="ownRequests">The microprogram writes it with its own requests.</param>
        /// <param name="repeats">More operands of this format can follow.</param>
        /// <param name="noAlternative">The prefix ALT is illegal.</param>
        public OperandFormat(OperandAccess access, OperandType type, int steps, bool implicitDescriptor = false, bool ownRequests = false,
            bool repeats = false, bool noAlternative = false)
        {
            NoAlternative = noAlternative;
            Repeats = repeats;
            OwnRequests = ownRequests;
            ImplicitDescriptor = implicitDescriptor;
            Access = access;
            Type = type;
            Steps = steps;
        }
    }

    /// <summary>
    /// What the prefetch knows about an instruction from its code alone.
    /// </summary>
    /// <remarks>
    /// <para>On the board this is in PROMs addressed by the 11-bit operation code (EP of the
    /// prefetch status register, NEC-01 3.17.1). The PROMs are not copied. The rows here are the
    /// instruction formats printed in ND-05.009.4, chapters 10 to 16, and the tests check each row
    /// against the microcode that has to fit it.</para>
    /// <para>A code without a row has <see cref="Known"/> false.</para>
    /// <para>The steps are a list because the microcode asks for more of them than there are operands: F ADD2 stores
    /// its sum in a step of its own (001110B), W ADD2 in the step of its second operand (001150B).
    /// Where a result goes is a choice of three in each step: 5104 sheet 5, 3A and 6A.</para>
    /// </remarks>
    public sealed class InstructionFormat
    {
        /// <summary>Number of operation codes: 11 bits.</summary>
        public const int CodeCount = 0x800;

        // A code that is not defined has no operand. It goes to 000453B like "all the illegal macro instructions" (ND-30.013.02, 9.4.6).
        private static readonly InstructionFormat Undefined = new InstructionFormat(true, OperandType.Word, false, []);
        private static readonly InstructionFormat[] Table = Build();

        /// <summary>False for the instructions that this unit cannot run yet. A code that is not defined is known: it has no operand.</summary>
        public readonly bool Known;

        /// <summary>False for a code that is not defined: ILLI, the prefetch's signal for an illegal instruction (5104 sheet 5; ND-500/2).</summary>
        public bool Defined => !ReferenceEquals(this, Undefined);

        /// <summary>The data type of the instruction (what ORT selects).</summary>
        public readonly OperandType Type;

        /// <summary>
        /// The low two bits of the code name a register: the "n" of the assembly notation.
        /// </summary>
        public readonly bool HasRegister;

        /// <summary>The general operands in the order they follow the code.</summary>
        public readonly OperandFormat[] Operands;

        /// <summary>The steps, one for each PRF,PCONT and one for the first; empty without an operand.</summary>
        public readonly PrefetchStep[] Steps;

        /// <summary>Bytes of the jump displacement after the operands: 0, 1 or 2, or 4 for GO:W.</summary>
        public readonly int DisplacementBytes;

        /// <summary>
        /// GO: the prefetch jumps by itself. It knows the instruction from the first byte (PAL 15C, 5104 sheet 2) and stops reading
        /// ahead (GO, gate 9E on sheet 3). The microprogram only has the word that ends every instruction, 000266B.
        /// </summary>
        public readonly bool JumpsAlone;

        /// <summary>
        /// A direct address of four bytes follows the operation code, before the operands (13.8 to 13.10). It is in the displacement
        /// register in the first step (000317B, 000321B, 000327B).
        /// </summary>
        public readonly bool DirectAddress;

        /// <summary>
        /// The loops of 13.4 to 13.6. The prefetch moves P when the microprogram has ended them with PRF,CEOPT or PRF,CEOPF, before the index
        /// is stored. The other jumps leave it to the PRF,EOP in 000266B.
        /// </summary>
        public bool IsLoop { get; private init; }

        /// <summary>
        /// The microprogram makes the jump: it starts the prefetch at the new address with PRF,START. JUMPG and the returns, which have the branch
        /// trap in their trap conditions (13.2 and 13.11). The calls do the same and do not have it (13.7, 13.8).
        /// </summary>
        public bool JumpsByMicroprogram { get; private init; }

        /// <summary>
        /// The PRF,EOP at the end does not clock P. Only BP: the address its trap reports is that of the BP itself.
        /// </summary>
        /// <remarks>
        /// That P has not moved is shown three times. The breakpoint trap comes "before" the instruction (ND-05.009.4, 6.4, class B). The trap routine
        /// takes P as it is for it (011062B, 011076B). And the ND-500 monitor finds its break point only at the address of the BP.
        /// INFERRED is that the prefetch is what holds P: for the trap board the word 000451B is the same as 002710B, which sets the
        /// overflow bit before the same 000266B, and there P has to move. The control memory of the prefetch has not been read.
        /// </remarks>
        public bool KeepsProgramCounter { get; private init; }

        /// <summary>Where the arguments are. If anywhere, the last of <see cref="Operands"/> and of <see cref="Steps"/> is an argument.</summary>
        public readonly ArgumentPlace Arguments;

        /// <summary>The number of operands of the instruction itself.</summary>
        public int OwnOperands => Operands.Length - (Arguments == ArgumentPlace.None ? 0 : 1);

        private InstructionFormat(bool known, OperandType type, bool hasRegister, OperandFormat[] operands, int displacementBytes = 0,
            ResultPlace last = ResultPlace.CodeRegister, params ResultPlace[] more)
        {
            Known = known;
            Type = type;
            HasRegister = hasRegister;
            Operands = operands;
            DisplacementBytes = displacementBytes;
            Steps = ListSteps(operands, last, more);
        }

        // GO: a displacement and nothing else.
        private InstructionFormat(int displacementBytes)
        {
            Known = true;
            Type = OperandType.Word;
            JumpsAlone = true;
            DisplacementBytes = displacementBytes;
            Operands = [];
            Steps = [];
        }

        // A call or an entry point: empty steps, the operands with a step each, empty steps, and then the arguments. Also the
        // stores that read the table of the process first.
        private InstructionFormat(bool directAddress, int before, OperandFormat[] operands, int after, ArgumentPlace arguments)
        {
            Known = true;
            Type = OperandType.Word;
            DirectAddress = directAddress;
            Arguments = arguments;
            int all = operands.Length + (arguments == ArgumentPlace.None ? 0 : 1);
            Operands = new OperandFormat[all];
            Steps = new PrefetchStep[before + all + after];
            operands.CopyTo(Operands, 0);
            int at = 0;
            while (at < before)
            {
                Steps[at++] = new PrefetchStep(0, false, ResultPlace.CodeRegister, true);
            }

            for (int i = 0; i < operands.Length; i++)
            {
                Steps[at++] = new PrefetchStep(i, true, operands[i].Access == OperandAccess.Write ? ResultPlace.ThisOperand : ResultPlace.CodeRegister);
            }

            for (int i = 0; i < after; i++)
            {
                Steps[at++] = new PrefetchStep(operands.Length == 0 ? 0 : operands.Length - 1, false, ResultPlace.CodeRegister, true);
            }

            if (arguments != ArgumentPlace.None)
            {
                Operands[all - 1] = new OperandFormat(OperandAccess.Address, OperandType.Word, 1, repeats: true, noAlternative: true);
                Steps[at] = new PrefetchStep(all - 1, true, ResultPlace.CodeRegister);
            }
        }

        // The steps of each operand, then those that only take a result. "last" is for a result that is stored in the
        // last step of the last operand.
        private static PrefetchStep[] ListSteps(OperandFormat[] operands, ResultPlace last, ResultPlace[] more)
        {
            int count = more.Length;
            for (int i = 0; i < operands.Length; i++)
            {
                count += operands[i].Steps;
            }

            PrefetchStep[] steps = new PrefetchStep[count];
            int at = 0;
            for (int i = 0; i < operands.Length; i++)
            {
                // An operand that is written takes the result, but in a list of several that begins with the
                // destination the result comes later.
                bool written = !operands[i].OwnRequests && operands[i].Access is OperandAccess.Write or OperandAccess.ReadWrite && (operands.Length == 1 || i != 0);
                for (int s = 0; s < operands[i].Steps; s++)
                {
                    steps[at++] = new PrefetchStep(i, s == 0, written ? ResultPlace.ThisOperand : ResultPlace.CodeRegister);
                }
            }

            if (last != ResultPlace.CodeRegister)
            {
                steps[at - 1] = new PrefetchStep(operands.Length - 1, steps[at - 1].BringsOperand, last);
            }

            for (int i = 0; i < more.Length; i++)
            {
                steps[at++] = new PrefetchStep(operands.Length - 1, false, more[i], more[i] == ResultPlace.CodeRegister);
            }

            return steps;
        }

        /// <summary>
        /// True when the first byte starts a two-byte code: its six top bits are ones.
        /// </summary>
        /// <param name="firstByte">First byte of the instruction.</param>
        /// <returns>True for a long code.</returns>
        /// <remarks>NEC-01 3.17.1: "the codes 11111xx do not exist for short codes. When the six
        /// most significant bits are one, it means long operation code."</remarks>
        public static bool IsLongCode(byte firstByte)
        {
            return firstByte >= 0xFC;
        }

        /// <summary>
        /// The 11-bit operation code EP (not complemented): bit 10 set for a long code, then
        /// ten bits of it; a short code has its eight bits.
        /// </summary>
        /// <param name="code">The code as the manual writes it, 0-373B or 176000B-177777B.</param>
        /// <returns>The index, 0 to 3777B.</returns>
        public static int OperationCode(int code)
        {
            return code > 0xFF ? 0x400 | (code & 0x3FF) : code;
        }

        /// <summary>Finds the row of an operation code.</summary>
        /// <param name="operationCode">From <see cref="OperationCode"/>.</param>
        /// <returns>The row; <see cref="Known"/> is false when its operands are not built yet.</returns>
        public static InstructionFormat Find(int operationCode)
        {
            return Table[operationCode];
        }

        private static InstructionFormat[] Build()
        {
            const OperandType Bi = OperandType.Bit;
            const OperandType By = OperandType.Byte;
            const OperandType H = OperandType.Halfword;
            const OperandType W = OperandType.Word;
            const OperandType F = OperandType.Float;
            const OperandType D = OperandType.Double;
            const OperandAccess R = OperandAccess.Read;
            const OperandAccess Wr = OperandAccess.Write;
            const OperandAccess Rw = OperandAccess.ReadWrite;
            const OperandAccess Aa = OperandAccess.Address;

            InstructionFormat[] t = new InstructionFormat[CodeCount];
            System.Array.Fill(t, Undefined);

            // One line per section. Codes are hexadecimal; the section numbers are those of
            // ND-05.009.4. "Reg" rows cover four codes, one per register.

            // 10.1 load, 10.4 store
            Reg(t, 0xFC04, Bi, R); Reg(t, 0x04, By, R); Reg(t, 0x08, H, R); Reg(t, 0x0C, W, R); Reg(t, 0x10, F, R); Reg(t, 0x14, D, R);
            // Store bit takes two steps on its destination: 000010B works on the register, then after PCONT
            // 001116B has the old byte on the B bus to change one bit of it.
            Four(t, 0xFC0C, new InstructionFormat(true, Bi, true, [new OperandFormat(Wr, Bi, 2)]));
            Reg(t, 0x1C, By, Wr); Reg(t, 0xFC10, H, Wr); Reg(t, 0x20, W, Wr); Reg(t, 0x24, F, Wr); Reg(t, 0x28, D, Wr);
            // 10.2, 10.3, 10.5, 10.6: B and R registers
            One(t, 0xFC08, W, R); One(t, 0x18, W, R); One(t, 0xFC0A, W, Wr); One(t, 0xFC09, W, Wr);
            // 10.9 compare, 10.11 test
            Reg(t, 0xFC18, Bi, R); Reg(t, 0x30, By, R); Reg(t, 0xFC1C, H, R); Reg(t, 0x34, W, R); Reg(t, 0x38, F, R); Reg(t, 0x3C, D, R);
            One(t, 0x41, Bi, R); One(t, 0x42, By, R); One(t, 0x43, H, R); One(t, 0x44, W, R); One(t, 0x45, F, R); One(t, 0x46, D, R);
            // 10.12 negate, 10.13 invert, 10.14 invert with carry, 10.15 absolute, 10.16 clear. Negate and
            // absolute have one code for F and D: only the sign, in the most significant half, changes.
            Reg(t, 0xFE08, By); Reg(t, 0xFE0C, H); Reg(t, 0x90, W); Reg(t, 0x94, F);
            Reg(t, 0xFE10, Bi); Reg(t, 0xFE14, By); Reg(t, 0xFE18, H); Reg(t, 0x98, W);
            Reg(t, 0xFF10, W);
            Reg(t, 0xFF00, By); Reg(t, 0xFF04, H); Reg(t, 0xFF08, W); Reg(t, 0xFF0C, F);
            Reg(t, 0x84, W); Reg(t, 0x88, F); Reg(t, 0x8C, D);
            // 10.17 store zero, 10.18 set to one, 10.19 increment, 10.20 decrement. The manual prints "w" for the
            // two bit forms, but 000141B and 000146B change one bit of the old byte on the B bus.
            One(t, 0xFC85, Bi, Rw); One(t, 0x48, By, Wr); One(t, 0x49, H, Wr); One(t, 0x4A, W, Wr); One(t, 0x4B, F, Wr); One(t, 0x4C, D, Wr);
            One(t, 0xFC86, Bi, Rw); One(t, 0xFC87, By, Wr); One(t, 0xFC88, H, Wr); One(t, 0x4D, W, Wr); One(t, 0x47, F, Wr); One(t, 0xFC89, D, Wr);
            One(t, 0xFC8A, By, Rw); One(t, 0x4E, H, Rw); One(t, 0x4F, W, Rw); One(t, 0x50, F, Rw); One(t, 0xFC8B, D, Rw);
            One(t, 0xFC8C, By, Rw); One(t, 0xFC8D, H, Rw); One(t, 0x51, W, Rw); One(t, 0xFC8E, F, Rw); One(t, 0xFC8F, D, Rw);
            // 10.21 and, 10.22 or, 10.23 exclusive or
            Reg(t, 0xFDCC, Bi, R); Reg(t, 0xFC90, By, R); Reg(t, 0xFC94, H, R); Reg(t, 0xE4, W, R);
            Reg(t, 0xFDF8, Bi, R); Reg(t, 0xFC98, By, R); Reg(t, 0xFC9C, H, R); Reg(t, 0xA0, W, R);
            Reg(t, 0xFDFC, Bi, R); Reg(t, 0xFCA0, By, R); Reg(t, 0xFCA4, H, R); Reg(t, 0xA4, W, R);
            // 10.34 integer part, 10.35 the same with rounding
            Reg(t, 0xFE60, F, R); Reg(t, 0xFE64, D, R); Reg(t, 0xFE68, F, R); Reg(t, 0xFE6C, D, R);
            // 11.1 add, 11.2 subtract, 11.3 multiply, 11.4 divide
            Reg(t, 0xFC34, By, R); Reg(t, 0xFC38, H, R); Reg(t, 0x54, W, R); Reg(t, 0x58, F, R); Reg(t, 0x5C, D, R);
            Reg(t, 0xFC3C, By, R); Reg(t, 0xFC40, H, R); Reg(t, 0x60, W, R); Reg(t, 0x64, F, R); Reg(t, 0x68, D, R);
            Reg(t, 0xFC44, By, R); Reg(t, 0xFC48, H, R); Reg(t, 0x6C, W, R); Reg(t, 0x70, F, R); Reg(t, 0x74, D, R);
            Reg(t, 0xFC4C, By, R); Reg(t, 0xFC50, H, R); Reg(t, 0x78, W, R); Reg(t, 0x7C, F, R); Reg(t, 0xE8, D, R);
            // 11.17 add with carry, 11.18 subtract with carry
            Reg(t, 0xFE40, W, R); Reg(t, 0xFE44, W, R);
            // 12.4 square root
            Reg(t, 0xFCD4, F, R); Reg(t, 0xFCD8, D, R);
            // 12.5 to 12.10, 12.12 to 12.15: the functions
            Reg(t, 0xFF58, F, R); Reg(t, 0xFF84, D, R); Reg(t, 0xFF5C, F, R); Reg(t, 0xFF88, D, R);
            Reg(t, 0xFF60, F, R); Reg(t, 0xFF8C, D, R); Reg(t, 0xFF64, F, R); Reg(t, 0xFF90, D, R);
            Reg(t, 0xFF68, F, R); Reg(t, 0xFF94, D, R); Reg(t, 0xFF6C, F, R); Reg(t, 0xFF98, D, R);
            Reg(t, 0xFF74, F, R); Reg(t, 0xFFA0, D, R); Reg(t, 0xFF78, F, R); Reg(t, 0xFFA4, D, R);
            Reg(t, 0xFF7C, F, R); Reg(t, 0xFFA8, D, R); Reg(t, 0xFF80, F, R); Reg(t, 0xFFAC, D, R);
            // 13.2 jump general. The microprogram takes the address from the operand and starts the prefetch there (000267B, 002220B). With
            // a descriptor and an index outside the table it goes on after the instruction instead (002222B to 002225B).
            t[0xB4] = new InstructionFormat(true, W, false, [new OperandFormat(R, W, 1, noAlternative: true)]) { JumpsByMicroprogram = true };
            // 13.7 to 13.10: calls, stack initialization and entry points. The number of empty steps is the number of prefetch
            // commands before the first operand is used and after the last: 000317B and 002341B, 002343B; 000324B, 002415B; 000326B, 002467B,
            // 002470B, 002471B; and so on. After the number of arguments a call has two. A call never gets there itself, but the
            // trap routine that takes the arguments of a monitor call does: 010511B and 010512B.
            OperandFormat word = new OperandFormat(R, W);
            OperandFormat count = new OperandFormat(R, By);
            OperandFormat own = new OperandFormat(R, W, 1, noAlternative: true);
            t[0xC3] = new InstructionFormat(true, 2, [count], 2, ArgumentPlace.AfterOperands);
            t[0xB5] = new InstructionFormat(false, 0, [word, count], 2, ArgumentPlace.AfterOperands);
            t[0xDC] = new InstructionFormat(true, 2, [word, word], 1, ArgumentPlace.None);
            t[0xDF] = new InstructionFormat(true, 2, [own, own], 2, ArgumentPlace.InTheCaller);
            t[0x9C] = new InstructionFormat(false, 2, [], 0, ArgumentPlace.InTheCaller);
            t[0xB8] = new InstructionFormat(false, 1, [own], 1, ArgumentPlace.InTheCaller);
            t[0xBA] = new InstructionFormat(false, 1, [own, own], 2, ArgumentPlace.InTheCaller);
            t[0xDD] = new InstructionFormat(true, 3, [], 0, ArgumentPlace.InTheCaller);
            t[0xDE] = new InstructionFormat(true, 2, [own], 2, ArgumentPlace.InTheCaller);
            t[0xBC] = new InstructionFormat(false, 1, [own, own], 1, ArgumentPlace.None);
            t[0xBD] = new InstructionFormat(false, 1, [count], 1, ArgumentPlace.InTheCaller);

            // 15.4 load address, 15.5 into R, 15.6 into B. W and F share a code; both scale by 4.
            Reg(t, 0xFE20, Bi, Aa); Reg(t, 0xFE24, By, Aa); Reg(t, 0xFE28, H, Aa); Reg(t, 0xFD3C, W, Aa); Reg(t, 0xFE2C, D, Aa);
            One(t, 0xFC55, Bi, Aa); One(t, 0xFC5A, By, Aa); One(t, 0xFCB1, H, Aa); One(t, 0xBE, W, Aa); One(t, 0xFCB2, D, Aa);
            One(t, 0xFCB3, Bi, Aa); One(t, 0xFCBC, By, Aa); One(t, 0xFD37, H, Aa); One(t, 0xFD63, W, Aa); One(t, 0xFD38, D, Aa);
            // 13.1 jump with a displacement of one, two or four bytes
            t[0xC0] = new InstructionFormat(1); t[0xC1] = new InstructionFormat(2); t[0xC2] = new InstructionFormat(4);

            // 13.11 returns: RET, RETK, RETD, RETT, IF K RET, RETB and RETBK. They have no operand; the microprogram reads the frame.
            Return(t, 0x80); Return(t, 0x81); Return(t, 0x82); Return(t, 0x83); Return(t, 0x9D); Return(t, 0xFE1C); Return(t, 0xFE1D);

            // 15.13 and 15.14: heap. The step after the last operand of GETB has none, so that the microprogram can read the heap when the size was
            // a constant or in a register. For the element of FREEB ("s") only the address is used (EA1, 002646B).
            Four(t, 0xFE4C, new InstructionFormat(true, W, true, [new OperandFormat(R, By)], 0, ResultPlace.CodeRegister, ResultPlace.CodeRegister));
            Two(t, 0xFDB6, new OperandFormat(R, By), new OperandFormat(Wr, W, 1, ownRequests: true));

            // 16.5 to 16.7: SETE and CLTE; L, ST1, TOS and THA are registers; for HL, LL, OTE1 and OTE2 the microprogram also uses the table
            // of the process, after a step without an operand (000461B, 012503B).
            AndOneMore(t, 0xFD39, By, new OperandFormat(R, By)); AndOneMore(t, 0xFD3A, By, new OperandFormat(R, By));
            One(t, 0xFD3B, W, R); One(t, 0xFDB9, W, R); One(t, 0xFDBD, W, R); One(t, 0xFDCA, W, R);
            AndOneMore(t, 0xFDB7, W, new OperandFormat(R, W)); AndOneMore(t, 0xFDB8, W, new OperandFormat(R, W));
            AndOneMore(t, 0xFDBB, W, new OperandFormat(R, W)); AndOneMore(t, 0xFDBC, W, new OperandFormat(R, W));

            // 16.8 L, HL, LL, ST1, TOS, THA, P, CED, CAD and PS are registers.
            One(t, 0xFDC0, W, Wr); One(t, 0xFDC1, W, Wr); One(t, 0xFDC2, W, Wr); One(t, 0xFDC3, W, Wr); One(t, 0xFDC9, W, Wr);
            One(t, 0xFDCB, W, Wr); One(t, 0xFD62, W, Wr); One(t, 0xFE54, W, Wr); One(t, 0xFE55, W, Wr); One(t, 0xFE7C, W, Wr);
            // CES and CAS, the segment of P (012560B); not in the reference manual.
            One(t, 0xFE56, W, Wr); One(t, 0xFE57, W, Wr);
            // OTE, MTE, CTE and TEMM are read from the table of the process before the PCONT that brings the operand (012470B). The other
            // order cannot be: with a register as operand the reads would be stopped (REGCON, 5109 sheet 2).
            InstructionFormat fromTable = new InstructionFormat(false, 1, [new OperandFormat(Wr, W)], 0, ArgumentPlace.None);
            t[OperationCode(0xFDC5)] = fromTable; t[OperationCode(0xFDC6)] = fromTable;
            t[OperationCode(0xFD70)] = fromTable; t[OperationCode(0xFD71)] = fromTable;
            t[OperationCode(0xFE50)] = fromTable; t[OperationCode(0xFE51)] = fromTable;
            t[OperationCode(0xFE52)] = fromTable; t[OperationCode(0xFE53)] = fromTable;

            // 12 ATAN2: two operands
            RegOf(t, 0xFF70, F, [], new OperandFormat(R, F), new OperandFormat(R, F));
            RegOf(t, 0xFF9C, D, [], new OperandFormat(R, D), new OperandFormat(R, D));

            // 15.7 CHAIN: the address, the offset and the number of levels, and a step without an operand, in which the microprogram reads the links.
            RegOf(t, 0xFD6C, W, [ResultPlace.CodeRegister], new OperandFormat(Aa, W), new OperandFormat(R, W), new OperandFormat(R, W));

            // 16.1 BP, 16.9 to 16.15, 16.19, 16.22 and 16.24: SOLO, TUTTI, the caches, the memory management and the whole tables. No operand.
            t[0x02] = new InstructionFormat(true, W, false, []) { KeepsProgramCounter = true };
            None(t, 0xFE00); None(t, 0xFE01);
            for (int code = 0xFF14; code <= 0xFF1D; code++)
            {
                None(t, code);
            }

            // 16.17 to 16.21 RWIP, ZWIP, RPGU and ZPGU: the number of a page or of 16 pages, a word. Those that read take a step more (010576B, 010617B).
            RegOf(t, 0xFE88, W, [ResultPlace.CodeRegister], new OperandFormat(R, W)); RegOf(t, 0xFE8C, W, [ResultPlace.CodeRegister], new OperandFormat(R, W));
            RegOf(t, 0xFE94, W, [ResultPlace.CodeRegister], new OperandFormat(R, W)); RegOf(t, 0xFE98, W, [ResultPlace.CodeRegister], new OperandFormat(R, W));
            One(t, 0xFE90, W, R); One(t, 0xFE9C, W, R);

            // 16.23 RIOM: the address in the ND-100, the buffer, which the microprogram writes from the address in EA1 (005417B), and the number of halfwords.
            AndOneMore(t, 0xFE76, H, new OperandFormat(R, W), new OperandFormat(Wr, H, 1, ownRequests: true), new OperandFormat(R, W));

            // 16.3 BY TSET. The microprogram reads and writes the halfword the byte is in itself (005361B, 005372B).
            t[OperationCode(0xFD40)] = new InstructionFormat(true, By, false, [new OperandFormat(Rw, By, 1, ownRequests: true)]);

            // 16.25 RDUS. The microprogram reads the operand again, past the cache (005405B, 005413B).
            RegOf(t, 0xFEA0, Bi, [], new OperandFormat(R, Bi, 1, ownRequests: true)); RegOf(t, 0xFEA4, By, [], new OperandFormat(R, By, 1, ownRequests: true));
            RegOf(t, 0xFEA8, H, [], new OperandFormat(R, H, 1, ownRequests: true)); RegOf(t, 0xFEAC, W, [], new OperandFormat(R, W, 1, ownRequests: true));

            // Codes that are free for microprograms of the user, with the operands the prefetch fetches for them (ND-05.012.01, 16.1.1 to 16.1.3).
            // Group 1, no operand.
            None(t, 0x9E); None(t, 0x9F); None(t, 0xFE1E); None(t, 0xFE1F); None(t, 0xFF1E); None(t, 0xFF1F);
            for (int code = 0xFE04; code <= 0xFE07; code++)
            {
                None(t, code);
            }

            // Group 2, one operand in memory: eight codes for each type. Group 3, a register and one general operand: sixteen for each type.
            for (int n = 0; n < 8; n++)
            {
                One(t, 0xFF30 + n, By, R); One(t, 0xFF38 + n, H, R); One(t, 0xFF40 + n, W, R); One(t, 0xFF48 + n, F, R); One(t, 0xFF50 + n, D, R);
            }

            for (int n = 0; n < 16; n += 4)
            {
                Reg(t, 0xFEC0 + n, By, R); Reg(t, 0xFED0 + n, H, R); Reg(t, 0xFEE0 + n, W, R); Reg(t, 0xFEF0 + n, F, R); Reg(t, 0xFF20 + n, D, R);
            }

            // 13.3 conditional jumps 304B to 333B: the even code has a byte displacement, the odd a halfword.
            // Bit 0 of the code is part of the condition's pair here, not a register number.
            for (int code = 0xC4; code <= 0xDB; code++)
            {
                t[OperationCode(code)] = new InstructionFormat(true, W, false, [], 1 + (code & 1));
            }

            // 13.3, second format: the number of a status bit comes before the displacement. Of each pair in
            // the table the byte form is listed first.
            Jump(t, 0xFC7B, By, 1); Jump(t, 0xFD64, By, 2); Jump(t, 0xFD65, By, 1); Jump(t, 0xFC84, By, 2);

            // 13.4 loop with increment, 13.5 with decrement, 13.6 with a general step. The table of 13.6 is misprinted (BY, H and
            // W with a byte displacement all have 0FD32H); the codes are those of the octal table of all instructions at the
            // end of the manual, rows 176450 and 176460, where 108 is LOOP:B and 109 is LOOP:H.
            Loop(t, 0xFCDE, By, 2, 1); Loop(t, 0xFCDF, H, 2, 1); Loop(t, 0xBF, W, 2, 1); Loop(t, 0xFD1C, F, 2, 1); Loop(t, 0xFD1D, D, 2, 1);
            Loop(t, 0xFD1E, By, 2, 2); Loop(t, 0xFD1F, H, 2, 2); Loop(t, 0xE1, W, 2, 2); Loop(t, 0xFD21, F, 2, 2); Loop(t, 0xFD22, D, 2, 2);
            Loop(t, 0xFD23, By, 2, 1); Loop(t, 0xFD24, H, 2, 1); Loop(t, 0xFD25, W, 2, 1); Loop(t, 0xFD26, F, 2, 1); Loop(t, 0xFD27, D, 2, 1);
            Loop(t, 0xFD28, By, 2, 2); Loop(t, 0xFD29, H, 2, 2); Loop(t, 0xFD2A, W, 2, 2); Loop(t, 0xFD2B, F, 2, 2); Loop(t, 0xFD2C, D, 2, 2);
            Loop(t, 0xFD2D, By, 3, 1); Loop(t, 0xFD2E, H, 3, 1); Loop(t, 0xFD2F, W, 3, 1); Loop(t, 0xFD30, F, 3, 1); Loop(t, 0xFD31, D, 3, 1);
            Loop(t, 0xFD32, By, 3, 2); Loop(t, 0xFD33, H, 3, 2); Loop(t, 0xFD34, W, 3, 2); Loop(t, 0xFD35, F, 3, 2); Loop(t, 0xFD36, D, 3, 2);

            // 15.8 load index, 15.9 calculate index. The index has two steps. LIND uses it in the first (000264B) and loads the register
            // in the second (002165B); CIND uses it in the second (000265B, 002175B). The manual has them for F and D
            // too (177710B to 177727B), but no entry for those has been found in this microprogram.
            OperandType[] indexes = [By, H, W];
            int[] load = [0xFD0C, 0xFD10, 0xAC];
            int[] calculate = [0xFD14, 0xFD18, 0xB0];
            for (int i = 0; i < indexes.Length; i++)
            {
                OperandFormat limit = new OperandFormat(R, indexes[i]);
                RegOf(t, load[i], indexes[i], [], new OperandFormat(R, indexes[i], 2), limit, limit);
                RegOf(t, calculate[i], indexes[i], [ResultPlace.CodeRegister], new OperandFormat(R, indexes[i], 2), limit, limit);
            }

            // 15.10 no operation, 15.11 set flag, 15.12 clear flag
            None(t, 0x03); None(t, 0xFE02); None(t, 0xFE03);
            // 16.9 load and store half a double register
            Reg(t, 0xFE30, W, R); Reg(t, 0xFE34, W, R); Reg(t, 0xFE38, W, Wr); Reg(t, 0xFE3C, W, Wr);

            const ResultPlace Code = ResultPlace.CodeRegister;
            const ResultPlace This = ResultPlace.ThisOperand;
            const ResultPlace First = ResultPlace.FirstOperand;

            // 10.7 move. A bit that is written is read first: the microcode changes one bit of the old byte (001120B).
            Two(t, 0xFC0B, new OperandFormat(R, Bi), new OperandFormat(Rw, Bi));
            Two(t, 0x19, new OperandFormat(R, By), new OperandFormat(Wr, By)); Two(t, 0xFC14, new OperandFormat(R, H), new OperandFormat(Wr, H));
            Two(t, 0x1A, new OperandFormat(R, W), new OperandFormat(Wr, W)); Two(t, 0x1B, new OperandFormat(R, F), new OperandFormat(Wr, F));
            Two(t, 0x2C, new OperandFormat(R, D), new OperandFormat(Wr, D));
            // 10.8 swap: the second operand is stored first (002016B, 002017B)
            Swap(t, 0xFCBD, Bi); Swap(t, 0xFCBE, By); Swap(t, 0xFCBF, H); Swap(t, 0x52, W); Swap(t, 0xFCDC, F);
            t[OperationCode(0xFCDD)] = new InstructionFormat(true, D, false, [new OperandFormat(Rw, D, 2), new OperandFormat(Rw, D, 2)],
                0, Code, This, This, First, First);
            // 10.10 compare two operands
            Two(t, 0xFC15, new OperandFormat(R, Bi), new OperandFormat(R, Bi)); Two(t, 0x2D, new OperandFormat(R, By), new OperandFormat(R, By));
            Two(t, 0xFC16, new OperandFormat(R, H), new OperandFormat(R, H)); Two(t, 0x2E, new OperandFormat(R, W), new OperandFormat(R, W));
            Two(t, 0x2F, new OperandFormat(R, F), new OperandFormat(R, F)); Two(t, 0x40, new OperandFormat(R, D), new OperandFormat(R, D));
            // 10.24 to 10.26 shifts: the count is a byte
            Into(t, 0xFCA8, By, By); Into(t, 0xFCA9, H, By); Into(t, 0xFCAA, W, By);
            Into(t, 0xFCAB, By, By); Into(t, 0xFCAC, H, By); Into(t, 0xFCAD, W, By);
            Into(t, 0xFCAE, By, By); Into(t, 0xFCAF, H, By); Into(t, 0xFCB0, W, By);
            // 10.27 get bit, 10.28 put bit, 10.29 clear bit, 10.30 set bit. The manual prints "w" for the last three,
            // but the microcode reads the operand first.
            RegOf(t, 0xFCB4, By, [Code], new OperandFormat(R, By), new OperandFormat(R, By));
            RegOf(t, 0xFCB8, H, [Code], new OperandFormat(R, H), new OperandFormat(R, By));
            RegOf(t, 0xFDD0, W, [Code], new OperandFormat(R, W), new OperandFormat(R, By));
            RegOf(t, 0xFDD4, By, [First], new OperandFormat(Rw, By), new OperandFormat(R, By));
            RegOf(t, 0xFDD8, H, [First], new OperandFormat(Rw, H), new OperandFormat(R, By));
            RegOf(t, 0xFDDC, W, [First], new OperandFormat(Rw, W), new OperandFormat(R, By));
            Into(t, 0xFE7D, By, By); Into(t, 0xFE7E, H, By); Into(t, 0xFE7F, W, By);
            Into(t, 0xFE80, By, By); Into(t, 0xFE81, H, By); Into(t, 0xFE82, W, By);
            // 10.31 get bit field, 10.32 put bit field
            RegOf(t, 0xFDE0, By, [Code], new OperandFormat(R, By), new OperandFormat(R, By), new OperandFormat(R, By));
            RegOf(t, 0xFDE4, H, [Code], new OperandFormat(R, H), new OperandFormat(R, By), new OperandFormat(R, By));
            RegOf(t, 0xFDE8, W, [Code], new OperandFormat(R, W), new OperandFormat(R, By), new OperandFormat(R, By));
            RegOf(t, 0xFDEC, By, [First], new OperandFormat(Rw, By), new OperandFormat(R, By), new OperandFormat(R, By));
            RegOf(t, 0xFDF0, H, [First], new OperandFormat(Rw, H), new OperandFormat(R, By), new OperandFormat(R, By));
            RegOf(t, 0xFDF4, W, [First], new OperandFormat(Rw, W), new OperandFormat(R, By), new OperandFormat(R, By));
            // 10.33 remainder: the quotient to the third operand, then the remainder to the register. For D that takes one
            // step more (002123B).
            ThreeAndRegister(t, 0xFE58, F, Code); ThreeAndRegister(t, 0xFE5C, D, Code, Code);
            // 11.5 add, 11.6 subtract: whole numbers are stored in the step of the second operand (001150B)
            IntoAtOnce(t, 0xFC17, By); IntoAtOnce(t, 0xFC54, H); IntoAtOnce(t, 0x53, W); Into(t, 0xFC56, F, F); IntoDouble(t, 0xFC57);
            IntoAtOnce(t, 0xFC58, By); IntoAtOnce(t, 0xFC59, H); IntoAtOnce(t, 0xE0, W); Into(t, 0xFC5B, F, F); IntoDouble(t, 0xFC5C);
            // 11.7 multiply (the manual prints three operands; the microcode takes two and stores in the first), 11.8 divide
            Into(t, 0xFC5D, By, By); Into(t, 0xFC5E, H, H); Into(t, 0xFC5F, W, W); Into(t, 0xFC60, F, F); IntoDouble(t, 0xFC61);
            Into(t, 0xFC62, By, By); Into(t, 0xFC63, H, H); Into(t, 0xFC64, W, W); Into(t, 0xFC65, F, F); IntoDouble(t, 0xFC66);
            // 11.9 to 11.12: add, subtract, multiply, divide with three operands
            Three(t, 0xFC67, By); Three(t, 0xFC68, H); Three(t, 0xFC69, W); Three(t, 0xFC6A, F); Three(t, 0xFC6B, D);
            Three(t, 0xFC6C, By); Three(t, 0xFC6D, H); Three(t, 0xFC6E, W); Three(t, 0xFC6F, F); Three(t, 0xFC70, D);
            Three(t, 0xFC71, By); Three(t, 0xFC72, H); Three(t, 0xFC73, W); Three(t, 0xFC74, F); Three(t, 0xFC75, D);
            Three(t, 0xFC76, By); Three(t, 0xFC77, H); Three(t, 0xFC78, W); Three(t, 0xFC79, F); Three(t, 0xFC7A, D);
            // 11.13 to 11.16: the third operand, then the register
            ThreeAndRegister(t, 0xFC20, By, Code); ThreeAndRegister(t, 0xFC24, H, Code); ThreeAndRegister(t, 0xFC28, W, Code);
            ThreeAndRegister(t, 0xFC2C, By, Code); ThreeAndRegister(t, 0xFC30, H, Code); ThreeAndRegister(t, 0xFC7C, W, Code);
            ThreeAndRegister(t, 0xFC80, W, Code); ThreeAndRegister(t, 0xFE48, W, Code);
            // 11.19 multiply and add, 11.20 sum of products
            RegOf(t, 0xFCE8, By, [], new OperandFormat(R, By), new OperandFormat(R, By)); RegOf(t, 0xFCEC, H, [], new OperandFormat(R, H), new OperandFormat(R, H));
            RegOf(t, 0xA8, W, [], new OperandFormat(R, W), new OperandFormat(R, W)); RegOf(t, 0xFCF0, F, [], new OperandFormat(R, F), new OperandFormat(R, F));
            RegOf(t, 0xFCF4, D, [], new OperandFormat(R, D), new OperandFormat(R, D));
            RegOf(t, 0xFCF8, By, [Code], new OperandFormat(R, By), new OperandFormat(R, By)); RegOf(t, 0xFCFC, H, [Code], new OperandFormat(R, H), new OperandFormat(R, H));
            RegOf(t, 0xFD00, W, [Code], new OperandFormat(R, W), new OperandFormat(R, W)); RegOf(t, 0xFD04, F, [Code], new OperandFormat(R, F), new OperandFormat(R, F));
            RegOf(t, 0xFD08, D, [], new OperandFormat(R, D), new OperandFormat(R, D));
            // 12.1, 12.2: powers with a whole exponent
            RegOf(t, 0xFCC0, F, [Code], new OperandFormat(R, F), new OperandFormat(R, W)); RegOf(t, 0xFCC4, D, [Code], new OperandFormat(R, D), new OperandFormat(R, W));
            RegOf(t, 0xFCC8, By, [Code], new OperandFormat(R, By), new OperandFormat(R, By)); RegOf(t, 0xFCCC, H, [Code], new OperandFormat(R, H), new OperandFormat(R, H));
            RegOf(t, 0xFCD0, W, [Code], new OperandFormat(R, W), new OperandFormat(R, W));

            // 12.3 POLY: x, the degree and the coefficients. The degree has a step more: after the word that reads it there are two
            // prefetch commands before the first coefficient is used (002033B and then 002034B or 002040B; 002055B and 002056B or 002063B).
            RegOf(t, 0xFCE0, F, [], new OperandFormat(R, F), new OperandFormat(R, By, 2), new OperandFormat(R, F, 1, repeats: true));
            RegOf(t, 0xFCE4, D, [], new OperandFormat(R, D), new OperandFormat(R, By, 2), new OperandFormat(R, D, 2, repeats: true));

            // Chapter 14. The prefetch reads the length of a string, also of one that is written: the first word of every
            // instruction takes it from the B bus and reads the address itself (000665B to 000730B). All have a step after the last operand,
            // since the word that takes that operand has a PRF,PCONT (003402B, 003773B).
            OperandFormat text = new OperandFormat(R, W, 1, true);
            OperandFormat oneByte = new OperandFormat(R, By);
            OperandFormat table = new OperandFormat(Aa, By);
            OperandFormat number = new OperandFormat(R, W);
            OperandType[] elements = [Bi, By, H, W, F, D];
            for (int i = 0; i < elements.Length; i++)
            {
                // 14.2 move, 14.7 move m elements, 14.8 fill, 14.9 fill m elements
                AndOneMore(t, 0xFD66 + i, elements[i], text, text);
                AndOneMore(t, 0xFD76 + i, elements[i], text, text, number);
                RegOf(t, 0xFD7C + (4 * i), elements[i], [Code], text);
                RegOf(t, 0xFD94 + (4 * i), elements[i], [Code], text, number);
            }

            // 14.3 to 14.6: move while, until, translated, translated until
            AndOneMore(t, 0xFD72, By, text, text, oneByte, oneByte); AndOneMore(t, 0xFD73, By, text, text, oneByte, oneByte);
            AndOneMore(t, 0xFD74, By, text, text, table); AndOneMore(t, 0xFD75, By, text, text, table);
            // 14.10 to 14.13: compare, translated, with pad, both
            AndOneMore(t, 0xFDAC, By, text, text); AndOneMore(t, 0xFDAD, By, text, text, table);
            AndOneMore(t, 0xFDBE, By, text, text, oneByte); AndOneMore(t, 0xFDBF, By, text, text, table, oneByte);
            // 14.14 skip, 14.15 locate, 14.16 scan, 14.17 span, 14.18 match, 14.19 set parity, 14.20 check parity
            AndOneMore(t, 0xFDAE, By, text, oneByte); AndOneMore(t, 0xFDAF, Bi, text, new OperandFormat(R, Bi)); AndOneMore(t, 0xFDB0, By, text, oneByte);
            AndOneMore(t, 0xFDB1, By, text, oneByte, table); AndOneMore(t, 0xFDB2, By, text, oneByte, table); AndOneMore(t, 0xFDB3, By, text, text);
            AndOneMore(t, 0xFDB4, By, text, oneByte); AndOneMore(t, 0xFDB5, By, text, oneByte);

            // Chapter 17. "Descriptor addressing is implicit; a DESC prefix is not allowed", as for a string. The first word of every instruction takes the
            // first word of a descriptor from the B bus (001022B to 001040B, 007172B, 007175B) and the microprogram reads the address itself, also that of a
            // destination. Each operand ends with a PRF,PCONT (007356B, 007357B, 007400B), so there is one step after the last. A width of zero does the same:
            // it enters at 007442B, 007443B or 007444B, with as many of them as there are operands left.
            AndOneMore(t, 0xFEB0, W, text, text, text); AndOneMore(t, 0xFE85, W, text, text, text);     // PADD, PADDR
            AndOneMore(t, 0xFEB1, W, text, text, text); AndOneMore(t, 0xFE86, W, text, text, text);     // PSUB, PSUBR
            AndOneMore(t, 0xFEB4, W, text, text, text); AndOneMore(t, 0xFE91, W, text, text, text);     // PMPY, PMPYR
            AndOneMore(t, 0xFEB2, W, text, text); AndOneMore(t, 0xFE87, W, text, text);                 // PSHIFT, PSHIFTR
            AndOneMore(t, 0xFEB5, W, text, text); AndOneMore(t, 0xFE92, W, text, text);                 // PPACK, PPACKR
            AndOneMore(t, 0xFEB6, W, text, text); AndOneMore(t, 0xFE93, W, text, text);                 // PUPACK, PUPACKR
            AndOneMore(t, 0xFEB3, W, text, text);                                                       // PCOMP
            RegOf(t, 0xFEB8, W, [Code], text); RegOf(t, 0xFEBC, W, [Code], text);                       // WPCONV, PWCONV

            // 15.1 block move: the address of the destination is all the prefetch gives, in one step also for D (003300B)
            Block(t, 0xFD20, By); Block(t, 0xFE78, H); Block(t, 0xFE79, W); Block(t, 0xFE7A, F); Block(t, 0xFE7B, D);

            // 15.2 convert, in the order of the table: from each type to the five others
            OperandType[] types = [Bi, By, H, W, F, D];
            int convert = 0xFD44;
            for (int from = 0; from < types.Length; from++)
            {
                for (int to = 0; to < types.Length; to++)
                {
                    if (to != from)
                    {
                        Two(t, convert++, new OperandFormat(R, types[from]), new OperandFormat(types[to] == Bi ? Rw : Wr, types[to]));
                    }
                }
            }

            // 15.3 convert with rounding
            Two(t, 0xFE70, new OperandFormat(R, F), new OperandFormat(Wr, By)); Two(t, 0xFE71, new OperandFormat(R, D), new OperandFormat(Wr, By));
            Two(t, 0xFE72, new OperandFormat(R, F), new OperandFormat(Wr, H)); Two(t, 0xFE73, new OperandFormat(R, D), new OperandFormat(Wr, H));
            Two(t, 0xFE74, new OperandFormat(R, F), new OperandFormat(Wr, W)); Two(t, 0xFE75, new OperandFormat(R, D), new OperandFormat(Wr, W));
            Two(t, 0xFE83, new OperandFormat(R, W), new OperandFormat(Wr, F)); Two(t, 0xFE84, new OperandFormat(R, D), new OperandFormat(Wr, F));
            return t;
        }

        // Two operands, and no result or one to the second.
        private static void Two(InstructionFormat[] t, int code, OperandFormat first, OperandFormat second)
        {
            t[OperationCode(code)] = new InstructionFormat(true, first.Type, false, [first, second]);
        }

        // A step more than the operands need, with nothing in it.
        private static void AndOneMore(InstructionFormat[] t, int code, OperandType type, params OperandFormat[] operands)
        {
            t[OperationCode(code)] = new InstructionFormat(true, type, false, operands, 0, ResultPlace.CodeRegister, ResultPlace.CodeRegister);
        }

        private static void Block(InstructionFormat[] t, int code, OperandType type)
        {
            AndOneMore(t, code, type, new OperandFormat(OperandAccess.Read, type), new OperandFormat(OperandAccess.Write, type, 1, ownRequests: true),
                new OperandFormat(OperandAccess.Read, OperandType.Word));
        }

        private static void Swap(InstructionFormat[] t, int code, OperandType type)
        {
            OperandFormat operand = new OperandFormat(OperandAccess.ReadWrite, type);
            t[OperationCode(code)] = new InstructionFormat(true, type, false, [operand, operand], 0,
                ResultPlace.CodeRegister, ResultPlace.ThisOperand, ResultPlace.FirstOperand);
        }

        // The result goes to the first operand, in a step after the second.
        private static void Into(InstructionFormat[] t, int code, OperandType first, OperandType second)
        {
            t[OperationCode(code)] = new InstructionFormat(true, first, false,
                [new OperandFormat(OperandAccess.ReadWrite, first), new OperandFormat(OperandAccess.Read, second)], 0,
                ResultPlace.CodeRegister, ResultPlace.FirstOperand);
        }

        // The result goes to the first operand, in the step of the second.
        private static void IntoAtOnce(InstructionFormat[] t, int code, OperandType type)
        {
            t[OperationCode(code)] = new InstructionFormat(true, type, false,
                [new OperandFormat(OperandAccess.ReadWrite, type), new OperandFormat(OperandAccess.Read, type)], 0, ResultPlace.FirstOperand);
        }

        private static void IntoDouble(InstructionFormat[] t, int code)
        {
            t[OperationCode(code)] = new InstructionFormat(true, OperandType.Double, false,
                [new OperandFormat(OperandAccess.ReadWrite, OperandType.Double, 2), new OperandFormat(OperandAccess.Read, OperandType.Double)], 0,
                ResultPlace.CodeRegister, ResultPlace.FirstOperand, ResultPlace.FirstOperand);
        }

        private static OperandFormat[] ReadReadWrite(OperandType type)
        {
            return [new OperandFormat(OperandAccess.Read, type), new OperandFormat(OperandAccess.Read, type), new OperandFormat(OperandAccess.Write, type)];
        }

        private static void Three(InstructionFormat[] t, int code, OperandType type)
        {
            t[OperationCode(code)] = new InstructionFormat(true, type, false, ReadReadWrite(type));
        }

        private static void ThreeAndRegister(InstructionFormat[] t, int code, OperandType type, params ResultPlace[] more)
        {
            Four(t, code, new InstructionFormat(true, type, true, ReadReadWrite(type), 0, ResultPlace.CodeRegister, more));
        }

        // Several operands and a register; "more" are the steps after the last operand.
        private static void RegOf(InstructionFormat[] t, int code, OperandType type, ResultPlace[] more, params OperandFormat[] operands)
        {
            Four(t, code, new InstructionFormat(true, type, true, operands, 0, ResultPlace.CodeRegister, more));
        }

        private static void None(InstructionFormat[] t, int code)
        {
            t[OperationCode(code)] = new InstructionFormat(true, OperandType.Word, false, []);
        }

        private static void Return(InstructionFormat[] t, int code)
        {
            t[OperationCode(code)] = new InstructionFormat(true, OperandType.Word, false, []) { JumpsByMicroprogram = true };
        }

        private static void One(InstructionFormat[] t, int code, OperandType type, OperandAccess access)
        {
            t[OperationCode(code)] = new InstructionFormat(true, type, false, [new OperandFormat(access, type)]);
        }

        private static void Jump(InstructionFormat[] t, int code, OperandType type, int displacementBytes)
        {
            t[OperationCode(code)] = new InstructionFormat(true, type, false, [new OperandFormat(OperandAccess.Read, type)], displacementBytes);
        }

        // The index is stepped, and the limit (and before it the step) is read. The displacement comes in a step after the last
        // operand. The index is stored in that step, 002323B or for D 002251B and 002252B.
        private static void Loop(InstructionFormat[] t, int code, OperandType type, int count, int displacementBytes)
        {
            OperandFormat[] operands = new OperandFormat[count];
            operands[0] = new OperandFormat(OperandAccess.ReadWrite, type, type == OperandType.Double ? 2 : 1);
            for (int i = 1; i < count; i++)
            {
                operands[i] = new OperandFormat(OperandAccess.Read, type);
            }

            t[OperationCode(code)] = new InstructionFormat(true, type, false, operands, displacementBytes,
                ResultPlace.CodeRegister, ResultPlace.FirstOperand)
            {
                IsLoop = true,
            };
        }

        private static void Reg(InstructionFormat[] t, int code, OperandType type)
        {
            Four(t, code, new InstructionFormat(true, type, true, []));
        }

        private static void Reg(InstructionFormat[] t, int code, OperandType type, OperandAccess access)
        {
            Four(t, code, new InstructionFormat(true, type, true, [new OperandFormat(access, type)]));
        }

        private static void Four(InstructionFormat[] t, int code, InstructionFormat row)
        {
            int first = OperationCode(code);
            for (int n = 0; n < 4; n++)
            {
                t[first + n] = row;
            }
        }
    }
}
