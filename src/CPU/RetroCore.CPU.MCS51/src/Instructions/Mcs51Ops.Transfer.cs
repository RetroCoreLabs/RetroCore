//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// Data transfer: MOV, MOVC, MOVX, PUSH, POP, XCH, XCHD (pages 2-52 to 2-59, 2-64, 2-72).
    /// No flags change, except that a write to PSW or to ACC changes what PSW reads.
    /// </summary>
    internal static partial class Mcs51Ops
    {
        /// <summary>
        /// MOV A,src (74h #data, E5h direct, E6h-E7h @Ri, E8h-EFh Rn).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        /// <exception cref="Mcs51NotModeledException">
        /// For MOV A,ACC (E5h E0h): "MOV A,ACC is not a valid instruction" (page 2-52).
        /// </exception>
        internal static void MovA(Mcs51Cpu cpu, byte opcode)
        {
            if (opcode == 0xE5)
            {
                byte address = cpu.FetchCodeByte();
                if (address == Mcs51Sfr.ACC) throw cpu.NotModeled("MOV A,ACC (\"not a valid instruction\", page 2-52)");
                cpu.S.ACC = cpu.ReadDirect(address);
                return;
            }
            if (opcode == 0x74)
            {
                cpu.S.ACC = cpu.FetchCodeByte();
                return;
            }
            cpu.S.ACC = AccumulatorSource(cpu, opcode);
        }

        /// <summary>
        /// MOV Rn,A (F8h-FFh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovRegisterA(Mcs51Cpu cpu, byte opcode)
        {
            cpu.R(opcode & 7) = cpu.S.ACC;
        }

        /// <summary>
        /// MOV Rn,#data (78h-7Fh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovRegisterImmediate(Mcs51Cpu cpu, byte opcode)
        {
            cpu.R(opcode & 7) = cpu.FetchCodeByte();
        }

        /// <summary>
        /// MOV Rn,direct (A8h-AFh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovRegisterDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte value = cpu.ReadDirect(cpu.FetchCodeByte());
            cpu.R(opcode & 7) = value;
        }

        /// <summary>
        /// MOV direct,A (F5h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovDirectA(Mcs51Cpu cpu, byte opcode)
        {
            cpu.WriteDirect(cpu.FetchCodeByte(), cpu.S.ACC);
        }

        /// <summary>
        /// MOV direct,Rn (88h-8Fh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovDirectRegister(Mcs51Cpu cpu, byte opcode)
        {
            cpu.WriteDirect(cpu.FetchCodeByte(), cpu.R(opcode & 7));
        }

        /// <summary>
        /// MOV direct,direct (85h). The source address is the first operand byte and the
        /// destination the second: the encoding on page 2-54 is "1000 0101, dir. addr. (src),
        /// dir. addr. (dest)", the reverse of the assembler's operand order.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovDirectDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte source = cpu.FetchCodeByte();
            byte destination = cpu.FetchCodeByte();
            cpu.WriteDirect(destination, cpu.ReadDirect(source));
        }

        /// <summary>
        /// MOV direct,@Ri (86h, 87h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovDirectIndirect(Mcs51Cpu cpu, byte opcode)
        {
            byte destination = cpu.FetchCodeByte();
            cpu.WriteDirect(destination, cpu.ReadIndirect(cpu.R(opcode & 1)));
        }

        /// <summary>
        /// MOV direct,#data (75h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovDirectImmediate(Mcs51Cpu cpu, byte opcode)
        {
            byte destination = cpu.FetchCodeByte();
            cpu.WriteDirect(destination, cpu.FetchCodeByte());
        }

        /// <summary>
        /// MOV @Ri,A (F6h, F7h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovIndirectA(Mcs51Cpu cpu, byte opcode)
        {
            cpu.WriteIndirect(cpu.R(opcode & 1), cpu.S.ACC);
        }

        /// <summary>
        /// MOV @Ri,direct (A6h, A7h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovIndirectDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte value = cpu.ReadDirect(cpu.FetchCodeByte());
            cpu.WriteIndirect(cpu.R(opcode & 1), value);
        }

        /// <summary>
        /// MOV @Ri,#data (76h, 77h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovIndirectImmediate(Mcs51Cpu cpu, byte opcode)
        {
            byte value = cpu.FetchCodeByte();
            cpu.WriteIndirect(cpu.R(opcode & 1), value);
        }

        /// <summary>
        /// MOV DPTR,#data16 (90h): high byte first in the instruction (page 2-56).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovDptr(Mcs51Cpu cpu, byte opcode)
        {
            byte high = cpu.FetchCodeByte();
            byte low = cpu.FetchCodeByte();
            ref CpuStateMcs51 s = ref cpu.S;
            s.DPH = high;
            s.DPL = low;
        }

        /// <summary>
        /// MOVC A,@A+DPTR (93h) and MOVC A,@A+PC (83h): read program memory. "The PC is
        /// incremented to the address of the following instruction before being added with the
        /// Accumulator" (page 2-57).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Movc(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            int baseAddress = opcode == 0x93 ? (s.DPH << 8) | s.DPL : s.PC;
            s.ACC = cpu.ReadCode((ushort)(baseAddress + s.ACC));
        }

        /// <summary>
        /// MOVX A,@DPTR (E0h) and MOVX A,@Ri (E2h, E3h): read external data memory. With @Ri the
        /// low address byte is Ri and the high byte is whatever P2 drives on its pins, because
        /// "the contents of the Port 2 SFR remain at the Port 2 pins throughout the external memory
        /// cycle" (pages 2-58 and 3-9).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovxRead(Mcs51Cpu cpu, byte opcode)
        {
            cpu.S.ACC = cpu.ReadExternalData(ExternalAddress(cpu, opcode));
        }

        /// <summary>
        /// MOVX @DPTR,A (F0h) and MOVX @Ri,A (F2h, F3h): write external data memory.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovxWrite(Mcs51Cpu cpu, byte opcode)
        {
            cpu.WriteExternalData(ExternalAddress(cpu, opcode), cpu.S.ACC);
        }

        /// <summary>
        /// PUSH direct (C0h): "The Stack Pointer is incremented by one. The contents of the
        /// indicated variable is then copied into the internal RAM location addressed by the
        /// Stack Pointer" (page 2-64).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void PushDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte value = cpu.ReadDirect(cpu.FetchCodeByte());
            cpu.Push(value);
        }

        /// <summary>
        /// POP direct (D0h): "The contents of the internal RAM location addressed by the Stack
        /// Pointer is read, and the Stack Pointer is decremented by one. The value read is then
        /// transferred to the directly addressed byte" (page 2-64).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void PopDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte address = cpu.FetchCodeByte();
            byte value = cpu.Pop();
            cpu.WriteDirect(address, value);
        }

        /// <summary>
        /// XCH A,direct (C5h), XCH A,@Ri (C6h, C7h), XCH A,Rn (C8h-CFh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Xch(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            byte a = s.ACC;
            int low = opcode & 0x0F;
            if (low >= 8)
            {
                ref byte r = ref cpu.R(opcode & 7);
                s.ACC = r;
                r = a;
            }
            else if (low == 5)
            {
                byte address = cpu.FetchCodeByte();
                byte value = cpu.ReadDirect(address);
                cpu.WriteDirect(address, a);
                s.ACC = value;
            }
            else
            {
                byte address = cpu.R(opcode & 1);
                byte value = cpu.ReadIndirect(address);
                cpu.WriteIndirect(address, a);
                s.ACC = value;
            }
        }

        /// <summary>
        /// XCHD A,@Ri (D6h, D7h): exchange the low nibble of A with the low nibble of the
        /// indirect byte; the high nibbles stay (page 2-73).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Xchd(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            byte address = cpu.R(opcode & 1);
            byte value = cpu.ReadIndirect(address);
            byte a = s.ACC;
            cpu.WriteIndirect(address, (byte)((value & 0xF0) | (a & 0x0F)));
            s.ACC = (byte)((a & 0xF0) | (value & 0x0F));
        }

        /// <summary>
        /// The 16-bit address a MOVX puts on the pins.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode: bit 1 clear for @DPTR, set for @Ri.
        /// </param>
        /// <returns>
        /// The address.
        /// </returns>
        private static ushort ExternalAddress(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            if ((opcode & 0x02) == 0) return (ushort)((s.DPH << 8) | s.DPL);
            return (ushort)((cpu.GetPortPins(2) << 8) | cpu.R(opcode & 1));
        }
    }
}
