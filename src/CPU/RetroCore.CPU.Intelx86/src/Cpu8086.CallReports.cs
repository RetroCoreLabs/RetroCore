//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Decode;

namespace RetroCore.CPU.Intelx86
{
    // What the debugger's call stack is told. The host program keeps a tracker attached to every machine,
    // so the reports are made by the handlers of the call and return instructions, and no other
    // instruction pays for them.
    public sealed partial class Cpu8086
    {
        private const byte CallNearOpcode = 0xE8;
        private const byte Group5Opcode = 0xFF;           // INC, DEC, CALL, JMP and PUSH by the reg field

        // CALL near and far, INT3, INT n, INTO, and group 5 for its two forms of CALL.
        private static readonly byte[] s_callOpcodes = { CallNearOpcode, 0x9A, 0xCC, 0xCD, 0xCE, Group5Opcode };

        // RET, RETF and IRET. The 8086 and 8088 also have the first four at C0, C1, C8 and C9.
        private static readonly byte[] s_returnOpcodes = { 0xC2, 0xC3, 0xCA, 0xCB, 0xCF };
        private static readonly byte[] s_returnOpcodes8086 = { 0xC0, 0xC1, 0xC8, 0xC9 };

        // The handlers that report, or null while no call-stack tracker is attached.
        private CallReporter[]? _callReporters;

        /// <inheritdoc/>
        protected override void CallStackChanged()
        {
            if ((CallStack != null) == (_callReporters != null)) return;
            if (_callReporters != null)
            {
                for (int i = 0; i < _callReporters.Length; i++)
                {
                    _table.Primary[_callReporters[i].Opcode] = _callReporters[i].Handler;
                }
                _callReporters = null;
                return;
            }

            byte[] more = _level < CpuLevel.Intel80186 ? s_returnOpcodes8086 : System.Array.Empty<byte>();
            CallReporter[] reporters = new CallReporter[s_callOpcodes.Length + s_returnOpcodes.Length + more.Length];
            int count = 0;
            AddReporters(reporters, ref count, s_callOpcodes, isCall: true);
            AddReporters(reporters, ref count, s_returnOpcodes, isCall: false);
            AddReporters(reporters, ref count, more, isCall: false);
            _callReporters = reporters;
        }

        private void AddReporters(CallReporter[] reporters, ref int count, byte[] opcodes, bool isCall)
        {
            for (int i = 0; i < opcodes.Length; i++)
            {
                CallReporter reporter = new CallReporter(this, opcodes[i], _table.Primary[opcodes[i]]);
                _table.Primary[opcodes[i]] = !isCall ? reporter.RunReturn : opcodes[i] == CallNearOpcode ? reporter.RunCallNear : reporter.RunCall;
                reporters[count++] = reporter;
            }
        }

