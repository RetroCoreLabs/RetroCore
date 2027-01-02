//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.Amd;
using RetroCore.Chips.Sun;
using RetroCore.CPU.SPARC;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// Runs the real SS1+ PROM (<c>525-1108-05_1.3_ver_4.bin</c>) from the state the
    /// hardware resets to, with nothing set up by hand, and writes what it did at the end.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reset state (SPARC V8 §7.6): PC 0, nPC 4, PSR.S 1, PSR.ET 0, the MMU in boot
    /// state. So the first instruction is EPROM byte 0, and any trap taken before the
    /// PROM sets ET puts the CPU in error mode, which the test fails on.
    /// </para>
    /// <para>
    /// The dump goes to <c>sun4c-ss1plus-reset-boot.txt</c> in the test output folder:
    /// the registers, the console text, the last TBR changes, the last changes of the
    /// error registers with the instruction that made them, the valid PTEs below the
    /// PROM, and the last instructions disassembled.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Sun4cSS1PlusResetBootTests
    {
        private const int Instructions = 100_000_000;
        private const int TailLines = 300;
        private const int TailTraps = 32;

        [Test]
        public void SS1Plus_FromReset_RunsWithoutEnteringErrorMode()
        {
            Sun4cMachine machine = BuildSs1PlusWithItsProm(out string loadedPath);
            machine.Reset();

            // The last PCs and the last traps, kept cheaply; disassembled after the run.
            uint[] pcs = new uint[TailLines];
            string[] traps = new string[TailTraps];
            int trapCount = 0;

            // Everything the PROM sends out of either SCC, and how often it touched each.
            StringBuilder ttya = new StringBuilder();
            StringBuilder ttyb = new StringBuilder();
            StringBuilder keyboardOut = new StringBuilder();
            int consoleSccAccesses = 0;
            int keyboardSccAccesses = 0;
            machine.SccConsole.OnChannelATransmit += b => ttya.Append(Printable(b));
            machine.SccConsole.OnChannelBTransmit += b => ttyb.Append(Printable(b));
            machine.SccKeyboard.OnChannelATransmit += b => keyboardOut.Append($"{b:X2} ");
            machine.SccConsole.OnRegisterAccess += (a, v, w) => consoleSccAccesses++;
            machine.SccKeyboard.OnRegisterAccess += (a, v, w) => keyboardSccAccesses++;

            // Every change of the error registers, with the instruction that caused it.
            string[] errors = new string[TailTraps];
            int errorCount = 0;
            Sun4cBusErrorRegisters er = machine.MmuChip.ErrorRegisters;
            uint lastSer = er.SyncError, lastSevar = er.SyncErrorVa, lastAser = er.AsyncError, lastAsevar = er.AsyncErrorVa;

            int executed = 0;
            uint currentPc = 0;

            // Timer interrupt lines and interrupt register values, first ones only.
            const int TimerEventsKept = 64;
            string[] timerEvents = new string[TimerEventsKept];
            int timerEventCount = 0;
            machine.CounterTimer.OnLevel10Changed += a =>
            {
                if (timerEventCount < TimerEventsKept) timerEvents[timerEventCount] = $"  #{executed:N0}  PC 0x{currentPc:X8}  level 10 line {(a ? "on" : "off")}";
                timerEventCount++;
            };
            machine.CounterTimer.OnLevel14Changed += a =>
            {
                if (timerEventCount < TimerEventsKept) timerEvents[timerEventCount] = $"  #{executed:N0}  PC 0x{currentPc:X8}  level 14 line {(a ? "on" : "off")}";
                timerEventCount++;
            };
            byte lastIntReg = machine.InterruptRegister.Register;

            // The instructions that ran just before the PROM started to print its
            // counter-timer complaint, frozen at its second byte.
            const int ComplaintLines = 20000;
            const string Complaint = "The c";
            uint[] complaintPcs = new uint[ComplaintLines];
            int complaintAt = -1;
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if (complaintAt < 0 && ttya.ToString().EndsWith(Complaint, StringComparison.Ordinal)) complaintAt = executed;
            };
            // A device that throws (a part that is not modelled) ends the run; the dump is
            // still written, with the instruction that hit it as the last one listed.
            Exception? fault = null;
            // Loads and stores to the counter-timer page, as the PROM maps it.
            const uint TimerPageVa = 0xFFD0_6000;
            const int TimerAccessesKept = 400;
            string[] timerAccesses = new string[TimerAccessesKept];
            int timerAccessCount = 0;

            // Loads and stores to the ESP register page (PA 0xF8800000) and its DMA register page
            // (PA 0xF8400000), at the VAs the PROM maps them to (the page map section below).
            const uint EspPageVa = 0xFFD1_2000;
            const uint EspDmaPageVa = 0xFFD1_4000;
            const int EspAccessesKept = 600;
            string[] espAccesses = new string[EspAccessesKept];
            int espAccessCount = 0;

            // The PROM is threaded Forth: NEXT at 0xFFEC1120 fetches the 16-bit token at
            // the interpreter pointer g5, looks it up in the table at g2, and jumps. Each
            // pass from the first counter-timer access until the complaint is kept.
            const uint ForthNext = 0xFFEC_1120;
            const int ForthStepsKept = 6000;
            string[] forthSteps = new string[ForthStepsKept];
            int forthStepCount = 0;

            // Alternate-space loads and stores to the error registers (control space, ASI 2,
            // 0x60000000-0x6000000F), from the moment the PROM prints its SER test title.
            const string SerTestTitle = "Synchronous Error Reg Test";
            const int ErrorRegAccessesKept = 600;
            string[] errorRegAccesses = new string[ErrorRegAccessesKept];
            int errorRegAccessCount = 0;
            bool inSerTest = false;
            const int SerForthStepsKept = 2000;
            string[] serForthSteps = new string[SerForthStepsKept];
            int serForthStepCount = 0;
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if (!inSerTest && ttya.ToString().EndsWith(SerTestTitle, StringComparison.Ordinal)) inSerTest = true;
            };

            // The memory test's check loop: "ld [%o0], %o2" at 0xFFE81004, then "cmp %o2, %o4"
            // at 0xFFE81008 against the expected pattern. Every mismatch is kept.
            const uint MemoryCheckCompare = 0xFFE8_1008;
            const int MemoryMismatchesKept = 64;
            string[] memoryMismatches = new string[MemoryMismatchesKept];
            int memoryMismatchCount = 0;

            // Every LANCE DVMA halfword, in order: the init block, the descriptors, the buffers
            // and what the chip writes back. The machine's own DVMA callbacks still do the work.
            const int LanceDvmaKept = 4000;
            string[] lanceDvma = new string[LanceDvmaKept];
            int lanceDvmaCount = 0;
            if (machine.Lance != null)
            {
                Am7990Lance.DmaReadCallback lanceIn = machine.Lance.Chip.DmaIn!;
                Am7990Lance.DmaWriteCallback lanceOut = machine.Lance.Chip.DmaOut!;
                machine.Lance.Chip.DmaIn = a =>
                {
                    ushort v = lanceIn(a);
                    if (lanceDvmaCount < LanceDvmaKept) lanceDvma[lanceDvmaCount] = $"  #{executed:N0}  read  0x{a:X6} = 0x{v:X4}";
                    lanceDvmaCount++;
                    return v;
                };
                machine.Lance.Chip.DmaOut = (a, v) =>
                {
                    if (lanceDvmaCount < LanceDvmaKept) lanceDvma[lanceDvmaCount] = $"  #{executed:N0}  write 0x{a:X6} = 0x{v:X4}";
                    lanceDvmaCount++;
                    lanceOut(a, v);
                };
            }

            uint lastTbr = machine.Sparc.State.TBR;
            for (; executed < Instructions; executed++)
            {
                if (machine.WatchdogResets != 0) break;
                uint pc = machine.Sparc.State.PC;
                pcs[executed % TailLines] = pc;
                if (complaintAt < 0) complaintPcs[executed % ComplaintLines] = pc;
                currentPc = pc;
                if (pc == MemoryCheckCompare && machine.Sparc.Registers.O2 != machine.Sparc.Registers.O4)
                {
                    SPARCRegisters mr = machine.Sparc.Registers;
                    if (memoryMismatchCount < MemoryMismatchesKept)
                        memoryMismatches[memoryMismatchCount] = $"  #{executed:N0}  address 0x{mr.O0:X8}  read 0x{mr.O2:X8}  expected 0x{mr.O4:X8}  end 0x{mr.O1:X8}";
                    memoryMismatchCount++;
                }
                if (pc == ForthNext && timerAccessCount > 0 && complaintAt < 0 && forthStepCount < ForthStepsKept)
                {
                    SPARCRegisters fr = machine.Sparc.Registers;
                    uint ip = fr.G5;
                    uint token = ((uint)machine.Sparc.ReadByteForDebugger(ip) << 8) | machine.Sparc.ReadByteForDebugger(ip + 1);
                    uint slot = fr.G2 + token * 2;
                    uint code = (((uint)machine.Sparc.ReadByteForDebugger(slot) << 8) | machine.Sparc.ReadByteForDebugger(slot + 1)) * 2 + fr.G2;
                    forthSteps[forthStepCount++] = $"  #{executed:N0}  IP 0x{ip:X8}  token 0x{token:X4}  code 0x{code:X8}  top 0x{fr.G4:X8}  next 0x{fr.G7:X8}";
                }
                // The same Forth steps for the first value of the SER test: from its first store
                // until its second store.
                if (pc == ForthNext && errorRegAccessCount >= 1 && errorRegAccessCount <= 2 && serForthStepCount < SerForthStepsKept)
                {
                    SPARCRegisters fr = machine.Sparc.Registers;
                    uint ip = fr.G5;
                    uint token = ((uint)machine.Sparc.ReadByteForDebugger(ip) << 8) | machine.Sparc.ReadByteForDebugger(ip + 1);
                    uint slot = fr.G2 + token * 2;
                    uint code = (((uint)machine.Sparc.ReadByteForDebugger(slot) << 8) | machine.Sparc.ReadByteForDebugger(slot + 1)) * 2 + fr.G2;
                    serForthSteps[serForthStepCount++] = $"  #{executed:N0}  IP 0x{ip:X8}  token 0x{token:X4}  code 0x{code:X8}  top 0x{fr.G4:X8}  next 0x{fr.G7:X8}";
                }

                // Decode a format 3 load or store (op 3, op3 0x00-0x0F) and its address.
                uint word = ((uint)machine.Sparc.ReadByteForDebugger(pc) << 24) | ((uint)machine.Sparc.ReadByteForDebugger(pc + 1) << 16)
                    | ((uint)machine.Sparc.ReadByteForDebugger(pc + 2) << 8) | machine.Sparc.ReadByteForDebugger(pc + 3);
                uint op3 = (word >> 19) & 0x3F;
                bool timerAccess = false;
                bool timerStore = false;
                uint timerEa = 0;
                int timerRd = (int)((word >> 25) & 31);
                uint timerStored = 0;
                if ((word >> 30) == 3 && op3 < 0x10)
                {
                    uint ea = Reg(machine.Sparc.Registers, (int)((word >> 14) & 31));
                    ea += ((word >> 13) & 1) != 0 ? (uint)(((int)(word << 19)) >> 19) : Reg(machine.Sparc.Registers, (int)(word & 31));
                    uint page = ea & 0xFFFF_E000u;
                    if (page == EspPageVa || page == EspDmaPageVa)
                    {
                        timerAccess = true;
                        timerEa = ea;
                        timerStore = op3 >= 4 && op3 <= 7;
                        timerStored = Reg(machine.Sparc.Registers, timerRd);
                    }
                    else if ((ea & 0xFFFF_F000u) == TimerPageVa)
                    {
                        timerAccess = true;
                        timerEa = ea;
                        timerStore = op3 >= 4 && op3 <= 7;
                        timerStored = Reg(machine.Sparc.Registers, timerRd);
                    }
                }
                // Format 3 alternate-space load or store (op3 0x10-0x1F, i = 0) to ASI 2.
                bool errorRegAccess = false;
                bool errorRegStore = false;
                uint errorRegEa = 0;
                uint errorRegStored = 0;
                if (inSerTest && (word >> 30) == 3 && op3 >= 0x10 && op3 < 0x20 && ((word >> 13) & 1) == 0
                    && ((word >> 5) & 0xFF) == 2)
                {
                    uint ea = Reg(machine.Sparc.Registers, (int)((word >> 14) & 31)) + Reg(machine.Sparc.Registers, (int)(word & 31));
                    if ((ea & 0xFFFF_FFF0u) == 0x6000_0000u)
                    {
                        errorRegAccess = true;
                        errorRegEa = ea;
                        errorRegStore = op3 >= 0x14 && op3 <= 0x17;
                        errorRegStored = Reg(machine.Sparc.Registers, timerRd);
                    }
                }
                try
                {
                    machine.Step();
                }
                catch (Exception ex)
                {
                    fault = ex;
                    executed++;
                    break;
                }
                if (errorRegAccess)
                {
                    uint value = errorRegStore ? errorRegStored : Reg(machine.Sparc.Registers, timerRd);
                    if (errorRegAccessCount < ErrorRegAccessesKept)
                        errorRegAccesses[errorRegAccessCount] = $"  #{executed:N0}  PC 0x{pc:X8}  {(errorRegStore ? "store" : "load ")} 0x{errorRegEa:X8}  0x{value:X8}  {machine.Sparc.DebuggerDisassembler!.DisassembleSingleInstruction(pc)}";
                    errorRegAccessCount++;
                }
                if (timerAccess && (timerEa & 0xFFFF_E000u) != (TimerPageVa & 0xFFFF_E000u))
                {
                    uint value = timerStore ? timerStored : Reg(machine.Sparc.Registers, timerRd);
                    if (espAccessCount < EspAccessesKept)
                        espAccesses[espAccessCount] = $"  #{executed:N0}  PC 0x{pc:X8}  {(timerStore ? "store" : "load ")} 0x{timerEa:X8}  0x{value:X8}  {machine.Sparc.DebuggerDisassembler!.DisassembleSingleInstruction(pc)}";
                    espAccessCount++;
                }
                else if (timerAccess)
                {
                    uint value = timerStore ? timerStored : Reg(machine.Sparc.Registers, timerRd);
                    if (timerAccessCount < TimerAccessesKept)
                        timerAccesses[timerAccessCount] = $"  #{executed:N0}  PC 0x{pc:X8}  {(timerStore ? "store" : "load ")} 0x{timerEa:X8}  0x{value:X8}  {machine.Sparc.DebuggerDisassembler!.DisassembleSingleInstruction(pc)}";
                    timerAccessCount++;
                }
                if (er.SyncError != lastSer || er.SyncErrorVa != lastSevar
                    || er.AsyncError != lastAser || er.AsyncErrorVa != lastAsevar)
                {
                    lastSer = er.SyncError;
                    lastSevar = er.SyncErrorVa;
                    lastAser = er.AsyncError;
                    lastAsevar = er.AsyncErrorVa;
                    errors[errorCount % TailTraps] =
                        $"  #{executed:N0}  PC 0x{pc:X8} {machine.Sparc.DebuggerDisassembler!.DisassembleSingleInstruction(pc)}  ->  SER 0x{lastSer:X4} SEVAR 0x{lastSevar:X8} ASER 0x{lastAser:X4} ASEVAR 0x{lastAsevar:X8}  PTE(SEVAR) 0x{machine.MmuChip.ReadPte(lastSevar):X8} ctx {machine.MmuChip.Context}";
                    errorCount++;
                }
                if (machine.InterruptRegister.Register != lastIntReg)
                {
                    lastIntReg = machine.InterruptRegister.Register;
                    if (timerEventCount < TimerEventsKept) timerEvents[timerEventCount] = $"  #{executed:N0}  PC 0x{pc:X8}  interrupt register 0x{lastIntReg:X2}";
                    timerEventCount++;
                }
                uint tbr = machine.Sparc.State.TBR;
                if (tbr != lastTbr)
                {
                    traps[trapCount % TailTraps] =
                        $"  #{executed:N0}  PC 0x{pc:X8} -> tt 0x{(tbr >> 4) & 0xFF:X2}  SER 0x{machine.MmuChip.ErrorRegisters.SyncError:X4} SEVAR 0x{machine.MmuChip.ErrorRegisters.SyncErrorVa:X8}";
                    trapCount++;
                    lastTbr = tbr;
                }
            }

            CpuState s = machine.Sparc.State;
            StringBuilder dump = new StringBuilder(64 * 1024);
            dump.AppendLine("# Sun-4c SS1+ PROM from reset");
            dump.AppendLine($"PROM:        {loadedPath}");
            dump.AppendLine($"Retired:     {executed:N0}");
            dump.AppendLine($"PC / nPC:    0x{s.PC:X8} / 0x{s.NPC:X8}");
            dump.AppendLine($"PSR:         0x{s.PSR:X8}   TBR: 0x{s.TBR:X8} (tt 0x{(s.TBR >> 4) & 0xFF:X2})   WIM: 0x{s.WIM:X8}");
            dump.AppendLine($"Halted:      {machine.WatchdogResets}");
            dump.AppendLine($"Fault:       {(fault == null ? "none" : fault.GetType().Name + ": " + fault.Message)}");
            dump.AppendLine($"Boot state:  {machine.MmuChip.BootState}   context {machine.MmuChip.Context}   system enable 0x{machine.SystemEnable.Register:X2}");
            dump.AppendLine($"SER 0x{machine.MmuChip.ErrorRegisters.SyncError:X8}  SEVAR 0x{machine.MmuChip.ErrorRegisters.SyncErrorVa:X8}  "
                + $"ASER 0x{machine.MmuChip.ErrorRegisters.AsyncError:X8}  ASEVAR 0x{machine.MmuChip.ErrorRegisters.AsyncErrorVa:X8}");
            dump.AppendLine($"Interrupt register 0x{machine.InterruptRegister.Register:X2}  highest IPL {machine.InterruptRegister.HighestIpl}");
            dump.AppendLine($"Serial SCC register accesses {consoleSccAccesses:N0}, keyboard SCC {keyboardSccAccesses:N0}");
            dump.AppendLine($"ttya out:     \"{ttya}\"");
            dump.AppendLine($"ttyb out:     \"{ttyb}\"");
            dump.AppendLine($"keyboard out: {keyboardOut}");
            // What the PROM programmed into the ESP: register 9 is the clock conversion factor for
            // the chip clock it expects, register 5 the select timeout, register 8 config 1.
            RetroCore.Chips.Ncr.SCSI.NCR53C90.NCR53C90 espChip = machine.EspBoard!.Esp;
            dump.AppendLine($"ESP:          clock conversion {espChip.ClockConversion}  select timeout 0x{espChip.SelectTimeout:X2}  config1 0x{espChip.Configuration1:X2}  config2 0x{espChip.Configuration2:X2}");
            SPARCRegisters r = machine.Sparc.Registers;
            dump.AppendLine($"g: {r.G0:X8} {r.G1:X8} {r.G2:X8} {r.G3:X8} {r.G4:X8} {r.G5:X8} {r.G6:X8} {r.G7:X8}");
            dump.AppendLine($"o: {r.O0:X8} {r.O1:X8} {r.O2:X8} {r.O3:X8} {r.O4:X8} {r.O5:X8} {r.O6:X8} {r.O7:X8}");
            dump.AppendLine($"l: {r.L0:X8} {r.L1:X8} {r.L2:X8} {r.L3:X8} {r.L4:X8} {r.L5:X8} {r.L6:X8} {r.L7:X8}");
            dump.AppendLine($"i: {r.I0:X8} {r.I1:X8} {r.I2:X8} {r.I3:X8} {r.I4:X8} {r.I5:X8} {r.I6:X8} {r.I7:X8}");
            dump.AppendLine();
            dump.AppendLine($"## Last TBR changes ({trapCount:N0} in all; a change means a trap was taken or the PROM moved TBR)");
            int firstTrap = trapCount < TailTraps ? 0 : trapCount % TailTraps;
            int validTraps = trapCount < TailTraps ? trapCount : TailTraps;
            for (int i = 0; i < validTraps; i++) dump.AppendLine(traps[(firstTrap + i) % TailTraps]);
            dump.AppendLine();
            dump.AppendLine($"## First timer line and interrupt register changes ({timerEventCount:N0} in all)");
            for (int i = 0; i < timerEventCount && i < TimerEventsKept; i++) dump.AppendLine(timerEvents[i]);
            dump.AppendLine();
            dump.AppendLine($"## First ESP and ESP DMA register accesses ({espAccessCount:N0} in all; a load shows the value after it)");
            for (int i = 0; i < espAccessCount && i < EspAccessesKept; i++) dump.AppendLine(espAccesses[i]);
            dump.AppendLine();
            dump.AppendLine($"## First counter-timer page accesses ({timerAccessCount:N0} in all; a load shows the value after it)");
            for (int i = 0; i < timerAccessCount && i < TimerAccessesKept; i++) dump.AppendLine(timerAccesses[i]);
            dump.AppendLine();
            dump.AppendLine($"## Forth steps from the first counter-timer access to the complaint ({forthStepCount:N0} kept)");
            for (int i = 0; i < forthStepCount; i++) dump.AppendLine(forthSteps[i]);
            dump.AppendLine();
            dump.AppendLine($"## Last error register changes ({errorCount:N0} in all; a read that clears them also shows here)");
            int firstError = errorCount < TailTraps ? 0 : errorCount % TailTraps;
            int validErrors = errorCount < TailTraps ? errorCount : TailTraps;
            for (int i = 0; i < validErrors; i++) dump.AppendLine(errors[(firstError + i) % TailTraps]);
            dump.AppendLine();
            dump.AppendLine($"## First error register accesses from the \"{SerTestTitle}\" title on ({errorRegAccessCount:N0} in all; a load shows the value after it)");
            for (int i = 0; i < errorRegAccessCount && i < ErrorRegAccessesKept; i++) dump.AppendLine(errorRegAccesses[i]);
            dump.AppendLine();
            dump.AppendLine($"## Memory test check-loop mismatches ({memoryMismatchCount:N0} in all)");
            for (int i = 0; i < memoryMismatchCount && i < MemoryMismatchesKept; i++) dump.AppendLine(memoryMismatches[i]);
            dump.AppendLine();
            dump.AppendLine($"## LANCE DVMA halfwords ({lanceDvmaCount:N0} in all, the first {LanceDvmaKept:N0} kept)");
            for (int i = 0; i < lanceDvmaCount && i < LanceDvmaKept; i++) dump.AppendLine(lanceDvma[i]);
            dump.AppendLine();
            dump.AppendLine($"## Forth steps from the SER test's first store to its second ({serForthStepCount:N0} kept)");
            for (int i = 0; i < serForthStepCount; i++) dump.AppendLine(serForthSteps[i]);
            dump.AppendLine();
            // The PROM maps its devices just below itself; show every valid PTE there.
            dump.AppendLine($"## Valid page map entries, context {machine.MmuChip.Context}, VA 0xFFD00000-0xFFDFFFFF");
            for (uint va = 0xFFD0_0000; va < 0xFFE0_0000; va += 0x1000)
            {
                uint pte = machine.MmuChip.ReadPte(va);
                if ((pte & 0x8000_0000u) == 0) continue;
                uint type = (pte >> 26) & 3;
                uint pa = (pte & 0xFFFFu) << 12;
                if (type == 1) pa |= 0xF000_0000u;
                dump.AppendLine($"  VA 0x{va:X8}  segmap {machine.MmuChip.ReadSegmap(va),3}  PTE 0x{pte:X8}  type {type}  PA 0x{pa:X8}");
            }
            dump.AppendLine();
            int validPcs = executed < TailLines ? executed : TailLines;
            int firstPc = executed < TailLines ? 0 : executed % TailLines;
            dump.AppendLine($"## Last {validPcs} instructions (disassembled after the run, with the final MMU state)");
            for (int i = 0; i < validPcs; i++)
            {
                uint pc = pcs[(firstPc + i) % TailLines];
                dump.AppendLine($"{pc:X8}: {machine.Sparc.DebuggerDisassembler!.DisassembleSingleInstruction(pc)}");
            }
            if (complaintAt >= 0)
            {
                dump.AppendLine();
                dump.AppendLine($"## {ComplaintLines} instructions before the counter-timer complaint (it began at #{complaintAt:N0})");
                for (int i = 0; i < ComplaintLines; i++)
                {
                    uint pc = complaintPcs[(complaintAt + i) % ComplaintLines];
                    dump.AppendLine($"{pc:X8}: {machine.Sparc.DebuggerDisassembler!.DisassembleSingleInstruction(pc)}");
                }
            }
            string outPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "sun4c-ss1plus-reset-boot.txt");
            File.WriteAllText(outPath, dump.ToString());
            TestContext.Out.WriteLine($"[Sun-4c reset boot] {executed:N0} retired, PC 0x{s.PC:X8}, dump: {outPath}");

            Assert.That(fault, Is.Null, $"a device threw at PC 0x{s.PC:X8}; see the dump. {fault?.Message}");
            Assert.That(machine.WatchdogResets, Is.EqualTo(0),
                "the CPU entered error mode: a trap was taken with ET = 0. The dump shows the last instructions.");
        }

        /// <summary>
        /// The SS1+ PROM's "Timing CPU Clock Speed" test must pass: no counter-timer complaint on ttya.
        /// </summary>
        /// <remarks>
        /// The PROM sets counter 0's limit to 10 µs, runs an empty 10-pass loop, reads counter 0
        /// and wants its L bit set. Red while emulated time moves one CPU clock per instruction
        /// (Nuget/BUGS.md, "Sun-4c emulated time runs one CPU clock per instruction").
        /// </remarks>
        [Test]
        public void SS1Plus_FromReset_CounterTimerTestPasses()
        {
            // The test runs at about instruction 18,733,000; the complaint follows within 2,000.
            const int RunFor = 19_000_000;
            Sun4cMachine machine = BuildSs1PlusWithItsProm(out _);
            machine.Reset();
            StringBuilder ttya = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b => ttya.Append(Printable(b));
            for (int i = 0; i < RunFor; i++)
            {
                if (machine.WatchdogResets != 0) break;
                machine.Step();
            }
            string text = ttya.ToString();
            Assert.That(text, Does.Contain("Timing CPU Clock Speed"), "the PROM did not reach its clock-speed test");
            Assert.That(text, Does.Not.Contain("The counter-timer is not working"));
        }

        /// <summary>
        /// An integer register of the current window by its instruction number: g0-g7, o0-o7, l0-l7, i0-i7.
        /// </summary>
        private static uint Reg(SPARCRegisters r, int n)
        {
            switch (n)
            {
                case 0: return 0;
                case 1: return r.G1;
                case 2: return r.G2;
                case 3: return r.G3;
                case 4: return r.G4;
                case 5: return r.G5;
                case 6: return r.G6;
                case 7: return r.G7;
                case 8: return r.O0;
                case 9: return r.O1;
                case 10: return r.O2;
                case 11: return r.O3;
                case 12: return r.O4;
                case 13: return r.O5;
                case 14: return r.O6;
                case 15: return r.O7;
                case 16: return r.L0;
                case 17: return r.L1;
                case 18: return r.L2;
                case 19: return r.L3;
                case 20: return r.L4;
                case 21: return r.L5;
                case 22: return r.L6;
                case 23: return r.L7;
                case 24: return r.I0;
                case 25: return r.I1;
                case 26: return r.I2;
                case 27: return r.I3;
                case 28: return r.I4;
                case 29: return r.I5;
                case 30: return r.I6;
                default: return r.I7;
            }
        }

        /// <summary>
        /// A transmitted byte as text: printable ASCII as itself, anything else as a hex escape.
        /// </summary>
        private static string Printable(byte b)
        {
            if (b >= 0x20 && b < 0x7F) return ((char)b).ToString();
            if (b == 0x0A) return "\\n";
            if (b == 0x0D) return "\\r";
            return $"\\x{b:X2}";
        }

        /// <summary>
        /// Builds an SS1+ with its real PROM from the model's ROM folder in the data folder
        /// (<c>&lt;data folder&gt;/Machines/Sun4c/ROMs</c>), where the machine itself looks.
        /// </summary>
        /// <remarks>
        /// The PROM is not kept in the repository. When it is not installed the test fails with
        /// the ROM helper's text, which names the file wanted and the folder searched.
        /// </remarks>
        /// <param name="loadedPath">The full path of the PROM file that was loaded.</param>
        /// <returns>The machine, not yet reset.</returns>
        private static Sun4cMachine BuildSs1PlusWithItsProm(out string loadedPath)
        {
            TestRoms.Require(typeof(Sun4cSS1PlusMachine));
            string home = RetroCorePaths.GetMachineHome(typeof(Sun4cSS1PlusMachine));
            Sun4cMachine machine = Sun4cMachine.FromRomDirectory("ss1+", home, out loadedPath);
            Assert.That(loadedPath, Is.Not.Empty,
                "the ROM lookup found the SS1+ PROM, but the machine's own loader did not find it under " + home);
            return machine;
        }
    }
}
