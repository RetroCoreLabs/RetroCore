//
// SPDX-License-Identifier: MIT AND BSD-2-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The host TCP/IP instruction is ported, and changed since, from Hercules:
//   https://github.com/SDL-Hercules-390/hyperion/blob/master/tcpip.c
//   Copyright (c) 2003-2010, Jason Paul Winter, BSD-2-Clause licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Text;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The two emulator-only extras: operation code 75, the host TCP/IP instruction
    /// (<see cref="S370Facility.HostTcpIp"/>), and DIAGNOSE code 8, host commands
    /// (<see cref="S370Facility.HostCommandDiagnose"/>). Both OFF by default.
    /// </summary>
    /// <remarks>
    /// Neither exists on an IBM machine. Both come from the emulator MVS 3.8J turnkey 5 was built
    /// for. The TCP/IP instruction follows its source, named at the top of this file; DIAGNOSE 8 is
    /// written from its published description, with its source read as a specification only. The behaviour is written up in the
    /// shared doc <c>architecture/s370-tk5-extra-instructions.md</c>.
    /// </remarks>
    public static partial class S370Handlers
    {
        /// <summary>DIAGNOSE 8 flag byte (R2 bits 0-7): reserved bits, must be zero.</summary>
        private const uint DiagnoseFlagsReserved = 0x1F;

        /// <summary>DIAGNOSE 8 flag byte: return the response in the buffer at R1+1, length R2+1.</summary>
        private const uint DiagnoseFlagResponse = 0x40;

        /// <summary>DIAGNOSE 8: the longest command line, in bytes.</summary>
        private const uint DiagnoseMaxCommand = 256;

        /// <summary>
        /// 75 R1,D2(X2,B2): the host TCP/IP instruction (RX format; R1 is not used). Privileged
        /// unless <see cref="S370Facility.HostTcpIpProblemState"/> is on. One execution:
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        ///  - When R0 is 0, the first host step (<see cref="S370HostTcpIp.Begin"/>) runs and R0 becomes 1. A program that is interrupted during the copy and runs the instruction again finds R0 = 1, and the first step is not repeated.
        ///  - While R1 is not 0: up to 256 bytes are copied between the buffer in slot R2 (from its start) and storage at the operand address; R3 = 0 to the buffer, else from it. After each piece the operand address and base register B2 go up and R1 down by the piece's length. The buffer position starts again from the buffer's start each time the instruction runs, as in the reference.
        ///  - The second host step (<see cref="S370HostTcpIp.Finish"/>) runs; R15 = 0. When it must wait for host work, the instruction does not complete and runs again (<see cref="S370HostTcpIpStep.Wait"/>).
        ///  - A slot that holds nothing: R15 = -1 and the instruction ends.
        /// The condition code is not changed.
        /// </remarks>
        public static void HostTcpIp(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            if (r.ProblemState && !cpu.Model.Has(S370Facility.HostTcpIpProblemState))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.PrivilegedOperation);
                return;
            }

            S370HostTcpIp host = cpu.HostTcpIp!;
            uint address = cpu.AddressRX(i);
            int b2 = S370Fields.B1(i);
            if (r.GetGeneral(0) == 0)
            {
                if (host.Begin(r) == S370HostTcpIpStep.Error)
                {
                    r.SetGeneral(15, 0xFFFFFFFFu);
                    return;
                }

                r.SetGeneral(0, 1);
            }

            if (r.GetGeneral(1) != 0)
            {
                byte[]? buffer = host.Buffer(r.GetGeneral(2));
                if (buffer == null)
                {
                    r.SetGeneral(15, 0xFFFFFFFFu);
                    return;
                }

                int position = 0;
                bool toHost = r.GetGeneral(3) == 0;
                while (r.GetGeneral(1) != 0)
                {
                    uint piece = Math.Min(r.GetGeneral(1), 256u);
                    if (position + piece > buffer.Length)
                    {
                        // The program asked for more than the buffer holds.
                        r.SetGeneral(15, 0xFFFFFFFFu);
                        return;
                    }

                    if (!cpu.CheckOperand(address, piece, 1, !toHost)) return;
                    for (uint n = 0; n < piece; n++)
                    {
                        uint a = (address + n) & S370Cpu.AddressMask24;
                        if (toHost) buffer[position + (int)n] = cpu.Read8(a);
                        else cpu.Write8(a, buffer[position + (int)n]);
                    }

                    address = (address + piece) & S370Cpu.AddressMask24;
                    r.SetGeneral(b2, r.GetGeneral(b2) + piece);
                    position += (int)piece;
                    r.SetGeneral(1, r.GetGeneral(1) - piece);
                }
            }

            S370HostTcpIpStep step = host.Finish(r);
            if (step == S370HostTcpIpStep.Wait)
            {
                cpu.RepeatInstruction();
                return;
            }

            r.SetGeneral(15, step == S370HostTcpIpStep.Error ? 0xFFFFFFFFu : 0u);
        }

        /// <summary>
        /// 83 R1,R3,D2(B2): DIAGNOSE (privileged). Its meaning is model dependent (GA22-7000-4
        /// page 110: not in the Principles of Operation). Only code 8 (the second-operand address
        /// is 8) with <see cref="S370Facility.HostCommandDiagnose"/> on is built; every other
        /// DIAGNOSE is a specification exception (reference behaviour for an invalid function code,
        /// no IBM source found: the codes are in each model's own unpublished maintenance books).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        /// Code 8, as Hercules does it (no IBM document describes it):
        ///  - R1 = real address of the EBCDIC command line; R3 bits 0-7 = flags, bits 8-31 = its length. Flag 40: response wanted, in the buffer at the real address in R1+1, length in R3+1.
        ///  - Specification exception when a reserved flag bit (1F) is one, the length is over 256, or a response is wanted and R1 and R3 are next to each other or either is 15.
        ///  - Length 0: the CPU enters the stopped state, CC 0, R3 unchanged.
        ///  - Otherwise the line is converted from EBCDIC (IBM code page 1047) and run when its first word is in <see cref="S370Cpu.AllowedHostCommands"/>; a refused command is not run and its answer says so. With flag 40 the answer goes to the buffer in EBCDIC (as much as fits): CC 0 and R3+1 = its length when it fits, else CC 1 and R3+1 = the bytes that did not fit. Without flag 40: CC 0. Then R3 = 0.
        /// </remarks>
        public static void DIAGNOSE(S370Cpu cpu, ulong i)
        {
            uint code = cpu.AddressBD1(i);
            if (code != 8 || !cpu.Model.Has(S370Facility.HostCommandDiagnose))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            int r3 = S370Fields.R2(i);
            uint command = r.GetGeneral(r1);
            uint flags = r.GetGeneral(r3) >> 24;
            uint length = r.GetGeneral(r3) & 0x00FFFFFFu;
            bool response = (flags & DiagnoseFlagResponse) != 0;
            if ((flags & DiagnoseFlagsReserved) != 0
                || length > DiagnoseMaxCommand
                || (response && (r1 == r3 + 1 || r3 == r1 + 1 || r1 == 15 || r3 == 15)))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (length == 0)
            {
                r.ConditionCode = 0;
                cpu.EnterStopMode(StopMode.STOP, "DIAGNOSE 8 with a command length of zero stops the CPU", r.PC);
                return;
            }

            Span<byte> line = stackalloc byte[(int)DiagnoseMaxCommand];
            line = line.Slice(0, (int)length);
            if (!cpu.ReadReal(command, line)) return;
            StringBuilder text = new StringBuilder((int)length);
            for (int k = 0; k < line.Length; k++) text.Append((char)S370HostTcpIp.EbcdicToAscii(line[k]));

            string answer = RunHostCommand(cpu, text.ToString().TrimEnd());
            int cc = 0;
            if (response)
            {
                uint buffer = r.GetGeneral(r1 + 1);
                uint room = r.GetGeneral(r3 + 1);
                uint fits = Math.Min((uint)answer.Length, room);
                byte[] ebcdic = new byte[fits];
                for (int k = 0; k < ebcdic.Length; k++) ebcdic[k] = S370HostTcpIp.AsciiToEbcdic((byte)answer[k]);
                if (!cpu.WriteReal(buffer, ebcdic)) return;
                if ((uint)answer.Length <= room)
                {
                    r.SetGeneral(r3 + 1, (uint)answer.Length);
                }
                else
                {
                    r.SetGeneral(r3 + 1, (uint)answer.Length - room);
                    cc = 1;
                }
            }

            r.SetGeneral(r3, 0);
            r.ConditionCode = cc;
        }

        /// <summary>
        /// Run a DIAGNOSE 8 command line if its first word is allowed; otherwise answer that it
        /// is refused. Answers use ISO 8859-1 characters only (anything else becomes '?').
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="line">The command line.</param>
        /// <returns>The answer.</returns>
        private static string RunHostCommand(S370Cpu cpu, string line)
        {
            string trimmed = line.TrimStart();
            int space = trimmed.IndexOf(' ', StringComparison.Ordinal);
            string first = space < 0 ? trimmed : trimmed.Substring(0, space);
            string[] allowed = cpu.AllowedHostCommands;
            bool ok = false;
            for (int k = 0; k < allowed.Length; k++)
            {
                if (first.Length > 0 && string.Equals(allowed[k], first, StringComparison.OrdinalIgnoreCase))
                {
                    ok = true;
                    break;
                }
            }

            string answer;
            if (!ok)
            {
                answer = "DIAGNOSE 8: command '" + first + "' is not allowed (the host-command list does not name it).";
            }
            else if (cpu.HostCommands == null)
            {
                answer = "DIAGNOSE 8: no host command handler is attached.";
            }
            else
            {
                answer = cpu.HostCommands.Run(trimmed) ?? string.Empty;
            }

            StringBuilder latin1 = new StringBuilder(answer.Length);
            for (int k = 0; k < answer.Length; k++) latin1.Append(answer[k] > 0xFF ? '?' : answer[k]);
            return latin1.ToString();
        }
    }
}