        // The linear address of the top of the stack, so that slots compare across the whole stack.
        private uint StackSlot(ref CpuState8086 s)
        {
            bool stack32 = s.Pmode && _level >= CpuLevel.Intel80386 && ((s.SsAccess >> 8) & 0x04) != 0;
            uint sp = stack32 ? s.ESP : (s.ESP & 0xFFFFu);
            uint ssBase = s.Pmode ? s.SsBase : ((uint)s.SS << 4);
            return ssBase + sp;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The linear address of the top of the stack.
        /// </remarks>
        public override bool TryGetStackPointer(out uint address)
        {
            address = StackSlot(ref _regs.State);
            return true;
        }

        /// <summary>
        /// Where "step over" stops: the address after the instruction when it is a CALL, near or far, or
        /// an INT, INT3 or INTO.
        /// </summary>
        /// <param name="address">
        /// The linear address after the call; 0 when there is no call.
        /// </param>
        /// <returns>
        /// True when the next instruction is a call.
        /// </returns>
        public override bool TryGetStepOverTarget(out uint address)
        {
            uint pc = BreakpointAddress;
            address = 0;
            if (!IsCall(pc)) return false;
            address = AddressAfter(pc, _disasm.CodeIs32Bit);
            return true;
        }

        private bool IsCall(uint linear)
        {
            // An instruction has at most 15 bytes, so no more prefixes than that are looked at.
            for (uint i = 0; i < 15; i++)
            {
                byte code = ReadByteForDebugger(linear + i);
                if (IsPrefix(code)) continue;
                if (code != Group5Opcode) return System.Array.IndexOf(s_callOpcodes, code) >= 0;
                int form = (ReadByteForDebugger(linear + i + 1) >> 3) & 7;
                return form == 2 || form == 3;      // CALL near, CALL far
            }
            return false;
        }

        // Segment, LOCK and repeat prefixes; from the 80386 on FS, GS and the two size prefixes too.
        private bool IsPrefix(byte code)
        {
            switch (code)
            {
                case 0x26:
                case 0x2E:
                case 0x36:
                case 0x3E:
                case 0xF0:
                case 0xF2:
                case 0xF3:
                    return true;
                case 0x64:
                case 0x65:
                case 0x66:
                case 0x67:
                    return _level >= CpuLevel.Intel80386;
                default:
                    return false;
            }
        }

        // The address after the instruction at an address, worked out from its bytes, read without any
        // effect on the machine.
        private uint AddressAfter(uint linear, bool code32)
        {
            return linear + (uint)Cpu8086Decoder.Decode(
                new CodeBytes(Bus, _protectedSegmenter), linear, code32, _level >= CpuLevel.Intel80186).Length;
        }

        // Reports a call that has just run.
        private void ReportCall(ref CpuState8086 s, uint callerLinear, uint returnLinear)
        {
            uint now = BreakpointAddress;
            if (now == returnLinear) return;   // INTO that did not trap
            CallStack?.OnCallOnStack(callerPc: callerLinear, targetPc: now, returnPc: returnLinear, returnSlot: StackSlot(ref s));
        }

        // One call or return instruction: runs the ordinary handler and tells the tracker. An instruction
        // that faults leaves its handler with an exception, so it is not reported. A call goes with the
        // stack slot its return address went to, and a return with the stack pointer after it, so the
        // tracker drops a subroutine the program left by moving the stack.
        private sealed class CallReporter
        {
            private const int CallNear = 2;                // the reg field of group 5
            private const int CallFar = 3;

            private readonly Cpu8086 _cpu;

            public CallReporter(Cpu8086 cpu, byte opcode, OpHandler handler)
            {
                _cpu = cpu;
                Opcode = opcode;
                Handler = handler;
            }

            public byte Opcode { get; }

            public OpHandler Handler { get; }

            public void RunCall(ref CpuState8086 s)
            {
                // Both before the instruction runs: a far call changes CS.
                uint caller = LinearCodeAddress(ref s, s.InstructionStartEip);
                bool code32 = _cpu._disasm.CodeIs32Bit;
                Handler(ref s);
                if (Opcode == Group5Opcode && s.ModRmReg != CallNear && s.ModRmReg != CallFar) return;
                _cpu.ReportCall(ref s, caller, _cpu.AddressAfter(caller, code32));
            }

            // The commonest call by far. Its length is known without its bytes: EIP stands behind the opcode,
            // and a displacement as wide as the operand size follows.
            public void RunCallNear(ref CpuState8086 s)
            {
                uint caller = LinearCodeAddress(ref s, s.InstructionStartEip);
                uint length = s.EIP - s.InstructionStartEip + s.OperandSize;
                Handler(ref s);
                _cpu.ReportCall(ref s, caller, caller + length);
            }

            public void RunReturn(ref CpuState8086 s)
            {
                Handler(ref s);
                _cpu.CallStack?.OnReturnFromStack(_cpu.BreakpointAddress, _cpu.StackSlot(ref s));
            }
        }
    }
}
