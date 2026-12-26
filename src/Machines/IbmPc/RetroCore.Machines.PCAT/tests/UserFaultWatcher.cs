//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.CPU.Base;
using RetroCore.CPU.Intelx86;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Records the faults a protected-mode guest takes in code that runs at privilege level 3,
    /// read from the frame the CPU pushed when it entered the fault handler.
    /// </summary>
    /// <remarks>
    /// <para>It is attached as the CPU's debugger, which the CPU asks before every instruction
    /// with that instruction's linear address. It never stops the CPU. When the address is the
    /// entry of the handler for invalid opcode (6), general protection (13) or page fault (14),
    /// the frame is on the handler's stack (i486 PRM 1992, section 9.6.1, figure 9-5): for 13
    /// and 14 the error code, then EIP, CS and EFLAGS; for 6 no error code. A 16-bit gate pushes
    /// words, a 32-bit gate doublewords.</para>
    /// <para>Kernels take faults on purpose in their own code (OS/2 pops stale selectors and
    /// repairs them in its handler), so only frames whose saved CS has privilege level 3 are
    /// recorded, with the code bytes at the faulting address. Page faults at level 3 are
    /// normal demand paging; they are only counted.</para>
    /// <para>The handler addresses are read again from the IDT every 200 000 instructions,
    /// because a guest builds and changes its IDT while it boots.</para>
    /// </remarks>
    internal sealed class UserFaultWatcher : IDebuggerHost
    {
        private readonly PcAtMachineBase _machine;
        private readonly StringBuilder _log = new StringBuilder();
        private readonly uint[] _entry = new uint[3];
        private readonly bool[] _gate32 = new bool[3];
        private int _sinceRead;
        private int _recorded;

        /// <summary>
        /// The most frames written to the log; later ones are only counted.
        /// </summary>
        private const int MaxRecorded = 40;

        /// <summary>
        /// The vectors watched, in the order of the entry table.
        /// </summary>
        private static readonly byte[] Vectors = { 6, 13, 14 };

        /// <summary>
        /// Watches <paramref name="machine"/>'s CPU.
        /// </summary>
        /// <param name="machine">
        /// The machine whose CPU this watcher is attached to.
        /// </param>
        public UserFaultWatcher(PcAtMachineBase machine)
        {
            _machine = machine;
        }

        /// <summary>
        /// Gets the number of level-3 invalid-opcode and general-protection faults seen.
        /// </summary>
        public int UserFaults { get; private set; }

        /// <summary>
        /// Gets the number of level-3 page faults seen.
        /// </summary>
        public int UserPageFaults { get; private set; }

        /// <summary>
        /// Gets the recorded frames, one line each.
        /// </summary>
        public string Log => _log.ToString();

        /// <inheritdoc/>
        public bool HasBreakpoints => true;

        /// <inheritdoc/>
        public bool ShouldBreak(uint pc)
        {
            if (--_sinceRead <= 0)
            {
                ReadGates();
            }
            for (int i = 0; i < 3; i++)
            {
                if (_entry[i] != 0 && pc == _entry[i])
                {
                    OnHandlerEntered(i);
                }
            }
            return false;
        }

        /// <inheritdoc/>
        public void OnInstructionExecuted(uint pc, InstructionFlags flags)
        {
        }

        // Read the frame on the handler's stack and record it when it came from level 3.
        private void OnHandlerEntered(int index)
        {
            ref CpuState8086 st = ref _machine.Cpu80x86.Registers.State;
            byte vector = Vectors[index];
            bool hasError = vector != 6;
            int item = _gate32[index] ? 4 : 2;
            // The B bit of SS (bit 2 of the access word's high byte, as the CPU keeps it)
            // says whether the stack offset is ESP or SP (i486 PRM 1992, section 6.3.1.2).
            bool stack32 = ((st.SsAccess >> 8) & 0x04) != 0;
            uint top = st.SsBase + (stack32 ? st.ESP : st.ESP & 0xFFFFu);
            uint at = top;
            uint error = 0;
            if (hasError)
            {
                error = Read(at, item);
                at += (uint)item;
            }
            uint eip = Read(at, item);
            uint cs = Read(at + (uint)item, item) & 0xFFFFu;
            if ((cs & 3u) != 3u)
            {
                return;
            }
            if (vector == 14)
            {
                UserPageFaults++;
                return;
            }
            UserFaults++;
            if (_recorded >= MaxRecorded)
            {
                return;
            }
            _recorded++;
            uint codeLinear = SelectorBase(cs) + eip;
            _log.Append("vector ").Append(vector)
                .Append(" error ").Append(error.ToString("X4"))
                .Append(" at ").Append(cs.ToString("X4")).Append(':').Append(eip.ToString("X8"))
                .Append(" (linear ").Append(codeLinear.ToString("X8")).Append(") code");
            for (uint b = 0; b < 12; b++)
            {
                _log.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(_machine, codeLinear + b).ToString("X2"));
            }
            _log.Append(" | EAX ").Append(st.EAX.ToString("X8"))
                .Append(" EBX ").Append(st.EBX.ToString("X8"))
                .Append(" ECX ").Append(st.ECX.ToString("X8"))
                .Append(" EDX ").Append(st.EDX.ToString("X8"))
                .Append(" DS ").Append(st.DS.ToString("X4"))
                .Append(" ES ").Append(st.ES.ToString("X4"))
                .Append('\n');

            // The descriptor the error code names (its low three bits are flags, not part of
            // the index), and for a far CALL (9A, offset word then selector word with a 16-bit
            // operand) the descriptor of the selector it calls.
            if (vector == 13 && (error & 0xFFF8u) != 0)
            {
                AppendDescriptor("error selector", error & 0xFFFCu);
            }
            if (PcAtXenixDiagnosticTests.ReadLinear(_machine, codeLinear) == 0x9A)
            {
                AppendDescriptor("call selector", Read(codeLinear + 3, 2));
            }
            _log.Append("    CPL of handler stack SS ").Append(st.SS.ToString("X4"))
                .Append(", TSS base ").Append(st.TrBase.ToString("X8")).Append(" bytes 0-27");
            for (uint b = 0; b < 28; b++)
            {
                _log.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(_machine, st.TrBase + b).ToString("X2"));
            }
            _log.Append('\n');
        }

        // Append the 8 bytes of a selector's descriptor and the table it came from.
        private void AppendDescriptor(string label, uint selector)
        {
            ref CpuState8086 st = ref _machine.Cpu80x86.Registers.State;
            bool ldt = (selector & 4u) != 0;
            uint d = (ldt ? st.LdtrBase : st.GdtrBase) + (selector & 0xFFF8u);
            _log.Append("    ").Append(label).Append(' ').Append(selector.ToString("X4"))
                .Append(ldt ? " (LDT at " : " (GDT at ").Append(d.ToString("X8")).Append("):");
            for (uint b = 0; b < 8; b++)
            {
                _log.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(_machine, d + b).ToString("X2"));
            }
            _log.Append('\n');
        }

        // Read each watched vector's gate from the IDT and work out its handler's linear entry.
        private void ReadGates()
        {
            _sinceRead = 200_000;
            ref CpuState8086 st = ref _machine.Cpu80x86.Registers.State;
            if ((st.CR0 & 1u) == 0)
            {
                _entry[0] = _entry[1] = _entry[2] = 0;
                return;
            }
            for (int i = 0; i < 3; i++)
            {
                uint gate = st.IdtrBase + (uint)(Vectors[i] * 8);
                if ((uint)(Vectors[i] * 8 + 7) > st.IdtrLimit)
                {
                    _entry[i] = 0;
                    continue;
                }
                uint offset = Read(gate, 2) | (Read(gate + 6, 2) << 16);
                uint selector = Read(gate + 2, 2);
                byte type = PcAtXenixDiagnosticTests.ReadLinear(_machine, gate + 5);
                _gate32[i] = (type & 0x08) != 0;
                if (!_gate32[i])
                {
                    offset &= 0xFFFFu;
                }
                _entry[i] = SelectorBase(selector) + offset;
            }
        }

        // The base of a selector's descriptor, from the GDT or the current LDT.
        private uint SelectorBase(uint selector)
        {
            ref CpuState8086 st = ref _machine.Cpu80x86.Registers.State;
            uint table = (selector & 4u) != 0 ? st.LdtrBase : st.GdtrBase;
            uint d = table + (selector & 0xFFF8u);
            return Read(d + 2, 2)
                | ((uint)PcAtXenixDiagnosticTests.ReadLinear(_machine, d + 4) << 16)
                | ((uint)PcAtXenixDiagnosticTests.ReadLinear(_machine, d + 7) << 24);
        }

        // Read a little-endian word or doubleword at a linear address.
        private uint Read(uint linear, int size)
        {
            uint value = 0;
            for (int i = size - 1; i >= 0; i--)
            {
                value = (value << 8) | PcAtXenixDiagnosticTests.ReadLinear(_machine, linear + (uint)i);
            }
            return value;
        }
    }
}
