//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// Program branching: AJMP, LJMP, SJMP, JMP @A+DPTR, ACALL, LCALL, RET, RETI, the
    /// conditional jumps, CJNE, DJNZ (pages 2-28, 2-32, 2-35, 2-36, 2-43 to 2-51, 2-65, 2-69).
    /// Every branch takes the same number of cycles whether it is taken or not.
    /// </summary>
    internal static partial class Mcs51Ops
    {
        /// <summary>
        /// NOP (00h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Nop(Mcs51Cpu cpu, byte opcode)
        {
        }

        /// <summary>
        /// The reserved opcode A5h ("Reserved" in the opcode map, page 2-26).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        /// <exception cref="Mcs51NotModeledException">
        /// Always: the manual does not say what the chip does with it.
        /// </exception>
        internal static void Reserved(Mcs51Cpu cpu, byte opcode)
        {
            throw cpu.NotModeled("reserved opcode A5h (page 2-26)");
        }

        /// <summary>
        /// AJMP addr11 (every opcode with low five bits 00001: 01h, 21h, ... E1h): the target is the
        /// high five bits of the PC after the instruction, the three opcode bits 7-5, and the
        /// operand byte (page 2-32).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Ajmp(Mcs51Cpu cpu, byte opcode)
        {
            byte low = cpu.FetchCodeByte();
            ref CpuStateMcs51 s = ref cpu.S;
            s.PC = AbsoluteTarget(s.PC, opcode, low);
        }

        /// <summary>
        /// LJMP addr16 (02h): high byte first (page 2-51).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Ljmp(Mcs51Cpu cpu, byte opcode)
        {
            byte high = cpu.FetchCodeByte();
            byte low = cpu.FetchCodeByte();
            cpu.S.PC = (ushort)((high << 8) | low);
        }

        /// <summary>
        /// SJMP rel (80h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Sjmp(Mcs51Cpu cpu, byte opcode)
        {
            byte offset = cpu.FetchCodeByte();
            JumpRelative(ref cpu.S, offset);
        }

        /// <summary>
        /// JMP @A+DPTR (73h): PC = A + DPTR, 16-bit, no flags (page 2-48).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void JmpIndirect(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            s.PC = (ushort)(((s.DPH << 8) | s.DPL) + s.ACC);
        }

        /// <summary>
        /// ACALL addr11 (every opcode with low five bits 10001): push the PC after the instruction
        /// (low byte first), then jump as AJMP does (page 2-28).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Acall(Mcs51Cpu cpu, byte opcode)
        {
            byte low = cpu.FetchCodeByte();
            ref CpuStateMcs51 s = ref cpu.S;
            ushort returnPc = s.PC;
            ushort target = AbsoluteTarget(returnPc, opcode, low);
            cpu.Push((byte)returnPc);
            cpu.Push((byte)(returnPc >> 8));
            s.PC = target;
            cpu.NotifyCall(s.PrevPC, target, returnPc);
        }

        /// <summary>
        /// LCALL addr16 (12h): push the PC after the instruction, low byte first (page 2-51).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Lcall(Mcs51Cpu cpu, byte opcode)
        {
            byte high = cpu.FetchCodeByte();
            byte low = cpu.FetchCodeByte();
            ref CpuStateMcs51 s = ref cpu.S;
            ushort returnPc = s.PC;
            ushort target = (ushort)((high << 8) | low);
            cpu.Push((byte)returnPc);
            cpu.Push((byte)(returnPc >> 8));
            s.PC = target;
            cpu.NotifyCall(s.PrevPC, target, returnPc);
        }

        /// <summary>
        /// RET (22h): pop the high byte, then the low byte, into PC (page 2-65).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Ret(Mcs51Cpu cpu, byte opcode)
        {
            byte high = cpu.Pop();
            byte low = cpu.Pop();
            ushort target = (ushort)((high << 8) | low);
            cpu.S.PC = target;
            cpu.NotifyReturn(target);
        }

        /// <summary>
        /// RETI (32h): as RET, and it "restores the interrupt logic to accept additional interrupts
        /// at the same priority level as the one just processed" (page 2-65): the in-progress
        /// flip-flop of the higher level that is set is cleared. The polling cycle at its end
        /// is blocked (page 3-24), so one more instruction always runs before the next interrupt.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Reti(Mcs51Cpu cpu, byte opcode)
        {
            byte high = cpu.Pop();
            byte low = cpu.Pop();
            ref CpuStateMcs51 s = ref cpu.S;
            ushort target = (ushort)((high << 8) | low);
            s.PC = target;
            if ((s.InterruptInProgress & 2) != 0) s.InterruptInProgress = (byte)(s.InterruptInProgress & ~2);
            else s.InterruptInProgress = (byte)(s.InterruptInProgress & ~1);
            s.InterruptBlockedByInstruction = true;
            cpu.NotifyReturn(target);
        }

        /// <summary>
        /// JC rel (40h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Jc(Mcs51Cpu cpu, byte opcode)
        {
            byte offset = cpu.FetchCodeByte();
            ref CpuStateMcs51 s = ref cpu.S;
            if ((s.PSW & Mcs51Sfr.PswCY) != 0) JumpRelative(ref s, offset);
        }

        /// <summary>
        /// JNC rel (50h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Jnc(Mcs51Cpu cpu, byte opcode)
        {
            byte offset = cpu.FetchCodeByte();
            ref CpuStateMcs51 s = ref cpu.S;
            if ((s.PSW & Mcs51Sfr.PswCY) == 0) JumpRelative(ref s, offset);
        }

        /// <summary>
        /// JZ rel (60h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Jz(Mcs51Cpu cpu, byte opcode)
        {
            byte offset = cpu.FetchCodeByte();
            ref CpuStateMcs51 s = ref cpu.S;
            if (s.ACC == 0) JumpRelative(ref s, offset);
        }

        /// <summary>
        /// JNZ rel (70h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Jnz(Mcs51Cpu cpu, byte opcode)
        {
            byte offset = cpu.FetchCodeByte();
            ref CpuStateMcs51 s = ref cpu.S;
            if (s.ACC != 0) JumpRelative(ref s, offset);
        }

        /// <summary>
        /// JB bit,rel (20h). Not read-modify-write: a port bit is read from its pin.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Jb(Mcs51Cpu cpu, byte opcode)
        {
            byte bit = cpu.FetchCodeByte();
            byte offset = cpu.FetchCodeByte();
            if (cpu.ReadBit(bit)) JumpRelative(ref cpu.S, offset);
        }

        /// <summary>
        /// JNB bit,rel (30h). A port bit is read from its pin.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Jnb(Mcs51Cpu cpu, byte opcode)
        {
            byte bit = cpu.FetchCodeByte();
            byte offset = cpu.FetchCodeByte();
            if (!cpu.ReadBit(bit)) JumpRelative(ref cpu.S, offset);
        }

        /// <summary>
        /// JBC bit,rel (10h): if the bit is set, clear it and jump (page 2-46). JBC is on the
        /// read-modify-write list, so a port bit is read from its latch (page 3-9).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Jbc(Mcs51Cpu cpu, byte opcode)
        {
            byte bit = cpu.FetchCodeByte();
            byte offset = cpu.FetchCodeByte();
            if (!cpu.ReadBitLatch(bit)) return;
            cpu.WriteBit(bit, false);
            JumpRelative(ref cpu.S, offset);
        }

        /// <summary>
        /// CJNE (B4h A,#data; B5h A,direct; B6h-B7h @Ri,#data; B8h-BFh Rn,#data): jump if the two
        /// differ. "The carry flag is set if the unsigned integer value of dest-byte is less than
        /// the unsigned integer value of src-byte; otherwise, the carry is cleared" (page 2-35).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Cjne(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            int low = opcode & 0x0F;
            byte destination;
            byte source;
            if (low == 4)
            {
                destination = s.ACC;
                source = cpu.FetchCodeByte();
            }
            else if (low == 5)
            {
                destination = s.ACC;
                source = cpu.ReadDirect(cpu.FetchCodeByte());
            }
            else if (low < 8)
            {
                destination = cpu.ReadIndirect(cpu.R(opcode & 1));
                source = cpu.FetchCodeByte();
            }
            else
            {
                destination = cpu.R(opcode & 7);
                source = cpu.FetchCodeByte();
            }
            byte offset = cpu.FetchCodeByte();
            SetFlag(ref s, Mcs51Sfr.PswCY, destination < source);
            if (destination != source) JumpRelative(ref s, offset);
        }

        /// <summary>
        /// DJNZ Rn,rel (D8h-DFh): decrement, jump if not zero. No flags (page 2-43).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void DjnzRegister(Mcs51Cpu cpu, byte opcode)
        {
            byte offset = cpu.FetchCodeByte();
            ref byte r = ref cpu.R(opcode & 7);
            r--;
            if (r != 0) JumpRelative(ref cpu.S, offset);
        }

        /// <summary>
        /// DJNZ direct,rel (D5h). Read-modify-write: a port is read from its latch (page 3-9).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void DjnzDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte address = cpu.FetchCodeByte();
            byte offset = cpu.FetchCodeByte();
            byte value = (byte)(cpu.ReadDirectLatch(address) - 1);
            cpu.WriteDirect(address, value);
            if (value != 0) JumpRelative(ref cpu.S, offset);
        }

        /// <summary>
        /// The target of AJMP and ACALL: "the high-order five bits of the PC (after incrementing
        /// the PC twice), opcode bits 7-5, and the second byte of the instruction" (page 2-32).
        /// </summary>
        /// <param name="pcAfter">
        /// The PC after the instruction.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        /// <param name="low">
        /// The operand byte.
        /// </param>
        /// <returns>
        /// The target address.
        /// </returns>
        private static ushort AbsoluteTarget(ushort pcAfter, byte opcode, byte low)
        {
            return (ushort)((pcAfter & 0xF800) | ((opcode & 0xE0) << 3) | low);
        }
    }
}
