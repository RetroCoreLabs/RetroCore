//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.IBM3705
{
    /// <content>Branches, EXIT, IN and OUT.</content>
    internal static partial class Ibm3705Handlers
    {
        /// <summary>B T: branch (page 4-5).</summary>
        internal static void OpB(Ibm3705Cpu cpu, uint op) => cpu.SetReg(0, Displace(cpu.GetReg(0), (op >> 1) & 0x3FF, op));

        /// <summary>BCL T: branch when C is on (page 4-5).</summary>
        internal static void OpBCL(Ibm3705Cpu cpu, uint op)
        {
            if ((cpu.Registers.FLAGS & Ibm3705State.ConditionC) != 0) OpB(cpu, op);
        }

        /// <summary>BZL T: branch when Z is on (page 4-5).</summary>
        internal static void OpBZL(Ibm3705Cpu cpu, uint op)
        {
            if ((cpu.Registers.FLAGS & Ibm3705State.ConditionZ) != 0) OpB(cpu, op);
        }

        /// <summary>BB R(N,M),T: branch when a bit is one (page 4-6).</summary>
        internal static void OpBB(Ibm3705Cpu cpu, uint op)
        {
            if (((GetByte(cpu, op) << (int)BitOf(op)) & 0x80) != 0) ShortBranch(cpu, op);
        }

        /// <summary>
        /// BCT R(N),T: count down, branch while not zero; N=0 byte 0, N=1 bytes 0 and 1 (page 4-6).
        /// A count of zero is 256 or 65,536.
        /// </summary>
        internal static void OpBCT(Ibm3705Cpu cpu, uint op)
        {
            uint register = Odd(op);
            uint old = cpu.GetReg(register);
            uint mask = ByteOne(op) ? 0xFFFFu : 0xFF00u;
            uint count = (old - (ByteOne(op) ? 1u : 0x100u)) & mask;
            cpu.SetReg(register, (old & ~mask) | count);
            if (count != 0) ShortBranch(cpu, op);
        }

        /// <summary>BAL R,A: link and branch; no link in register 0 (page 4-6).</summary>
        internal static void OpBAL(Ibm3705Cpu cpu, uint op)
        {
            if (!cpu.TryFetchSecond(out uint second)) return;
            if (Wide(op) != 0) cpu.SetReg(Wide(op), cpu.GetReg(0));
            cpu.SetReg(0, ((op & 0xF) << 16) | second);
        }

        /// <summary>BALR R1,R2: the branch address is read before the link is stored; R1=0 no link, R2=0 no branch (page 4-7).</summary>
        internal static void OpBALR(Ibm3705Cpu cpu, uint op)
        {
            uint target = cpu.GetReg(Left(op));
            if (Wide(op) != 0) cpu.SetReg(Wide(op), cpu.GetReg(0));
            cpu.SetReg(0, target);
        }

        /// <summary>LA R,A: load an address; register 0 is a branch; the latches stay (page 4-11).</summary>
        internal static void OpLA(Ibm3705Cpu cpu, uint op)
        {
            if (cpu.TryFetchSecond(out uint second)) cpu.SetReg(Wide(op), ((op & 0xF) << 16) | second);
        }

        /// <summary>IN R,E (page 4-17).</summary>
        internal static void OpIN(Ibm3705Cpu cpu, uint op) => cpu.Input(Wide(op), External(op));

        /// <summary>OUT R,E (page 4-18).</summary>
        internal static void OpOUT(Ibm3705Cpu cpu, uint op) => cpu.Output(Wide(op), External(op));

        /// <summary>EXIT (page 4-17).</summary>
        internal static void OpEXIT(Ibm3705Cpu cpu, uint op) => cpu.Exit();

        /// <summary>The E field: bits 1-3 and 8-11.</summary>
        private static uint External(uint op) => ((op >> 8) & 0x70) | ((op >> 4) & 0xF);

        private static void ShortBranch(Ibm3705Cpu cpu, uint op) => cpu.SetReg(0, Displace(cpu.GetReg(0), (op >> 1) & 0x3F, op));
    }
}
