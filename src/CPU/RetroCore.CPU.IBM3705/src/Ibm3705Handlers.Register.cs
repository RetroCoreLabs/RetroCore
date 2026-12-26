//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.IBM3705
{
    /// <content>Immediate and register-to-register instructions.</content>
    internal static partial class Ibm3705Handlers
    {
        /// <summary>LRI R(N),I: load (page 4-11).</summary>
        internal static void OpLRI(Ibm3705Cpu cpu, uint op) => LogicalByte(cpu, op, op & 0xFF);

        /// <summary>ARI R(N),I: add (page 4-8).</summary>
        internal static void OpARI(Ibm3705Cpu cpu, uint op) => AddByte(cpu, op, op & 0xFF);

        /// <summary>SRI R(N),I: subtract (page 4-9).</summary>
        internal static void OpSRI(Ibm3705Cpu cpu, uint op) => SubtractByte(cpu, op, op & 0xFF);

        /// <summary>CRI R(N),I: compare (page 4-14).</summary>
        internal static void OpCRI(Ibm3705Cpu cpu, uint op) => Compare(cpu, GetByte(cpu, op), op & 0xFF);

        /// <summary>XRI R(N),I: exclusive OR (page 4-16).</summary>
        internal static void OpXRI(Ibm3705Cpu cpu, uint op) => LogicalByte(cpu, op, GetByte(cpu, op) ^ (op & 0xFF));

        /// <summary>ORI R(N),I: OR (page 4-16).</summary>
        internal static void OpORI(Ibm3705Cpu cpu, uint op) => LogicalByte(cpu, op, GetByte(cpu, op) | (op & 0xFF));

        /// <summary>NRI R(N),I: AND (page 4-15).</summary>
        internal static void OpNRI(Ibm3705Cpu cpu, uint op) => LogicalByte(cpu, op, GetByte(cpu, op) & op & 0xFF);

        /// <summary>TRM R(N),I: test under mask; the register stays (page 4-17).</summary>
        internal static void OpTRM(Ibm3705Cpu cpu, uint op) => NotZero(cpu, GetByte(cpu, op) & op & 0xFF);

        /// <summary>ACR R1(N1),R2(N2): add (page 4-7).</summary>
        internal static void OpACR(Ibm3705Cpu cpu, uint op) => AddByte(cpu, op, GetByte2(cpu, op));

        /// <summary>SCR R1(N1),R2(N2): subtract (page 4-8).</summary>
        internal static void OpSCR(Ibm3705Cpu cpu, uint op) => SubtractByte(cpu, op, GetByte2(cpu, op));

        /// <summary>CCR R1(N1),R2(N2): compare (page 4-13).</summary>
        internal static void OpCCR(Ibm3705Cpu cpu, uint op) => Compare(cpu, GetByte(cpu, op), GetByte2(cpu, op));

        /// <summary>XCR R1(N1),R2(N2): exclusive OR (page 4-16).</summary>
        internal static void OpXCR(Ibm3705Cpu cpu, uint op) => LogicalByte(cpu, op, GetByte(cpu, op) ^ GetByte2(cpu, op));

        /// <summary>OCR R1(N1),R2(N2): OR (page 4-15).</summary>
        internal static void OpOCR(Ibm3705Cpu cpu, uint op) => LogicalByte(cpu, op, GetByte(cpu, op) | GetByte2(cpu, op));

        /// <summary>NCR R1(N1),R2(N2): AND (page 4-14).</summary>
        internal static void OpNCR(Ibm3705Cpu cpu, uint op) => LogicalByte(cpu, op, GetByte(cpu, op) & GetByte2(cpu, op));

        /// <summary>LCR R1(N1),R2(N2): load; C for an even number of one bits (page 4-11).</summary>
        internal static void OpLCR(Ibm3705Cpu cpu, uint op)
        {
            uint value = GetByte2(cpu, op);
            SetByte(cpu, op, value);
            ParityLatches(cpu, value);
        }

        /// <summary>LCOR R1(N1),R2(N2): load shifted right one; C is the bit shifted out (page 4-12).</summary>
        internal static void OpLCOR(Ibm3705Cpu cpu, uint op)
        {
            uint value = GetByte2(cpu, op);
            SetByte(cpu, op, value >> 1);
            cpu.SetCz((value & 1) != 0, (value >> 1) == 0);
        }

        /// <summary>LHR R1,R2: load bytes 0 and 1 (page 4-11).</summary>
        internal static void OpLHR(Ibm3705Cpu cpu, uint op) => LogicalHalf(cpu, op, Second(cpu, op));

        /// <summary>XHR R1,R2: exclusive OR of bytes 0 and 1 (page 4-16).</summary>
        internal static void OpXHR(Ibm3705Cpu cpu, uint op) => LogicalHalf(cpu, op, First(cpu, op) ^ Second(cpu, op));

        /// <summary>OHR R1,R2: OR of bytes 0 and 1 (page 4-15).</summary>
        internal static void OpOHR(Ibm3705Cpu cpu, uint op) => LogicalHalf(cpu, op, First(cpu, op) | Second(cpu, op));

        /// <summary>NHR R1,R2: AND of bytes 0 and 1 (page 4-14).</summary>
        internal static void OpNHR(Ibm3705Cpu cpu, uint op) => LogicalHalf(cpu, op, First(cpu, op) & Second(cpu, op));

        /// <summary>CHR R1,R2: compare bytes 0 and 1 (page 4-13).</summary>
        internal static void OpCHR(Ibm3705Cpu cpu, uint op) => Compare(cpu, First(cpu, op), Second(cpu, op));

        /// <summary>LR R1,R2: load (page 4-10).</summary>
        internal static void OpLR(Ibm3705Cpu cpu, uint op) => LogicalWide(cpu, op, cpu.GetReg(Left(op)));

        /// <summary>XR R1,R2: exclusive OR (page 4-16).</summary>
        internal static void OpXR(Ibm3705Cpu cpu, uint op) => LogicalWide(cpu, op, cpu.GetReg(Wide(op)) ^ cpu.GetReg(Left(op)));

        /// <summary>OR R1,R2: OR (page 4-15).</summary>
        internal static void OpOR(Ibm3705Cpu cpu, uint op) => LogicalWide(cpu, op, cpu.GetReg(Wide(op)) | cpu.GetReg(Left(op)));

        /// <summary>NR R1,R2: AND (page 4-14).</summary>
        internal static void OpNR(Ibm3705Cpu cpu, uint op) => LogicalWide(cpu, op, cpu.GetReg(Wide(op)) & cpu.GetReg(Left(op)));

        /// <summary>CR R1,R2: compare (page 4-13).</summary>
        internal static void OpCR(Ibm3705Cpu cpu, uint op) => Compare(cpu, cpu.GetReg(Wide(op)), cpu.GetReg(Left(op)));

        /// <summary>AHR R1,R2: add bytes 0 and 1; C is the carry out of byte 0 (page 4-7).</summary>
        internal static void OpAHR(Ibm3705Cpu cpu, uint op)
        {
            uint sum = First(cpu, op) + Second(cpu, op);
            SetHalf(cpu, op, sum, sum > 0xFFFF, (sum & 0xFFFF) == 0);
        }

        /// <summary>SHR R1,R2: subtract bytes 0 and 1; C when less than zero (page 4-8).</summary>
        internal static void OpSHR(Ibm3705Cpu cpu, uint op)
        {
            uint first = First(cpu, op);
            uint second = Second(cpu, op);
            SetHalf(cpu, op, first - second, first < second, first == second);
        }

        /// <summary>LHOR R1,R2: load bytes 0 and 1 shifted right one; C is the bit shifted out (page 4-12).</summary>
        internal static void OpLHOR(Ibm3705Cpu cpu, uint op)
        {
            uint value = Second(cpu, op);
            SetHalf(cpu, op, value >> 1, (value & 1) != 0, (value >> 1) == 0);
        }

        /// <summary>AR R1,R2: add; C is the carry out of the register (page 4-7).</summary>
        internal static void OpAR(Ibm3705Cpu cpu, uint op)
        {
            uint sum = cpu.GetReg(Wide(op)) + cpu.GetReg(Left(op));
            SetWide(cpu, op, sum, sum > cpu.Mask, (sum & cpu.Mask) == 0);
        }

        /// <summary>SR R1,R2: subtract; C when less than zero (page 4-8).</summary>
        internal static void OpSR(Ibm3705Cpu cpu, uint op)
        {
            uint first = cpu.GetReg(Wide(op));
            uint second = cpu.GetReg(Left(op));
            SetWide(cpu, op, first - second, first < second, first == second);
        }

        /// <summary>LOR R1,R2: load shifted right one; C is the bit shifted out (page 4-12).</summary>
        internal static void OpLOR(Ibm3705Cpu cpu, uint op)
        {
            uint value = cpu.GetReg(Left(op));
            SetWide(cpu, op, value >> 1, (value & 1) != 0, (value >> 1) == 0);
        }

        /// <summary>Bytes 0 and 1 of R1.</summary>
        private static uint First(Ibm3705Cpu cpu, uint op) => cpu.GetReg(Wide(op)) & 0xFFFF;

        /// <summary>Bytes 0 and 1 of R2.</summary>
        private static uint Second(Ibm3705Cpu cpu, uint op) => cpu.GetReg(Left(op)) & 0xFFFF;

        /// <summary>Logical compare: C when the first is less, Z when equal.</summary>
        private static void Compare(Ibm3705Cpu cpu, uint first, uint second) => cpu.SetCz(first < second, first == second);
    }
}
