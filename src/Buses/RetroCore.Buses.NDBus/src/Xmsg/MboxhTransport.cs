//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: MboxhTransport.cs
// PURPOSE: IXmsgTransport over the card-DRAM MBOXH activation queue.
//
// The on-card XMSG client cannot issue MON 200 (it is a 68K), so it asks the
// ND-100 SINTRAN kernel (PDRIV/DOIT) to execute each XMSG call by linking an
// activation element onto the MBOXH queue and ringing SCIP. The kernel runs the
// call, writes its reply back into card DRAM, sets the element's done-bit and
// rings the doorbell; the card reaps the element and reads the reply.
//
// This transport reproduces the CARD side of that handshake, one call at a time
// (the ND500 bring-up uses a single reused element + slot). See the transport
// spec ENNS0-MBOXH-XMSG-BRINGUP.md for the element/param layout.
//
// NOTE - hypothesis status after reading the kernel driver MP-P2-PIOC-DRIV.NPL (2026-08-09):
//   (H1) VALIDATED: PDRIV's PISAC ("UPDATE XMSG PARAMETER BOX", @100636) writes the reply
//        registers back into the param block BEFORE setting NXFNC bit1 done (@100637-100642),
//        so reading the block on the done-bit is safe. NXFNC bit3 = "working" (set at pickup,
//        @100723); the kernel never writes the MBOXH head - unlinking is the card's reaper.
//   (H2) still OPEN: the NXXTB "established" handle value after the virgin element. Note the
//        kernel ZEROES NXXTB on an XMSG crash (XEIXT/XENRU, @100630-100634) - a restart after
//        that needs a fresh virgin element, which Reset() provides.
// ============================================================================

