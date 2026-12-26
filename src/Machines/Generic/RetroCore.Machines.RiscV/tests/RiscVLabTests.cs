//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Chips.RiscV;
using RetroCore.Common.Format;
using RetroCore.CPU.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The RISC-V course labs, chapters 0 to 10: each lab program runs on the machine its chapter
/// names, and each test checks what the chapter tells the reader they will see.
/// </summary>
/// <remarks>
/// The chapters are in the riscv-course repository (github.com/RetroCoreLabs/riscv-course,
/// docs/labs/), which carries its own copy of the lab files. The programs and their ELF files
/// these tests run are in tests/assets/labs/; keep the two copies the same. Addresses and instruction words below come from the toolchain's
/// objdump of the committed ELF files; the tests also look the addresses up in the ELF
/// symbol table, so a rebuilt program that moved would fail here first. Chapter 5 runs the
/// FreeRTOS demo from the media root instead (riscv32-rtos), and chapter 9 the OpenSBI
/// firmware and Linux kernel (riscv64-linux); without them those tests fail with a message
/// that says how to build them. The chapter 9 addresses inside OpenSBI and the kernel come
/// from the objdump of fw_jump-rv64.elf and vmlinux next to those images.
/// </remarks>
[TestFixture]
public class RiscVLabTests
{
    // Where every lab program starts: the first byte of RAM.
    private const uint Start = 0x8000_0000;

    // Enough instructions for any of the labs 0 to 3 to reach the power-off write.
    private const int RunLimit = 10_000;

    // ── Chapter 0: registers, formats, encoding ───────────────────────

    // addi a0, zero, 5 / addi a1, zero, -3 / add a2, a0, a1
    private const uint AddiA0Word = 0x0050_0513;
    private const uint AddiA1Word = 0xFFD0_0593;
    private const uint AddA2Word = 0x00B5_0633;

    // The Try line: addi a1, zero, 7.
    private const uint TryAddiA1Word = 0x0070_0593;

