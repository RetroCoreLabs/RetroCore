//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: XmsgClient.cs
// PURPOSE: REUSABLE typed XMSG program-to-program client.
//
// Mirrors what the ND 68K comms-board firmware's LOC-XMSG library does: it
// builds each XMSG call and hands it to an IXmsgTransport, then returns the
// kernel's real reply so the caller can BRANCH on it (port numbers, buffer
// addresses, and status/error such as XRTRA "trace already active"). This is
// exactly what fixed-byte replay could not do.
//
// Function codes/options/errors are REUSED from RetroCore.CPU.ND100.Sintran
// (XmsgFunction, XmsgOptions, XroutService, XroutError) - not duplicated.
// ============================================================================

using RetroCore.CPU.ND100.Sintran; // XmsgFunction, XmsgOptions

namespace RetroCore.Buses.NDBus.Xmsg
{
    /// <summary>Typed XMSG client over an <see cref="IXmsgTransport"/>. NON-async (post + poll): a Post*
    /// method issues one XMSG function; the caller then drives <see cref="Poll"/> once per clock until it
    /// returns true with the reply. This is an explicit state-machine style so it ports to C (no
    /// async/await) - mirroring PIOCOS's own cooperative coroutines. Boards reuse this with their transport.</summary>
    public sealed class XmsgClient
    {
        private readonly IXmsgTransport _transport;

        public XmsgClient(IXmsgTransport transport)
        {
            _transport = transport;
        }

        /// <summary>The transport this client drives (so a board can Poll() it from its clock).</summary>
        public IXmsgTransport Transport => _transport;

        /// <summary>True while a posted call is still in flight (not yet completed by <see cref="Poll"/>).</summary>
        public bool Busy => _transport.Busy;

        /// <summary>True if the last completed call ended on a timeout guard (its reply is default).</summary>
        public bool TimedOut => _transport.TimedOut;

        /// <summary>Advance the in-flight call one tick; returns true once it has completed with its reply.
        /// Call once per device clock. When it returns true the client is idle again (ready for the next Post*).</summary>
        public bool Poll(out XmsgReply reply) => _transport.Poll(out reply);

        /// <summary>Combine an XMSG function code with option flags into the raw T word. The function
        /// occupies the low 6 bits; options are the high bits (e.g. XFSND | XFROU, XFRCV | wake-on-status).</summary>
        public static ushort FuncWord(XmsgFunction func, XmsgOptions opts = XmsgOptions.None)
            => (ushort)(((ushort)opts & 0xFFC0) | ((ushort)func & 0x003F));

        /// <summary>Post an arbitrary XMSG call (escape hatch for functions without a typed Post* helper).
        /// Precondition: !Busy. The reply arrives via <see cref="Poll"/>.</summary>
        public void Post(XmsgFunction func, XmsgOptions opts,
                         ushort a = 0, ushort d = 0, ushort x = 0, uint uaddr = 0)
            => _transport.Post(FuncWord(func, opts), a, d, x, uaddr);

        // -- Typed helpers for the functions the ENNS0 bring-up uses. Each POSTS one call; poll for the
        //    reply. Register roles cite the COSMOS Programmer Guide (ND-60.164.3). --

        /// <summary>XFOPN (10): open a port and return its identifier.
        /// Manual: COSMOS Programmer Guide (ND-60.164.3) section 3.1.1 "Open a Port", page 278.
        /// IN  : T = function (no other input parameters).
        /// OUT : T = ISTAT (result status); A = PORTNO (port number assigned by XMSG).
        /// The opened port becomes the task's default port. So Reply.A carries the assigned port number.</summary>
        public void PostOpenPort(XmsgOptions opts = XmsgOptions.None)
            => Post(XmsgFunction.XFOPN, opts);