using System;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Xmsg
{
    /// <summary>Minimal card-DRAM access the MBOXH transport needs. A board (e.g. NDBusEthernetIIHle)
    /// implements this over its own DRAM helpers, keeping the transport board-independent. All addresses
    /// are 0-based card-DRAM byte offsets; word/long access is big-endian (the 68K byte order).</summary>
    public interface IMboxhCardMemory
    {
        ushort ReadWord(uint addr);
        void WriteWord(uint addr, ushort value);
        uint ReadLong(uint addr);
        void WriteLong(uint addr, uint value);
        /// <summary>Ring the card->ND-100 doorbell (SCIP) so PDRIV comes and services the queue.</summary>
        void RaiseNdInterrupt();
    }

    public sealed class MboxhTransport : IXmsgTransport
    {
        // Element field byte offsets (from the element address). See the transport spec.
        private const uint NXMSG = 0;   // link to next element (0 = end)
        private const uint NXFNC = 4;   // status: bit1 set by ND-100 = done
        private const uint NXPAR = 6;   // byte-ptr to the 6-word param block
        private const uint NXXTB = 10;  // XT block: 0 = "virgin" (first request for this slot)
        private const uint NXLB = 12;   // local bank
        private const uint NXPNU = 14;  // process/slot number

        // Param block word offsets (at the NXPAR address): w0=func(T) w1=A w2=D w3=X w4/w5=uaddr.
        private const uint P_FUNC = 0, P_A = 2, P_D = 4, P_X = 6, P_UADDR = 8;

        private readonly IMboxhCardMemory _mem;
        private readonly uint _headAddr;   // MBOXH queue head cell (byte-ptr)
        private readonly uint _elemAddr;   // the single reused activation element
        private readonly uint _nxparAddr;  // the single reused param block
        private readonly ushort _slot;     // NXPNU
        private readonly ushort _nxxtbEstablished; // (H2) NXXTB after the virgin element
        private readonly int _waitTicks;   // per-call timeout guard (in Poll() calls)

        private bool _inFlight;   // a call has been posted and not yet completed by Poll()
        private int _ticksLeft;
        private bool _virginUsed; // first call after Reset() is virgin (NXXTB=0)

        /// <summary>NXLB - the local memory bank the NEXT posted element's user buffer lives in. The real
        /// card varies this per call (the *XM-ENNS0 registration reads/writes its message buffer in bank
        /// 0x0010, then drops to bank 0x0000 for the send/receive/release), and the ND-100 driver (PDRIV)
        /// inserts a kernel-side XFDBK whenever this bank changes between elements. Hardcoding it to 0 (the
        /// old bug) suppressed that second XFDBK and left the buffer reads in the wrong bank, so the ENNS0
        /// registration never took and START-NETWORK-SERVER stalled. The caller sets this from the captured
        /// per-step NXLB before each Post. See DOCS\ND_EthernetII_HLE_BURST2_FINDINGS_2026-07-30.md.</summary>
        public ushort CurrentBank { get; set; }

        public MboxhTransport(IMboxhCardMemory mem, uint headAddr, uint elemAddr, uint nxparAddr,
                              ushort slot, ushort nxxtbEstablished = 0x1003, int waitTicks = 200000)
        {
            _mem = mem;
            _headAddr = headAddr;
            _elemAddr = elemAddr;
            _nxparAddr = nxparAddr;
            _slot = slot;
            _nxxtbEstablished = nxxtbEstablished;
            _waitTicks = waitTicks;
        }

        /// <summary>Clear transport state (call when the card resets). The next call is virgin again.</summary>
        public void Reset()
        {
            _inFlight = false;
            _ticksLeft = 0;
            _virginUsed = false;
        }

        /// <summary>True while a call is in flight (single-element transport allows only one at a time).</summary>
        public bool Busy => _inFlight;

        public void Post(ushort funcWord, ushort a, ushort d, ushort x, uint uaddr)
        {
            if (_inFlight)
                throw new InvalidOperationException("MboxhTransport: a call is already in flight (single-element transport)");

            // EXACTLY-ONCE GUARD (NDIX 1988 cross-check, 2026-08-09): a previous call abandoned by the
            // timeout guard may STILL be in service - PDRIV marks the element NXFNC bit3 "working" when
            // it picks it up (MP-P2-PIOC-DRIV.NPL @100723) and only sets bit1 "done" AFTER the PISAC
            // reply write-back (@100637-100642). Reusing the element while bit3-without-bit1 stands
            // lets the kernel's late write-back clobber THIS call's param block and hand its reply to
            // the wrong caller - the exact "func-mismatch hangs the subdevice" failure NDIX documents,
            // and undetectable here because the reply's T slot returns ISTAT (no func echo). We cannot
            // block (the caller owns pacing), but we must never let it happen silently.
            ushort prevFnc = _mem.ReadWord(_elemAddr + NXFNC);
            if ((prevFnc & 0x0008) != 0 && (prevFnc & 0x0002) == 0)
                Logger.Log(
                    $"[MBOXH] EXACTLY-ONCE VIOLATION: reposting over an element still IN SERVICE (NXFNC=0x{prevFnc:X4}, working w/o done) - kernel write-back will race this call",
                    Logger.LogLevel.Error);

            // 6-word param block.
            _mem.WriteWord(_nxparAddr + P_FUNC, funcWord);
            _mem.WriteWord(_nxparAddr + P_A, a);
            _mem.WriteWord(_nxparAddr + P_D, d);
            _mem.WriteWord(_nxparAddr + P_X, x);
            _mem.WriteLong(_nxparAddr + P_UADDR, uaddr);

            // Activation element (single, reused). First call after Reset() is virgin (NXXTB=0), which
            // makes the kernel issue XFDBK+XFWDF before this element's own function.
            ushort nxxtb = _virginUsed ? _nxxtbEstablished : (ushort)0;
            _virginUsed = true;

            _mem.WriteLong(_elemAddr + NXMSG, 0);         // single element (no link)
            _mem.WriteWord(_elemAddr + NXFNC, 0);         // new (ND-100 sets bit1 when done)
            _mem.WriteLong(_elemAddr + NXPAR, _nxparAddr);
            _mem.WriteWord(_elemAddr + NXXTB, nxxtb);
            _mem.WriteWord(_elemAddr + NXLB, CurrentBank); // per-call bank (was hardcoded 0 - see CurrentBank)
            _mem.WriteWord(_elemAddr + NXPNU, _slot);

            // Link onto the queue head (LIFO) and ring SCIP so PDRIV services it.
            _mem.WriteLong(_headAddr, _elemAddr);
            _mem.RaiseNdInterrupt();

            _inFlight = true;
            TimedOut = false;
            _ticksLeft = _waitTicks;
        }

        /// <summary>True if the last completed call ended by the per-call timeout guard rather than a
        /// kernel reply. Set when Poll() returns true on timeout; cleared on the next Post().</summary>
        public bool TimedOut { get; private set; }

        /// <summary>Advance the in-flight call one tick. Returns true once the call has completed - either
        /// the kernel wrote its reply back (reply valid) OR the timeout guard fired (see <see cref="TimedOut"/>,
        /// reply is default). Returns false while still waiting or when idle.</summary>
        public bool Poll(out XmsgReply reply)
        {
            reply = default;
            if (!_inFlight) return false;

            // PDRIV sets NXFNC bit1 = done and rings the doorbell back; the card then reaps the element.
            // NXFNC bit1 is the ONLY completion signal (VALIDATED 2026-08-09 against MP-P2-PIOC-DRIV.NPL):
            // the kernel sets bit3 "working" at pickup (@100723), runs the call, PISAC-writes the reply
            // registers back, and only THEN sets bit1 "done" (@100637-100642). It NEVER touches the MBOXH
            // head - unlinking is the card's own reaper below. The old alternate condition "|| head == 0"
            // was therefore never a kernel signal; had it ever fired first it would have fabricated a
            // "reply" out of the still-unanswered REQUEST block (e.g. an XFRRE's func word 0x4029 read
            // back as a positive ISTAT). Removed - do not re-add it.
            ushort nxfnc = _mem.ReadWord(_elemAddr + NXFNC);
            if ((nxfnc & 0x0002) != 0)
            {
                // (H1) Reply registers: read back from the param block. VALIDATE vs PDRIV write-back.
                // This is the PIOC 6-word reply format from MP-P2-PIOC-DRIV.NPL (PISAC): the ND-100 kernel
                // overwrites the request block in place with the return registers. The func/T slot returns
                // ISTAT - matching every "T:=ISTAT" (or "T:=METYP") line in the COSMOS Programmer Guide
                // (ND-60.164.3) function reference. DO NOT "correct" this layout from the manual: it is
                // byte-verified against the firmware + the ND-100 kernel driver source.
                ushort istat = _mem.ReadWord(_nxparAddr + P_FUNC); // func slot returns ISTAT (T)
                ushort a = _mem.ReadWord(_nxparAddr + P_A);
                ushort d = _mem.ReadWord(_nxparAddr + P_D);
                ushort x = _mem.ReadWord(_nxparAddr + P_X);

                _mem.WriteLong(_headAddr, 0); // reaper: unlink the consumed element
                _inFlight = false;
                reply = new XmsgReply(istat, a, d, x);
                return true;
            }

            if (--_ticksLeft <= 0)
            {
                _inFlight = false;
                TimedOut = true;
                return true; // completed by timeout; reply is default, caller checks TimedOut
            }
            return false; // still waiting
        }
    }
}
