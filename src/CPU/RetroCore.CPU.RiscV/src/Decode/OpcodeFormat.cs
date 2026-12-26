//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// How an instruction's operands are printed. One formatter per value, shared by every
    /// instruction of that shape.
    /// </summary>
    public enum OpcodeFormat
    {
        /// <summary>
        /// Mnemonic only: <c>ecall</c>, <c>mret</c>, <c>fence.i</c>.
        /// </summary>
        None,

        /// <summary>
        /// <c>add rd, rs1, rs2</c>.
        /// </summary>
        R,

        /// <summary>
        /// <c>addi rd, rs1, imm</c>.
        /// </summary>
        I,

        /// <summary>
        /// <c>slli rd, rs1, shamt</c>.
        /// </summary>
        Shift,

        /// <summary>
        /// <c>lw rd, imm(rs1)</c>.
        /// </summary>
        Load,

        /// <summary>
        /// <c>sw rs2, imm(rs1)</c>.
        /// </summary>
        Store,

        /// <summary>
        /// <c>beq rs1, rs2, target</c>.
        /// </summary>
        Branch,

        /// <summary>
        /// <c>jal rd, target</c>.
        /// </summary>
        Jal,

        /// <summary>
        /// <c>jalr rd, imm(rs1)</c>.
        /// </summary>
        Jalr,

        /// <summary>
        /// <c>lui rd, imm20</c>.
        /// </summary>
        U,

        /// <summary>
        /// <c>csrrw rd, csr, rs1</c>.
        /// </summary>
        Csr,

        /// <summary>
        /// <c>csrrwi rd, csr, uimm</c>.
        /// </summary>
        CsrI,

        /// <summary>
        /// <c>clz rd, rs1</c>: one source register.
        /// </summary>
        Unary,

        /// <summary>
        /// <c>lr.w rd, (rs1)</c>, with an <c>.aq</c>, <c>.rl</c> or <c>.aqrl</c> suffix when those bits are set.
        /// </summary>
        LoadReserved,

        /// <summary>
        /// <c>amoadd.w rd, rs2, (rs1)</c> and <c>sc.w</c>, with the same suffixes as <see cref="LoadReserved"/>.
        /// </summary>
        Atomic,

        /// <summary>
        /// <c>sfence.vma rs1, rs2</c>: two source registers, no destination.
        /// </summary>
        Rs1Rs2,

        /// <summary>
        /// <c>flw fd, imm(rs1)</c>.
        /// </summary>
        FLoad,

        /// <summary>
        /// <c>fsw fs2, imm(rs1)</c>.
        /// </summary>
        FStore,

        /// <summary>
        /// <c>fadd.s fd, fs1, fs2</c>, with the rounding mode after them when the encoding has
        /// an rm field that is not dyn.
        /// </summary>
        FR,

        /// <summary>
        /// <c>fmadd.s fd, fs1, fs2, fs3</c>, with the rounding mode as for <see cref="FR"/>.
        /// </summary>
        FR4,

        /// <summary>
        /// <c>fsqrt.s fd, fs1</c> and <c>fcvt.s.d fd, fs1</c>, with the rounding mode as for <see cref="FR"/>.
        /// </summary>
        F2,

        /// <summary>
        /// <c>feq.s rd, fs1, fs2</c>: an integer result from two floating-point sources.
        /// </summary>
        FCmp,

        /// <summary>
        /// <c>fcvt.w.s rd, fs1</c>, <c>fmv.x.w</c> and <c>fclass.s</c>: an integer result from one
        /// floating-point source, with the rounding mode as for <see cref="FR"/>.
        /// </summary>
        FToX,

        /// <summary>
        /// <c>fcvt.s.w fd, rs1</c> and <c>fmv.w.x</c>: a floating-point result from one integer
        /// source, with the rounding mode as for <see cref="FR"/>.
        /// </summary>
        XToF,
    }
}