        /// <summary>XFGET (02): reserve a message buffer of a given size.
        /// Manual: section 3.2.1 "Reserving Message Buffer", page 282.
        /// IN  : A = NBYTES (number of bytes requested); options XFWTF (wait) / XFEXC (exclusive).
        /// OUT : T = ISTAT; A = MESAD (the message identifier, i.e. the buffer handle).
        /// NBYTES=0 reserves a bare descriptor only (to be paired with XFDUB). So the caller should pass
        /// the requested size in <paramref name="a"/>; the reply's A is the message identifier.</summary>
        public void PostGetMessage(ushort a = 0, ushort d = 0, ushort x = 0, uint uaddr = 0)
            => Post(XmsgFunction.XFGET, XmsgOptions.None, a, d, x, uaddr);

        /// <summary>XFWRI (07): copy bytes from the user buffer into the 'task current' message.
        /// Manual: section 3.2.6 "Writing into Message Buffers", page 285.
        /// IN  : D = NBYTES (bytes to write); A = UADD (user buffer address); X = DISP (displacement in
        ///       bytes within the message, -1 = append at current displacement); option XFRES resets length.
        /// OUT : T = ISTAT; D = NBYTES actually written (A is also loaded with NBYTES per the manual).
        /// NOTE (PIOC/driver path): the real user buffer is the 12-byte block's user32bitAddress field
        /// (see <paramref name="uaddr"/>), per manual page 325 "user32bitAddress ... used in ... XFWRI".</summary>
        public void PostWrite(ushort a, ushort d, ushort x, uint uaddr)
            => Post(XmsgFunction.XFWRI, XmsgOptions.None, a, d, x, uaddr);

        /// <summary>XFSND (12): send the 'current' message to another port.
        /// Manual: section 3.2.11 "Sending Message", page 288.
        /// IN  : AD = MAGNO (magic number of the RECEIVING port; -1 in both A and D = reply to last sender);
        ///       X  = PORTNO (the SENDING port, i.e. one of THIS task's ports; 0 = default port).
        /// OUT : T = ISTAT.
        /// Routing to XROUT is selected by the XFROU option (which makes XMSG IGNORE MAGNO and send the
        /// message to the local routing task), NOT by putting 0 in a register. XFRRO adds remote-XROUT
        /// (system number then in A). So <paramref name="a"/>/<paramref name="d"/> = destination MAGNO and
        /// <paramref name="port"/> = the local sending port (mapped to X).
        /// TODO(verify): the previous comment claimed "X = destination port (0 = XROUT)"; per the manual X
        /// is the local SENDING port and XROUT is reached via the XFROU option - corrected here.</summary>
        public void PostSend(ushort a, ushort d, ushort port, uint uaddr, XmsgOptions opts = XmsgOptions.None)
            => Post(XmsgFunction.XFSND, opts, a, d, port, uaddr);

        /// <summary>XFRCV (13): receive (unchain) the next message queued on a port.
        /// Manual: section 3.2.13 "Receiving Next Message", page 291.
        /// IN  : A = PORTNO (receiving port; 0 = default port); options XFWTF (wait) / XFWAK (wake-on-status).
        /// OUT : T = METYP (message type XMTNO/XMROU/XMTHI/XMTRE, or a result status &lt;= 0);
        ///       A = RPORT (hashed magic number of the remote port); D = MESAD (message identifier);
        ///       X = NBYTES (message length in bytes; for an XMTRE returned message X is the return reason).</summary>
        public void PostReceive(ushort port, ushort d = 0, ushort x = 0, uint uaddr = 0,
                                XmsgOptions opts = XmsgOptions.None)
            => Post(XmsgFunction.XFRCV, opts, port, d, x, uaddr);

