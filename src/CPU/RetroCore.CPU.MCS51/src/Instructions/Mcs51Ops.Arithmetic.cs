//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// Arithmetic: ADD, ADDC, SUBB, INC, DEC, MUL, DIV, DA (pages 2-29 to 2-45, 2-60, 2-70).
    /// </summary>
    internal static partial class Mcs51Ops
    {
        /// <summary>
        /// ADD A,src (24h-2Fh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Add(Mcs51Cpu cpu, byte opcode)
        {
            byte value = AccumulatorSource(cpu, opcode);
            AddToAccumulator(ref cpu.S, value, 0);
        }

        /// <summary>
        /// ADDC A,src (34h-3Fh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Addc(Mcs51Cpu cpu, byte opcode)
        {
            byte value = AccumulatorSource(cpu, opcode);
            ref CpuStateMcs51 s = ref cpu.S;
            AddToAccumulator(ref s, value, Carry(ref s));
        }

        /// <summary>
        /// SUBB A,src (94h-9Fh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Subb(Mcs51Cpu cpu, byte opcode)
        {
            byte value = AccumulatorSource(cpu, opcode);
            SubtractFromAccumulator(ref cpu.S, value);
        }

        /// <summary>
        /// INC A (04h). No flags.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void IncA(Mcs51Cpu cpu, byte opcode)
        {
            cpu.S.ACC++;
        }

        /// <summary>
        /// INC direct (05h). Read-modify-write: a port is read from its latch (page 3-9).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void IncDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte address = cpu.FetchCodeByte();
            cpu.WriteDirect(address, (byte)(cpu.ReadDirectLatch(address) + 1));
        }

        /// <summary>
        /// INC @Ri (06h, 07h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void IncIndirect(Mcs51Cpu cpu, byte opcode)
        {
            byte address = cpu.R(opcode & 1);
            cpu.WriteIndirect(address, (byte)(cpu.ReadIndirect(address) + 1));
        }

        /// <summary>
        /// INC Rn (08h-0Fh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void IncRegister(Mcs51Cpu cpu, byte opcode)
        {
            cpu.R(opcode & 7)++;
        }

        /// <summary>
        /// DEC A (14h). No flags.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void DecA(Mcs51Cpu cpu, byte opcode)
        {
            cpu.S.ACC--;
        }

        /// <summary>
        /// DEC direct (15h). Read-modify-write: a port is read from its latch.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void DecDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte address = cpu.FetchCodeByte();
            cpu.WriteDirect(address, (byte)(cpu.ReadDirectLatch(address) - 1));
        }

        /// <summary>
        /// DEC @Ri (16h, 17h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void DecIndirect(Mcs51Cpu cpu, byte opcode)
        {
            byte address = cpu.R(opcode & 1);
            cpu.WriteIndirect(address, (byte)(cpu.ReadIndirect(address) - 1));
        }

        /// <summary>
        /// DEC Rn (18h-1Fh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void DecRegister(Mcs51Cpu cpu, byte opcode)
        {
            cpu.R(opcode & 7)--;
        }

        /// <summary>
        /// INC DPTR (A3h): a 16-bit increment, FFFFh rolls to 0000h. No flags (page 2-45).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void IncDptr(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            s.DPL++;
            if (s.DPL == 0) s.DPH++;
        }

        /// <summary>
        /// MUL AB (A4h): "the low-order byte of the sixteen-bit product is left in the Accumulator, and
        /// the high-order byte in B. If the product is greater than 255 (0FFH) the overflow flag
        /// is set; otherwise it is cleared. The carry flag is always cleared" (page 2-60).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void Mul(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            int product = s.ACC * s.B;
            s.ACC = (byte)product;
            s.B = (byte)(product >> 8);
            int psw = s.PSW & ~(Mcs51Sfr.PswCY | Mcs51Sfr.PswOV);
            if (product > 0xFF) psw |= Mcs51Sfr.PswOV;
            s.PSW = (byte)psw;
        }

        /// <summary>
        /// DIV AB (84h): A gets the quotient and B the remainder; CY and OV are cleared (page 2-42).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        /// <exception cref="Mcs51NotModeledException">
        /// When B is 0: "the values returned in the Accumulator and B-register will be undefined"
        /// (page 2-42). The hardware returns some value; which one is not known.
        /// </exception>
        internal static void Div(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            if (s.B == 0) throw cpu.NotModeled("DIV AB with B = 0 (A and B undefined per the manual, page 2-42)");
            int a = s.ACC;
            int b = s.B;
            s.ACC = (byte)(a / b);
            s.B = (byte)(a % b);
            s.PSW = (byte)(s.PSW & ~(Mcs51Sfr.PswCY | Mcs51Sfr.PswOV));
        }

        /// <summary>
        /// DA A (D4h), the algorithm of pages 2-39 and 2-40: add 6 if the low nibble is above 9
        /// or AC is set; then add 60h if CY is now set or the high nibble is above 9. Each add
        /// can set CY but never clears it. OV and AC are not changed.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void DecimalAdjust(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            int a = s.ACC;
            int psw = s.PSW;
            if ((a & 0x0F) > 9 || (psw & Mcs51Sfr.PswAC) != 0)
            {
                a += 0x06;
                if (a > 0xFF) psw |= Mcs51Sfr.PswCY;
                a &= 0xFF;
            }
            if ((psw & Mcs51Sfr.PswCY) != 0 || (a >> 4) > 9)
            {
                a += 0x60;
                if (a > 0xFF) psw |= Mcs51Sfr.PswCY;
                a &= 0xFF;
            }
            s.ACC = (byte)a;
            s.PSW = (byte)psw;
        }
    }
}