    [Test]
    public void Lab00_StepAddiAndAdd_FillsA0A1A2()
    {
        RiscV32BareMachine machine = Load("00-registers", "registers-rv32.elf", out ElfReader.ElfInfo elf);
        Assert.That(Symbol(elf, "_start"), Is.EqualTo(Start));
        RunUntilPc(machine, Start);

        machine.RiscVCpu.ExecuteOne();
        Assert.That((uint)machine.RiscVCpu.State.X10, Is.EqualTo(5u), "a0 after addi a0, zero, 5");

        machine.RiscVCpu.ExecuteOne();
        Assert.That((uint)machine.RiscVCpu.State.X11, Is.EqualTo(0xFFFF_FFFDu), "a1 after addi a1, zero, -3");
        Assert.That((int)machine.RiscVCpu.State.X11, Is.EqualTo(-3));

        machine.RiscVCpu.ExecuteOne();
        Assert.That((uint)machine.RiscVCpu.State.X12, Is.EqualTo(2u), "a2 after add a2, a0, a1");
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo((ulong)Symbol(elf, "done")));
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo(0x8000_000Cul));

        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(machine.PowerOffRequest, Is.EqualTo(SiFiveTestRequest.Pass));
    }

    [Test]
    public void Lab00_InstructionWords_DecodeToTheFieldsInTheChapter()
    {
        RiscV32BareMachine machine = Load("00-registers", "registers-rv32.elf", out ElfReader.ElfInfo elf);

        uint addiA0 = ReadWord(machine, Start);
        uint addiA1 = ReadWord(machine, Start + 4);
        uint add = ReadWord(machine, Start + 8);
        Assert.That(addiA0, Is.EqualTo(AddiA0Word));
        Assert.That(addiA1, Is.EqualTo(AddiA1Word));
        Assert.That(add, Is.EqualTo(AddA2Word));

        // addi is I-type: imm[11:0] | rs1 | funct3 | rd | opcode.
        Assert.That(Opcode(addiA0), Is.EqualTo(0x13u), "OP-IMM");
        Assert.That(Rd(addiA0), Is.EqualTo(10u), "rd = x10 = a0");
        Assert.That(Funct3(addiA0), Is.EqualTo(0u), "funct3 000 = addi");
        Assert.That(Rs1(addiA0), Is.EqualTo(0u), "rs1 = x0 = zero");
        Assert.That(ImmI(addiA0), Is.EqualTo(5));

        Assert.That(Opcode(addiA1), Is.EqualTo(0x13u));
        Assert.That(Rd(addiA1), Is.EqualTo(11u), "rd = x11 = a1");
        Assert.That(addiA1 >> 20, Is.EqualTo(0xFFDu), "imm[11:0] as stored");
        Assert.That(ImmI(addiA1), Is.EqualTo(-3), "sign-extended from bit 11");

        // add is R-type: funct7 | rs2 | rs1 | funct3 | rd | opcode.
        Assert.That(Opcode(add), Is.EqualTo(0x33u), "OP");
        Assert.That(Rd(add), Is.EqualTo(12u), "rd = x12 = a2");
        Assert.That(Funct3(add), Is.EqualTo(0u));
        Assert.That(Rs1(add), Is.EqualTo(10u), "rs1 = x10 = a0");
        Assert.That(Rs2(add), Is.EqualTo(11u), "rs2 = x11 = a1");
        Assert.That(add >> 25, Is.EqualTo(0u), "funct7 0000000 = add, not sub");

        // The debugger's disassembly shows ABI names.
        CpuRiscVDisassembler dis = machine.RiscVCpu.Disassembler;
        Assert.That(dis.DisassembleSingleInstruction(Start), Is.EqualTo("addi a0, zero, 5"));
        Assert.That(dis.DisassembleSingleInstruction(Start + 4), Is.EqualTo("addi a1, zero, -3"));
        Assert.That(dis.DisassembleSingleInstruction(Start + 8), Is.EqualTo("add a2, a0, a1"));
    }

    [Test]
    public void Lab00_Try_AddiA1Seven_MakesA2Twelve()
    {
        // The Try step changes "addi a1, zero, -3" to "addi a1, zero, 7". This test makes the
        // same change by writing the new instruction word over the old one in RAM.
        RiscV32BareMachine machine = Load("00-registers", "registers-rv32.elf", out ElfReader.ElfInfo elf);
        WriteWord(machine, Start + 4, TryAddiA1Word);
        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That((uint)machine.RiscVCpu.State.X11, Is.EqualTo(7u));
        Assert.That((uint)machine.RiscVCpu.State.X12, Is.EqualTo(12u), "5 + 7");
    }

    // ── Chapter 1: loads, stores, branches, calls, the ABI ────────────

    private const uint Add3 = 0x8000_0024;
    private const uint TwiceSum = 0x8000_0060;
    private const uint Main = 0x8000_00A4;
    private const uint StackTop = 0x8000_10E0;

    // In twice_sum: the instruction after "jal ra, add3", and "addi a2, zero, 1".
    private const uint AfterCallAdd3 = 0x8000_0084;
    private const uint LoadA2One = 0x8000_0074;

    // In main: the instruction after "jal ra, twice_sum". In _start: the one after "call main".
    private const uint AfterCallTwiceSum = 0x8000_00BC;
    private const uint AfterCallMain = 0x8000_000C;

    // The Try line: add3(x, x, 2) compiles to addi a2, zero, 2.
    private const uint TryLoadA2TwoWord = 0x0020_0613;

    [Test]
    public void Lab01_Main_Returns42()
    {
        RiscV32BareMachine machine = Load("01-calls", "calls-rv32.elf", out ElfReader.ElfInfo elf);
        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That((uint)machine.RiscVCpu.State.X10, Is.EqualTo(42u), "a0 = twice_sum(10) = (10 + 10 + 1) * 2");
    }

    [Test]
    public void Lab01_CallFrames_AtAdd3Entry_HoldTheChapterValues()
    {
        RiscV32BareMachine machine = Load("01-calls", "calls-rv32.elf", out ElfReader.ElfInfo elf);
        Assert.That(Symbol(elf, "add3"), Is.EqualTo(Add3));
        Assert.That(Symbol(elf, "twice_sum"), Is.EqualTo(TwiceSum));
        Assert.That(Symbol(elf, "main"), Is.EqualTo(Main));
        Assert.That(Symbol(elf, "_stack_top"), Is.EqualTo(StackTop));

        // Breakpoint 1: main's first instruction. The stack is empty.
        RunUntilPc(machine, Main);
        Assert.That((uint)machine.RiscVCpu.State.X2, Is.EqualTo(StackTop), "sp");
        Assert.That((uint)machine.RiscVCpu.State.X1, Is.EqualTo(AfterCallMain), "ra = back into _start");

        // Breakpoint 2: twice_sum's first instruction.
        RunUntilPc(machine, TwiceSum);
        Assert.That((uint)machine.RiscVCpu.State.X10, Is.EqualTo(10u), "a0 = x");
        Assert.That((uint)machine.RiscVCpu.State.X1, Is.EqualTo(AfterCallTwiceSum), "ra = back into main");
        Assert.That((uint)machine.RiscVCpu.State.X2, Is.EqualTo(0x8000_10D0u), "sp: main took 16 bytes");

        // Breakpoint 3: add3's first instruction.
        RunUntilPc(machine, Add3);
        Assert.That((uint)machine.RiscVCpu.State.X10, Is.EqualTo(10u), "a0 = a");
        Assert.That((uint)machine.RiscVCpu.State.X11, Is.EqualTo(10u), "a1 = b");
        Assert.That((uint)machine.RiscVCpu.State.X12, Is.EqualTo(1u), "a2 = c");
        Assert.That((uint)machine.RiscVCpu.State.X1, Is.EqualTo(AfterCallAdd3), "ra = back into twice_sum");
        Assert.That((uint)machine.RiscVCpu.State.X2, Is.EqualTo(0x8000_10A0u), "sp: twice_sum took 48 bytes");
        Assert.That((uint)machine.RiscVCpu.State.X8, Is.EqualTo(0x8000_10D0u), "s0 = twice_sum's frame pointer");

        // The stack, from sp up: twice_sum's frame (48 bytes), then main's (16 bytes).
        Assert.That(ReadWord(machine, 0x8000_10AC), Is.EqualTo(10u), "twice_sum's x, at s0 - 36");
        Assert.That(ReadWord(machine, 0x8000_10C8), Is.EqualTo(0x8000_10E0u), "twice_sum saved main's s0");
        Assert.That(ReadWord(machine, 0x8000_10CC), Is.EqualTo(AfterCallTwiceSum), "twice_sum saved its ra");
        Assert.That(ReadWord(machine, 0x8000_10D8), Is.EqualTo(0u), "main saved _start's s0, still 0");
        Assert.That(ReadWord(machine, 0x8000_10DC), Is.EqualTo(AfterCallMain), "main saved its ra");

        // Step out of add3: the result is back in a0 and sp is where it was.
        RunUntilPc(machine, AfterCallAdd3);
        Assert.That((uint)machine.RiscVCpu.State.X10, Is.EqualTo(21u), "add3(10, 10, 1)");
        Assert.That((uint)machine.RiscVCpu.State.X2, Is.EqualTo(0x8000_10A0u), "add3 gave its 32 bytes back");
    }

    [Test]
    public void Lab01_Try_Add3WithTwo_Returns44()
    {
        // The Try step changes add3(x, x, 1) to add3(x, x, 2). The only instruction that
        // changes is "addi a2, zero, 1"; this test writes "addi a2, zero, 2" over it in RAM.
        RiscV32BareMachine machine = Load("01-calls", "calls-rv32.elf", out ElfReader.ElfInfo elf);
        Assert.That(ReadWord(machine, LoadA2One), Is.EqualTo(0x0010_0613u), "addi a2, zero, 1");
        WriteWord(machine, LoadA2One, TryLoadA2TwoWord);
        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That((uint)machine.RiscVCpu.State.X10, Is.EqualTo(44u), "(10 + 10 + 2) * 2");
    }

    // ── Chapter 2: CSRs, machine mode, traps ─────────────────────────

    private const uint Bad = 0x8000_0010;
    private const uint After = 0x8000_0014;
    private const uint Handler = 0x8000_002C;

    // csrw mhartid, zero, and the Try line: ecall.
    private const uint CsrwMhartidWord = 0xF140_1073;
    private const uint EcallWord = 0x0000_0073;

    [Test]
    public void Lab02_IllegalInstruction_SetsMepcMcauseMtval_AndJumpsToMtvec()
    {
        RiscV32BareMachine machine = Load("02-traps", "traps-rv32.elf", out ElfReader.ElfInfo elf);
        Assert.That(Symbol(elf, "bad"), Is.EqualTo(Bad));
        Assert.That(Symbol(elf, "after"), Is.EqualTo(After));
        Assert.That(Symbol(elf, "handler"), Is.EqualTo(Handler));
        Assert.That(ReadWord(machine, Bad), Is.EqualTo(CsrwMhartidWord));

        RunUntilPc(machine, Bad);
        CSRFile csrs = machine.RiscVCpu.State.Csrs;
        Assert.That(csrs.Read(CSRFile.MTVEC), Is.EqualTo((ulong)Handler), "mtvec, written by csrw");
        Assert.That(machine.RiscVCpu.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M), "the program runs in machine mode");

        // One step: the bad instruction does not run; the hart traps to mtvec.
        machine.RiscVCpu.ExecuteOne();
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo((ulong)Handler), "pc = mtvec");
        Assert.That(csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)Bad), "mepc = the instruction that trapped");
        Assert.That(csrs.Read(CSRFile.MCAUSE), Is.EqualTo(2ul), "mcause 2 = illegal instruction");
        Assert.That(csrs.Read(CSRFile.MTVAL), Is.EqualTo((ulong)CsrwMhartidWord), "mtval = the instruction bits");
        Assert.That(csrs.Read(CSRFile.MHARTID), Is.EqualTo(0ul), "mhartid did not change");

        // The handler adds 4 to mepc and returns there.
        RunUntilPc(machine, After);
        Assert.That(csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)After));
        Assert.That((uint)machine.RiscVCpu.State.X10, Is.EqualTo(1u), "a0 counted one trap");

        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(machine.PowerOffRequest, Is.EqualTo(SiFiveTestRequest.Pass));
    }

    [Test]
    public void Lab02_Try_Ecall_GivesMcause11()
    {
        // The Try step changes "csrw mhartid, zero" to "ecall". This test writes the ecall word
        // over the old one in RAM.
        RiscV32BareMachine machine = Load("02-traps", "traps-rv32.elf", out ElfReader.ElfInfo elf);
        WriteWord(machine, Bad, EcallWord);
        RunUntilPc(machine, Handler);
        CSRFile csrs = machine.RiscVCpu.State.Csrs;
        Assert.That(csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)Bad), "mepc = the ecall");
        Assert.That(csrs.Read(CSRFile.MCAUSE), Is.EqualTo(11ul), "mcause 11 = ecall from machine mode");
        Assert.That(csrs.Read(CSRFile.MTVAL), Is.EqualTo(0ul), "ecall leaves mtval 0");

        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That((uint)machine.RiscVCpu.State.X10, Is.EqualTo(1u));
    }

    // ── Chapter 3: M and C, RV32 vs RV64 ─────────────────────────────

    // The bytes of code in each build of mc.c: main's last byte + 1 - 0x8000_0000.
    private const int Rv32imCodeBytes = 152;
    private const int Rv32imcCodeBytes = 100;
    private const int Rv64imCodeBytes = 152;
    private const int Rv64imcCodeBytes = 108;

    // Words that are the same in all four builds, or in both builds of one width.
    private const uint MulA0A0A1Word = 0x02B5_0533;
    private const uint DivA0A0A1Word = 0x02B5_4533;
    private const uint RemA0A0A1Word = 0x02B5_6533;
    private const uint RetWord = 0x0000_8067;
    private const ushort CJrRaHalf = 0x8082;
    private const ushort CLiA1TwoHalf = 0x4589;
    private const ushort CSwA0Half = 0xC008;
    private const ushort CSdA0Half = 0xE008;

    // In mc-rv32imc.elf: product, quotient, main, the return point after product, and results.
    private const uint Rv32cProduct = 0x8000_001E;
    private const uint Rv32cQuotient = 0x8000_0024;
    private const uint Rv32cMain = 0x8000_0030;
    private const uint Rv32cAfterProduct = 0x8000_0040;
    private const uint Rv32cResults = 0x8000_0064;

    // "c.li a1, 2" before the call to quotient, and the Try line: "c.li a1, 0".
    private const uint Rv32cQuotientDivisor = 0x8000_004A;
    private const ushort CLiA1ZeroHalf = 0x4581;

    // In mc-rv64imc.elf.
    private const uint Rv64cProduct = 0x8000_0020;
    private const uint Rv64cAfterProduct = 0x8000_0044;
    private const uint Rv64cResults = 0x8000_0070;

    // 100000 * 100000 = 10,000,000,000 = 0x2_540B_E400. RV32 keeps the low 32 bits.
    private const ulong Product64 = 0x2_540B_E400;
    private const uint Product32 = 0x540B_E400;

    [Test]
    public void Lab03_FourBuilds_HaveTheChapterSizesAndWords()
    {
        ElfReader.ElfInfo rv32im = Elf("03-mc", "mc-rv32im.elf");
        ElfReader.ElfInfo rv32imc = Elf("03-mc", "mc-rv32imc.elf");
        ElfReader.ElfInfo rv64im = Elf("03-mc", "mc-rv64im.elf");
        ElfReader.ElfInfo rv64imc = Elf("03-mc", "mc-rv64imc.elf");
        Assert.That(rv32im.Is32Bit && rv32imc.Is32Bit, Is.True, "the RV32 builds are ELF32");
        Assert.That(rv64im.Is32Bit || rv64imc.Is32Bit, Is.False, "the RV64 builds are ELF64");

        Assert.That(CodeBytes(rv32im), Is.EqualTo(Rv32imCodeBytes), "rv32im");
        Assert.That(CodeBytes(rv32imc), Is.EqualTo(Rv32imcCodeBytes), "rv32imc");
        Assert.That(CodeBytes(rv64im), Is.EqualTo(Rv64imCodeBytes), "rv64im");
        Assert.That(CodeBytes(rv64imc), Is.EqualTo(Rv64imcCodeBytes), "rv64imc");

        Assert.That(Symbol(rv32im, "product"), Is.EqualTo(0x8000_0024u));
        Assert.That(Symbol(rv32imc, "product"), Is.EqualTo(Rv32cProduct));
        Assert.That(Symbol(rv64im, "product"), Is.EqualTo(0x8000_0024u));
        Assert.That(Symbol(rv64imc, "product"), Is.EqualTo(Rv64cProduct));
        Assert.That(Symbol(rv32imc, "quotient"), Is.EqualTo(Rv32cQuotient));
        Assert.That(Symbol(rv32imc, "main"), Is.EqualTo(Rv32cMain));
        Assert.That(Symbol(rv32imc, "results"), Is.EqualTo(Rv32cResults));
        Assert.That(Symbol(rv64imc, "results"), Is.EqualTo(Rv64cResults));

        // product is "mul a0, a0, a1" then a return, in every build.
        Assert.That(ElfWord(rv32im, 0x8000_0024), Is.EqualTo(MulA0A0A1Word), "rv32im mul");
        Assert.That(ElfWord(rv32im, 0x8000_0028), Is.EqualTo(RetWord), "rv32im ret = jalr zero, 0(ra)");
        Assert.That(ElfWord(rv64im, 0x8000_0024), Is.EqualTo(MulA0A0A1Word), "rv64im mul: the same word");
        Assert.That(ElfWord(rv64im, 0x8000_0028), Is.EqualTo(RetWord));
        Assert.That(ElfWord(rv32imc, Rv32cProduct), Is.EqualTo(MulA0A0A1Word), "mul has no 16-bit form");
        Assert.That(ElfHalf(rv32imc, Rv32cProduct + 4), Is.EqualTo(CJrRaHalf), "ret as c.jr ra");
        Assert.That(ElfWord(rv64imc, Rv64cProduct), Is.EqualTo(MulA0A0A1Word));
        Assert.That(ElfHalf(rv64imc, Rv64cProduct + 4), Is.EqualTo(CJrRaHalf));
        Assert.That(ElfWord(rv32imc, Rv32cQuotient), Is.EqualTo(DivA0A0A1Word), "div");
        Assert.That(ElfWord(rv32imc, Symbol(rv32imc, "remainder_of")), Is.EqualTo(RemA0A0A1Word), "rem");

        // Storing the result: sw on RV32, sd on RV64; compressed, c.sw and c.sd.
        Assert.That(ElfWord(rv32im, 0x8000_0060), Is.EqualTo(0x00A4_2023u), "sw a0, 0(s0)");
        Assert.That(ElfWord(rv64im, 0x8000_0060), Is.EqualTo(0x00A4_3023u), "sd a0, 0(s0)");
        Assert.That(ElfHalf(rv32imc, 0x8000_0048), Is.EqualTo(CSwA0Half), "c.sw a0, 0(s0)");
        Assert.That(ElfHalf(rv64imc, 0x8000_004C), Is.EqualTo(CSdA0Half), "c.sd a0, 0(s0)");
        Assert.That(ElfHalf(rv32imc, Rv32cQuotientDivisor), Is.EqualTo(CLiA1TwoHalf), "c.li a1, 2");
        Assert.That(ElfWord(rv32im, 0x8000_0064), Is.EqualTo(0x0020_0593u), "addi a1, zero, 2: the same instruction in 4 bytes");

        // The call to main: c.jal on RV32. RV64 has no c.jal, so it stays a 4-byte jal.
        Assert.That(ElfWord(rv32im, 0x8000_0008), Is.EqualTo(0x0340_00EFu), "jal ra, main");
        Assert.That(ElfWord(rv64im, 0x8000_0008), Is.EqualTo(0x0340_00EFu), "jal ra, main");
        Assert.That(ElfHalf(rv32imc, 0x8000_0008), Is.EqualTo((ushort)0x2025), "c.jal main");
        Assert.That(ElfWord(rv64imc, 0x8000_0008), Is.EqualTo(0x02A0_00EFu), "jal ra, main");
        Assert.That(Symbol(rv32im, "results"), Is.EqualTo(0x8000_0098u));
        Assert.That(Symbol(rv64im, "results"), Is.EqualTo(0x8000_0098u));

        // c.li a1, 2 cut into its fields: funct3 010, imm[5] 0, rd 01011, imm[4:0] 00010, op 01.
        Assert.That((CLiA1TwoHalf >> 13) & 0x7, Is.EqualTo(0x2), "funct3 010 = c.li");
        Assert.That((CLiA1TwoHalf >> 12) & 0x1, Is.EqualTo(0x0), "imm[5]");
        Assert.That((CLiA1TwoHalf >> 7) & 0x1F, Is.EqualTo(11), "rd = x11 = a1");
        Assert.That((CLiA1TwoHalf >> 2) & 0x1F, Is.EqualTo(2), "imm[4:0] = 2");
        Assert.That(CLiA1TwoHalf & 0x3, Is.EqualTo(0x1), "low bits 01: a 16-bit instruction");
        Assert.That(MulA0A0A1Word & 0x3, Is.EqualTo(0x3u), "low bits 11: a 32-bit instruction");

        // The debugger's disassembly of the compressed build.
        RiscV32BareMachine machine = Load("03-mc", "mc-rv32imc.elf", out ElfReader.ElfInfo elf);
        CpuRiscVDisassembler dis = machine.RiscVCpu.Disassembler;
        Assert.That(dis.DisassembleSingleInstruction(Rv32cProduct), Is.EqualTo("mul a0, a0, a1"));
        Assert.That(dis.DisassembleSingleInstruction(Rv32cProduct + 4), Is.EqualTo("c.jr zero, 0(ra)"), "the 16-bit name, the operands of the jalr it stands for");
        Assert.That(dis.DisassembleSingleInstruction(Rv32cQuotientDivisor), Is.EqualTo("c.li a1, zero, 2"), "the 16-bit name, the operands of addi a1, zero, 2");
    }

    [Test]
    public void Lab03_Rv32Builds_WrapTheProduct_AndRoundTheQuotientTowardZero()
    {
        string[] files = { "mc-rv32im.elf", "mc-rv32imc.elf" };
        for (int i = 0; i < files.Length; i++)
        {
            RiscV32BareMachine machine = Load("03-mc", files[i], out ElfReader.ElfInfo elf);
            machine.Run(RunLimit);
            Assert.That(machine.PoweredOff, Is.True, files[i]);
            uint results = Symbol(elf, "results");
            Assert.That(ReadWord(machine, results), Is.EqualTo(Product32), files[i] + ": 10,000,000,000 keeps its low 32 bits");
            Assert.That(ReadWord(machine, results + 4), Is.EqualTo(0xFFFF_FFFDu), files[i] + ": -7 / 2 = -3");
            Assert.That(ReadWord(machine, results + 8), Is.EqualTo(0xFFFF_FFFFu), files[i] + ": -7 % 2 = -1");
        }
    }

    [Test]
    public void Lab03_Rv64Builds_KeepTheWholeProduct()
    {
        string[] files = { "mc-rv64im.elf", "mc-rv64imc.elf" };
        for (int i = 0; i < files.Length; i++)
        {
            RiscV64NuttxMachine machine = LoadRv64("03-mc", files[i], out ElfReader.ElfInfo elf);
            machine.Run(RunLimit);
            Assert.That(machine.PoweredOff, Is.True, files[i]);
            uint results = Symbol(elf, "results");
            Assert.That(ReadDouble(machine, results), Is.EqualTo(Product64), files[i] + ": 10,000,000,000 fits in 64 bits");
            Assert.That(ReadDouble(machine, results + 8), Is.EqualTo(0xFFFF_FFFF_FFFF_FFFDul), files[i] + ": -3");
            Assert.That(ReadDouble(machine, results + 16), Is.EqualTo(0xFFFF_FFFF_FFFF_FFFFul), files[i] + ": -1");
        }
    }

    [Test]
    public void Lab03_StepProduct_OnRv32AndRv64()
    {
        // RV32: a0 = a1 = 100000 at product; one step runs mul, the next c.jr ra (2 bytes).
        RiscV32BareMachine rv32 = Load("03-mc", "mc-rv32imc.elf", out ElfReader.ElfInfo elf32);
        RunUntilPc(rv32, Rv32cProduct);
        Assert.That((uint)rv32.RiscVCpu.State.X10, Is.EqualTo(100_000u), "a0");
        Assert.That((uint)rv32.RiscVCpu.State.X11, Is.EqualTo(100_000u), "a1");
        Assert.That((uint)rv32.RiscVCpu.State.X1, Is.EqualTo(Rv32cAfterProduct), "ra");
        rv32.RiscVCpu.ExecuteOne();
        Assert.That(rv32.RiscVCpu.State.PC, Is.EqualTo((ulong)(Rv32cProduct + 4)), "mul is 4 bytes");
        Assert.That((uint)rv32.RiscVCpu.State.X10, Is.EqualTo(Product32));
        rv32.RiscVCpu.ExecuteOne();
        Assert.That(rv32.RiscVCpu.State.PC, Is.EqualTo((ulong)Rv32cAfterProduct), "c.jr ra went back");

        // RV64: the same two instructions, a 64-bit result.
        RiscV64NuttxMachine rv64 = LoadRv64("03-mc", "mc-rv64imc.elf", out ElfReader.ElfInfo elf64);
        Assert.That(Symbol(elf64, "product"), Is.EqualTo(Rv64cProduct));
        RunUntilPc(rv64, Rv64cProduct);
        Assert.That(rv64.RiscVCpu.State.X10, Is.EqualTo(100_000ul), "a0");
        rv64.RiscVCpu.ExecuteOne();
        Assert.That(rv64.RiscVCpu.State.X10, Is.EqualTo(Product64));
        rv64.RiscVCpu.ExecuteOne();
        Assert.That(rv64.RiscVCpu.State.PC, Is.EqualTo((ulong)Rv64cAfterProduct));
    }

    [Test]
    public void Lab03_Try_DivideByZero_GivesAllOnes_WithoutATrap()
    {
        // The Try step changes quotient(-7, 2) to quotient(-7, 0). Only "c.li a1, 2" before the
        // call changes; this test writes "c.li a1, 0" over it in RAM.
        RiscV32BareMachine machine = Load("03-mc", "mc-rv32imc.elf", out ElfReader.ElfInfo elf);
        Assert.That(ReadHalf(machine, Rv32cQuotientDivisor), Is.EqualTo(CLiA1TwoHalf));
        WriteHalf(machine, Rv32cQuotientDivisor, CLiA1ZeroHalf);
        Assert.That(machine.RiscVCpu.Disassembler.DisassembleSingleInstruction(Rv32cQuotientDivisor), Is.EqualTo("c.li a1, zero, 0"));
        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True, "no trap: the program ran to the end");
        Assert.That(machine.PowerOffRequest, Is.EqualTo(SiFiveTestRequest.Pass));
        Assert.That(machine.RiscVCpu.State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0ul), "mcause never written");
        Assert.That(ReadWord(machine, Rv32cResults + 4), Is.EqualTo(0xFFFF_FFFFu), "-7 / 0 = all ones");
        Assert.That(ReadWord(machine, Rv32cResults + 8), Is.EqualTo(0xFFFF_FFFFu), "remainder_of still divides by 2");
    }

    // ── Chapter 4: timers, interrupts, the UART ──────────────────────

    private const uint TimerWait = 0x8000_0040;
    private const uint TimerAfterWfi = 0x8000_0044;
    private const uint TimerHandler = 0x8000_0070;
    private const uint TimerMret = 0x8000_0094;
    private const ulong McauseMachineTimer = 0x8000_0007;

    // The first deadline: mtime was 12 when the program read it, plus 10,000.
    private const ulong FirstDeadline = 10_012;

    // The Try line: TICKS 5, so "li t0, 3" after the wfi becomes "li t0, 5".
    private const uint LiT0ThreeWord = 0x0030_0293;
    private const uint LiT0FiveWord = 0x0050_0293;

    // Enough for five ticks 10,000 mtime ticks apart; the idle WFI skips most of them.
    private const int TimerRunLimit = 1_000_000;

    [Test]
    public void Lab04_TimerFires_HandlerSeesTheInterrupt_AndPrints123()
    {
        RiscV32BareMachine machine = Load("04-timer", "timer-rv32.elf", out ElfReader.ElfInfo elf);
        Assert.That(Symbol(elf, "wait"), Is.EqualTo(TimerWait));
        Assert.That(Symbol(elf, "handler"), Is.EqualTo(TimerHandler));
        Assert.That(ReadWord(machine, TimerMret), Is.EqualTo(0x3020_0073u), "mret");
        StringBuilder console = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);

        // The program sets mtimecmp, mie.MTIE and mstatus.MIE, then waits.
        RunMachineUntilPc(machine, TimerWait, TimerRunLimit);
        CSRFile csrs = machine.RiscVCpu.State.Csrs;
        Assert.That(machine.Clint.GetMtimecmp(0), Is.EqualTo(FirstDeadline), "mtimecmp");
        Assert.That(csrs.Read(CSRFile.MIE), Is.EqualTo(0x80ul), "mie: MTIE");
        Assert.That(csrs.Read(CSRFile.MSTATUS), Is.EqualTo(0x8ul), "mstatus: MIE");
        Assert.That(csrs.Read(CSRFile.MIP), Is.EqualTo(0ul), "nothing pending yet");

        // First tick: the hart leaves WFI and enters the handler.
        RunMachineUntilPc(machine, TimerHandler, TimerRunLimit);
        Assert.That(machine.Clint.Mtime, Is.EqualTo(10_013ul), "mtime one tick past the deadline");
        Assert.That(csrs.Read(CSRFile.MCAUSE), Is.EqualTo(McauseMachineTimer), "interrupt bit + cause 7");
        Assert.That(csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)TimerAfterWfi), "mepc = the instruction after wfi");
        Assert.That(csrs.Read(CSRFile.MIP), Is.EqualTo(0x80ul), "mip: MTIP");
        Assert.That(csrs.Read(CSRFile.MSTATUS), Is.EqualTo(0x1880ul), "MIE off, MPIE on, MPP = M");
        Assert.That((uint)machine.RiscVCpu.State.X8, Is.EqualTo(0u), "s0 before the handler counts");

        // At mret: the tick is printed and the next deadline written, so MTIP is gone.
        RunMachineUntilPc(machine, TimerMret, TimerRunLimit);
        Assert.That(console.ToString(), Is.EqualTo("1"));
        Assert.That(machine.Clint.GetMtimecmp(0), Is.EqualTo(FirstDeadline + 10_000), "mtimecmp + 10,000");
        Assert.That(csrs.Read(CSRFile.MIP), Is.EqualTo(0ul), "MTIP cleared by the new deadline");
        machine.Run(1);
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo((ulong)TimerAfterWfi), "mret goes to mepc");
        Assert.That(csrs.Read(CSRFile.MSTATUS), Is.EqualTo(0x88ul), "MIE back on, MPIE on, MPP = U");

        machine.Run(TimerRunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(console.ToString(), Is.EqualTo("123\n"));
        Assert.That((uint)machine.RiscVCpu.State.X8, Is.EqualTo(3u), "three ticks");
    }

    [Test]
    public void Lab04_Try_FiveTicks_Prints12345()
    {
        // The Try step changes TICKS from 3 to 5. Only "li t0, 3" after the wfi changes; this
        // test writes "li t0, 5" over it in RAM.
        RiscV32BareMachine machine = Load("04-timer", "timer-rv32.elf", out ElfReader.ElfInfo elf);
        Assert.That(ReadWord(machine, TimerAfterWfi), Is.EqualTo(LiT0ThreeWord), "li t0, 3");
        WriteWord(machine, TimerAfterWfi, LiT0FiveWord);
        StringBuilder console = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);
        machine.Run(TimerRunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(console.ToString(), Is.EqualTo("12345\n"));
        Assert.That(machine.Clint.GetMtimecmp(0), Is.EqualTo(FirstDeadline + 50_000), "five deadlines passed, the sixth set");
    }

    // ── Chapter 5: an RTOS context switch (FreeRTOS on riscv32-rtos) ─

    private const uint RtosSwitchContext = 0x8000_1436;
    private const uint RtosMret = 0x8000_212E;
    private const uint RtosCurrentTcb = 0x8008_0024;
    private const uint RtosTimerTaskEcall = 0x8000_1948;
    private const uint RtosReceiveTask = 0x8000_01B6;
    private const uint RtosSendTask = 0x8000_013A;
    private const uint RtosIdleTask = 0x8000_0C94;
    private const uint RtosTimerTcb = 0x8008_2E80;
    private const uint RtosTimerSavedSp = 0x8008_2D94;
    private const uint RtosRxTcb = 0x8008_1280;
    private const uint RtosRxSpAtStart = 0x8008_1250;

    // Where FreeRTOS keeps the task name inside a task control block.
    private const uint TcbNameOffset = 52;

    // In main_blinky: "c.li a4, 1", the Tx task's priority; the Try line makes it "c.li a4, 3".
    private const uint RtosTxPriority = 0x8000_0288;
    private const ushort CLiA4OneHalf = 0x4705;
    private const ushort CLiA4ThreeHalf = 0x470D;

    // The first switch comes after about 136,000 instructions.
    private const int RtosRunLimit = 1_000_000;

    [Test]
    public void Lab05_FirstSwitch_SavesTmrSvc_AndStartsRx()
    {
        RiscV32RtosMachine machine = LoadRtos(out ElfReader.ElfInfo elf);

        RunMachineUntilPc(machine, RtosSwitchContext, RtosRunLimit);
        CSRFile csrs = machine.RiscVCpu.State.Csrs;
        Assert.That(csrs.Read(CSRFile.MCAUSE), Is.EqualTo(11ul), "ecall from machine mode: the task gave up the CPU");
        Assert.That(csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)RtosTimerTaskEcall), "the ecall");
        Assert.That(ReadWord(machine, RtosTimerTaskEcall), Is.EqualTo(0x0000_0073u), "ecall");
        Assert.That(ReadWord(machine, RtosCurrentTcb), Is.EqualTo(RtosTimerTcb), "pxCurrentTCB: the timer task");
        Assert.That(TaskName(machine, RtosTimerTcb), Is.EqualTo("Tmr Svc"));
        Assert.That(ReadWord(machine, RtosTimerTcb), Is.EqualTo(RtosTimerSavedSp), "first TCB word: the saved sp");

        // The saved context: 31 words from the saved sp.
        Assert.That(ReadWord(machine, RtosTimerSavedSp), Is.EqualTo(RtosTimerTaskEcall + 4), "word 0: where the task goes on");
        Assert.That(ReadWord(machine, RtosTimerSavedSp + 4), Is.EqualTo(0x8000_1946u), "word 1: ra");
        Assert.That(ReadWord(machine, RtosTimerSavedSp + 120), Is.EqualTo(0x1880u), "word 30: mstatus");

        RunMachineUntilPc(machine, RtosMret, RtosRunLimit);
        Assert.That(ReadWord(machine, RtosCurrentTcb), Is.EqualTo(RtosRxTcb), "pxCurrentTCB: Rx");
        Assert.That(TaskName(machine, RtosRxTcb), Is.EqualTo("Rx"));
        Assert.That(csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)RtosReceiveTask), "Rx starts at prvQueueReceiveTask");
        Assert.That((uint)machine.RiscVCpu.State.X2, Is.EqualTo(RtosRxSpAtStart), "sp: Rx's own stack");
        machine.Run(1);
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo((ulong)RtosReceiveTask));
    }

    [Test]
    public void Lab05_Try_TxPriorityThree_RunsTxFirst()
    {
        // The Try step gives Tx priority 3, above Rx's 2. Only "c.li a4, 1" before Tx's
        // xTaskCreate changes; this test writes "c.li a4, 3" over it in RAM.
        RiscV32RtosMachine machine = LoadRtos(out ElfReader.ElfInfo elf);
        Assert.That(ReadHalf(machine, RtosTxPriority), Is.EqualTo(CLiA4OneHalf), "c.li a4, 1");
        WriteHalf(machine, RtosTxPriority, CLiA4ThreeHalf);
        Assert.That(machine.RiscVCpu.Disassembler.DisassembleSingleInstruction(RtosTxPriority), Is.EqualTo("c.li a4, zero, 3"));

        RunMachineUntilPc(machine, RtosSwitchContext, RtosRunLimit);
        Assert.That(TaskName(machine, ReadWord(machine, RtosCurrentTcb)), Is.EqualTo("Tmr Svc"), "the timer task still goes first");
        RunMachineUntilPc(machine, RtosMret, RtosRunLimit);
        Assert.That(TaskName(machine, ReadWord(machine, RtosCurrentTcb)), Is.EqualTo("Tx"), "then Tx, not Rx");
        Assert.That(machine.RiscVCpu.State.Csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)RtosSendTask), "Tx starts at prvQueueSendTask");
    }

    // ── Chapter 6: U, S and M privilege, delegation, sret (riscv64-xv6) ─

    private const uint PrivKernel = 0x8000_0058;
    private const uint PrivUser = 0x8000_0070;
    private const uint PrivFirstEcall = 0x8000_0078;
    private const uint PrivSecondEcall = 0x8000_0080;
    private const uint PrivSHandler = 0x8000_0088;
    private const uint PrivSret = 0x8000_00A4;
    private const uint PrivMHandler = 0x8000_00C8;

    // "li t0, 256" before "csrw medeleg, t0", and the Try line: "li t0, 0".
    private const uint PrivMedelegValue = 0x8000_001C;
    private const uint LiT0TwoFiftySixWord = 0x1000_0293;
    private const uint LiT0ZeroWord = 0x0000_0293;

    // mstatus on this RV64 hart always shows UXL = 2 (bits 33:32) and SXL = 2 (bits 35:34).
    private const ulong Mstatus64 = 0xA_0000_0000;

    [Test]
    public void Lab06_MretToS_SretToU_EcallTrapsIntoS()
    {
        RiscV64Xv6Machine machine = LoadPriv(out ElfReader.ElfInfo elf);
        Assert.That(Symbol(elf, "kernel"), Is.EqualTo(PrivKernel));
        Assert.That(Symbol(elf, "user"), Is.EqualTo(PrivUser));
        Assert.That(Symbol(elf, "s_handler"), Is.EqualTo(PrivSHandler));
        Assert.That(Symbol(elf, "m_handler"), Is.EqualTo(PrivMHandler));
        Assert.That(ReadWord(machine, PrivFirstEcall), Is.EqualTo(EcallWord));
        Assert.That(ReadWord(machine, PrivSecondEcall), Is.EqualTo(EcallWord));
        Assert.That(ReadWord(machine, PrivSret), Is.EqualTo(0x1020_0073u), "sret");
        StringBuilder console = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);
        CSRFile csrs = machine.RiscVCpu.State.Csrs;

        // mret has run: the hart is in S at kernel.
        RunUntilPc(machine, PrivKernel);
        Assert.That(machine.RiscVCpu.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_S), "priv 1 = S");
        Assert.That(csrs.Read(CSRFile.MEDELEG), Is.EqualTo(0x100ul), "medeleg: bit 8, ecall from U");
        Assert.That(csrs.Read(CSRFile.STVEC), Is.EqualTo((ulong)PrivSHandler), "stvec");
        Assert.That(csrs.Read(CSRFile.MTVEC), Is.EqualTo((ulong)PrivMHandler), "mtvec");
        Assert.That(csrs.Read(CSRFile.MSTATUS), Is.EqualTo(Mstatus64 | 0x80), "mret: MPIE 1, MPP back to U");

        // sret has run: the hart is in U at user.
        RunUntilPc(machine, PrivUser);
        Assert.That(machine.RiscVCpu.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_U), "priv 0 = U");
        Assert.That(csrs.Read(CSRFile.MSTATUS), Is.EqualTo(Mstatus64 | 0xA0), "sret: SPIE 1, SPP 0");

        // The first ecall traps into S, not M.
        RunUntilPc(machine, PrivSHandler);
        Assert.That(machine.RiscVCpu.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_S), "the kernel runs in S");
        Assert.That(csrs.Read(CSRFile.SCAUSE), Is.EqualTo(8ul), "scause 8 = ecall from U-mode");
        Assert.That(csrs.Read(CSRFile.SEPC), Is.EqualTo((ulong)PrivFirstEcall), "sepc = the ecall");
        Assert.That(csrs.Read(CSRFile.STVAL), Is.EqualTo(0ul));
        Assert.That(csrs.Read(CSRFile.SSTATUS), Is.EqualTo(0x2_0000_0000ul), "SPP 0: it came from U; UXL = 2");
        Assert.That(csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0ul), "M-mode saw nothing");
        Assert.That(csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)PrivKernel), "mepc still holds what the program wrote");
        Assert.That(machine.RiscVCpu.State.X10, Is.EqualTo((ulong)'U'), "a0 = 'U'");
        Assert.That(machine.RiscVCpu.State.X17, Is.EqualTo(1ul), "a7 = SYS_PUTC");

        // The handler prints, moves sepc on, and sret goes back to U after the ecall.
        RunUntilPc(machine, PrivSret);
        Assert.That(console.ToString(), Is.EqualTo("U"));
        Assert.That(csrs.Read(CSRFile.SEPC), Is.EqualTo((ulong)PrivFirstEcall + 4));
        machine.RiscVCpu.ExecuteOne();
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo((ulong)PrivFirstEcall + 4));
        Assert.That(machine.RiscVCpu.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_U));

        // The second ecall is SYS_EXIT: the kernel prints a newline and powers off.
        RunUntilPc(machine, PrivSHandler);
        Assert.That(csrs.Read(CSRFile.SEPC), Is.EqualTo((ulong)PrivSecondEcall));
        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(machine.PowerOffRequest, Is.EqualTo(SiFiveTestRequest.Pass));
        Assert.That(console.ToString(), Is.EqualTo("U\n"));
        Assert.That(csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0ul), "no trap ever reached M");
    }

    [Test]
    public void Lab06_Try_NoDelegation_EcallGoesToM()
    {
        // The Try step changes medeleg from 1 << 8 to 0. Only "li t0, 256" before
        // "csrw medeleg, t0" changes; this test writes "li t0, 0" over it in RAM.
        RiscV64Xv6Machine machine = LoadPriv(out ElfReader.ElfInfo elf);
        Assert.That(ReadWord(machine, PrivMedelegValue), Is.EqualTo(LiT0TwoFiftySixWord), "li t0, 256");
        WriteWord(machine, PrivMedelegValue, LiT0ZeroWord);
        StringBuilder console = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);

        RunUntilPc(machine, PrivMHandler);
        CSRFile csrs = machine.RiscVCpu.State.Csrs;
        Assert.That(machine.RiscVCpu.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M), "the trap went to M");
        Assert.That(csrs.Read(CSRFile.MEDELEG), Is.EqualTo(0ul));
        Assert.That(csrs.Read(CSRFile.MCAUSE), Is.EqualTo(8ul), "mcause 8 = ecall from U-mode");
        Assert.That(csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)PrivFirstEcall), "mepc = the ecall");
        Assert.That(csrs.Read(CSRFile.MSTATUS), Is.EqualTo(Mstatus64 | 0x20), "MPP 0: it came from U; SPIE still 1");
        Assert.That(csrs.Read(CSRFile.SCAUSE), Is.EqualTo(0ul), "S-mode saw nothing");

        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(console.ToString(), Is.EqualTo("M\n"));
    }

    // ── Chapter 7: Sv39 paging, page faults, the TLB (riscv64-xv6) ───

    private const uint PagingLeafFlags = 0x8000_007C;
    private const uint PagingKernel = 0x8000_00D8;
    private const uint PagingLoad = 0x8000_00E0;
    private const uint PagingStore = 0x8000_00E4;
    private const uint PagingStoreSd = 0x8000_00E8;
    private const uint PagingAfter = 0x8000_00EC;
    private const uint PagingSHandler = 0x8000_0118;
    private const uint PagingSret = 0x8000_0134;
    private const uint PagingDataPage = 0x8000_1000;
    private const uint PagingRoot = 0x8000_2000;
    private const uint PagingLevel1 = 0x8000_3000;
    private const uint PagingLevel0 = 0x8000_4000;
    private const ulong PagingVa = 0x4020_1000;

    // satp: MODE 8 (Sv39) in bits 63:60, the root's page number 0x80002 below.
    private const ulong PagingSatp = 0x8000_0000_0008_0002;

    // The PTEs the program writes: PPN in bits 53:10, flags in bits 7:0.
    private const ulong RootGigapageLow = 0xC7;           // VA 0 -> PA 0: V R W A D
    private const ulong RootPointer = 0x2000_0C01;        // -> level1 (0x80003): V
    private const ulong RootGigapageHigh = 0x2000_00CF;   // VA 0x8000_0000 -> PA 0x8000_0000: V R W X A D
    private const ulong Level1Pointer = 0x2000_1001;      // -> level0 (0x80004): V
    private const ulong LeafReadOnly = 0x2000_0443;       // -> data_page (0x80001): V R A
    private const ulong LeafWrittenTo = 0x2000_04C7;      // V R W A D: the handler set W, the store set D

    // "ori t0, t0, 0x43" at leaf_flags, and the Try line: "ori t0, t0, 0x47" (W as well).
    private const uint OriLeafReadOnlyWord = 0x0432_E293;
    private const uint OriLeafWritableWord = 0x0472_E293;

    [Test]
    public void Lab07_ThreeLevelWalk_StorePageFault_HandlerMakesThePageWritable()
    {
        RiscV64Xv6Machine machine = LoadOnXv6("07-paging", "paging-rv64.elf", out ElfReader.ElfInfo elf);
        Assert.That(Symbol(elf, "kernel"), Is.EqualTo(PagingKernel));
        Assert.That(Symbol(elf, "load"), Is.EqualTo(PagingLoad));
        Assert.That(Symbol(elf, "store"), Is.EqualTo(PagingStore));
        Assert.That(Symbol(elf, "after"), Is.EqualTo(PagingAfter));
        Assert.That(Symbol(elf, "s_handler"), Is.EqualTo(PagingSHandler));
        Assert.That(Symbol(elf, "data_page"), Is.EqualTo(PagingDataPage));
        Assert.That(Symbol(elf, "root"), Is.EqualTo(PagingRoot));
        Assert.That(Symbol(elf, "level1"), Is.EqualTo(PagingLevel1));
        Assert.That(Symbol(elf, "level0"), Is.EqualTo(PagingLevel0));
        Assert.That(Symbol(elf, "leaf_flags"), Is.EqualTo(PagingLeafFlags));
        Assert.That(ReadWord(machine, PagingLeafFlags), Is.EqualTo(OriLeafReadOnlyWord), "ori t0, t0, 0x43");
        Assert.That(ReadWord(machine, PagingStoreSd), Is.EqualTo(0x00B9_3423u), "sd a1, 8(s2)");
        StringBuilder console = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);
        CSRFile csrs = machine.RiscVCpu.State.Csrs;

        // M-mode has built the table, turned paging on and dropped to S.
        RunUntilPc(machine, PagingKernel);
        Assert.That(machine.RiscVCpu.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_S));
        Assert.That(csrs.Read(CSRFile.SATP), Is.EqualTo(PagingSatp));
        Assert.That(ReadDouble(machine, PagingRoot), Is.EqualTo(RootGigapageLow), "root[0]");
        Assert.That(ReadDouble(machine, PagingRoot + 8), Is.EqualTo(RootPointer), "root[1]");
        Assert.That(ReadDouble(machine, PagingRoot + 16), Is.EqualTo(RootGigapageHigh), "root[2]");
        Assert.That(ReadDouble(machine, PagingLevel1 + 8), Is.EqualTo(Level1Pointer), "level1[1]");
        Assert.That(ReadDouble(machine, PagingLevel0 + 8), Is.EqualTo(LeafReadOnly), "level0[1]");

        // The walk by hand, as the chapter does it: VPN[2], VPN[1], VPN[0] and the offset.
        Assert.That((PagingVa >> 30) & 0x1FF, Is.EqualTo(1ul), "VPN[2]");
        Assert.That((PagingVa >> 21) & 0x1FF, Is.EqualTo(1ul), "VPN[1]");
        Assert.That((PagingVa >> 12) & 0x1FF, Is.EqualTo(1ul), "VPN[0]");
        Assert.That((PagingSatp & 0xFFF_FFFF_FFFF) << 12, Is.EqualTo((ulong)PagingRoot), "root = satp.PPN x 4096");
        Assert.That((RootPointer >> 10) << 12, Is.EqualTo((ulong)PagingLevel1), "root[1].PPN x 4096");
        Assert.That((Level1Pointer >> 10) << 12, Is.EqualTo((ulong)PagingLevel0), "level1[1].PPN x 4096");
        Assert.That((LeafReadOnly >> 10) << 12, Is.EqualTo((ulong)PagingDataPage), "level0[1].PPN x 4096");

        // The load goes through the walk and reads data_page.
        RunUntilPc(machine, PagingLoad);
        machine.RiscVCpu.ExecuteOne();
        Assert.That(machine.RiscVCpu.State.X10, Is.EqualTo(0x1122_3344_5566_7788ul), "a0 = data_page's first word");

        // The store faults: the page has no W.
        RunUntilPc(machine, PagingSHandler);
        Assert.That(csrs.Read(CSRFile.SCAUSE), Is.EqualTo(15ul), "scause 15 = store page fault");
        Assert.That(csrs.Read(CSRFile.SEPC), Is.EqualTo((ulong)PagingStoreSd), "sepc = the sd");
        Assert.That(csrs.Read(CSRFile.STVAL), Is.EqualTo(PagingVa + 8), "stval = the virtual address it tried");
        Assert.That(csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0ul), "delegated: M saw nothing");
        Assert.That(ReadDouble(machine, PagingDataPage + 8), Is.EqualTo(0ul), "nothing was stored");

        // The handler sets W and returns to the sd, which now works.
        RunUntilPc(machine, PagingSret);
        Assert.That(ReadDouble(machine, PagingLevel0 + 8), Is.EqualTo(LeafReadOnly | 0x04), "W set");
        machine.RiscVCpu.ExecuteOne();
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo((ulong)PagingStoreSd), "sret goes back to the store");
        RunUntilPc(machine, PagingAfter);
        Assert.That(ReadDouble(machine, PagingDataPage + 8), Is.EqualTo(7ul), "the store reached data_page");
        Assert.That(ReadDouble(machine, PagingLevel0 + 8), Is.EqualTo(LeafWrittenTo), "the hart set D");
        Assert.That(machine.RiscVCpu.State.X8, Is.EqualTo(1ul), "s0: one page fault");

        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(machine.PowerOffRequest, Is.EqualTo(SiFiveTestRequest.Pass));
        Assert.That(machine.RiscVCpu.State.X12, Is.EqualTo(7ul), "a2 = the 7 read back");
        Assert.That(console.ToString(), Is.EqualTo("7\n"));
    }

    [Test]
    public void Lab07_Try_WritableLeaf_NoPageFault()
    {
        // The Try step adds PTE_W to the leaf's flags: "ori t0, t0, 0x43" becomes
        // "ori t0, t0, 0x47". This test writes the new word over the old one in RAM.
        RiscV64Xv6Machine machine = LoadOnXv6("07-paging", "paging-rv64.elf", out _);
        WriteWord(machine, PagingLeafFlags, OriLeafWritableWord);
        StringBuilder console = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);
        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(console.ToString(), Is.EqualTo("7\n"));
        Assert.That(machine.RiscVCpu.State.X8, Is.EqualTo(0ul), "s0: no page fault");
        Assert.That(machine.RiscVCpu.State.Csrs.Read(CSRFile.SCAUSE), Is.EqualTo(0ul), "no trap at all");
        Assert.That(ReadDouble(machine, PagingLevel0 + 8), Is.EqualTo(LeafWrittenTo), "V R W A D: the store set D");
    }

    // ── Chapter 8: the PLIC and a virtio disk read (riscv32-bare) ─────

    private const uint VirtioSector = 0x8000_00B8;
    private const uint VirtioNotify = 0x8000_0164;
    private const uint VirtioWait = 0x8000_0168;
    private const uint VirtioDone = 0x8000_016C;
    private const uint VirtioTrap = 0x8000_01AC;
    private const uint VirtioMret = 0x8000_01C8;
    private const uint VirtioDesc = 0x8000_1000;
    private const uint VirtioAvail = 0x8000_2000;
    private const uint VirtioUsed = 0x8000_3000;
    private const uint VirtioHeader = 0x8000_4000;
    private const uint VirtioAnswer = 0x8000_4010;
    private const uint VirtioBuffer = 0x8000_5000;

    // "li t1, 1" at sector, and the Try line: "li t1, 2".
    private const uint LiSectorOneWord = 0x0010_0313;
    private const uint LiSectorTwoWord = 0x0020_0313;

    // mcause after the disk's interrupt: bit 31 (an interrupt) and cause 11 (machine external).
    private const uint MachineExternalInterrupt = 0x8000_000B;

    [Test]
    public void Lab08_DiskRead_RequestThroughTheQueue_InterruptThroughThePlic()
    {
        RiscV32BareMachine machine = LoadVirtio(out ElfReader.ElfInfo elf);
        Assert.That(Symbol(elf, "sector"), Is.EqualTo(VirtioSector));
        Assert.That(Symbol(elf, "notify"), Is.EqualTo(VirtioNotify));
        Assert.That(Symbol(elf, "wait"), Is.EqualTo(VirtioWait));
        Assert.That(Symbol(elf, "done"), Is.EqualTo(VirtioDone));
        Assert.That(Symbol(elf, "m_trap"), Is.EqualTo(VirtioTrap));
        Assert.That(Symbol(elf, "desc"), Is.EqualTo(VirtioDesc));
        Assert.That(Symbol(elf, "avail"), Is.EqualTo(VirtioAvail));
        Assert.That(Symbol(elf, "used"), Is.EqualTo(VirtioUsed));
        Assert.That(Symbol(elf, "header"), Is.EqualTo(VirtioHeader));
        Assert.That(Symbol(elf, "answer"), Is.EqualTo(VirtioAnswer));
        Assert.That(Symbol(elf, "buffer"), Is.EqualTo(VirtioBuffer));
        Assert.That(ReadWord(machine, VirtioSector), Is.EqualTo(LiSectorOneWord), "li t1, 1");
        Assert.That(ReadWord(machine, VirtioMret), Is.EqualTo(0x3020_0073u), "mret");
        StringBuilder console = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);

        // Everything is set up; the request is in memory, and the disk has not been told yet.
        RunMachineUntilPc(machine, VirtioNotify, RunLimit);
        Assert.That(machine.RiscVCpu.State.X18, Is.EqualTo(0x7472_6976ul), "s2: the magic value");
        Assert.That(machine.RiscVCpu.State.X19, Is.EqualTo(2ul), "s3: device ID 2, a block device");
        Assert.That(ReadWord(machine, RiscVVirt.VirtioBase + 0x070), Is.EqualTo(15u), "status: ACKNOWLEDGE DRIVER FEATURES_OK DRIVER_OK");
        Assert.That(ReadWord(machine, VirtioHeader), Is.EqualTo(0u), "type 0: read");
        Assert.That(ReadDouble(machine, VirtioHeader + 8), Is.EqualTo(1ul), "sector 1");
        Assert.That(ReadDouble(machine, VirtioDesc), Is.EqualTo((ulong)VirtioHeader), "desc[0].addr");
        Assert.That(ReadWord(machine, VirtioDesc + 8), Is.EqualTo(16u), "desc[0].len");
        Assert.That(ReadWord(machine, VirtioDesc + 12), Is.EqualTo(0x0001_0001u), "desc[0] flags NEXT, next 1");
        Assert.That(ReadDouble(machine, VirtioDesc + 16), Is.EqualTo((ulong)VirtioBuffer), "desc[1].addr");
        Assert.That(ReadWord(machine, VirtioDesc + 24), Is.EqualTo(512u), "desc[1].len");
        Assert.That(ReadWord(machine, VirtioDesc + 28), Is.EqualTo(0x0002_0003u), "desc[1] flags NEXT WRITE, next 2");
        Assert.That(ReadDouble(machine, VirtioDesc + 32), Is.EqualTo((ulong)VirtioAnswer), "desc[2].addr");
        Assert.That(ReadWord(machine, VirtioDesc + 40), Is.EqualTo(1u), "desc[2].len");
        Assert.That(ReadWord(machine, VirtioDesc + 44), Is.EqualTo(2u), "desc[2] flags WRITE");
        Assert.That(ReadHalf(machine, VirtioAvail + 2), Is.EqualTo(1), "avail.idx");
        Assert.That(ReadHalf(machine, VirtioAvail + 4), Is.EqualTo(0), "avail.ring[0] = descriptor 0");
        Assert.That(machine.Bus.ReadMemory(VirtioAnswer), Is.EqualTo((byte)0xFF), "no answer yet");
        Assert.That(ReadHalf(machine, VirtioUsed + 2), Is.EqualTo(0), "used.idx");
        Assert.That(machine.Plic.IsAsserted(0), Is.False);

        // The notify: the disk serves the request, and its interrupt reaches the hart.
        RunMachineUntilPc(machine, VirtioTrap, RunLimit);
        CSRFile csrs = machine.RiscVCpu.State.Csrs;
        Assert.That(csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)MachineExternalInterrupt), "machine external interrupt");
        Assert.That(csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)VirtioWait), "taken after the notify store");
        Assert.That(machine.Plic.IsAsserted(0), Is.True, "PLIC context 0 is asserting MEIP");
        Assert.That(machine.Bus.ReadMemory(VirtioAnswer), Is.EqualTo((byte)0), "answer 0: OK");
        Assert.That(ReadHalf(machine, VirtioUsed + 2), Is.EqualTo(1), "used.idx");
        Assert.That(ReadWord(machine, VirtioUsed + 4), Is.EqualTo(0u), "used.ring[0].id: descriptor 0");
        Assert.That(ReadWord(machine, VirtioUsed + 8), Is.EqualTo(513u), "used.ring[0].len: 512 data bytes and the answer");
        Assert.That(ReadWord(machine, VirtioBuffer), Is.EqualTo(0x6C6C_6548u), "\"Hell\" in the buffer");

        // The handler: claim, acknowledge, complete.
        RunMachineUntilPc(machine, VirtioMret, RunLimit);
        Assert.That(machine.RiscVCpu.State.X11, Is.EqualTo(1ul), "a1: the claim gave source 1");
        Assert.That(machine.RiscVCpu.State.X12, Is.EqualTo(1ul), "a2: interrupt status bit 0, used buffer");
        Assert.That(ReadWord(machine, RiscVVirt.VirtioBase + 0x060), Is.EqualTo(0u), "acknowledged");
        Assert.That(machine.Plic.IsAsserted(0), Is.False, "MEIP is down");

        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(machine.PowerOffRequest, Is.EqualTo(SiFiveTestRequest.Pass));
        Assert.That(machine.RiscVCpu.State.X10, Is.EqualTo(0ul), "a0: the answer, 0 = OK");
        Assert.That(console.ToString(), Is.EqualTo("Hello from sector 1.\n"));
    }

    [Test]
    public void Lab08_Try_SectorTwo_PrintsTheNextSector()
    {
        // The Try step reads sector 2: "li t1, 1" at sector becomes "li t1, 2".
        RiscV32BareMachine machine = LoadVirtio(out _);
        WriteWord(machine, VirtioSector, LiSectorTwoWord);
        StringBuilder console = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);
        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(ReadDouble(machine, VirtioHeader + 8), Is.EqualTo(2ul), "sector 2");
        Assert.That(console.ToString(), Is.EqualTo("And this is sector 2.\n"));
    }

    [Test]
    public void Lab08_DiskImage_HoldsOneLineOfTextInEachOfItsFirstThreeSectors()
    {
        byte[] image = File.ReadAllBytes(LabPath("08-virtio", "disk.img"));
        Assert.That(image.Length, Is.EqualTo(4 * 512), "four sectors");
        Assert.That(Encoding.ASCII.GetString(image, 0, 18), Is.EqualTo("This is sector 0.\n"));
        Assert.That(Encoding.ASCII.GetString(image, 512, 21), Is.EqualTo("Hello from sector 1.\n"));
        Assert.That(Encoding.ASCII.GetString(image, 1024, 22), Is.EqualTo("And this is sector 2.\n"));
        Assert.That(image[512 + 21], Is.EqualTo((byte)0), "the text ends with a zero byte");
    }

    // ── Chapter 9: OpenSBI, the device tree, the Linux entry (riscv64-linux) ─

    private const uint BootRomBase = 0x0000_1000;
    private const uint OpenSbiStart = 0x8000_0000;
    private const uint OpenSbiMret = 0x8001_0FA0;     // fw_jump-rv64.elf sbi_hart_switch_mode + 0xAA, linked at 0
    private const uint KernelEntry = 0x8020_0000;
    private const uint KernelStart = 0x8020_10D8;     // vmlinux _start_kernel, 0xFFFFFFFF800010D8 linked
    private const uint TreeFromBootRom = 0x8FE0_0000; // the top 2 MiB of 256 MiB RAM
    private const uint TreeForKernel = 0x8220_0000;   // where fw_jump copies it

    // OpenSBI and the kernel reach the kernel's first instruction well inside this.
    private const int LinuxEntryLimit = 50_000_000;

    [Test]
    public void Lab09_BootRom_OpenSbi_Kernel_EachHandsOnTheHartAndTheTree()
    {
        AssertLinuxImages();
        RiscV64LinuxMachine machine = new RiscV64LinuxMachine();
        StringBuilder console = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);
        CSRFile csrs = machine.RiscVCpu.State.Csrs;

        // The boot ROM: auipc, csrr a0 mhartid, lwu a1, lwu t0, jr t0; the entry; the tree.
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo((ulong)BootRomBase));
        Assert.That(ReadWord(machine, BootRomBase + 0x00), Is.EqualTo(0x0000_0297u), "auipc t0, 0");
        Assert.That(ReadWord(machine, BootRomBase + 0x04), Is.EqualTo(0xF140_2573u), "csrr a0, mhartid");
        Assert.That(ReadWord(machine, BootRomBase + 0x08), Is.EqualTo(0x01C2_E583u), "lwu a1, 28(t0)");
        Assert.That(ReadWord(machine, BootRomBase + 0x0C), Is.EqualTo(0x0182_E283u), "lwu t0, 24(t0)");
        Assert.That(ReadWord(machine, BootRomBase + 0x10), Is.EqualTo(0x0002_8067u), "jr t0");
        Assert.That(ReadWord(machine, BootRomBase + 0x18), Is.EqualTo(OpenSbiStart), "the entry");
        Assert.That(ReadWord(machine, BootRomBase + 0x1C), Is.EqualTo(TreeFromBootRom), "the tree");
        Assert.That(machine.DeviceTreeAddress, Is.EqualTo(TreeFromBootRom));
        Assert.That(ReadWord(machine, TreeFromBootRom), Is.EqualTo(0xEDFE_0DD0u), "magic d00dfeed, stored big-endian");
        Assert.That(ReadBigEndian(machine, TreeFromBootRom + 4), Is.EqualTo((uint)machine.DeviceTree.Length), "totalsize");

        // OpenSBI's first instruction, in M.
        RunMachineUntilPc(machine, OpenSbiStart, RunLimit);
        Assert.That(machine.RiscVCpu.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M));
        Assert.That(machine.RiscVCpu.State.X10, Is.EqualTo(0ul), "a0: hart 0");
        Assert.That(machine.RiscVCpu.State.X11, Is.EqualTo((ulong)TreeFromBootRom), "a1: the tree");

        // The mret that leaves OpenSBI: to the kernel, in S, with the tree's new place.
        RunMachineUntilPc(machine, OpenSbiMret, LinuxEntryLimit);
        Assert.That(csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)KernelEntry));
        Assert.That((csrs.Read(CSRFile.MSTATUS) >> 11) & 3, Is.EqualTo(1ul), "MPP = S");
        Assert.That(csrs.Read(CSRFile.MEDELEG), Is.EqualTo(0xB109ul));
        Assert.That(csrs.Read(CSRFile.MIDELEG), Is.EqualTo(0x222ul));
        Assert.That(console.ToString(), Does.Contain("Domain0 Next Address        : 0x0000000080200000"));
        Assert.That(console.ToString(), Does.Contain("Domain0 Next Arg1           : 0x0000000082200000"));
        Assert.That(console.ToString(), Does.Contain("Domain0 Next Mode           : S-mode"));

        // The kernel's first instruction.
        machine.RiscVCpu.ExecuteOne();
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo((ulong)KernelEntry));
        Assert.That(machine.RiscVCpu.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_S));
        Assert.That(machine.RiscVCpu.State.X10, Is.EqualTo(0ul), "a0: hart 0");
        Assert.That(machine.RiscVCpu.State.X11, Is.EqualTo((ulong)TreeForKernel), "a1: the tree");
        Assert.That(csrs.Read(CSRFile.SATP), Is.EqualTo(0ul), "no paging yet");
        Assert.That(ReadWord(machine, TreeForKernel), Is.EqualTo(0xEDFE_0DD0u), "the copied tree's magic");
        Assert.That(ReadWord(machine, KernelEntry), Is.EqualTo(0x106F_5A4Du), "li s4, -13 ('MZ'), then the j");
        Assert.That(ReadDouble(machine, KernelEntry + 0x08), Is.EqualTo(0x20_0000ul), "text_offset");
        Assert.That(ReadDouble(machine, KernelEntry + 0x30), Is.EqualTo(0x0000_0056_4353_4952ul), "\"RISCV\"");
        Assert.That(ReadWord(machine, KernelEntry + 0x38), Is.EqualTo(0x0543_5352u), "\"RSC\" 5");
        machine.RiscVCpu.ExecuteOne();
        machine.RiscVCpu.ExecuteOne();
        Assert.That(machine.RiscVCpu.State.PC, Is.EqualTo((ulong)KernelStart), "_start_kernel");
        Assert.That(ReadWord(machine, KernelStart), Is.EqualTo(0x1040_1073u), "csrw sie, zero");
    }

    [Test]
    public void Lab09_Try_OpenSbiAddsItsOwnMemory_ToTheTreeItPassesOn()
    {
        // The Try step compares the two trees: the one the boot ROM handed OpenSBI and the copy
        // OpenSBI hands the kernel. The copy is bigger, because OpenSBI adds reserved-memory
        // nodes that keep the kernel out of the firmware's own RAM.
        AssertLinuxImages();
        RiscV64LinuxMachine machine = new RiscV64LinuxMachine();
        RunMachineUntilPc(machine, OpenSbiMret, LinuxEntryLimit);
        uint before = ReadBigEndian(machine, TreeFromBootRom + 4);
        uint after = ReadBigEndian(machine, TreeForKernel + 4);
        Assert.That(before, Is.EqualTo((uint)machine.DeviceTree.Length));
        Assert.That(after, Is.GreaterThan(before), "OpenSBI's copy is bigger");
        Assert.That(TreeHolds(machine, TreeFromBootRom, before, "mmode_resv"), Is.False, "the boot ROM's tree");
        Assert.That(TreeHolds(machine, TreeForKernel, after, "mmode_resv0@80040000"), Is.True, "OpenSBI's read-write region");
        Assert.That(TreeHolds(machine, TreeForKernel, after, "mmode_resv1@80000000"), Is.True, "OpenSBI's code");

        // The sizes the chapter shows, read with mem.dump 0x8FE00004 4 and 0x82200004 4.
        Assert.That(before, Is.EqualTo(0xB5Eu));
        Assert.That(after, Is.EqualTo(0xF7Eu));
    }

    // True when the text appears in the tree's bytes: a node name or a property's string.
    private static bool TreeHolds(RiscVVirt machine, uint tree, uint size, string text)
    {
        for (uint i = 0; i + text.Length <= size; i++)
        {
            int n = 0;
            while (n < text.Length && machine.Bus.ReadMemory(tree + i + (uint)n) == (byte)text[n]) n++;
            if (n == text.Length) return true;
        }
        return false;
    }

    // ── Chapter 10: floating point, fcsr and the rounding modes (riscv64-xv6) ─

    private const uint FloatSetRounding = 0x8000_0008;
    private const uint FloatThird = 0x8000_001C;
    private const uint FloatByZero = 0x8000_0028;
    private const uint FloatInvalid = 0x8000_0038;
    private const uint FloatDouble = 0x8000_0048;
    private const uint FloatTies = 0x8000_0064;
    private const uint FloatDone = 0x8000_0090;

    // fsrmi 0, and the Try line: fsrmi 3 (round up).
    private const uint FsrmiZeroWord = 0x0020_5073;
    private const uint FsrmiThreeWord = 0x0021_D073;

    // Single-precision results sit NaN-boxed in the 64-bit f registers: the high 32 bits all ones.
    private const ulong Boxed = 0xFFFF_FFFF_0000_0000;
    private const ulong OneThirdSingle = Boxed | 0x3EAA_AAAB;
    private const ulong InfinitySingle = Boxed | 0x7F80_0000;
    private const ulong CanonicalNanSingle = Boxed | 0x7FC0_0000;
    private const ulong TwoAndAHalfSingle = Boxed | 0x4020_0000;
    private const ulong OneThirdDouble = 0x3FD5_5555_5555_5555;

    // fflags bits: NV 4, DZ 3, OF 2, UF 1, NX 0.
    private const ulong FlagNX = 0x01;
    private const ulong FlagDZ = 0x08;
    private const ulong FlagNV = 0x10;

    [Test]
    public void Lab10_EachSumRaisesItsFlag_AndEachRoundingModeItsInteger()
    {
        RiscV64Xv6Machine machine = LoadOnXv6("10-float", "float-rv64.elf", out ElfReader.ElfInfo elf);
        Assert.That(Symbol(elf, "third"), Is.EqualTo(FloatThird));
        Assert.That(Symbol(elf, "by_zero"), Is.EqualTo(FloatByZero));
        Assert.That(Symbol(elf, "invalid"), Is.EqualTo(FloatInvalid));
        Assert.That(Symbol(elf, "double"), Is.EqualTo(FloatDouble));
        Assert.That(Symbol(elf, "ties"), Is.EqualTo(FloatTies));
        Assert.That(Symbol(elf, "done"), Is.EqualTo(FloatDone));
        Assert.That(ReadWord(machine, FloatSetRounding), Is.EqualTo(FsrmiZeroWord), "fsrmi 0");
        Assert.That(ReadWord(machine, FloatThird), Is.EqualTo(0x1810_7553u), "fdiv.s fa0, ft0, ft1");
        CSRFile csrs = machine.RiscVCpu.State.Csrs;

        // Before the program runs, the FPU is off.
        Assert.That(csrs.Read(CSRFile.MSTATUS) & CSRFile.MSTATUS_FS, Is.EqualTo(0ul), "FS = Off");

        // 1/3 in single precision: the division, then the flags.
        RunUntilPc(machine, FloatThird);
        Assert.That(csrs.Read(CSRFile.MSTATUS) & CSRFile.MSTATUS_FS, Is.Not.EqualTo(0ul), "FS is on");
        Assert.That(machine.RiscVCpu.State.F0, Is.EqualTo(Boxed | 0x3F80_0000), "ft0 = 1.0");
        Assert.That(machine.RiscVCpu.State.F1, Is.EqualTo(Boxed | 0x4040_0000), "ft1 = 3.0");
        Assert.That(csrs.Fflags, Is.EqualTo((byte)0), "converting 1 and 3 is exact");
        machine.RiscVCpu.ExecuteOne();
        Assert.That(machine.RiscVCpu.State.F10, Is.EqualTo(OneThirdSingle), "fa0 = 1/3, rounded to nearest");
        Assert.That(csrs.Fflags, Is.EqualTo((byte)FlagNX), "NX: the answer was rounded");
        Assert.That(csrs.Read(CSRFile.FCSR), Is.EqualTo(FlagNX), "fcsr: frm 0, NX");

        RunUntilPc(machine, FloatByZero);
        Assert.That(machine.RiscVCpu.State.X10, Is.EqualTo(FlagNX), "a0 = the flags after 1/3");
        Assert.That(csrs.Fflags, Is.EqualTo((byte)0), "fsflags zero cleared them");

        RunUntilPc(machine, FloatInvalid);
        Assert.That(machine.RiscVCpu.State.F11, Is.EqualTo(InfinitySingle), "fa1 = 1/0 = infinity");
        Assert.That(machine.RiscVCpu.State.X11, Is.EqualTo(FlagDZ), "a1 = DZ");

        RunUntilPc(machine, FloatDouble);
        Assert.That(machine.RiscVCpu.State.F3, Is.EqualTo(Boxed | 0xBF80_0000), "ft3 = -1.0");
        Assert.That(machine.RiscVCpu.State.F12, Is.EqualTo(CanonicalNanSingle), "fa2 = the canonical NaN");
        Assert.That(machine.RiscVCpu.State.X12, Is.EqualTo(FlagNV), "a2 = NV");

        RunUntilPc(machine, FloatTies);
        Assert.That(machine.RiscVCpu.State.F13, Is.EqualTo(OneThirdDouble), "fa3 = 1/3 in double precision, not boxed");
        Assert.That(machine.RiscVCpu.State.X13, Is.EqualTo(FlagNX), "a3 = NX");

        RunUntilPc(machine, FloatDone);
        Assert.That(machine.RiscVCpu.State.F14, Is.EqualTo(TwoAndAHalfSingle), "fa4 = 2.5");
        Assert.That(machine.RiscVCpu.State.X14, Is.EqualTo(2ul), "frm (nearest, ties to even): 2");
        Assert.That(machine.RiscVCpu.State.X15, Is.EqualTo(3ul), "rup: 3");
        Assert.That(machine.RiscVCpu.State.X16, Is.EqualTo(3ul), "rmm: 3");
        Assert.That(machine.RiscVCpu.State.X17, Is.EqualTo(2ul), "rtz: 2");
        Assert.That(machine.RiscVCpu.State.X18, Is.EqualTo(2ul), "rdn: 2");
        Assert.That(machine.RiscVCpu.State.X9, Is.EqualTo(FlagNX), "s1 = fcsr: frm 0, NX from the conversions");
        Assert.That(csrs.Read(CSRFile.MSTATUS) & CSRFile.MSTATUS_FS, Is.EqualTo((ulong)CSRFile.MSTATUS_FS), "FS = Dirty");
        Assert.That(csrs.Read(CSRFile.MSTATUS) >> 63, Is.EqualTo(1ul), "SD: some state is dirty");

        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        Assert.That(machine.PowerOffRequest, Is.EqualTo(SiFiveTestRequest.Pass));
    }

    [Test]
    public void Lab10_Try_RoundUp_ChangesTheDoubleAndTheTie()
    {
        // The Try step changes "fsrmi 0" to "fsrmi 3": frm = round up. This test writes the new
        // word over the old one in RAM.
        RiscV64Xv6Machine machine = LoadOnXv6("10-float", "float-rv64.elf", out ElfReader.ElfInfo elf);
        Assert.That(ReadWord(machine, FloatSetRounding), Is.EqualTo(FsrmiZeroWord));
        WriteWord(machine, FloatSetRounding, FsrmiThreeWord);
        Assert.That(machine.RiscVCpu.Disassembler.DisassembleSingleInstruction(FloatSetRounding), Does.StartWith("csrrwi"));
        machine.Run(RunLimit);
        Assert.That(machine.PoweredOff, Is.True);
        CpuStateRiscV s = machine.RiscVCpu.State;
        Assert.That(s.Csrs.Frm, Is.EqualTo((byte)3), "frm = RUP");
        Assert.That(s.F10, Is.EqualTo(OneThirdSingle), "single 1/3: nearest was already up");
        Assert.That(s.F13, Is.EqualTo(0x3FD5_5555_5555_5556ul), "double 1/3: one more in the last bit");
        Assert.That(s.X14, Is.EqualTo(3ul), "2.5 rounded up by frm: 3");
        Assert.That(s.X15, Is.EqualTo(3ul), "rup in the instruction: still 3");
        Assert.That(s.X17, Is.EqualTo(2ul), "rtz in the instruction: still 2");
        Assert.That(s.X18, Is.EqualTo(2ul), "rdn in the instruction: still 2");
        Assert.That(s.X9, Is.EqualTo(0x61ul), "fcsr: frm 3 in bits 7:5, NX");
        Assert.That(s.X10, Is.EqualTo(FlagNX));
        Assert.That(s.X13, Is.EqualTo(FlagNX));
    }

    // ── Helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// Builds a riscv64-xv6 machine, the RV64 hart with S-mode that chapters 6, 7 and 10 use,
    /// and loads the chapter 6 program into it in place of whatever it started with.
    /// </summary>
    /// <param name="elf">
    /// The parsed ELF file, for its symbols.
    /// </param>
    /// <returns>
    /// The machine, reset and stopped at the boot ROM.
    /// </returns>
    private static RiscV64Xv6Machine LoadPriv(out ElfReader.ElfInfo elf)
    {
        return LoadOnXv6("06-priv", "priv-rv64.elf", out elf);
    }

    /// <summary>
    /// Builds a riscv64-xv6 machine and loads one lab program into it in place of whatever it
    /// started with. The program does not need the xv6 kernel; the machine is used for its hart.
    /// </summary>
    /// <param name="folder">
    /// The lab folder under tests/assets/labs.
    /// </param>
    /// <param name="file">
    /// The ELF file in that folder.
    /// </param>
    /// <param name="elf">
    /// The parsed ELF file, for its symbols.
    /// </param>
    /// <returns>
    /// The machine, reset and stopped at the boot ROM.
    /// </returns>
    private static RiscV64Xv6Machine LoadOnXv6(string folder, string file, out ElfReader.ElfInfo elf)
    {
        string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "labs", folder, file);
        elf = ElfReader.ParseFile(path);
        RiscV64Xv6Machine machine = new RiscV64Xv6Machine();
        Assert.That(machine.TryLoadFile(path), Is.True, path);
        return machine;
    }

    /// <summary>
    /// Builds a riscv32-bare machine and loads one lab program into it.
    /// </summary>
    /// <param name="folder">
    /// The lab folder under tests/assets/labs.
    /// </param>
    /// <param name="file">
    /// The ELF file in that folder.
    /// </param>
    /// <param name="elf">
    /// The parsed ELF file, for its symbols.
    /// </param>
    /// <returns>
    /// The machine, reset and stopped at the boot ROM.
    /// </returns>
    private static RiscV32BareMachine Load(string folder, string file, out ElfReader.ElfInfo elf)
    {
        string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "labs", folder, file);
        elf = ElfReader.ParseFile(path);
        RiscV32BareMachine machine = new RiscV32BareMachine();
        Assert.That(machine.TryLoadFile(path), Is.True, path);
        return machine;
    }

    /// <summary>
    /// Builds a riscv32-bare machine with the chapter 8 disk image in its virtio disk slot, and
    /// loads the chapter 8 program into it.
    /// </summary>
    /// <param name="elf">
    /// The parsed ELF file, for its symbols.
    /// </param>
    /// <returns>
    /// The machine, reset and stopped at the boot ROM.
    /// </returns>
    private static RiscV32BareMachine LoadVirtio(out ElfReader.ElfInfo elf)
    {
        RiscV32BareMachine machine = Load("08-virtio", "virtio-rv32.elf", out elf);
        byte[] image = File.ReadAllBytes(LabPath("08-virtio", "disk.img"));
        Assert.That(machine.Mount(RiscVVirt.DiskSlot, 0, new MemoryStream(image), "disk.img", true), Is.True, "mount vda");
        return machine;
    }

    /// <summary>
    /// Fails, saying how to build them, when the OpenSBI or Linux image of riscv64-linux is
    /// not in the media root.
    /// </summary>
    private static void AssertLinuxImages()
    {
        Assert.That(File.Exists(RiscV64LinuxMachine.FirmwarePath()), Is.True,
            "image missing: " + RiscV64LinuxMachine.FirmwarePath() + " - run src/eng/scripts/riscv/build-guests.ps1 -Only opensbi");
        Assert.That(File.Exists(RiscV64LinuxMachine.KernelPath()), Is.True,
            "image missing: " + RiscV64LinuxMachine.KernelPath() + " - run src/eng/scripts/riscv/build-guests.ps1 -Only linux");
    }

    /// <summary>
    /// Reads a 32-bit big-endian value, as the device tree stores every number.
    /// </summary>
    /// <param name="machine">
    /// The machine.
    /// </param>
    /// <param name="address">
    /// The first byte, the highest one.
    /// </param>
    /// <returns>
    /// The value.
    /// </returns>
    private static uint ReadBigEndian(RiscVVirt machine, uint address)
    {
        return ((uint)machine.Bus.ReadMemory(address) << 24)
            | ((uint)machine.Bus.ReadMemory(address + 1) << 16)
            | ((uint)machine.Bus.ReadMemory(address + 2) << 8)
            | machine.Bus.ReadMemory(address + 3);
    }

    /// <summary>
    /// The full path of a file in one of the lab folders, as copied next to the tests.
    /// </summary>
    /// <param name="folder">
    /// The lab folder under tests/assets/labs.
    /// </param>
    /// <param name="file">
    /// The file in that folder.
    /// </param>
    /// <returns>
    /// The path.
    /// </returns>
    private static string LabPath(string folder, string file)
    {
        return Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "labs", folder, file);
    }

    /// <summary>
    /// Looks a symbol up in the ELF file's symbol table.
    /// </summary>
    /// <param name="elf">
    /// The parsed ELF file.
    /// </param>
    /// <param name="name">
    /// The symbol name.
    /// </param>
    /// <returns>
    /// The symbol's address.
    /// </returns>
    private static uint Symbol(ElfReader.ElfInfo elf, string name)
    {
        Assert.That(elf.TryGetSymbol(name, out ElfReader.Symbol symbol), Is.True, name);
        return (uint)symbol.Value;
    }

    /// <summary>
    /// Steps one instruction at a time until the PC reaches an address: what a breakpoint does.
    /// </summary>
    /// <param name="machine">
    /// The machine.
    /// </param>
    /// <param name="pc">
    /// The address to stop at.
    /// </param>
    private static void RunUntilPc(RiscVVirt machine, uint pc)
    {
        for (int i = 0; i < RunLimit; i++)
        {
            if (machine.RiscVCpu.State.PC == pc) return;
            machine.RiscVCpu.ExecuteOne();
        }
        Assert.Fail("The PC never reached 0x" + pc.ToString("X8") + ".");
    }

    /// <summary>
    /// Builds a riscv64-nuttx machine, the RV64 hart the chapters use, and loads one lab
    /// program into it in place of whatever it started with.
    /// </summary>
    /// <param name="folder">
    /// The lab folder under tests/assets/labs.
    /// </param>
    /// <param name="file">
    /// The ELF file in that folder.
    /// </param>
    /// <param name="elf">
    /// The parsed ELF file, for its symbols.
    /// </param>
    /// <returns>
    /// The machine, reset and stopped at the boot ROM.
    /// </returns>
    private static RiscV64NuttxMachine LoadRv64(string folder, string file, out ElfReader.ElfInfo elf)
    {
        string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "labs", folder, file);
        elf = ElfReader.ParseFile(path);
        RiscV64NuttxMachine machine = new RiscV64NuttxMachine();
        Assert.That(machine.TryLoadFile(path), Is.True, path);
        return machine;
    }

    /// <summary>
    /// Builds a riscv32-rtos machine, which loads the FreeRTOS demo from the media root.
    /// </summary>
    /// <param name="elf">
    /// The parsed demo, for its symbols.
    /// </param>
    /// <returns>
    /// The machine, reset and stopped at the boot ROM.
    /// </returns>
    /// <remarks>
    /// The chapter's addresses come from objdump of the demo that build-guests builds (FreeRTOS
    /// 202411.00, GCC 10.2). The symbol checks here fail first if a different build moved them.
    /// </remarks>
    private static RiscV32RtosMachine LoadRtos(out ElfReader.ElfInfo elf)
    {
        string demo = RiscV32RtosMachine.DemoPath();
        Assert.That(File.Exists(demo), Is.True,
            "image missing: " + demo + " - run src/eng/scripts/riscv/build-guests.ps1 -Only freertos");
        elf = ElfReader.ParseFile(demo);
        Assert.That(Symbol(elf, "vTaskSwitchContext"), Is.EqualTo(RtosSwitchContext));
        Assert.That(Symbol(elf, "freertos_risc_v_trap_handler"), Is.EqualTo(0x8000_2000u));
        Assert.That(Symbol(elf, "processed_source"), Is.EqualTo(0x8000_20D0u));
        Assert.That(Symbol(elf, "pxCurrentTCB"), Is.EqualTo(RtosCurrentTcb));
        Assert.That(Symbol(elf, "prvTimerTask"), Is.EqualTo(0x8000_18CCu));
        Assert.That(Symbol(elf, "xQueueReceive"), Is.EqualTo(0x8000_07E6u));
        Assert.That(Symbol(elf, "xTaskDelayUntil"), Is.EqualTo(0x8000_135Cu));
        Assert.That(Symbol(elf, "prvQueueReceiveTask"), Is.EqualTo(RtosReceiveTask));
        Assert.That(Symbol(elf, "prvQueueSendTask"), Is.EqualTo(RtosSendTask));
        Assert.That(Symbol(elf, "prvIdleTask"), Is.EqualTo(RtosIdleTask));
        Assert.That(Symbol(elf, "main_blinky"), Is.EqualTo(0x8000_0248u));
        RiscV32RtosMachine machine = new RiscV32RtosMachine();
        Assert.That(machine.EntryPoint, Is.EqualTo(0x8000_0000ul), "the demo is loaded");
        Assert.That(ReadWord(machine, RtosMret), Is.EqualTo(0x3020_0073u), "mret at the end of the trap handler");
        return machine;
    }

    /// <summary>
    /// Parses one lab ELF file without loading it into a machine.
    /// </summary>
    /// <param name="folder">
    /// The lab folder under tests/assets/labs.
    /// </param>
    /// <param name="file">
    /// The ELF file in that folder.
    /// </param>
    /// <returns>
    /// The parsed file.
    /// </returns>
    private static ElfReader.ElfInfo Elf(string folder, string file)
    {
        return ElfReader.ParseFile(Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "labs", folder, file));
    }

    /// <summary>
    /// The bytes of code in a lab 3 build: from the start of RAM to the end of main, the last
    /// function. It is the "text" figure the size tool prints.
    /// </summary>
    /// <param name="elf">
    /// The parsed ELF file.
    /// </param>
    /// <returns>
    /// The byte count.
    /// </returns>
    private static int CodeBytes(ElfReader.ElfInfo elf)
    {
        Assert.That(elf.TryGetSymbol("main", out ElfReader.Symbol main), Is.True);
        return (int)(main.Value + main.Size - Start);
    }

    /// <summary>
    /// Reads 32 bits from an ELF file's loaded bytes, as they would sit in RAM.
    /// </summary>
    /// <param name="elf">
    /// The parsed ELF file.
    /// </param>
    /// <param name="address">
    /// The address.
    /// </param>
    /// <returns>
    /// The word, lowest byte first.
    /// </returns>
    private static uint ElfWord(ElfReader.ElfInfo elf, uint address)
    {
        return ElfHalf(elf, address) | ((uint)ElfHalf(elf, address + 2) << 16);
    }

    /// <summary>
    /// Reads 16 bits from an ELF file's loaded bytes, as they would sit in RAM.
    /// </summary>
    /// <param name="elf">
    /// The parsed ELF file.
    /// </param>
    /// <param name="address">
    /// The address.
    /// </param>
    /// <returns>
    /// The half-word, lowest byte first.
    /// </returns>
    private static ushort ElfHalf(ElfReader.ElfInfo elf, uint address)
    {
        for (int i = 0; i < elf.LoadSegments.Count; i++)
        {
            ElfReader.LoadSegment segment = elf.LoadSegments[i];
            if (address < segment.PhysicalAddress) continue;
            ulong offset = address - segment.PhysicalAddress;
            if (offset + 2 <= (ulong)segment.Bytes.Length)
            {
                return (ushort)(segment.Bytes[(int)offset] | (segment.Bytes[(int)offset + 1] << 8));
            }
        }
        Assert.Fail("0x" + address.ToString("X8") + " is not in the ELF file.");
        return 0;
    }

    /// <summary>
    /// Runs the whole machine one instruction at a time until the PC reaches an address. Unlike
    /// <see cref="RunUntilPc"/>, the timer and the other devices run too, so interrupts happen.
    /// </summary>
    /// <param name="machine">
    /// The machine.
    /// </param>
    /// <param name="pc">
    /// The address to stop at.
    /// </param>
    /// <param name="limit">
    /// The most instructions to run.
    /// </param>
    private static void RunMachineUntilPc(RiscVVirt machine, uint pc, int limit)
    {
        for (int i = 0; i < limit; i++)
        {
            if (machine.RiscVCpu.State.PC == pc) return;
            machine.Run(1);
        }
        Assert.Fail("The PC never reached 0x" + pc.ToString("X8") + ".");
    }

    /// <summary>
    /// Reads the name FreeRTOS keeps in a task control block.
    /// </summary>
    /// <param name="machine">
    /// The machine.
    /// </param>
    /// <param name="tcb">
    /// The task control block's address.
    /// </param>
    /// <returns>
    /// The name, up to its zero byte.
    /// </returns>
    private static string TaskName(RiscVVirt machine, uint tcb)
    {
        StringBuilder name = new StringBuilder();
        for (uint i = 0; i < 16; i++)
        {
            byte b = machine.Bus.ReadMemory(tcb + TcbNameOffset + i);
            if (b == 0) break;
            name.Append((char)b);
        }
        return name.ToString();
    }

    private static ushort ReadHalf(RiscVVirt machine, uint address)
    {
        return (ushort)(machine.Bus.ReadMemory(address) | (machine.Bus.ReadMemory(address + 1) << 8));
    }

    private static void WriteHalf(RiscVVirt machine, uint address, ushort value)
    {
        machine.Bus.WriteMemory(address, (byte)value);
        machine.Bus.WriteMemory(address + 1, (byte)(value >> 8));
    }

    private static ulong ReadDouble(RiscVVirt machine, uint address)
    {
        return ReadWord(machine, address) | ((ulong)ReadWord(machine, address + 4) << 32);
    }

    private static uint ReadWord(RiscVVirt machine, uint address)
    {
        // RISC-V is little-endian: the lowest address holds the lowest byte.
        return machine.Bus.ReadMemory(address)
            | ((uint)machine.Bus.ReadMemory(address + 1) << 8)
            | ((uint)machine.Bus.ReadMemory(address + 2) << 16)
            | ((uint)machine.Bus.ReadMemory(address + 3) << 24);
    }

    private static void WriteWord(RiscVVirt machine, uint address, uint value)
    {
        for (int i = 0; i < 4; i++) machine.Bus.WriteMemory(address + (uint)i, (byte)(value >> (8 * i)));
    }

    // Instruction fields, as the RISC-V spec lays them out (Volume I, "Base Instruction Formats").
    private static uint Opcode(uint ir) => ir & 0x7Fu;

    private static uint Rd(uint ir) => (ir >> 7) & 0x1Fu;

    private static uint Funct3(uint ir) => (ir >> 12) & 0x7u;

    private static uint Rs1(uint ir) => (ir >> 15) & 0x1Fu;

    private static uint Rs2(uint ir) => (ir >> 20) & 0x1Fu;

    private static int ImmI(uint ir) => (int)ir >> 20;
}