        /// <summary>XFREA (06): read bytes from the 'task current' message into the user buffer.
        /// Manual: section 3.2.8 "Reading from a Message Buffer", page 286.
        /// IN  : D = NBYTES (bytes to read); A = UADD (user buffer address); X = DISP (displacement in bytes,
        ///       -1 = resume from current displacement).
        /// OUT : T = ISTAT; D = NBYTES actually read (A also loaded with NBYTES per the manual).
        /// NOTE (PIOC/driver path): the real user buffer is the 12-byte block's user32bitAddress field
        /// (see <paramref name="uaddr"/>), per manual page 325 "user32bitAddress ... used in ... XFREA".</summary>
        public void PostRead(ushort a, ushort d, ushort x, uint uaddr)
            => Post(XmsgFunction.XFREA, XmsgOptions.None, a, d, x, uaddr);

        /// <summary>XFREL (03): release a message buffer back to the pool.
        /// Manual: section 3.2.3 "Releasing Message Buffer", page 283.
        /// IN  : A = MESAD (message identifier; -1 releases the 'task current' message).
        /// OUT : T = ISTAT.</summary>
        public void PostRelease(ushort a = 0, ushort d = 0, ushort x = 0, uint uaddr = 0)
            => Post(XmsgFunction.XFREL, XmsgOptions.None, a, d, x, uaddr);

        /// <summary>XFMST (09): get the sender's magic number plus the length and type of a received message.
        /// Manual: section 3.2.17 "Message Status", page 294.
        /// IN  : A = MESAD (message identifier; if not -1 it becomes the 'task current' message).
        /// OUT : T = METYP (message type or result status &lt;= 0); AD = MAGNO (magic number of the sending
        ///       port); X = NBYTES (message length in bytes).</summary>
        public void PostMessageStatus(ushort a = 0, ushort d = 0, ushort x = 0, uint uaddr = 0)
            => Post(XmsgFunction.XFMST, XmsgOptions.None, a, d, x, uaddr);

        /// <summary>XFDBK (35): define the bank number that a DRIVER's UADD physical addresses live in.
        /// Manual: section 3.2.10 "Define Bank Number for Drivers", page 287.
        /// IN  : A = BANKNO (bank number; UADD in XFREA/XFWRI/XFSMC is taken relative to this bank).
        /// OUT : T = ISTAT.
        /// Drivers only - NOT allowed from RT-programs, and the manual (page 325) lists XFDBK among the calls
        /// a PIOC process may NOT issue directly. It is instead inserted by the ND-100 driver (PDRIV), which
        /// "edits the multi-call block and inserts XFDBK calls if the PIOC bank is changed". Our transport's
        /// first ("virgin", NXXTB=0) element triggers exactly that kernel-side XFDBK+XFWDF - so exposing this
        /// helper is for that driver-side registration, consistent with the manual (not a PIOC direct call).</summary>
        public void PostDefineBank(ushort a = 0, ushort d = 0, ushort x = 0, uint uaddr = 0)
            => Post(XmsgFunction.XFDBK, XmsgOptions.None, a, d, x, uaddr);

        /// <summary>XFWDF (34): tell XMSG where to (re)start a driver that uses the XFWAK option.
        /// Manual: section 4.6 "Define Wake Up Context", page 298.
        /// IN  : B = DBREG (the driver's B register on restart); A = DREST (the driver's restart address, P reg).
        /// OUT : T = ISTAT.
        /// Drivers only - NOT allowed from RT-programs (manual page 325 also lists it among the PIOC-forbidden
        /// calls); like XFDBK it is part of the kernel-side driver registration our virgin element triggers.</summary>
        public void PostDefineWakeup(ushort a = 0, ushort d = 0, ushort x = 0, uint uaddr = 0)
            => Post(XmsgFunction.XFWDF, XmsgOptions.None, a, d, x, uaddr);

        // -- Server-response functions (RE'd from POCSPROCES @0xE380; see LOC-XMSG-CLIENT.md sec 8b) --

