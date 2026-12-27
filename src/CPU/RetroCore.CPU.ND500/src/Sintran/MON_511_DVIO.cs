//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public partial class SintranEmulation
    {
        // Argument indices - see the mapping table in the DVIO doc comment below.
        private const int DvioArgDevice = 0;
        private const int DvioArgOutCount = 1;
        private const int DvioArgOutBuffer = 2;
        private const int DvioArgInBuffer = 3;
        private const int DvioArgMaxBytes = 14;
        private const int DvioArgRetCount = 15;
        private const int DvioMinArgs = 16;

        /// <summary>
        /// DVIO - DeviceInputOutput
        /// Code 511B (octal) = 329 decimal
        ///
        /// The FUSED terminal output+input call: it writes a prompt to a device and then reads a
        /// line back from it. The carve names its input phase XNINSTR, which is literally MON 503B
        /// DVINST's body - so 511B == 504B DVOUTS followed by 503B DVINST on the same device.
        /// This handler therefore DELEGATES to <see cref="DVOUTS"/> and <see cref="DVINST"/>
        /// rather than duplicating them.
        /// </summary>
        /// <remarks>
        /// <para><b>ARGUMENT MAPPING - ESTABLISHED FROM EVIDENCE (2026-07-16), NOT GUESSED</b></para>
        /// <para>
        /// The ND LINKER (/mnt/d/ND/500/nd-linker/linker-b01.dom.asm) has exactly ONE call site for
        /// each of 503B/504B/511B, and each is a bare pass-through thunk:
        /// </para>
        /// <code>
        ///   B004AC8A: ents $0x4C
        ///   B004AC90: call $0xF8000143,$0xE ,b.0x14,b.0x18,b.0x1C,@b.0x20,b.0x24..b.0x48   ; 503B
        ///   B004ACA7: ents $0x20
        ///   B004ACAD: call $0xF8000144,$0x3 ,b.0x14,b.0x18,@b.0x1C                         ; 504B
        ///   B004ACB9: ents $0x54
        ///   B004ACBF: call $0xF8000149,$0x10,b.0x14,b.0x18,@b.0x1C,@b.0x20,b.0x24..b.0x50  ; 511B
        /// </code>
        /// <para>
        /// Nothing runs between `ents` and the `call`, so the thunk's b.0x14.. slots ARE its
        /// incoming arguments. Each thunk has ONE caller, which calls it with ZERO CALLG args
        /// after building the block at the top of its own frame.
        /// </para>
        /// <para>Three independent confirmations that this mapping is real:</para>
        /// <list type="number">
        /// <item><description>511B args 0..2 are built by an instruction sequence BYTE-IDENTICAL to
        /// the 504B DVOUTS caller's, and all three callers take arg0 from the same b.0x58. So args
        /// 0..2 ARE DVOUTS' (DeviceNo, NoOfBytes, @Buffer).</description></item>
        /// <item><description>arg4 is written `w move $0x7,b.0x100`; the live probe observed
        /// arg[4] == 7.</description></item>
        /// <item><description>args 10..13 are read from the table at 0xB0052F04, whose bytes in the
        /// loaded image are FF FF FF FF | 00 00 00 00 | 00 00 00 00 | 00 00 00 03; the live probe
        /// observed arg[10..13] == -1, 0, 0, 3.</description></item>
        /// </list>
        /// <para>
        /// The arithmetic 3 + (14 - 1 shared DeviceNo) = 16 predicted the COUNT but not the ORDER:
        /// DVINST's MaxNo and returned-count are relocated to the END (14, 15) so that indices 1..2
        /// can carry the output phase. A mapping built on that arithmetic would have put MaxNo at
        /// arg1 and clobbered the output byte count. This is why it was not guessed.
        /// </para>
        /// <code>
        ///   arg[ 0]  DeviceNo            (1 = own terminal)          } output phase
        ///   arg[ 1]  NoOfBytes to write                              } == 504B DVOUTS
        ///   arg[ 2]  @output buffer (the prompt)                     }
        ///   arg[ 3]  @input buffer                                   } input phase
        ///   arg[ 4]  BreakStrat          (observed 7)                } == 503B DVINST
        ///   arg[ 5]  EchoStrat           (observed -1)               }    args 3..13,
        ///   arg[ 6..9]   break/echo table words or string field      }    same indices
        ///   arg[10..13]  table words from 0xB0052F04 {-1,0,0,3}      }
        ///   arg[14]  MaxNo to read       (observed 12)
        ///   arg[15]  @returned byte count   *** OUT PARAMETER ***
        /// </code>
        /// <para>
        /// arg[15] is written by NOBODY before the call and read immediately after it - exactly the
        /// shape of the MON 412B FSCNT bug. It MUST be written or the caller keeps a stale count.
        /// </para>
        /// <para>
        /// STILL UNPROVEN (do not state as fact): the precise semantics of args 6..9. The caller
        /// fills them via an `h smove` from a [len][ptr] descriptor, so they are NOT plainly a
        /// 128-bit break table in the linker's usage. This handler does not need to resolve that:
        /// it passes indices 4..13 through to the SAME DVINST core, which is what the linker's own
        /// DVINST call site does with the identical values from the identical frame slots.
        /// </para>
        /// <para>Ported from nd500x ndmonlib mon_511B_DVIO.c.</para>
        /// </remarks>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result; may be Pending when input is not yet available.</returns>
        internal MonitorCallResult DVIO(uint argCount, uint[] argAddresses)
        {
            if (argCount < DvioMinArgs || argAddresses == null || argAddresses.Length < DvioMinArgs)
            {
                Logger.Log($"MON 511B [DVIO / DeviceInputOutput]: Missing parameters (need {DvioMinArgs}, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            uint deviceNo = ReadMemory32(argAddresses[DvioArgDevice]);
            uint outBytes = ReadMemory32(argAddresses[DvioArgOutCount]);
            uint maxBytes = ReadMemory32(argAddresses[DvioArgMaxBytes]);

            Logger.Log($"MON 511B [DVIO]: IN: DeviceNo={deviceNo} ({System.Convert.ToString(deviceNo, 8)}o), OutBytes={outBytes}, OutBuf=0x{argAddresses[DvioArgOutBuffer]:X8}, MaxNo={maxBytes}, InBuf=0x{argAddresses[DvioArgInBuffer]:X8}", Logger.LogLevel.Debug);

            // ---- Output phase: write the prompt (504B DVOUTS core) --------------------
            // DVOUTS' own argument order is (DeviceNo, NoOfBytes, @Buffer) = DVIO args 0,1,2.
            uint[] outArgs = new uint[3];
            outArgs[0] = argAddresses[DvioArgDevice];
            outArgs[1] = argAddresses[DvioArgOutCount];
            outArgs[2] = argAddresses[DvioArgOutBuffer];

            MonitorCallResult outResult = DVOUTS(3, outArgs);
            if (!outResult.Success)
            {
                Logger.Log($"MON 511B [DVIO]: output phase failed", Logger.LogLevel.Warning);
                return outResult;   // error code already in I1 / K flag already set by DVOUTS
            }

            // ---- Input phase: read the reply (503B DVINST core) -----------------------
            // DVINST expects (DevNo, MaxNo, @NoOfBytesRet, @Buff, BreakStrat, EchoStrat,
            // BreakT1..T4, EchoT1..T4). DVIO carries the same strategy/table values at the SAME
            // indices 4..13; only DevNo/MaxNo/retcount/buffer move, so remap those four and pass
            // 4..13 through untouched.
            uint[] inArgs = new uint[14];
            inArgs[0] = argAddresses[DvioArgDevice];
            inArgs[1] = argAddresses[DvioArgMaxBytes];
            inArgs[2] = argAddresses[DvioArgRetCount];
            inArgs[3] = argAddresses[DvioArgInBuffer];
            for (int i = 4; i < 14; i++)
            {
                inArgs[i] = argAddresses[i];
            }

            MonitorCallResult inResult = DVINST(14, inArgs);
            if (inResult.Pending)
            {
                // Not committed - the CPU rewinds to the CALLG and re-dispatches on resume. The
                // prompt is re-written on that retry, which is correct: SINTRAN's DVIO re-prompts
                // when the line is not yet available.
                Logger.Log($"MON 511B [DVIO]: no input on device {deviceNo} - suspend and retry", Logger.LogLevel.Debug);
                return inResult;
            }
            if (!inResult.Success)
            {
                Logger.Log($"MON 511B [DVIO]: input phase failed", Logger.LogLevel.Warning);
                return inResult;
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
