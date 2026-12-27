//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: IXmsgTransport.cs
// PURPOSE: Transport seam for a REUSABLE XMSG program-to-program client.
//
// The ND 68K communications boards (Ethernet II / ENCOS, HDLC, ...) run the
// PIOCOS RTOS and act as XMSG *clients* of the ND-100 SINTRAN kernel: they
// cannot issue MON 200 themselves, so they post each XMSG call onto the card's
// MBOXH activation queue for the kernel to execute, then read the reply back.
//
// This interface abstracts "run one XMSG call and give me the kernel's reply"
// so the same XmsgClient works over different transports:
//   - MboxhTransport  : card DRAM MBOXH queue + SCIP doorbell (this repo)
//   - (future)         : a host-side or wire transport, same semantics
//
// Async by design: a caller awaits the kernel reply the way a PIOCOS coroutine
// yields for it. In the single-threaded emulator the pending call is advanced
// by Poll() once per device clock tick, and the awaiting continuation resumes
// inline when the reply lands - a cooperative coroutine expressed as C# async.
// ============================================================================

using RetroCore.CPU.ND100.Sintran; // XmsgErrorCode, XroutError (reused, not duplicated)

namespace RetroCore.Buses.NDBus.Xmsg
{
    /// <summary>The result the ND-100 XMSG kernel returns for one executed XMSG call.</summary>
    public readonly struct XmsgReply
    {
        /// <summary>Returned status word (the MON-call ISTAT, delivered in T). 0 = success; otherwise an
        /// XmsgErrorCode, or - for calls sent to XROUT - an XroutError such as XRTRA (trace already active).</summary>
        public readonly ushort Istat;

        /// <summary>Returned A register. Role depends on the function (COSMOS Programmer Guide ND-60.164.3):
        /// PORTNO from XFOPN, MESAD (message identifier) from XFGET, RPORT (hashed remote magic) from
        /// XFRCV/XFRRE, or the high half of MAGNO from XFMST.</summary>
        public readonly ushort A;

        /// <summary>Returned D register. Role depends on the function: NBYTES actually read/written from
        /// XFREA/XFWRI, MESAD (message identifier) from XFRCV/XFRRE, or the low half of MAGNO from XFMST.</summary>
        public readonly ushort D;

        /// <summary>Returned X register. Role depends on the function: NBYTES (message length) from
        /// XFRCV/XFRRE/XFMST, or the return-reason error code when METYP = XMTRE (returned message).</summary>
        public readonly ushort X;

        public XmsgReply(ushort istat, ushort a, ushort d, ushort x)
        {
            Istat = istat; A = a; D = d; X = x;
        }

        /// <summary>True when the kernel reported success (ISTAT == 0).</summary>
        public bool Ok => Istat == 0;

        /// <summary>Interpret ISTAT as a general XMSG error code.</summary>
        public XmsgErrorCode Error => (XmsgErrorCode)Istat;

        /// <summary>Interpret ISTAT as an XROUT routing/naming error (valid when the call went to XROUT
        /// port 0). e.g. XRTRA=20 "Trace already active", XRUNN=2 "Unknown name".</summary>
        public XroutError XroutErr => (XroutError)Istat;

        public override string ToString() => $"XmsgReply(ISTAT=0x{Istat:X4} A=0x{A:X4} D=0x{D:X4} X=0x{X:X4})";
    }

    /// <summary>Executes XMSG calls on behalf of an on-card client and returns the kernel's reply.
    /// Deliberately NON-async (post + poll): the ND100X target ports this to C, which has no async/await,
    /// so a caller drives it as an explicit state machine ticked once per clock - mirroring PIOCOS's own
    /// cooperative-coroutine (jmp (A5) yield) model. C shape: a struct + xmsg_post()/xmsg_poll().</summary>
    public interface IXmsgTransport
    {
        /// <summary>True while a call is in flight (a <see cref="Post"/> not yet completed by <see cref="Poll"/>).</summary>
        bool Busy { get; }

        /// <summary>True if the last completed call ended on a timeout guard rather than a kernel reply
        /// (its <see cref="XmsgReply"/> is then default). Cleared on the next <see cref="Post"/>.</summary>
        bool TimedOut { get; }

        /// <summary>Post one XMSG call. Precondition: !Busy. <paramref name="funcWord"/> is the raw T value:
        /// the function code in the low 6 bits ORed with any option flags in the high bits (e.g.
        /// 0x800D = XFRCV | wake-on-status). <paramref name="uaddr"/> is the user/message-buffer byte
        /// address (0 when unused). The call is carried out over subsequent <see cref="Poll"/> calls.</summary>
        void Post(ushort funcWord, ushort a, ushort d, ushort x, uint uaddr);

        /// <summary>Advance an in-flight call one tick. Returns true once the ND-100 kernel has executed
        /// it and written the reply back (<paramref name="reply"/> valid, transport returns to idle);
        /// false while still waiting or when idle. Call once per device clock tick.</summary>
        bool Poll(out XmsgReply reply);
    }
}
