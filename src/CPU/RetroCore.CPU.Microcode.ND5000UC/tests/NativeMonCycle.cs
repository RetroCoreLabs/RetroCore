//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.ND500.Servicer;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The MON-call stop/restart cycle as the REAL microcode runs it, for every fixture that drives
    /// a program through <c>Nd5000CpuProcessBridge</c> (ND5000UC rung 10, 2026-09-09).
    /// <para>
    /// Contract: the bridge writes only the MOCALL stop RECORD; the CPU never parks. The microcode
    /// continues at LOCK_QUE -> CALL_END9 -> MSG_END0 (N5STA := 3) -> GIVEINT (ring + doorbell) ->
    /// CNTXTSAVE -> UNLOCK_QUE -> IDLE. SINTRAN's answer is a 3MONCO message (MICFU 24B) with
    /// KFLIP, NUMPA as a write-back mask, FUNCV and the returned values in the value array at
    /// 0o100, activated by ringing X5ACT; the IDLE poll claims it and MSG_CONMC delivers FUNCV ->
    /// X1, KFLIP -> K, the masked values to the addresses recorded at 0o40, then EXECUTEs at P = L.
    /// Reference: ND5000-ND100-MESSAGE-PROCESSING-REFERENCE-2026-08-23.md §3.6, §5.1-5.4.
    /// </para>
    /// </summary>
    internal static class NativeMonCycle
    {
        /// <summary>IDLE (024670) .. the last word of the poll loop, as MailboxOracleRunner uses it.</summary>
        public const int IdleLow = 0x29B8;
        public const int IdleHigh = 0x29D3;

        /// <summary>
        /// Ticks until the microcode has answered the process's stop (N5STA at <paramref name="message"/>
        /// reads ANSWER = 3), asserting on every tick that the CPU did NOT park. Returns false when the
        /// tick budget ran out first.
        /// </summary>
        public static bool TickUntilStopAnswered(CpuND5000UC cpu, ArrayMicroMemory mem, uint message, ref int ticks, int maxTicks)
        {
            uint staAddr = message + (uint)(N5MessageOffsets.N5STA * 2);
            while (ticks < maxTicks)
            {
                if ((mem.Read(staAddr, 2) & 0x1FFF) == 3) return true;
                cpu.Tick();
                ticks++;
                Assert.That(cpu.State.Stopped, Is.EqualTo(0),
                    $"the CPU must never park on a MON call (tick {ticks}, Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)})");
            }
            return (mem.Read(staAddr, 2) & 0x1FFF) == 3;
        }

        /// <summary>Ticks until the microcode is back in its IDLE poll. Returns false on budget.</summary>
        public static bool TickUntilIdle(CpuND5000UC cpu, ref int ticks, int maxTicks)
        {
            while (ticks < maxTicks && !(cpu.State.Mpc >= IdleLow && cpu.State.Mpc <= IdleHigh))
            {
                cpu.Tick();
                ticks++;
            }
            return cpu.State.Mpc >= IdleLow && cpu.State.Mpc <= IdleHigh;
        }

        /// <summary>
        /// Posts SINTRAN's restart into the process's message exactly as MONICO/MCCO write it
        /// (reference §5.1): KFLIP (the STOPR slot) := <paramref name="kFlag"/>, NUMPA := the
        /// write-back <paramref name="mask"/> (bit k = parameter k+1), FUNCV (the MCNO/MSWMC slots)
        /// := <paramref name="funcv"/>, each masked parameter's returned value into 5APn/5DPn at
        /// 0o100 + 2n, MICFU := 3MONCO, N5STA := MSGN500, then rings X5ACT (0 = work pending; the
        /// IDLE poll re-arms it to 1 when it claims).
        /// </summary>
        public static void PostMonitorCallRestart(ArrayMicroMemory mem, uint message, uint extBlock,
            uint funcv, bool kFlag, uint mask, uint[] values)
        {
            mem.Write(message + (uint)(N5MessageOffsets.STOPR * 2), 2, kFlag ? 1u : 0u);
            mem.Write(message + (uint)(N5MessageOffsets.NUMPA * 2), 2, mask & 0xFFFF);
            mem.Write(message + (uint)(N5MessageOffsets.MCNO * 2), 2, funcv >> 16);
            mem.Write(message + (uint)(N5MessageOffsets.MSWMC * 2), 2, funcv & 0xFFFF);
            for (int k = 0; k < 16; k++)
            {
                if ((mask & (1u << k)) == 0) continue;
                uint v = values != null && k < values.Length ? values[k] : 0;
                mem.Write(message + 0x80u + 4u * (uint)k, 4, v);
            }
            mem.Write(message + (uint)(N5MessageOffsets.MICFU * 2), 2, (ushort)N5MicroFunction.MonitorCallContinue);
            mem.Write(message + (uint)(N5MessageOffsets.N5STA * 2), 2, 1);
            mem.Write(extBlock + 0x0A, 2, 0);
        }
    }
}