        /// <summary>XFRRE (41): receive the next message AND read its data in one call.
        /// Manual: section 3.2.15 "Receive and Read Message", page 293.
        /// IN  : A = PORTNO (receiving port; 0 = default port); D = NBYTES (bytes to read); X = UADD (user
        ///       buffer address) in the RT interface. In the PIOC/driver interface UADD instead comes from
        ///       the 12-byte block's user32bitAddress field (manual page 325 lists XFRRE among the calls that
        ///       use user32bitAddress), which is why we pass X = 0 and the buffer in <paramref name="recvBuf"/>.
        ///       Options are the same as XFRCV (XFWTF wait / XFWAK wake-on-status); XFRMR releases the message
        ///       when its last byte is read.
        /// OUT : identical to XFRCV - T = METYP, A = RPORT, D = MESAD (message identifier), X = NBYTES.
        /// CONFIRMED (live, 2026-07-26): the message HANDLE is Reply.D (MESAD), NOT A - an earlier "handle
        /// in A" hypothesis was WRONG (that A value is RPORT, the hashed remote magic). Proof: an XFRRE
        /// returned D=0xE385 and the next XFMST with A=0xE385 succeeded. So chain Reply.D -> the next
        /// XFMST/XFSMC handle input; NEVER hardcode a handle. The card's server loop waits here for the
        /// START-NETWORK-SERVER request. Default flags 0x4000 = XFWAK (wake-on-status) match the firmware
        /// (XMRECEIVER @0xBED8 sets bit 0xE). <paramref name="hdrLen"/> is D = NBYTES (bytes to read).</summary>
        public void PostReceiveRead(ushort port, uint recvBuf, ushort hdrLen = 4,
                                    XmsgOptions opts = XmsgOptions.XFWAK)
            => Post(XmsgFunction.XFRRE, opts, port, hdrLen, 0, recvBuf);

        /// <summary>XFSMC (36): start a multi-call - execute a set of XMSG functions from one monitor call.
        /// Manual: section 4.2 "Start Multi-Call", page 296.
        /// IN  (manual/RT interface) : X = NCALLS (number of functions to execute; 0 or -1 re-executes the
        ///       previous multi-call); A = UADD (address of the parameter buffer, NCALLS blocks of 4 words
        ///       T/A/D/X, or 12-byte T/A/D/X + user32bitAddress blocks from PIOCOS). NCALLS=0/-1 re-runs.
        /// OUT : T/A/D/X are the return registers of the LAST executed function (XFSMC stops at the first
        ///       function returning a status &lt;= 0).
        /// Each sub-call block starts with a T word whose low 6 bits are an <see cref="XmsgFunction"/> code -
        /// e.g. the ENNS0 reply builder uses 8 = XFSCM, 7 = XFWRI, 0x020C = XFSND|XFSEC. Those "reply-descriptor
        /// type codes" are therefore NOT a separate enum: they ARE XmsgFunction values, reused here rather
        /// than duplicated (project rule: no code/enum duplication).
        /// REGISTER MAPPING CONFIRMED by firmware decode (2026-08-10, encos-ser-all-banks-68k.bin, the outer
        /// XFSMC trap in FUN_0000c044 @0xC1B4): T = 0x24 | opts, A and D are UNUSED, X = NCALLS (the descriptor
        /// count), and the descriptor array address goes in the user32bitAddress field - NOT in A. This matches
        /// the manual (A=UADD/X=NCALLS) via the PIOC/driver path (page 325 lists XFSMC as a user32bitAddress
        /// user, so UADD is delivered through user32bitAddress, not the A register). An EARLIER mapping put the
        /// count in D and 0 in X, which the kernel reads as NCALLS=0 = "re-execute the previous multi-call" -
        /// so the descriptor array never ran. Fixed here.</summary>
        public void PostMultiCall(ushort descCount, uint descAddr,
                                  XmsgOptions opts = XmsgOptions.None)
            => Post(XmsgFunction.XFSMC, opts, 0, 0, descCount, descAddr); // A=0, D=0, X=NCALLS, uaddr=&array
    }
}
