//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.IBM3705
{
    /// <content>Loads and stores.</content>
    internal static partial class Ibm3705Handlers
    {
        /// <summary>Base address of IC and STC when B is 0 (page 4-4).</summary>
        private const uint DirectBytes = 0x0680;

        /// <summary>Base address of LH and STH when B is 0.</summary>
        private const uint DirectHalfwords = 0x0700;

        /// <summary>Base address of L and ST when B is 0.</summary>
        private const uint DirectFullwords = 0x0780;

        /// <summary>IC R(N),D(B): insert a byte; C for an even number of one bits (page 4-9).</summary>
        internal static void OpIC(Ibm3705Cpu cpu, uint op)
        {
            if (!cpu.TryLoadByte(Base(cpu, op, DirectBytes) + (op & 0x7F), out uint value)) return;
            SetByte(cpu, op, value);
            ParityLatches(cpu, value);
        }

        /// <summary>STC R(N),D(B): store a byte (page 4-13).</summary>
        internal static void OpSTC(Ibm3705Cpu cpu, uint op) =>
            cpu.StoreByte(Base(cpu, op, DirectBytes) + (op & 0x7F), GetByte(cpu, op));

        /// <summary>
        /// ICT R(N),B: insert the byte at B and count B up. The count comes first, so an inserted
        /// byte 1 of the same register stays (page 4-9). B=0 is register 0 itself.
        /// </summary>
        internal static void OpICT(Ibm3705Cpu cpu, uint op)
        {
            uint address = cpu.GetReg(Left(op));
            cpu.SetReg(Left(op), address + 1);
            if (cpu.TryLoadByte(address, out uint value)) SetByte(cpu, op, value);
        }

        /// <summary>STCT R(N),B: store the byte at B and count B up, the count first (page 4-13).</summary>
        internal static void OpSTCT(Ibm3705Cpu cpu, uint op)
        {
            uint address = cpu.GetReg(Left(op));
            cpu.SetReg(Left(op), address + 1);
            cpu.StoreByte(address, GetByte(cpu, op));
        }

        /// <summary>LH R,D(B): load bytes 0 and 1, byte X zero; also loads the CRC remainder (page 4-10).</summary>
        internal static void OpLH(Ibm3705Cpu cpu, uint op)
        {
            if (!cpu.TryLoadHalf(Base(cpu, op, DirectHalfwords) + (op & 0x7E), out uint value)) return;
            cpu.LoadCrcRemainder(value);
            LogicalWide(cpu, op, value);
        }

        /// <summary>STH R,D(B): store bytes 0 and 1; R=0 stores zeros (page 4-12).</summary>
        internal static void OpSTH(Ibm3705Cpu cpu, uint op) =>
            cpu.StoreHalf(Base(cpu, op, DirectHalfwords) + (op & 0x7E), StoreValue(cpu, op));

        /// <summary>
        /// L R,D(B): load the low-order 18 or 20 bits of a fullword; without Extended Addressing its
        /// low-order halfword (page 4-10). Figure 4-1's third cycle is the second halfword.
        /// </summary>
        internal static void OpL(Ibm3705Cpu cpu, uint op)
        {
            uint address = Base(cpu, op, DirectFullwords) + (op & 0x7C);
            uint high = 0;
            if (cpu.Extended && !cpu.TryLoadHalf(address, out high)) return;
            if (!cpu.TryLoadHalf(address + 2, out uint low)) return;
            LogicalWide(cpu, op, ((high << 16) | low) & cpu.Mask);
        }

        /// <summary>
        /// ST R,D(B): store into the low-order bits of a fullword, the high-order bits stay; R=0
        /// stores zeros, except that the store at X'0010' that enters level 1 stores register 0
        /// itself (page 4-12, notes 3 to 5).
        /// </summary>
        internal static void OpST(Ibm3705Cpu cpu, uint op)
        {
            uint address = Base(cpu, op, DirectFullwords) + (op & 0x7C);
            uint value = StoreValue(cpu, op);
            if (cpu.Extended) cpu.StoreHalfUnderMask(address, value >> 16, cpu.Mask >> 16);
            cpu.StoreHalf(address + 2, value);
        }

        private static uint StoreValue(Ibm3705Cpu cpu, uint op)
        {
            uint register = Wide(op);
            return register != 0 || cpu.StoresRegisterZero ? cpu.GetReg(register) : 0;
        }
    }
}
