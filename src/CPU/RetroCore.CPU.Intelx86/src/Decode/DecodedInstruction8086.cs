//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Intelx86.Decode
{
    /// <summary>
    /// Identifies the mnemonic of a decoded 8086 / 8088 instruction. The
    /// disassembler maps these to lowercase Intel-syntax strings; the
    /// execute path does not consume this enum (it dispatches directly
    /// off the opcode byte via <see cref="DispatchTable.Primary"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Enum membership mirrors the legacy <c>Emulated.HW/Intel/CPU/IX86</c>
    /// mnemonic list, restricted to 8086 / 8088 — all 80286+ entries
    /// (BOUND, ENTER, LEAVE, IMUL r,r/m,imm, etc.) are omitted because
    /// they would never decode from real-8086 silicon. Adding 80186 / 80286
    /// later means appending entries — existing ordinals stay stable.
    /// </para>
    /// </remarks>
    public enum Mnemonic8086 : byte
    {
        /// <summary>Unrecognised encoding — disassembler emits a <c>DB</c> directive.</summary>
        Invalid = 0,
        /// <summary>ASCII Adjust After Addition.</summary>
        Aaa,
        /// <summary>ASCII Adjust Before Division.</summary>
        Aad,
        /// <summary>ASCII Adjust After Multiplication.</summary>
        Aam,
        /// <summary>ASCII Adjust After Subtraction.</summary>
        Aas,
        /// <summary>Add with Carry.</summary>
        Adc,
        /// <summary>Add.</summary>
        Add,
        /// <summary>Logical AND.</summary>
        And,
        /// <summary>Call near procedure.</summary>
        Call,
        /// <summary>Call far procedure (inter-segment).</summary>
        CallFar,
        /// <summary>Convert Byte to Word (sign-extend AL into AX).</summary>
        Cbw,
        /// <summary>Clear Carry Flag.</summary>
        Clc,
        /// <summary>Clear Direction Flag.</summary>
        Cld,
        /// <summary>Clear Interrupt Flag (maskable IRQs disabled).</summary>
        Cli,
        /// <summary>Complement Carry Flag.</summary>
        Cmc,
        /// <summary>Compare two operands (SUB without writeback).</summary>
        Cmp,
        /// <summary>Compare String byte.</summary>
        Cmpsb,
        /// <summary>Compare String word.</summary>
        Cmpsw,
        /// <summary>Convert Word to Doubleword (sign-extend AX into DX:AX).</summary>
        Cwd,
        /// <summary>Decimal Adjust After Addition.</summary>
        Daa,
        /// <summary>Decimal Adjust After Subtraction.</summary>
        Das,
        /// <summary>Decrement by 1.</summary>
        Dec,
        /// <summary>Unsigned divide.</summary>
        Div,
        /// <summary>Escape to coprocessor (FPU passthrough on 8086).</summary>
        Esc,
        /// <summary>Halt the CPU until next external interrupt.</summary>
        Hlt,
        /// <summary>Signed divide.</summary>
        Idiv,
        /// <summary>Signed multiply.</summary>
        Imul,
        /// <summary>Input from I/O port.</summary>
        In,
        /// <summary>Increment by 1.</summary>
        Inc,
        /// <summary>Software interrupt with vector immediate.</summary>
        Int,
        /// <summary>Software interrupt vector 3 (one-byte breakpoint encoding).</summary>
        Int3,
        /// <summary>Interrupt on Overflow (raises INT 4 when OF=1).</summary>
        Into,
        /// <summary>Return from interrupt (pops IP, CS, FLAGS).</summary>
        Iret,
        /// <summary>Jump if Above (CF=0 and ZF=0; alias JNBE).</summary>
        Ja,
        /// <summary>Jump if Above or Equal (CF=0; alias JNB / JNC).</summary>
        Jae,
        /// <summary>Jump if Below (CF=1; alias JNAE / JC).</summary>
        Jb,
        /// <summary>Jump if Below or Equal (CF=1 or ZF=1; alias JNA).</summary>
        Jbe,
        /// <summary>Jump if CX register is zero.</summary>
        Jcxz,
        /// <summary>Jump if Equal (ZF=1; alias JZ).</summary>
        Je,
        /// <summary>Jump if Greater (ZF=0 and SF=OF; alias JNLE).</summary>
        Jg,
        /// <summary>Jump if Greater or Equal (SF=OF; alias JNL).</summary>
        Jge,
        /// <summary>Jump if Less (SF≠OF; alias JNGE).</summary>
        Jl,
        /// <summary>Jump if Less or Equal (ZF=1 or SF≠OF; alias JNG).</summary>
        Jle,
        /// <summary>Unconditional near jump.</summary>
        Jmp,
        /// <summary>Unconditional far jump (inter-segment).</summary>
        JmpFar,
        /// <summary>Jump if Not Equal (ZF=0; alias JNZ).</summary>
        Jne,
        /// <summary>Jump if Not Overflow (OF=0).</summary>
        Jno,
        /// <summary>Jump if Not Parity (PF=0; alias JPO).</summary>
        Jnp,
        /// <summary>Jump if Not Sign (SF=0).</summary>
        Jns,
        /// <summary>Jump if Overflow (OF=1).</summary>
        Jo,
        /// <summary>Jump if Parity (PF=1; alias JPE).</summary>
        Jp,
        /// <summary>Jump if Sign (SF=1).</summary>
        Js,
        /// <summary>Load Status Flags into AH.</summary>
        Lahf,
        /// <summary>Load DS:r16 with far pointer from memory.</summary>
        Lds,
        /// <summary>Load Effective Address.</summary>
        Lea,
        /// <summary>Load ES:r16 with far pointer from memory.</summary>
        Les,
        /// <summary>Load FS:r16 with far pointer from memory (80386+, <c>0x0F 0xB4</c>).</summary>
        Lfs,
        /// <summary>Load GS:r16 with far pointer from memory (80386+, <c>0x0F 0xB5</c>).</summary>
        Lgs,
        /// <summary>Load SS:r16 with far pointer from memory (80386+, <c>0x0F 0xB2</c>).</summary>
        Lss,
        /// <summary>Load String byte.</summary>
        Lodsb,
        /// <summary>Load String word.</summary>
        Lodsw,
        /// <summary>Decrement CX and jump if CX≠0.</summary>
        Loop,
        /// <summary>Decrement CX and jump if CX≠0 and ZF=1 (alias LOOPZ).</summary>
        Loope,
        /// <summary>Decrement CX and jump if CX≠0 and ZF=0 (alias LOOPNZ).</summary>
        Loopne,
        /// <summary>Move data.</summary>
        Mov,
        /// <summary>Move String byte.</summary>
        Movsb,
        /// <summary>Move String word.</summary>
        Movsw,
        /// <summary>Move with sign-extend (80386+, <c>0x0F 0xBE/0xBF</c>).</summary>
        Movsx,
        /// <summary>Move with zero-extend (80386+, <c>0x0F 0xB6/0xB7</c>).</summary>
        Movzx,
        /// <summary>Unsigned multiply.</summary>
        Mul,
        /// <summary>Two's-complement negate.</summary>
        Neg,
        /// <summary>No operation (single-byte 0x90; also XCHG AX,AX).</summary>
        Nop,
        /// <summary>One's-complement (logical) NOT.</summary>
        Not,
        /// <summary>Logical inclusive OR.</summary>
        Or,
        /// <summary>Output to I/O port.</summary>
        Out,
        /// <summary>Pop word from stack.</summary>
        Pop,
        /// <summary>Pop FLAGS from stack.</summary>
        Popf,
        /// <summary>Push word onto stack.</summary>
        Push,
        /// <summary>Push FLAGS onto stack.</summary>
        Pushf,
        /// <summary>Rotate Through Carry Left.</summary>
        Rcl,
        /// <summary>Rotate Through Carry Right.</summary>
        Rcr,
        /// <summary>REP prefix (rendered separately; included for completeness).</summary>
        Rep,
        /// <summary>REPNE prefix (rendered separately; included for completeness).</summary>
        Repne,
        /// <summary>Return from near procedure.</summary>
        Ret,
        /// <summary>Return from far procedure (inter-segment).</summary>
        RetFar,
        /// <summary>Rotate Left.</summary>
        Rol,
        /// <summary>Rotate Right.</summary>
        Ror,
        /// <summary>Store AH into FLAGS low byte.</summary>
        Sahf,
        /// <summary>Shift Arithmetic Right (sign-preserving).</summary>
        Sar,
        /// <summary>Subtract with Borrow.</summary>
        Sbb,
        /// <summary>Scan String byte.</summary>
        Scasb,
        /// <summary>Scan String word.</summary>
        Scasw,
        /// <summary>Shift Logical Left (alias SAL).</summary>
        Shl,
        /// <summary>Shift Logical Right.</summary>
        Shr,
        // ── SETcc family (80386+, 0x0F 0x90..0x9F) ────────────────────
        // Sixteen "set byte on condition" mnemonics; one enum entry per
        // canonical Intel-syntax spelling. Aliases (e.g. SETC == SETB,
        // SETZ == SETE) reuse the same enum value; the disassembler renders
        // the canonical primary name.

        /// <summary>Set if Above (CF=0 and ZF=0; alias SETNBE) — 80386+.</summary>
        Seta,
        /// <summary>Set if Above or Equal (CF=0; alias SETNB / SETNC) — 80386+.</summary>
        Setae,
        /// <summary>Set if Below (CF=1; alias SETNAE / SETC) — 80386+.</summary>
        Setb,
        /// <summary>Set if Below or Equal (CF=1 or ZF=1; alias SETNA) — 80386+.</summary>
        Setbe,
        /// <summary>Set if Equal (ZF=1; alias SETZ) — 80386+.</summary>
        Sete,
        /// <summary>Set if Greater (ZF=0 and SF=OF; alias SETNLE) — 80386+.</summary>
        Setg,
        /// <summary>Set if Greater or Equal (SF=OF; alias SETNL) — 80386+.</summary>
        Setge,
        /// <summary>Set if Less (SF≠OF; alias SETNGE) — 80386+.</summary>
        Setl,
        /// <summary>Set if Less or Equal (ZF=1 or SF≠OF; alias SETNG) — 80386+.</summary>
        Setle,
        /// <summary>Set if Not Equal (ZF=0; alias SETNZ) — 80386+.</summary>
        Setne,
        /// <summary>Set if Not Overflow (OF=0) — 80386+.</summary>
        Setno,
        /// <summary>Set if Not Parity (PF=0; alias SETPO) — 80386+.</summary>
        Setnp,
        /// <summary>Set if Not Sign (SF=0) — 80386+.</summary>
        Setns,
        /// <summary>Set if Overflow (OF=1) — 80386+.</summary>
        Seto,
        /// <summary>Set if Parity (PF=1; alias SETPE) — 80386+.</summary>
        Setp,
        /// <summary>Set if Sign (SF=1) — 80386+.</summary>
        Sets,

        /// <summary>Set Carry Flag.</summary>
        Stc,
        /// <summary>Set Direction Flag.</summary>
        Std,
        /// <summary>Set Interrupt Flag.</summary>
        Sti,
        /// <summary>Store String byte.</summary>
        Stosb,
        /// <summary>Store String word.</summary>
        Stosw,
        /// <summary>Subtract.</summary>
        Sub,
        /// <summary>Logical compare (AND without writeback).</summary>
        Test,
        /// <summary>Wait for the BUSY pin to be asserted (FPU sync).</summary>
        Wait,
        /// <summary>Exchange operand contents.</summary>
        Xchg,
        /// <summary>Table look-up translation (load AL from DS:[BX+AL]).</summary>
        Xlat,
        /// <summary>Logical exclusive OR.</summary>
        Xor,

        // ── 80386+ bit manipulation + double-precision shifts (Phase B-3) ─

        /// <summary>Bit Test — set CF to selected bit; r/m unchanged (80386+, <c>0x0F 0xA3</c> reg form, <c>0x0F 0xBA /4</c> imm form).</summary>
        Bt,
        /// <summary>Bit Test and Set — set CF to selected bit, then set bit (80386+, <c>0x0F 0xAB</c> / <c>0x0F 0xBA /5</c>).</summary>
        Bts,
        /// <summary>Bit Test and Reset — set CF to selected bit, then clear bit (80386+, <c>0x0F 0xB3</c> / <c>0x0F 0xBA /6</c>).</summary>
        Btr,
        /// <summary>Bit Test and Complement — set CF to selected bit, then toggle bit (80386+, <c>0x0F 0xBB</c> / <c>0x0F 0xBA /7</c>).</summary>
        Btc,
        /// <summary>Bit Scan Forward — find lowest set bit, store index in dest (80386+, <c>0x0F 0xBC</c>). ZF=1 when source is zero.</summary>
        Bsf,
        /// <summary>Bit Scan Reverse — find highest set bit, store index in dest (80386+, <c>0x0F 0xBD</c>). ZF=1 when source is zero.</summary>
        Bsr,
        /// <summary>Double-precision Shift Left — shift dest left, filling low bits from source (80386+, <c>0x0F 0xA4</c> imm form, <c>0x0F 0xA5</c> CL form).</summary>
        Shld,
        /// <summary>Double-precision Shift Right — shift dest right, filling high bits from source (80386+, <c>0x0F 0xAC</c> imm form, <c>0x0F 0xAD</c> CL form).</summary>
        Shrd,

        // ── 80286+ system instructions (descriptor-table ops, 0x0F 0x00) ─

        /// <summary>Store Local Descriptor Table register (80286+, <c>0x0F 0x00 /0</c>).</summary>
        Sldt,
        /// <summary>Store Task Register (80286+, <c>0x0F 0x00 /1</c>).</summary>
        Str,
        /// <summary>Load Local Descriptor Table register (80286+, <c>0x0F 0x00 /2</c>).</summary>
        Lldt,
        /// <summary>Load Task Register (80286+, <c>0x0F 0x00 /3</c>).</summary>
        Ltr,
        /// <summary>Verify segment for read (80286+, <c>0x0F 0x00 /4</c>).</summary>
        Verr,
        /// <summary>Verify segment for write (80286+, <c>0x0F 0x00 /5</c>).</summary>
        Verw,
        /// <summary>Store Global Descriptor Table register (80286+, <c>0x0F 0x01 /0</c>).</summary>
        Sgdt,
        /// <summary>Store Interrupt Descriptor Table register (80286+, <c>0x0F 0x01 /1</c>).</summary>
        Sidt,
        /// <summary>Load Global Descriptor Table register (80286+, <c>0x0F 0x01 /2</c>).</summary>
        Lgdt,
        /// <summary>Load Interrupt Descriptor Table register (80286+, <c>0x0F 0x01 /3</c>).</summary>
        Lidt,
        /// <summary>Store Machine Status Word (CR0 low 16 bits) (80286+, <c>0x0F 0x01 /4</c>).</summary>
        Smsw,
        /// <summary>Load Machine Status Word (CR0 low 16 bits) (80286+, <c>0x0F 0x01 /6</c>).</summary>
        Lmsw,
        /// <summary>Load Access Rights byte (80286+, <c>0x0F 0x02</c>).</summary>
        Lar,
        /// <summary>Load Segment Limit (80286+, <c>0x0F 0x03</c>).</summary>
        Lsl,
        /// <summary>Clear Task Switch flag in CR0 (80286+, <c>0x0F 0x06</c>).</summary>
        Clts,
        /// <summary>Adjust Requested Privilege Level (80286+, <c>0x63</c>).</summary>
        Arpl,
        /// <summary>In-Circuit-Emulator Breakpoint (80386+, <c>0xF1</c>). Raises INT 1 on real silicon; stub no-op here.</summary>
        Icebp,
        /// <summary>Push all 16-bit GPRs onto the stack (80186+, <c>0x60</c>). Order: AX, CX, DX, BX, original-SP, BP, SI, DI.</summary>
        Pusha,
        /// <summary>Pop all 16-bit GPRs from the stack (80186+, <c>0x61</c>). Reverse of PUSHA.</summary>
        Popa,
        /// <summary>Check array index against bounds (80186+, <c>0x62</c>). Raises INT 5 if outside [m, m+2].</summary>
        Bound,
        /// <summary>Input string byte (80186+, <c>0x6C</c>). Reads from DX port to ES:DI.</summary>
        Insb,
        /// <summary>Input string word (80186+, <c>0x6D</c>).</summary>
        Insw,
        /// <summary>Output string byte (80186+, <c>0x6E</c>). Writes from DS:SI to DX port.</summary>
        Outsb,
        /// <summary>Output string word (80186+, <c>0x6F</c>).</summary>
        Outsw,
        /// <summary>Load All registers from memory — 80286 form at <c>0x0F 0x05</c>, 80386 form at <c>0x0F 0x07</c>. Both undocumented, both are stub no-ops.</summary>
        Loadall,

        // ── 80486+ instructions ─────────────────────────────────────────

        /// <summary>CPU identification (80486+, <c>0x0F 0xA2</c>).</summary>
        Cpuid,
        /// <summary>Byte swap 32-bit register (80486+, <c>0x0F 0xC8..0xCF</c>).</summary>
        Bswap,
        /// <summary>Compare and exchange — atomic primitive (80486+, <c>0x0F 0xB0/0xB1</c>).</summary>
        Cmpxchg,
        /// <summary>Exchange and add — atomic primitive (80486+, <c>0x0F 0xC0/0xC1</c>).</summary>
        Xadd,
        /// <summary>Invalidate cache without writeback (80486+, <c>0x0F 0x08</c>).</summary>
        Invd,
        /// <summary>Write back and invalidate cache (80486+, <c>0x0F 0x09</c>).</summary>
        Wbinvd,
        /// <summary>Invalidate TLB entry for memory operand (80486+, <c>0x0F 0x01 /7</c>).</summary>
        Invlpg,

        // ── 80186+ procedure frame ──────────────────────────────────────

        /// <summary>Make a stack frame (80186+, <c>0xC8 iw ib</c>): frame size in <see cref="DecodedInstruction8086.Imm"/>, nesting level in <see cref="DecodedInstruction8086.FarSegment"/>.</summary>
        Enter,
        /// <summary>Release a stack frame (80186+, <c>0xC9</c>).</summary>
        Leave,
    }

    /// <summary>
    /// Operand-class identifier carried in <see cref="DecodedInstruction8086.Op1Kind"/>
    /// / <see cref="DecodedInstruction8086.Op2Kind"/>. The disassembler
    /// branches on this when formatting; the decoder fills it in based on
    /// the opcode's encoding.
    /// </summary>
    public enum OperandKind8086 : byte
    {
        /// <summary>No operand in this slot — single-operand or zero-operand instruction.</summary>
        None = 0,
        /// <summary>Named 8-bit register from the GPR file (AL/CL/DL/BL/AH/CH/DH/BH); index in <c>RegIndex</c>.</summary>
        Reg8,
        /// <summary>Named 16-bit register (AX/CX/DX/BX/SP/BP/SI/DI); index in <c>RegIndex</c>.</summary>
        Reg16,
        /// <summary>Named 32-bit register (EAX/ECX/EDX/EBX/ESP/EBP/ESI/EDI); index in <c>RegIndex</c>. Emitted by the decoder when the encoding has a <c>0x66</c> operand-size override and the operand slot would otherwise be <see cref="Reg16"/> on a CpuLevel that honours the prefix (Intel80386+). 80486+ adds no further GPR-32 forms beyond what 80386 already covers.</summary>
        Reg32,
        /// <summary>Control register CR0..CR7 (80386+, <c>MOV r, CRn</c> / <c>MOV CRn, r</c>). Index 0..7 in <c>RegIndex</c>; Intel SDM defines only CR0 / CR2 / CR3 / CR4 — others are reserved.</summary>
        ControlReg,
        /// <summary>Debug register DR0..DR7 (80386+). Index 0..7; DR4/DR5 are aliased to DR6/DR7 on early 386.</summary>
        DebugReg,
        /// <summary>Test register TR3..TR7 (80486 only — TR6/TR7 are the ones in use; TR3..TR5 added on Pentium and removed thereafter). Index 0..7.</summary>
        TestReg,
        /// <summary>Segment register (ES/CS/SS/DS); index 0..3 in <c>RegIndex</c>.</summary>
        Seg,
        /// <summary>8-bit immediate; value in <c>Imm</c> low byte.</summary>
        Imm8,
        /// <summary>16-bit immediate; value in <c>Imm</c>.</summary>
        Imm16,
        /// <summary>32-bit immediate; value in <c>Imm</c> (low 32 bits of the <c>uint</c>). Emitted by the decoder when <c>0x66</c> operand-size override is in effect on an <see cref="Imm16"/>-shaped operand slot.</summary>
        Imm32,
        /// <summary>8-bit signed immediate sign-extended to 16-bit; raw byte in <c>Imm</c> low byte.</summary>
        Imm8Sx,
        /// <summary>8-bit signed immediate sign-extended to 32-bit; raw byte in <c>Imm</c> low byte. The 80186+ three-operand IMUL r32/r32/imm8 form needs this for its 32-bit variant.</summary>
        Imm8Sx32,
        /// <summary>Memory operand resolved through the embedded <see cref="DecodedModRm"/>; size byte/word implied by the mnemonic.</summary>
        ModRm8,
        /// <summary>16-bit memory or register operand via ModR/M.</summary>
        ModRm16,
        /// <summary>32-bit memory or register operand via ModR/M. Emitted when <c>0x66</c> operand-size override is in effect; the addressing-mode bytes are still 16-bit unless <c>0x67</c> address-size override is also present.</summary>
        ModRm32,
        /// <summary>Direct-offset memory operand (MOV moffs forms); 16-bit offset in <c>Imm</c>, size byte.</summary>
        Moffs8,
        /// <summary>Direct-offset memory operand, 16-bit access; offset in <c>Imm</c>.</summary>
        Moffs16,
        /// <summary>Direct-offset memory operand, 32-bit access; offset in <c>Imm</c>. Emitted under <c>0x66</c> operand-size override.</summary>
        Moffs32,
        /// <summary>PC-relative 8-bit displacement (Jcc, LOOP, JCXZ, JMP short); absolute target in <c>Imm</c> (already resolved to ushort).</summary>
        Rel8,
        /// <summary>PC-relative 16-bit displacement (near JMP/CALL); absolute target in <c>Imm</c>.</summary>
        Rel16,
        /// <summary>PC-relative 32-bit displacement (near JMP/CALL with 0x66 override on 80386+); absolute target in <c>Imm</c>.</summary>
        Rel32,
        /// <summary>Far pointer (seg:off) — segment in <c>FarSegment</c>, offset in <c>Imm</c>.</summary>
        FarPtr,
        /// <summary>Implicit accumulator AL (operand is fixed by the encoding).</summary>
        AL,
        /// <summary>Implicit accumulator AX.</summary>
        AX,
        /// <summary>Implicit DX (used by variable-port IN/OUT).</summary>
        DX,
        /// <summary>Implicit constant 1 (shift-by-1 forms).</summary>
        One,
        /// <summary>Implicit CL register (variable shift count).</summary>
        CL,
        /// <summary>Implicit ES segment operand (PUSH ES / POP ES).</summary>
        ES,
        /// <summary>Implicit CS segment operand (PUSH CS).</summary>
        CS,
        /// <summary>Implicit SS segment operand (PUSH SS / POP SS).</summary>
        SS,
        /// <summary>Implicit DS segment operand (PUSH DS / POP DS).</summary>
        DS,
        /// <summary>Implicit FS segment operand (PUSH FS / POP FS, 80386+).</summary>
        FS,
        /// <summary>Implicit GS segment operand (PUSH GS / POP GS, 80386+).</summary>
        GS,
    }

    /// <summary>
    /// Pure-data payload returned by <see cref="Cpu8086Decoder.Decode(RetroCore.Abstractions.ISystemBus, uint, bool, bool)"/>.
    /// Carries everything the <see cref="Disassembler.Intel8086Disassembler"/>
    /// needs to format a single instruction at a fixed linear address —
    /// prefixes, mnemonic, two operand descriptors, an embedded ModR/M for
    /// memory operands, and the total encoded length so the caller can
    /// advance its disassembly cursor.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why a struct.</b> Returned by-value, never boxed. Disassembly is
    /// not a hot path, but the struct shape keeps the decoder allocation-
    /// free and makes the data flow obvious.
    /// </para>
    /// <para>
    /// <b>Why not used by ExecuteOne yet.</b> Phase 5 scope is the
    /// disassembler. The execute path remains the optimised
    /// <see cref="DispatchTable"/> indirect dispatch; switching it to consume
    /// <see cref="DecodedInstruction8086"/> would need a measured-overhead
    /// study (per the execution plan's Phase 7 performance-pass roadmap).
    /// </para>
    /// </remarks>
    public readonly struct DecodedInstruction8086
    {
        /// <summary>Resolved mnemonic — <see cref="Mnemonic8086.Invalid"/> for unrecognised encodings.</summary>
        public readonly Mnemonic8086 Mnemonic;

        /// <summary>Operand-class for the first (destination) operand.</summary>
        public readonly OperandKind8086 Op1Kind;

        /// <summary>Operand-class for the second (source) operand.</summary>
        public readonly OperandKind8086 Op2Kind;

        /// <summary>
        /// Segment-override prefix observed before the opcode. <c>-1</c> = none.
        /// <c>0/1/2/3</c> = ES / CS / SS / DS (matching prefix bytes 0x26 / 0x2E
        /// / 0x36 / 0x3E). Disassembler prefixes memory operands when set.
        /// </summary>
        public readonly sbyte SegmentOverride;

        /// <summary>REP / REPE / REPNE prefix byte; <c>0</c> = none. Disassembler emits <c>rep</c> / <c>repne</c> when set on a string instruction.</summary>
        public readonly byte RepPrefix;

        /// <summary>LOCK prefix observed; emitted verbatim by the disassembler.</summary>
        public readonly bool LockPrefix;

        /// <summary>Primary opcode byte (post-prefix). Useful for tracing.</summary>
        public readonly byte Opcode;

        /// <summary>True when the instruction operates on byte operands (size disambiguation for ambiguous forms).</summary>
        public readonly bool IsByte;

        /// <summary>Register index 0..7 for <see cref="OperandKind8086.Reg8"/> / <see cref="OperandKind8086.Reg16"/> / <see cref="OperandKind8086.Seg"/>. Used for the operand slot whose kind names a register.</summary>
        public readonly byte RegIndex;

        /// <summary>Embedded ModR/M payload — meaningful only when at least one operand kind is <see cref="OperandKind8086.ModRm8"/> / <see cref="OperandKind8086.ModRm16"/>.</summary>
        public readonly DecodedModRm ModRm;

        /// <summary>Immediate / displacement / target depending on which operand kind names this field. Wave 4.5b items 5+6 widened this from <c>ushort</c> to <c>uint</c> so 80386+ 32-bit immediates fit; the existing 39 decoder callsites pass <c>ushort</c> values via implicit conversion (the new top 16 bits are zero on those paths). Already PC-resolved for relative-jump forms.</summary>
        public readonly uint Imm;

        /// <summary>Segment value for <see cref="OperandKind8086.FarPtr"/>; zero otherwise.</summary>
        public readonly ushort FarSegment;

        /// <summary>Total encoded length in bytes (prefixes + opcode + ModR/M + displacement + immediate). The caller advances its disassembly cursor by exactly this much.</summary>
        public readonly byte Length;

        /// <summary>True when the instruction runs with a 32-bit OPERAND size: a 32-bit code segment without a <c>0x66</c> prefix, or a 16-bit one with it (80386 Programmer's Reference Manual 1986, Table 17-1). 16-bit operand slots are then rendered as 32-bit (EAX/EBX/...) and 16-bit immediate slots are 32-bit. (Before 2026-11-22 this was the plain "0x66 seen" flag, which is the same thing in a 16-bit code segment.)</summary>
        public readonly bool OperandSizeOverride;

        /// <summary>True when the instruction runs with a 32-bit ADDRESS size: a 32-bit code segment without a <c>0x67</c> prefix, or a 16-bit one with it. The ModR/M decoder then uses the 32-bit forms (EAX..EDI base / index, SIB byte, 32-bit displacements) and a direct memory offset is 32 bits.</summary>
        public readonly bool AddressSizeOverride;

        /// <summary>Construct a decoded instruction. Internal — the decoder is the only producer.</summary>
        internal DecodedInstruction8086(
            Mnemonic8086 mnemonic,
            OperandKind8086 op1Kind,
            OperandKind8086 op2Kind,
            sbyte segmentOverride,
            byte repPrefix,
            bool lockPrefix,
            byte opcode,
            bool isByte,
            byte regIndex,
            in DecodedModRm modRm,
            uint imm,
            ushort farSegment,
            byte length)
            : this(mnemonic, op1Kind, op2Kind, segmentOverride, repPrefix, lockPrefix,
                   opcode, isByte, regIndex, in modRm, imm, farSegment, length,
                   operandSizeOverride: false, addressSizeOverride: false)
        { }

        /// <summary>Construct with all fields including the Wave 4.5b items 5+6 prefix-override booleans. Used by <see cref="Cpu8086Decoder.Decode(RetroCore.Abstractions.ISystemBus, uint, bool, bool)"/> when wrapping a result with prefix metadata.</summary>
        internal DecodedInstruction8086(
            Mnemonic8086 mnemonic,
            OperandKind8086 op1Kind,
            OperandKind8086 op2Kind,
            sbyte segmentOverride,
            byte repPrefix,
            bool lockPrefix,
            byte opcode,
            bool isByte,
            byte regIndex,
            in DecodedModRm modRm,
            uint imm,
            ushort farSegment,
            byte length,
            bool operandSizeOverride,
            bool addressSizeOverride)
        {
            Mnemonic = mnemonic;
            Op1Kind = op1Kind;
            Op2Kind = op2Kind;
            SegmentOverride = segmentOverride;
            RepPrefix = repPrefix;
            LockPrefix = lockPrefix;
            Opcode = opcode;
            IsByte = isByte;
            RegIndex = regIndex;
            ModRm = modRm;
            Imm = imm;
            FarSegment = farSegment;
            Length = length;
            OperandSizeOverride = operandSizeOverride;
            AddressSizeOverride = addressSizeOverride;
        }

        /// <summary>Return a copy of this decoded instruction with the prefix-override booleans set. Used by <see cref="Cpu8086Decoder.Decode(RetroCore.Abstractions.ISystemBus, uint, bool, bool)"/> to attach the 0x66/0x67 observations to a result produced by an inner DecodeOpcode call that doesn't know about them.</summary>
        internal DecodedInstruction8086 WithPrefixOverrides(bool operandSizeOverride, bool addressSizeOverride)
            => new DecodedInstruction8086(
                Mnemonic, Op1Kind, Op2Kind, SegmentOverride, RepPrefix, LockPrefix,
                Opcode, IsByte, RegIndex, in ModRm, Imm, FarSegment, Length,
                operandSizeOverride, addressSizeOverride);

        /// <summary>Return a copy with the immediate widened from 16-bit to 32-bit and the operand kinds promoted from <see cref="OperandKind8086.Imm16"/> / <see cref="OperandKind8086.Rel16"/> / <see cref="OperandKind8086.Moffs16"/> to their 32-bit twins. Used when the encoding had a <c>0x66</c> operand-size override and an additional 2 bytes have been read after <see cref="Cpu8086Decoder.DecodeOpcode"/> already consumed the 16-bit body.</summary>
        internal DecodedInstruction8086 WithImm32(uint imm32, byte newLength)
            => new DecodedInstruction8086(
                Mnemonic,
                Promote16To32(Op1Kind),
                Promote16To32(Op2Kind),
                SegmentOverride, RepPrefix, LockPrefix,
                Opcode, IsByte, RegIndex, in ModRm, imm32, FarSegment, newLength,
                OperandSizeOverride, AddressSizeOverride);

        private static OperandKind8086 Promote16To32(OperandKind8086 k) => k switch
        {
            OperandKind8086.Imm16 => OperandKind8086.Imm32,
            OperandKind8086.Rel16 => OperandKind8086.Rel32,
            OperandKind8086.Moffs16 => OperandKind8086.Moffs32,
            _ => k,
        };

        /// <summary>Return a copy with a new total length. Used to count the prefixes in front of an unrecognised opcode byte.</summary>
        internal DecodedInstruction8086 WithLength(byte newLength)
            => new DecodedInstruction8086(
                Mnemonic, Op1Kind, Op2Kind, SegmentOverride, RepPrefix, LockPrefix,
                Opcode, IsByte, RegIndex, in ModRm, Imm, FarSegment, newLength,
                OperandSizeOverride, AddressSizeOverride);

        /// <summary>Return a copy with a new immediate / target, new operand kinds, a new far-pointer selector and a new length. Used when a 32-bit operand or address size adds bytes after the 16-bit form was decoded.</summary>
        internal DecodedInstruction8086 WithImmAndKinds(uint imm, OperandKind8086 op1Kind, OperandKind8086 op2Kind, ushort farSegment, byte newLength)
            => new DecodedInstruction8086(
                Mnemonic, op1Kind, op2Kind, SegmentOverride, RepPrefix, LockPrefix,
                Opcode, IsByte, RegIndex, in ModRm, imm, farSegment, newLength,
                OperandSizeOverride, AddressSizeOverride);

        /// <summary>Build the canonical "unrecognised" decode of length 1 for opcode <paramref name="op"/>. Disassembler renders this as a <c>DB</c> directive.</summary>
        public static DecodedInstruction8086 InvalidByte(byte op)
            => new DecodedInstruction8086(
                Mnemonic8086.Invalid,
                OperandKind8086.None,
                OperandKind8086.None,
                -1, 0, false,
                op, false, 0,
                default,
                op, (ushort)0,
                1);
    }
}
