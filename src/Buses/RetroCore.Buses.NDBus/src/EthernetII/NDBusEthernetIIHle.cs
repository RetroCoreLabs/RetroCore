//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Amd;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND100.Sintran; // XmsgFunction, XmsgOptions (reused, not duplicated)
using RetroCore.Buses.NDBus.Xmsg; // reusable XMSG client + MBOXH transport (dynamic server flow)
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // ---------------------------------------------------------------------------------------------
    // ND Ethernet II controller (PCB 3094 / ND-110063) - HIGH-LEVEL EMULATION (HLE)
    //
    // Native C# reimplementation of the card's ND-100-facing behaviour. There is NO emulated MC68000
    // and NO ENCOS firmware image: the brain here IS the firmware, expressed directly. The 68K
    // controller (NDBusEthernetII) remains the byte-accurate ORACLE this is differentially validated
    // against (see Nd100TwoNodeEthernetHarnessTests). This class is the intended nd100x C-port target,
    // so it is written in a C-portable style (plain fields, explicit widths, DRAM offsets as consts,
    // no LINQ / no closures in the hot path).
    //
    // The wire side still uses the REAL Am7990 LANCE chip model (shared by both cores) - the brain
    // programs the LANCE exactly as the firmware would (init block + RX/TX descriptor rings in a
    // private area of card DRAM) and services it each clock. This keeps wire-level fidelity (address
    // filtering, CRC, the FCS-less-backend convention) without duplicating it.
    //
    // Host protocol reference: NDInsight SINTRAN\XMSG\DOC\COSMOS-RE\ETHII-HOST-PROTOCOL-SPEC-2026-07-25.md
    // (RE'd from the 68K firmware). Two channels:
    //   1. Low mailbox (0x404-0x4c0): boot/init + supervisory - IMPLEMENTED below (Layer 1).
    //   2. High command ring (0x18000+): per-packet TX/RX/pool - see ServiceCommandRing (gated on the
    //      linked-list node-layout RE; the wire path below works independently for validation).
    // ---------------------------------------------------------------------------------------------
    public sealed class NDBusEthernetIIHle : NDBusEthernetIIShared, IMboxhCardMemory
    {
        // -- IMboxhCardMemory (explicit): exposes the card-DRAM helpers to the reusable MboxhTransport
        //    without widening the public surface. Word/long access is big-endian (68K byte order),
        //    delegating to the shared base's verified DRAM accessors. --
        ushort IMboxhCardMemory.ReadWord(uint addr) => ReadDramWord(addr);
        void IMboxhCardMemory.WriteWord(uint addr, ushort value) => WriteDramWord(addr, value);
        uint IMboxhCardMemory.ReadLong(uint addr) => ReadDramLong(addr);
        void IMboxhCardMemory.WriteLong(uint addr, uint value) => WriteDramLong(addr, value);
        void IMboxhCardMemory.RaiseNdInterrupt() => RaiseNdInterrupt();

        // ===========================================================================================
        // Low mailbox cell offsets (68K DRAM offsets) - see host-protocol spec section 2.
        // ===========================================================================================
        private const uint MB_SIGNATURE = 0x404; // card: firmware-alive signature 0x5473 ('St')
        private const uint MB_REQ_BASEPTR = 0x406; // host: request base pointer (0 at reset)
        private const uint MB_REQUEST = 0x408; // host: request / subfunction word (0..5)
        private const uint MB_POST_CNT_A = 0x40a; // card: postbox counter A (inc on every SCIP)
        private const uint MB_POST_CODE = 0x40c; // card: postbox status / response code
        private const uint MB_POST_PARAM = 0x40e; // card: postbox second param word
        private const uint MB_POST_CNT_B = 0x410; // card: postbox counter B (inc with A)
        private const uint MB_MONITOR_FLAG = 0x412; // card: monitor flag (set 1)
        private const uint MB_STARTED = 0x4c0; // card: STARTED flag (1 = started, 0 = stopped)

        // ===========================================================================================
        // MBOXH XMSG activation queue (card -> ND-100). The real card's RTCOMMON drives the network
        // bring-up by posting XMSG requests here; the kernel PDRIV/DOIT pops each and issues it via
        // MON 200. This is what registers *XM-ENNS0 with XROUT. The HLE has no RTCOMMON, so we REPLAY
        // the exact conversation captured from the 68K oracle. Full spec + capture:
        // ENNS0-MBOXH-XMSG-BRINGUP.md. Queue head @0x4C2 (BE 32-bit byte-ptr, LIFO, 0=empty); element
        // @fixed 0x158E; slot NXPNU=5. Element fields: NXMSG=+0, NXFNC=+4/+5 (ND sets bit1 = done),
        // NXPAR=+6 (->6-word param: w0=func w1=A w2=D w3=X w4/w5=uaddr), NXXTB=+10 (0 = virgin ->
        // kernel adds XFDBK+XFWDF), NXLB=+12, NXPNU=+14.
        private const uint MBOXH_HEAD = 0x4c2;
        private const uint MBOXH_ELEM = 0x158e;
        private const ushort MBOXH_SLOT = 0x0005;
        private const uint MBOXH_MSGBUF = 0x1d350; // *XM-ENNS0 message buffer (read by the XFWRI step)

        // One replayed activation element + its param block.
        private readonly struct MboxhStep
        {
            public readonly ushort Func, A, D, X;
            public readonly uint Uaddr;
            public readonly ushort Nxxtb, Nxlb;
            public readonly uint Nxpar;
            public MboxhStep(ushort func, ushort a, ushort d, ushort x, uint uaddr,
                             ushort nxxtb, ushort nxlb, uint nxpar)
            {
                Func = func; A = a; D = d; X = x; Uaddr = uaddr; Nxxtb = nxxtb; Nxlb = nxlb; Nxpar = nxpar;
            }
        }

        // The captured bring-up conversation (oracle-mboxh-sequence.md). Step 0 = virgin (NXXTB=0),
        // which makes the kernel issue XFDBK+XFWDF before the element's own (dummy) function.
        private static readonly MboxhStep[] MboxhBringup =
        {
            new MboxhStep(0x0000, 0x0000, 0x0001, 0x0000, 0x10001, 0x0000, 0x0000, 0x1d31a), // XFDUM (virgin)
            new MboxhStep(0x000A, 0x0000, 0x0000, 0x0000, 0x00000, 0x1003, 0x0010, 0x1d3b0), // XFOPN
            new MboxhStep(0x0002, 0x0010, 0x0001, 0xD3D4, 0x1d350, 0x1003, 0x0010, 0x1d3b4), // XFGET
            new MboxhStep(0x0007, 0xE144, 0x0010, 0x0000, 0x1d350, 0x1003, 0x0010, 0x1d3c0), // XFWRI *XM-ENNS0
            new MboxhStep(0x040C, 0x0000, 0x0000, 0x0004, 0x00002, 0x1003, 0x0000, 0x1d3e0), // XFSND -> port 0
            new MboxhStep(0x800D, 0x0004, 0x0000, 0x0004, 0x00000, 0x1003, 0x0000, 0x1d3c4), // XFRCV
            new MboxhStep(0x0006, 0xE9A8, 0x0002, 0x0000, 0x1d350, 0x1003, 0x0000, 0x1d3c0), // XFREA
            new MboxhStep(0x0003, 0xFFFF, 0x0000, 0x0006, 0x00001, 0x1003, 0x0000, 0x1d3b0), // XFREL
            new MboxhStep(0x4029, 0x0004, 0x0004, 0x0001, 0x1d2f8, 0x1003, 0x0000, 0x1d3a8), // XFRRE
        };

        // The *XM-ENNS0 registration message (captured @0x1D350). FF09 = 9-char param -> "*XM-ENNS0".
        // Written before the conversation so the kernel's XFWRI copies the real name into the XMSG
        // message it sends to XROUT (port 0).
        private static readonly ushort[] MboxhMsgEnns0 =
        {
            0x5342, 0x000C, 0xFF09, 0x2A58, 0x4D2D, 0x454E, 0x4E53, 0x3001,
            0x0001, 0xD384, 0x0000, 0x0000, 0x0001, 0xE13C, 0xD340, 0x0004,
            0x0000, 0x0000, 0x000B, 0x0001, 0xD354, 0x0000, 0x0010, 0x0000,
            0x0001, 0xE13C, 0x0001, 0xD3BC, 0x0000, 0x0000, 0x0001, 0xE14C,
        };

        // Which register of each burst-1 call carries the runtime PORTNO that XFOPN returned. The client
        // substitutes the real opened port here instead of the recorded literal 4, so the registration
        // survives a boot that assigns a different port. Indices line up with MboxhBringup above.
        //   0 XFDUM(virgin)  1 XFOPN(->port)  2 XFGET  3 XFWRI  4 XFSND:X=port  5 XFRCV:A=port
        //   6 XFREA  7 XFREL  8 XFRRE:A=port
        private enum PortReg { None, A, X }
        private static readonly PortReg[] Burst1PortReg =
        {
            PortReg.None, PortReg.None, PortReg.None, PortReg.None,
            PortReg.X, PortReg.A, PortReg.None, PortReg.None, PortReg.A,
        };

        // Which register of each BURST-2 (MboxhServer) call carries the runtime PORTNO the card actually
        // opened this boot (XFOPN -> _b1Port). Burst 2 is a receive-drain of the card's own mailbox, so it
        // MUST receive/return on the live port, not the recorded literal 4 - the ND-100 assigns the card a
        // different port per boot (observed 4 on the WAN capture, 6 on the LAN path), and receiving on the
        // wrong port makes XFRRE come back XEIMA/empty (ISTAT 0xFFEA) so START-NETWORK-SERVER hangs at the
        // banner. XFRRE (0x4029) takes the receiving port in A; XFRTN (0x001F) takes A=message-handle and
        // X=PORTNO, so its port rides in X (its handle is threaded separately via handleOverride). XFMST
        // (0x0009) takes only a handle in A, no port. Indices line up with MboxhServer below.
        //   0 XFRRE:A  1 XFMST:-  2 XFRTN:X  3 XFRRE:A  4 XFRRE:A  5 XFMST:-  6 XFRRE:A
        private static readonly PortReg[] Burst2PortReg =
        {
            PortReg.A, PortReg.None, PortReg.X, PortReg.A, PortReg.A, PortReg.None, PortReg.A,
        };

        // TUNABLE: how many captured steps to replay. 1 = virgin only (validate XFDBK/XFWDF appear);
        // MboxhBringup.Length = the full *XM-ENNS0 registration conversation.
        private const int MBOXH_MAX_STEPS = 9;
        private const int MBOXH_WAIT_TICKS = 200000; // per-step ack (NXFNC done-bit) timeout guard
        // Minimum ticks after burst 1 completes before a doorbell counts as the burst-2 trigger. The
        // immediate ack-tail strobe fires at ~0 ticks; the real start-net-server delivery is ~47s later.
        private const int BURST2_TRIGGER_GAP_TICKS = 100;
        // Fallback arm for burst 2 when NO ND->card doorbell ever arrives. On the `start-net-server,,,Y`
        // path the net-server delivers START-NETWORK-SERVER to the card's port with a real doorbell edge
        // (see OnNdInterruptStrobe). But on the `,,,N` / auto-started-ENNS0 path the net-server never rings
        // the card: instead it drops straight into an XFRCV poll loop on the card's port (port 4), waiting
        // for the card's server response. There is no strobe to key off, so the doorbell-arm can never fire
        // and START-NETWORK-SERVER hangs at the banner. This gap (much larger than the doorbell gate, so it
        // only kicks in once we KNOW no doorbell is coming) arms burst 2 anyway - the card proactively posts
        // its interactive server response to the waiting XFRCV, exactly what the poll loop is blocked on.
        // ~+10s after burst 1 (200000 ticks measured ~= +0.29s in run-53596, so ~7e6 ticks ~= +10s). The LAN
        // net-server delivers the start-net-server letter to the card's port ~6.6s after burst 1 completes
        // (measured run-53596: burst1 done 31.435, XFSND to 0x00640354 at 38.079). Arming burst 2 EARLIER
        // (the old +0.3s) made its first XFRRE poll an empty port and burn the 200-poll budget ~6s before the
        // letter arrived. Arming AFTER the delivery lets the first XFRRE find the message already queued.
        private const int BURST2_FALLBACK_TICKS = 7_000_000;

        // ---------------------------------------------------------------------------------------------
        // BURST 2: the card's interactive response to START-NETWORK-SERVER (oracle capture 22:34:07,
        // ~51s after burst 1). The ND-100 delivers the start-net-server request to the card's *XM-ENNS0
        // port (an ND->card doorbell); the real card's RTCOMMON then runs this XFRRE/XFMST/XFSMC/XFRRE
        // conversation to accept the server and report "ENNS0 started, sysid 9800". Unlike burst 1, most
        // steps carry a card-authored message buffer at their uaddr, so each step preloads its own
        // payload (MboxhServerBufs[i]) before posting. Captured verbatim from oracle-mboxh-sequence.md.
        //
        // *** THE 2026-07-30 "ZERO XFSMC / PURE DRAIN / XFRTN" CONCLUSION BELOW IS DISPROVEN. ***
        // A full single-node oracle capture on the LAN path (`,,,N`, the exact HLE recipe) on 2026-08-09
        // (Boot_EnnS0_Lan_CaptureOracleBurst2; raw log + decode in
        // EthernetII\ETHII-ORACLE-STARTNET-CAPTURE-2026-08-09.log and ETHII-HLE-PROTOCOL-SPEC.md) shows
        // the real card issues 15x XFSMC (func 0x0024) and reaches "ENNS0 started, sysid 9800" via a
        // UNIFORM SERVER LOOP:  XFRRE(park) -> XFMST(handle) -> XFSMC-series(build reply) -> re-park.
        // There is NO XFRTN anywhere. The `XFRTN(0x001F)` at step 2 of the MboxhServer table below is
        // therefore the WRONG primitive, and the "pure drain" model is why the HLE never reaches
        // "started" (so SET-STATION-ADDRESS never fires and the MAC stays 00:..). The fix is to model
        // that uniform server loop with a DYNAMIC XFSMC reply-content builder (descriptor sub-funcs
        // 6=XFREA / 7=XFWRI / 0xC=XFSND, handles+magic threaded live) - the crux is the XFSMC batch
        // content, whose exact layout is the next decode target (POCSPROCES 0xE380 + the XFSMC handler
        // in encos-ser). The MboxhServer replay table is superseded by DriveConnAcceptServer and this
        // uniform-loop redesign; do NOT re-adopt the drain/XFRTN shape.
        //
        // ---- Original (WRONG) 2026-07-30 note, kept for provenance ----
        // "the old table was FABRICATED: across the ENTIRE oracle boot the real card issues ZERO XFSMC
        //  ... the real burst-2 is a pure RECEIVE-DRAIN ... XFRRE(port4) -> XFMST(0xE385) -> XFRRE ->
        //  XFRRE -> XFMST(0xE39A,X=0x0100) -> XFRRE(re-park)." That uniq-count missed / mis-scoped the
        // XFSMC calls; see the 2026-08-09 capture. (git history holds the pre-07-30 12-step table.)
        //
        // NOTE (handle determinism): the XFMST handles (0xE385, 0xE39A) are ND-100-side message handles.
        // The HLE ND-100 has proven deterministic for the FIRST (step-0 XFRRE reply D=0xE385 matched the
        // oracle exactly), so they are hardcoded here for the first correct-sequence test. If the second
        // received message comes back on a handle != 0xE39A, thread the preceding XFRRE reply.D (MESAD)
        // into the following XFMST.A instead of hardcoding (the replay engine already logs XFRRE reply.D).
        private static readonly MboxhStep[] MboxhServer =
        {
            new MboxhStep(0x4029, 0x0004, 0x0004, 0xE97C, 0x1d2f8, 0x1003, 0x0000, 0x1d3a8), // 0 XFRRE  (recv start-net request -> handle 0xE385)
            new MboxhStep(0x0009, 0xE385, 0x0000, 0x0000, 0x00000, 0x1003, 0x0000, 0x1d450), // 1 XFMST  (extract requester magic from 0xE385)
            // 2 XFRTN (31) - POSITIVELY REPLY to the *XM-ENNS0 letter. Disassembly of the START-NETWORK-
            // SERVER handler (@0o50722, XMSG-COMMAND.PROG) proved the gate: after XFSND of the *XM-ENNS0
            // letter the handler polls XFMST(handle) and branches on the message TYPE in T - it proceeds to
            // issue the XSNET(85) start ONLY when the poll returns a real server reply (type XMTNO=1 with the
            // server's magic in AD), not T<=0 (nothing) or T=XMTRE(4) (XROUT bounce = unknown name). A server
            // "normally will send a positive reply, and thereby give away its own magic number" (COSMOS
            // ND-60.164 sec on XSLET, p.36-37). The recorded receive-drain never replied, so the handler's
            // XFMST returned T<=0 forever and it looped ("wait 10 sec!") without ever starting the server.
            // XFRTN returns the received letter to the port it came from FROM the card's own port 4 (X=4), so
            // the reply carries port-4's magic as sender (no XFWD option). A=handle is threaded live from the
            // preceding XFRRE; D=0 return status. See DOCS\ND_EthernetII_HLE_BURST2_FINDINGS_2026-07-30.md.
            new MboxhStep(0x001F, 0xE385, 0x0000, 0x0004, 0x00000, 0x1003, 0x0000, 0x1d450), // 2 XFRTN  (reply to requester from port 4)
            new MboxhStep(0x4029, 0x0004, 0x0004, 0xE97C, 0x1d2f8, 0x1003, 0x0000, 0x1d3a8), // 3 XFRRE  (recv next)
            new MboxhStep(0x4029, 0x0004, 0x0004, 0xE97C, 0x1d2f8, 0x1003, 0x0000, 0x1d3a8), // 4 XFRRE  (recv next -> handle 0xE39A)
            new MboxhStep(0x0009, 0xE39A, 0x0000, 0x0100, 0x00000, 0x1003, 0x0000, 0x1d450), // 5 XFMST  (status of 0xE39A, banner)
            new MboxhStep(0x4029, 0x0004, 0x0004, 0xE97C, 0x1d2f8, 0x1003, 0x0000, 0x1d3a8), // 6 XFRRE  (re-park for keepalive)
        };

        // Per-step message buffers (written at MboxhServer[i].Uaddr before posting; null = no buffer).
        // CORRECTED 2026-07-30: burst 2 is a pure RECEIVE-DRAIN (see MboxhServer above), so the card
        // authors NO payloads - each XFRRE reads the ND-100's message INTO the recv buffer at its uaddr
        // (0x1d2f8) and each XFMST needs none. All six slots are null. (The old table's per-step buffers
        // were part of the fabricated XFSMC conversation and are preserved in git history.)
        private static readonly ushort[][] MboxhServerBufs =
        {
            null, // 0 XFRRE (recv destination filled by ND-100)
            null, // 1 XFMST
            null, // 2 XFRTN (reply - no card-authored payload; returns the received letter)
            null, // 3 XFRRE
            null, // 4 XFRRE
            null, // 5 XFMST
            null, // 6 XFRRE
        };

        // BURST 3 (MboxhConnAccept): the reactive connection-accept receiver, ENABLED after burst 2.
        //
        // After "ENNS0 started", the FIRST ENNS0-server letter is `DEFINE-NETWORK-CONNECTION D2XX,ENNS0`:
        // COSMOS sends an XSLET connection letter naming server *XM-ENNS0 (which the card registered to its
        // own port in burst 1), so the letter lands on the CARD's XMSG port, and the requester (port 4,
        // magic 0064 0271) then XFRCV-parks waiting for the accept. Until the card answers, the command never
        // returns "Ok" and X-C hangs (exactly the HLE symptom). The real 68K card answers it -
        //     XFRRE(recv the letter -> handle 0xE385) -> XFMST(0xE385) -> XFSMC(build accept) ->
        //     XFSND(020C) to magic 0064 0271 (= port 4) -> XFRRE (re-park)
        // captured 2026-07-31 12:32:49 (DOCS\ND_EthernetII_HLE_DEFNETCONN_ORACLE_CAPTURE_2026-07-31.md).
        //
        // IMPLEMENTED behaviorally (2026-08-01) as DriveConnAcceptServer() - a state machine over the real
        // XmsgClient, NOT a replay table. The exact accept recipe was decoded from the oracle's XFSMC
        // descriptor (DOCS\ND_EthernetII_HLE_DEFNETCONN_ORACLE_CAPTURE_2026-07-31.md "DECODED" section):
        //     XFRRE(card port; park until a real letter) -> XFMST(live handle -> requester MAGNO in A/D)
        //     -> XFSCM(live handle; set task-current) -> XFWRI(accept param 1: 01 02 0000)
        //     -> XFWRI(accept param 2 append: 02 02 000A) -> XFSND(XFSEC; A/D = requester MAGNO)
        // Everything runtime (handle, requester magic) is threaded LIVE from the replies; nothing hardcoded.
        // It OVERWRITES the received message body and XFSNDs it to the sender - it does NOT XFRTN (return),
        // which is exactly what avoids the 23B pool corruption the XFRTN attempts hit. The two accept params
        // are 4-byte XSLET blocks authored into card DRAM scratch (CA_ACCEPT_P1/P2) at reset.
        // (The earlier XFRTN-based MboxhConnAccept table was removed - it crashed XMSG, run-82192.)

        // POST-BURST-2 "DRAIN" table - CURRENTLY DISABLED at the drive site (see OnClock). History and why:
        //
        // PRIOR CONCLUSION OVERTURNED 2026-07-31. The earlier text here (preserved in git history) argued,
        // from a capture armed around `DEF-NETWORK-CONN D102 ENNS0` + conn-to, that the real card does ONLY
        // empty XFRRE across that span and therefore "no card-side drain can fix it - it's a registration/
        // routing-parity issue". That was measuring the WRONG command. `DEF-NETWORK-CONN D102` references an
        // ALREADY-established connection, so the card legitimately does nothing there. The command the HLE
        // actually hangs on is the EARLIER `DEFINE-NETWORK-CONNECTION D2XX,ENNS0` (which BINDS ENNS0 to a
        // connection). A fresh oracle capture armed around THAT command (Boot_EnnS0_Lan_CaptureOracleBurst2,
        // 2026-07-31 12:32:49; DOCS\ND_EthernetII_HLE_DEFNETCONN_ORACLE_CAPTURE_2026-07-31.md) shows the real
        // card runs a FULL XSLET-accept there:
        //     XFRRE(recv the *XM-ENNS0 letter -> handle 0xE385)
        //     -> XFMST(0xE385)  (requester magic 0064 0271 = port 4, NBYTES 0x1C)
        //     -> XFSMC (func 0x0024 = 36) series that assembles the accept reply at uaddr 0x1D422
        //     -> XFSND (020C) the accept to magic 0064 0271 (= port 4, the requester's XFRCV port)
        //     -> XFRRE (re-park)
        // The requester's XFRCV(port 4) only releases - and DEFINE-NETWORK-CONNECTION only returns "Ok" -
        // once that accept is sent. So the card DOES need to actively answer; the fix is a THIRD replay table
        // (MboxhConnAccept, TODO) transcribed from that capture, triggered on the second post-startup request.
        // The old drain's XFRTN(0x001F) was the wrong opcode (the real card uses XFSMC=0x24) and returned
        // XMSG-internal pool blocks -> "XMSG error code 23B" (run-57312); this table is kept in the safe
        // single-XFRRE form (no XFMST/XFRTN) only as a placeholder until MboxhConnAccept lands.
        private static readonly MboxhStep[] MboxhDrain =
        {
            new MboxhStep(0x4029, 0x0004, 0x0004, 0xE97C, 0x1d2f8, 0x1003, 0x0000, 0x1d3a8), // 0 XFRRE (keepalive park)
        };
        private static readonly PortReg[] DrainPortReg = { PortReg.A };
        // Paced re-poll for the idle drain: ~40ms/poll (INTER_POST_SETTLE_TICKS ~= 1ms) so an idle card
        // gently checks its port (~25/s) instead of spinning ~1000/s and starving the net-server (which is
        // exactly what a big EMPTY_XFRRE_POLL_BUDGET did during start-net-server, run-55348).
        private const int DRAIN_REPOLL_TICKS = 2_000_000;

        // Reusable MBOXH replay engine: drives one captured conversation (a MboxhStep[] table, with an
        // optional per-step payload) through the post/ack/reap cycle. Two instances: burst 1 (name
        // registration) and burst 2 (server response). Nested to avoid duplicating the drive logic.
        private sealed class MboxhReplay
        {
            private readonly MboxhStep[] _table;
            private readonly ushort[][] _bufs; // per-step payload at step.Uaddr (null table or null slot = none)
            private readonly PortReg[] _portRegs; // which register of each step carries the live opened port (null = none)
            private readonly int _max;
            private readonly string _tag;
            private readonly bool _loop;        // when true, Reset() and replay again instead of finishing (perpetual drain)
            private readonly int _repollTicks;  // ticks to wait between EMPTY XFWAK re-polls (paces a no-doorbell drain)
            public int Step;
            private bool _waiting;
            private int _waitTicks;
            private int _emptyPolls;   // consecutive empty re-polls of an XFWAK XFRRE (see Drive)
            // Live message handle (MESAD) captured from the most recent NON-empty XFRRE reply.D. XFMST takes
            // the message handle in A (COSMOS guide sec 3.2.17); XFRRE returns it in D (sec 3.2.15). The
            // recorded table hardcodes the XFMST.A handles (0xE385 / 0xE39A) from ONE capture, but those are
            // per-boot ND-100 message-buffer addresses - if a fresh boot hands the card a different handle,
            // an XFMST on the stale value reports status on the WRONG (or no) message, so XROUT never signals
            // the original sender to continue the conversation (build message 2). Threading the live handle
            // into the following XFMST makes XROUT wake the correct sender. 0 = none captured yet (fall back
            // to the recorded literal). See DOCS\ND_EthernetII_HLE_BURST2_FINDINGS_2026-07-30.md.
            private ushort _lastRxHandle;
            public bool Done;

            // XFWAK (0x4000) XFRRE re-poll budget. A wake-flagged receive that comes back EMPTY (METYP=0,
            // no MESAD handle) means "nothing waiting yet" - a real card parks on the wake and re-issues
            // when the doorbell says a message arrived; it does NOT barrel on to the next XFMST with a
            // stale handle (which is exactly what produced the step-8 ISTAT=-13 in the recorded replay).
            // We reproduce the park by re-posting the SAME XFRRE. The budget bounds it so a message that
            // never comes cannot hang the 65 s start-net-server window: each re-post lets the ND-100 CPU
            // advance a little between card ticks, so ~40000 polls span a few seconds of guest time, then
            // we give up and fall through (advancing) so the tail still logs for analysis.
            //
            // PROVEN 2026-07-30 (run-18516): with the CURRENT stale-content first-half reply the second
            // request NEVER arrives - all 40000 polls returned the identical empty reply. So the wait is
            // futile UNTIL the XFSMC enumeration content is built correctly (the ND-100 rejects the
            // recorded reply with "Trace already active" and never follows up). Budget kept small so the
            // faithful park costs little; raise it again once the reply-builder lands and a real second
            // message can actually appear. See DOCS\ND_EthernetII_HLE_BURST2_FINDINGS_2026-07-30.md.
            // Keep this SMALL. A high budget is actively harmful: a long empty-XFRRE spin re-posts an MBOXH
            // element every ~1ms, and that flood starves the PIL=1 net-server so it never gets to deliver the
            // start-net-server letter to the card's port (measured 2026-07-30 run-55348: a 50000-poll park
            // hammered the ND for 108s and the net-server sent XFSND to 0xFFFFFFFF (unresolved) instead of the
            // card port 6 - the letter was never delivered, so parking longer cannot help). The real cause of
            // the empty XFRRE is UPSTREAM: the HLE burst-1 *XM-ENNS0 registration does not reliably make the
            // name resolve to the card's opened port the way the real 68K firmware does, so the net-server's
            // name lookup fails and the letter is routed away instead of landing on the card. Fixing that
            // (registration parity) is the real work; until then a big park only makes it worse.
            //
            // Slowing the re-poll interval does NOT work: each XFRRE post is serviced by PDRIV, which rings
            // the card back, and that ring (OnNdInterruptStrobe -> NotifyNdDoorbell) releases the next poll
            // immediately (~1ms) regardless of the interval. So the budget is the real limit, and 200 polls
            // always burn out in ~0.3s - long before the net-server delivers the letter (~6.6s after burst 1,
            // measured run-53596). The fix is NOT to park longer but to ARM burst 2 AFTER the delivery (see
            // BURST2_FALLBACK_TICKS), so the first XFRRE finds the message already queued on the card's port.
            private const int EMPTY_XFRRE_POLL_BUDGET = 200;

            // Inter-post settle: ND-100 instructions to let run BETWEEN two card posts. The real 68K card
            // naturally spaces its MBOXH posts ~4-8 ms apart; the oracle log shows XROUT's OWN XMSG calls
            // (XFSND from port 5, XFRCV on port 1, XFREA) running BETWEEN each card post. The HLE was firing
            // all 12 burst-2 posts back-to-back in ~26 ms, starving XROUT so it never processed the card's
            // first-half reply and never set up message 0xE39A - leaving step-8 XFMST to fail -13 "in a
            // queue". Spacing every post (not just the step-6 XFWAK wait, which is too late - XROUT has
            // already given up by then) gives XROUT the CPU it needs between posts. Tuned empirically vs the
            // oracle's per-post spacing. See DOCS\ND_EthernetII_HLE_BURST2_FINDINGS_2026-07-30.md.
            private const int INTER_POST_SETTLE_TICKS = 50000;
            private int _settleLeft;   // ND-100-yield countdown before the next post (fallback only now)

            // Faithful ND->card doorbell pacing. The real 68K card posts its NEXT MBOXH element in RESPONSE
            // to the ND-100 ringing it back (CONTROL bit2 = NdInterrupt, seen as 0x0005->0x0001 after each
            // serviced card XMSG call; surfaced here as OnNdInterruptStrobe). It does NOT self-pace on a
            // timer. We reproduce that edge: after reaping a reply, HOLD the next post until the ND rings the
            // card back, so pacing tracks the ND-100's own servicing rate - which gives XROUT / the PIL=1
            // net-server exactly the CPU it needs (not so fast it starves them, not so slow PIL=1 runs ahead
            // to XFRCV(port5) before the completion). INTER_POST_SETTLE_TICKS is kept ONLY as a liveness
            // fallback for the case where the ND never rings (an empty park with nothing to deliver).
            private bool _awaitDoorbell;   // true = hold the next post until the ND->card doorbell strobes
            private int _doorbellFallback; // ticks until we post anyway (guards against a missed doorbell)

            public MboxhReplay(MboxhStep[] table, ushort[][] bufs, int max, string tag, PortReg[]? portRegs = null,
                               bool loop = false, int repollTicks = INTER_POST_SETTLE_TICKS)
            {
                _table = table; _bufs = bufs; _max = max; _tag = tag; _portRegs = portRegs;
                _loop = loop; _repollTicks = repollTicks;
            }

            public void Reset() { Step = 0; _waiting = false; _waitTicks = 0; _emptyPolls = 0; _settleLeft = 0; _lastRxHandle = 0; _awaitDoorbell = false; _doorbellFallback = 0; Done = false; }

            /// <summary>The ND-100 rang the card's doorbell (CONTROL NdInterrupt strobe). Release the next
            /// burst post - the real card is edge-driven by exactly this signal, not by a timer.</summary>
            public void NotifyNdDoorbell() { _awaitDoorbell = false; }

            /// <summary>One tick: post the next element (preloading its payload), or wait for the ND-100
            /// NXFNC done-bit then reap and advance. Guards each step with a timeout.</summary>
            public void Drive(NDBusEthernetIIHle owner)
            {
                if (!_waiting)
                {
                    // Hold the next post until the ND-100 rings the card back (faithful edge pacing, see the
                    // _awaitDoorbell note). Fallback: if the ND never rings within INTER_POST_SETTLE_TICKS,
                    // post anyway so a missed/absent doorbell cannot hang the start-net-server window.
                    if (_awaitDoorbell)
                    {
                        if (--_doorbellFallback > 0) return;
                        _awaitDoorbell = false;
                        Logger.Log($"[ETHHLE-MBOXH] {_tag} step {Step} doorbell-wait fallback fired - posting without an ND ring", Logger.LogLevel.Device);
                    }

                    if (Step >= _max || Step >= _table.Length)
                    {
                        // A looping replay (the perpetual reactive drain) never finishes: it Resets and
                        // replays from step 0 so the card keeps draining its XMSG port. A one-shot replay
                        // (burst 1 / burst 2) latches Done.
                        if (_loop)
                        {
                            Reset();
                            return;
                        }
                        Done = true;
                        Logger.Log($"[ETHHLE-MBOXH] {_tag} replay complete ({Step} step(s) posted)", Logger.LogLevel.Device);
                        return;
                    }
                    ushort[] buf = (_bufs != null && Step < _bufs.Length) ? _bufs[Step] : null;
                    // For an XFMST (9) or XFRTN (31) - both of which take the received message handle in A -
                    // override the recorded A with the live one captured from the preceding XFRRE, when we
                    // have it. 0 = keep the recorded literal.
                    ushort stepFuncLo = (ushort)(_table[Step].Func & 0x003F);
                    ushort handleOverride = ((stepFuncLo == 0x0009 || stepFuncLo == 0x001F) && _lastRxHandle != 0) ? _lastRxHandle : (ushort)0;
                    // Thread the live opened port into the receive/return steps (XFRRE:A, XFRTN:X). The card
                    // opens a different port per boot; the recorded table literal (4) only matches the WAN
                    // capture. _portRegs is null for tables that don't need it (keeps this engine generic).
                    PortReg portReg = (_portRegs != null && Step < _portRegs.Length) ? _portRegs[Step] : PortReg.None;
                    ushort portOverride = portReg != PortReg.None ? owner._b1Port : (ushort)0;
                    owner.PostMboxhStep(_table[Step], buf, _tag, handleOverride, portOverride, portReg);
                    _waiting = true;
                    _waitTicks = MBOXH_WAIT_TICKS;
                    return;
                }

                // PDRIV sets NXFNC bit1 = done and rings the doorbell back; then we reap (unlink head).
                ushort nxfnc = owner.ReadDramWord(MBOXH_ELEM + 4);
                uint head = owner.ReadDramLong(MBOXH_HEAD);
                if ((nxfnc & 0x0002) != 0 || head == 0)
                {
                    // DIAGNOSTIC: the kernel (PISAC) writes the reply back in place - ISTAT into param
                    // word P0 (NXPAR+0), A into P0.w1 (NXPAR+2). Log it so we can see exactly which step
                    // returns XROUT XRTRA=20 (0x14) / any error, and pin the trace-arm call (RE residual).
                    uint nxpar = _table[Step].Nxpar;
                    ushort istat = owner.ReadDramWord(nxpar + 0);
                    ushort rA = owner.ReadDramWord(nxpar + 2);
                    ushort rD = owner.ReadDramWord(nxpar + 4);
                    ushort rX = owner.ReadDramWord(nxpar + 6);
                    // Full reply so we can confirm the COSMOS-manual mapping: for XFRRE/XFRCV the manual
                    // says T=METYP, A=RPORT, D=MESAD (the handle), X=NBYTES. Watch D on the XFRRE (0x29)
                    // steps - that is the message handle the dynamic server flow must chain forward.
                    Logger.Log($"[ETHHLE-MBOXH] {_tag} step {Step} reply ISTAT=0x{istat:X4} A=0x{rA:X4} D=0x{rD:X4} X=0x{rX:X4} (func was 0x{_table[Step].Func:X4})", Logger.LogLevel.Device);

                    owner.WriteDramLong(MBOXH_HEAD, 0);

                    // XFWAK XFRRE that came back EMPTY: park and re-poll instead of advancing (see the
                    // EMPTY_XFRRE_POLL_BUDGET note). "Empty" = METYP(T/ISTAT)==0 AND D carries no MESAD
                    // handle (the recorded no-message reply is A=0x0004 D=0x0004 X=0xE97C; a real message
                    // returns D>=0x8000-ish, e.g. 0xE385). We re-issue the same step and DO NOT bump Step.
                    ushort func = _table[Step].Func;
                    bool isXfrre = (func & 0x003F) == 0x29;        // XFRRE function code (41)
                    bool hasWake = (func & 0x4000) != 0;           // XFWAK option
                    bool emptyRcv = istat == 0 && rD < 0x0100;     // no message waiting yet
                    // A LOOPING reactive receiver (the connection-accept drain) must park INDEFINITELY on an
                    // empty XFRRE - it is waiting for a user-typed command (DEFINE-NETWORK-CONNECTION) that may
                    // arrive seconds later, and it must NEVER advance to XFMST/XFRTN without a live handle (that
                    // would return a stale/absent handle and corrupt the XMSG pool). One-shot tables (burst 1/2)
                    // keep the bounded budget so a missing message can't hang the 65 s start-net-server window.
                    if (isXfrre && hasWake && emptyRcv && (_loop || _emptyPolls < EMPTY_XFRRE_POLL_BUDGET))
                    {
                        if (_emptyPolls == 0)
                            Logger.Log($"[ETHHLE-MBOXH] {_tag} step {Step} XFWAK receive empty - parking for a message (re-polling)", Logger.LogLevel.Device);
                        _emptyPolls++;
                        _waiting = false;   // re-post the SAME step (Step unchanged)...
                        // ...but only when the ND rings the card again: the real card PARKS on an empty
                        // XFRRE and re-checks port 4 only when the ND-100 doorbell says a message arrived.
                        // (Fallback timer still re-polls periodically so a missed doorbell can't hang us.)
                        _awaitDoorbell = true;
                        _doorbellFallback = _repollTicks;
                        return;
                    }

                    if (_emptyPolls > 0)
                    {
                        Logger.Log($"[ETHHLE-MBOXH] {_tag} step {Step} XFWAK wait ended after {_emptyPolls} poll(s) (message {(emptyRcv ? "never arrived - advancing anyway" : "arrived")})", Logger.LogLevel.Device);
                        _emptyPolls = 0;
                    }

                    // Capture the live message handle (MESAD) from a NON-empty XFRRE so the following XFMST
                    // references the actual received message rather than the recorded literal (see the
                    // _lastRxHandle note). A real message returns D >= 0x0100 (empty replies carry D < 0x0100).
                    if (isXfrre && rD >= 0x0100)
                    {
                        _lastRxHandle = rD;
                        Logger.Log($"[ETHHLE-MBOXH] {_tag} step {Step} captured live handle 0x{rD:X4} for the next XFMST", Logger.LogLevel.Device);
                    }

                    Step++;
                    _waiting = false;
                    // Pace the next post on the ND->card doorbell (edge-driven, like the real card), EXCEPT an
                    // XFMST that COMPLETES a just-received message: the oracle issues XFRRE->XFMST back-to-back
                    // (~12 ms, 38.391->38.403) with NO intervening doorbell, so fire it immediately. Every
                    // other transition waits for the ND-100 to ring the card back (CONTROL NdInterrupt), which
                    // self-paces to the ND's servicing rate and gives XROUT/PIL=1 the CPU it needs between
                    // posts. See DOCS\ND_EthernetII_HLE_BURST2_FINDINGS_2026-07-30.md.
                    bool nextIsXfmst = Step < _table.Length && (_table[Step].Func & 0x003F) == 0x0009;
                    _awaitDoorbell = !nextIsXfmst;
                    _doorbellFallback = INTER_POST_SETTLE_TICKS;
                }
                else if (--_waitTicks <= 0)
                {
                    Logger.Log($"[ETHHLE-MBOXH] {_tag} step {Step} TIMEOUT (NXFNC=0x{nxfnc:X4}) - aborting replay", Logger.LogLevel.Device);
                    Done = true;
                }
            }
        }

        private const ushort FW_ALIVE_SIGNATURE = 0x5473; // 'St' - written when the card is alive
        private const ushort POST_CODE_STARTED = 3;        // boot-complete report code
        private const ushort POST_CODE_STOP_ACK = 1;       // STOP acknowledged
        private const ushort POST_CODE_RANGE_ERR = 0xFFFE; // -2 : request word out of range

        // Mailbox request words. 0x408 = SUBFUNCTION (the dispatch index 0..5); 0x406 = REQUEST /
        // CMD_TEST_NUM (a secondary parameter). Verified from the 68K instrumented-RAM cell names +
        // a captured SUCCESSFUL ENNS0-POSU startup: the self-test uses REQUEST(0x406)=1, SUBFUNCTION
        // (0x408)=5 and the card answers MON_CODE(0x40c)=1, MON_PARAM(0x40e)=0x1E + counter bump + SCIP.
        private const uint MB_REQUEST_CMD = 0x406; // CMD_TEST_NUM (secondary param)
        private const ushort REQ_INITIATE = 0;
        private const ushort REQ_STOP = 1;
        private const ushort REQ_SELFTEST = 5;
        private const ushort POST_CODE_SELFTEST = 1;   // self-test OK response code
        private const ushort SELFTEST_PARAM = 0x1E;    // self-test result param (MON_PARAM)

        // ===========================================================================================
        // Private LANCE structures inside card DRAM (well above the host's 0x18xxx region, below the
        // 512 KB top). The host never inspects these - they are the brain's own working store, chosen
        // freely just as the firmware chose its own addresses. All 8-byte aligned where required.
        // ===========================================================================================
        private const uint LANCE_INIT_BLOCK = 0x70000; // 12-word Am7990 initialization block
        private const uint RX_RING = 0x70020;          // 8 RX descriptors * 8 bytes
        private const uint TX_RING = 0x70060;          // 4 TX descriptors * 8 bytes
        private const uint RX_BUF_BASE = 0x71000;      // 8 RX buffers * 2 KB
        private const uint TX_BUF_BASE = 0x75000;      // 4 TX buffers * 2 KB
        private const int RX_RING_LOG2 = 3;            // 2^3 = 8 entries
        private const int TX_RING_LOG2 = 2;            // 2^2 = 4 entries
        private const int RX_RING_COUNT = 1 << RX_RING_LOG2;
        private const int TX_RING_COUNT = 1 << TX_RING_LOG2;
        private const uint BUF_SIZE = 0x800;           // 2 KB per buffer (holds any Ethernet frame)

        // Am7990 descriptor bit constants (RMD1/TMD1 share the layout).
        private const ushort MD_OWN = 0x8000; // owned by LANCE
        private const ushort MD_STP = 0x0200; // start of packet
        private const ushort MD_ENP = 0x0100; // end of packet
        private const ushort MD_HADR = 0x00FF; // high address bits (16-23)
        private const ushort MD_ERR = 0x4000; // error (composite)
        private const ushort MCNT_MASK = 0x0FFF; // RMD3 message byte count

        // Am7990 CSR0 bits used here.
        private const ushort CSR0_INIT = 0x0001;
        private const ushort CSR0_STRT = 0x0002;
        private const ushort CSR0_STOP = 0x0004;
        private const ushort CSR0_TDMD = 0x0008;
        private const ushort CSR0_INEA = 0x0040;

        // CSR3 bus-master interface: BSWP (byte swap) = big-endian DMA buffer access (68000 card).
        private const ushort CSR3_BSWP = 0x0004;

        // LANCE register ports (StartAddress + 0 = RDP even, +2 = RAP even).
        private const uint LANCE_BASE = 0xEF00A0;
        private const uint LANCE_RDP = LANCE_BASE + 0; // even = high byte (SwapByteLanes)
        private const uint LANCE_RAP = LANCE_BASE + 2;

        // ===========================================================================================
        // Networking command-channel constants (68K DRAM offsets) - spec section 1b / 2 / 6
        // (ETHII-HOST-PROTOCOL-SPEC-2026-07-25.md). All offsets are into the 512 KB card DRAM.
        // ===========================================================================================

        // host_cmd_ring @ 0x18848 is a "posi" struct (NOT a bare pointer): +0 word magic, +4 long
        // chain head. POSIGETALL (@0x1199e) checks the magic and steals the whole chain (spec sec 6).
        private const uint HOST_CMD_RING = 0x18848;      // posi struct base (magic word @ +0)
        private const uint HOST_CMD_HEAD = 0x1884c;      // 0x18848 + 4: long chain head
        private const ushort HOST_CMD_MAGIC = 0xAAAF;    // posi magic guard word

        // rxpool @ 0x188c6: +0 word count/availability gate, +2 word buffer size, +4 long freehead.
        private const uint RXPOOL_COUNT = 0x188c6;       // 0 = pool disabled, 1 = enabled
        private const uint RXPOOL_BUFSIZE = 0x188c8;     // negotiated rx buffer size
        private const uint RXPOOL_FREEHEAD = 0x188ca;    // POST-RX-BUFFER appends free buffers here

        private const uint TXPENDING_LIST = 0x188ce;     // bare long head (TX pending FIFO)
        private const uint HOST_READY_RING = 0x188d6;    // bare long head, TAIL-append: completions

        private const uint STATION_MAC = 0x1885e;        // 6-byte station MAC
        private const uint PROMISC_FLAG = 0x18888;       // promiscuous flag word (init 1)
        private const uint MODE_GROUP = 0x18886;         // mode/group-count word (init 4)
        private const uint MODE8023_FLAG = 0x1888a;      // 802.3 length-field flag word (init 1)
        private const uint TX_ENABLE = 0x18408;          // long: >0 -> transmit allowed
        private const uint NMA_STATS = 0x1888c;          // nma_stats_block (READ-STATS source)
        private const int NMA_STATS_LEN = 0x3a;          // 58 bytes copied by READ-STATS

        // -------------------------------------------------------------------------------------------
        // nma_stats_block counter offsets (seam contract §3 - ND's own printed labels; addresses read
        // from the image, label table @0x65B76). All are 16-bit and SATURATE at 0xFFFF (§2.4) - the
        // firmware does `cmp.w #-1 ; bcc ; addq #1`, so a counter sticks at 0xFFFF and never wraps to 0.
        // Base 0x1888C; first labelled counter at 0x1888E. Only the counters the HLE can actually
        // observe are bumped below (tx-ok, rx-delivered, rx-dropped-no-pool, 802.3 length mismatch);
        // the rest stay 0 until their event is modelled, which is correct - a zero counter reads as
        // "that condition has not occurred".
        // -------------------------------------------------------------------------------------------
        private const uint STAT_TX_FRAMES_OK = 0x1888e;      // "frames transmitted successfully"
        private const uint STAT_TX_ONE_RETRY = 0x18892;      // "including after one collision"
        private const uint STAT_TX_MULTI_RETRY = 0x18896;    // "and after multiple collisions"
        private const uint STAT_TX_RETRY_ERRORS = 0x1889a;   // "frames aborted (excess collisions)"
        private const uint STAT_RX_FRAMES_DELIVERED = 0x1889c; // "frames received and given to user"
        private const uint STAT_RX_DROPPED_NO_POOL = 0x188a0;  // "received and dropped" (silent, §2.2)
        private const uint STAT_RX_MISSED = 0x188a4;         // "missed"
        private const uint STAT_RX_CRC_ERRORS = 0x188a8;     // "CRC errors"
        private const uint STAT_RX_FRAMING_ERRORS = 0x188aa; // "alignment errors"
        private const uint STAT_RX_OVERFLOW_ERRORS = 0x188ac;// "FIFO overflows"
        private const uint STAT_RX_BUFFER_ERRORS = 0x188ae;  // "buffer overflows"
        private const uint STAT_RX_8023_LEN_MISMATCH = 0x188b0; // "bad MA length field" (§2.1 gate 2)
        private const uint STAT_MA_RESTARTS = 0x188b2;       // "restarts"
        private const uint STAT_TX_LOST_CARRIER = 0x188b4;   // "loss of carrier"
        private const uint STAT_RX_LEN_OUT_OF_RANGE = 0x188b6; // frame < 60 or > 1514
        private const uint STAT_RX_ADDR_FILTER_REJECTS = 0x188b8; // dst not ours and filtering on
        private const uint STAT_HW_ERRORS_CODE_M1 = 0x188ba;
        private const uint STAT_TX_BUFFER_OR_UNDERFLOW = 0x188bc; // aliased: BUFF and UFLO both bump it
        private const uint STAT_TX_LATE_COLLISIONS = 0x188be;
        private const uint STAT_HW_ERRORS_CODE_M9 = 0x188c0; // escalates to FATALERROR
        private const uint STAT_HW_ERRORS_CODE_M10 = 0x188c2;// does NOT restart the MA
        private const uint STAT_WATCHDOG_NO_PROGRESS = 0x188c4; // watchdog code -5

        // Command / delivery NODE field map (link at offset 0) - spec section 6.
        private const uint NODE_NEXT = 0x00;         // long: list link (PLANC_APPD always uses off 0)
        private const uint NODE_PARAM = 0x04;        // word: requested rx buffer size / param
        private const uint NODE_OPCODE = 0x0a;       // word: opcode bits[15:10]; completion ORs top bits
        private const uint NODE_RESULT = 0x0c;       // long: result / error status
        private const uint NODE_TYPE = 0x14;         // long: node type (1 = frame)
        private const uint NODE_DESCR_BASE = 0x18;   // long: pointer to pool buffer (frame data)
        private const uint NODE_DESCR_LEN = 0x1c;    // word: descriptor length (2's-comp)
        private const uint NODE_HDRLEN = 0x1e;       // word: header length (0xe Ether II / 0xc 802.3)
        private const uint NODE_TOTALLEN = 0x20;     // word: total frame length
        private const uint NODE_DSTMAC = 0x22;       // 6 bytes: destination MAC
        private const uint NODE_SRCMAC = 0x28;       // 6 bytes: source MAC (header end 0x2e)

        // -------------------------------------------------------------------------------------------
        // DATA-plane command opcodes on the ring at 0x18848. DECODED 2026-07-27: this ring is drained
        // by DATASERVIC @0x6ACA (posi_getall @0x514A) and dispatched through the DATA jump table
        // @0x189E0 (maxcode byte @0x189DE) - NOT the CMDSERVICE control table @0x18982. The control
        // commands (SET-STATION, SET-MODE-FLAGS, group-address, READ-STATS) arrive on a SEPARATE
        // CMDSERVICE queue (@0x659C via 0x5106) that the HLE does not model yet. See
        // DOCS\ND_EthernetII_HLE_PHASE2_DISCREPANCIES_2026-07-27.md. The @0x189E0 table is runtime-built
        // so the numeric data codes are NOT statically knowable; the two below are the ones the current
        // wire/command tests exercise. TX is additionally gated by the verified type==1 field (DATASERVIC
        // TX handler @0x6B9E does `cmpi.l #1,(0x14,A0)`).
        // -------------------------------------------------------------------------------------------
        private const int OP_POST_RX_BUFFER = 0x12;  // POST-RX-BUFFER (data plane @0x6cee)

        // Completion codes ORed into node.word[0xa] top 6 bits.
        private const ushort CMPL_OK = 0x4c00;       // POST-RX-BUFFER + RX-delivery success
        private const ushort CMPL_TX_OK = 0x4400;    // TRANSMIT complete
        private const ushort CMPL_POOL_OK = 0x2400;  // ENABLE-RX-POOL
        private const ushort CMPL_MODE_OK = 0x1c00;  // SET-MODE
        private const ushort CMPL_STATS_OK = 0x5c00; // READ-STATS
        private const ushort CMPL_ERR = 0x5400;      // generic error / unknown opcode

        // ===========================================================================================
        // State
        // ===========================================================================================
        private readonly Am7990Lance _lance;
        private readonly RetroCore.Buses.NDBus.Network.LanceClock _lanceClock;
        private readonly InterruptInfo _lanceIrqInfo = new InterruptInfo();

        private readonly byte[] _stationMac = new byte[6];
        private bool _promisc;
        private bool _mode8023 = true; // COSMOS uses 802.3 framing; init default matches firmware (0x1888a=1)
        private bool _lanceStarted;
        private bool _cardStarted; // mirrors MB_STARTED

        // Deferred boot post: after reset release the alive signature is published this many clock
        // ticks later, so the host observes a genuine 0 -> 0x5473 edge (see OnResetExit).
        private const int BOOT_DELAY_TICKS = 64;
        private bool _bootPending;
        private bool _bootPosted;   // set once PublishBootReport has posted the READY mail
        private int _bootDelayTicks;

        // Uploaded self-test: on the real card the OPCOM doorbell wakes the 68K to run the driver's
        // uploaded self-test program, which posts a SECOND postbox mail (MON_CODE=1, MON_PARAM=0x1E,
        // counters advance, STARTED cleared) + a zeroed RESULT block = "no fault". The HLE has no 68K,
        // so we reproduce those ND-100-facing side effects natively, DEFERRED a few ticks after the
        // OPCOM doorbell so the mail lands AFTER the driver has processed (IDENT-acked) the boot mail -
        // matching the 68K's two-distinct-SCIPs ordering (without this the boot ISR has not advanced
        // when the self-test data appears). _selfTestDone makes it fire exactly once (first OPCOM).
        // Sized to spread the self-test mail well after the OPCOM doorbell. On the real card the second
        // mail lands ~340ms after the doorbell; a Clock() tick is roughly one ND-100 instruction, so the
        // gap is thousands of ticks. Answering in ~64 ticks bursts the two mails so close that POSU misses
        // the second edge and never enters its keepalive loop. Probe value - tune against the device log.
        private const int SELFTEST_DELAY_TICKS = 8192;
        private bool _selfTestArmed;   // OPCOM seen; post the self-test once boot is out + gap elapsed
        private bool _selfTestPending;
        private int _selfTestDelayTicks;
        private bool _selfTestDone;

        // MBOXH XMSG state machines. Burst 1 = *XM-ENNS0 name registration (armed once the self-test
        // completes). Burst 2 = the card's interactive response to START-NETWORK-SERVER (armed on the
        // ND->card doorbell that delivers the start-net-server request, ~47s after burst 1).
        //
        // Burst 1 is now driven by the REAL XMSG client (_xmsg over _mboxhTransport): it posts the
        // byte-verified oracle sequence (doc §4) but reads the ND-100's actual replies and threads the
        // runtime PORTNO returned by XFOPN into XFSND/XFRCV/XFRRE - the honest port of what RTCOMMON's
        // LOC-XMSG does, instead of blindly replaying the recorded port. Burst 2 still uses the replay
        // engine (the POCSPROCES server-loop decode is the next task).
        private bool _mboxhArmed;    // burst 1 active (drive the registration conversation)
        private readonly MboxhReplay _burst2 = new MboxhReplay(MboxhServer, MboxhServerBufs, MboxhServer.Length, "burst2", Burst2PortReg);
        // Perpetual post-burst-2 port drain (see MboxhDrain): looping XFRRE, paced at DRAIN_REPOLL_TICKS.
        private readonly MboxhReplay _drain = new MboxhReplay(MboxhDrain, null, MboxhDrain.Length, "drain", DrainPortReg, loop: true, repollTicks: DRAIN_REPOLL_TICKS);
        // Burst 3: behavioral connection-accept SERVER (DriveConnAcceptServer). A state machine over the real
        // XmsgClient that parks on XFRRE, and on a real ENNS0-server letter (DEFINE-NETWORK-CONNECTION) builds
        // a FRESH accept and XFSNDs it to the requester's live MAGNO - so the requester's XFRCV releases and
        // the command returns "Ok". Recipe decoded from the oracle (see the BURST 3 note above). No replay.
        // Recv: park on XFRRE. Mst: XFMST to learn the requester's live MAGNO. Smc: ONE XFSMC multicall
        // that IS the @0xBFF8 firmware accept recipe (XFSCM/XFWRI/XFWRI/XFSND from a single descriptor
        // array) - NOT four separate monitor calls. See BuildConnAcceptDescriptors + skill nd-ethernet-ii
        // sec 8b (the carve of encos-ser-all-banks-68k.bin @0xBFF8).
        // Recv/Mst/Smc = the conn-to ACCEPT path (edit-in-place). SnRead/SnMst/SnSend = the start-net
        // DIRECTORY path (fresh compose): SnRead XFREAs a received [0x0100] node record to accumulate a
        // remote, SnMst reads the query sender magic, SnSend composes+sends a [0x054A] reply per remote.
        private enum ConnAccState { Recv, Mst, Smc, SnRead, SnMst, SnSend, SnAck }
        private ConnAccState _caState;      // current step of the accept state machine
        private bool _caBusy;               // a call is in flight (posted, awaiting Poll)
        private ushort _caHandle;           // live message handle (MESAD) from the XFRRE reply.D
        private ushort _caReqMagA, _caReqMagD; // requester MAGNO (A=system, D=port-word) from the XFMST reply
        private ushort _snReqMagA, _snReqMagD; // start-net query sender MAGNO (from XFMST) to XFSND the reply to
        private int _snSendCursor;          // which accumulated remote the next query reply carries (round-robin)
        private ushort _snOp;               // the XROUT op selector (int param 10) of the received command letter
        private ushort _snHdr;              // the XROUT header word (serial | service) of that letter
        private bool _connAcceptArmed;      // burst 2 done -> the accept server is running
        // Accept-body scratch in card DRAM (free region: MBOXH ends ~0x1d450, LANCE starts 0x70000). The two
        // XSLET accept params, 4 bytes each, authored at reset: P1 = 01 02 0000 (p1=0 accepted),
        // P2 = 02 02 000A (p2=10). See the XSLET accept convention (body 01 02 0000 02 02 000A).
        internal const uint CA_ACCEPT_P1 = 0x1d500;
        internal const uint CA_ACCEPT_P2 = 0x1d508;
        // The XFSMC descriptor array (the @0xBFF8 accept recipe): 4 PIOCOS blocks of 12 bytes = 0x30 bytes,
        // ends 0x1d550 - clear of the accept params (0x1d500/0x1d508), the recv buffer (0x1d2f8), NXPAR
        // (0x1d31a) and the message buffer (0x1d350).
        internal const uint CA_DESC_ARRAY = 0x1d520;
        private const int CA_DESC_COUNT = 4;   // XFSCM, XFWRI, XFWRI, XFSND (the carve's optional XFREA omitted)
        private const int CA_DESC_STRIDE = 12; // bytes per PIOCOS descriptor block (6 words: T A D X uaddrHi uaddrLo)
        // The start-net DIRECTORY REPLY record (freshly composed, NOT edit-in-place - see the accept path,
        // which IS edit-in-place). Six 16-bit words = 12 bytes, in the free region after the descriptor array
        // (ends 0x1d550), clear of everything: header, param byte-length, then two 4-byte int params. See
        // ETHII-HLE-PROTOCOL-SPEC.md "CORRECTION 2026-08-10d" and the firmware CSEVENTS decode (P2 @0xcbcc /
        // senders A @0xdc5c, B @0xdeec) in POCSPROCES-EVENT-DISPATCH-2026-08-10.md sec 5.
        internal const uint SN_REPLY_BUF = 0x1d560;
        private const int SN_REPLY_BYTES = 12; // 6 words: header, len, {0102,echoedSysno}, {0202,ownSysid}
        // The start-net XFSMC SEND descriptor array (transport for the freshly-composed reply): 3 PIOCOS
        // 12-byte blocks = 0x24 bytes at 0x1d580, ends 0x1d5a4 - clear of SN_REPLY_BUF (ends 0x1d56c) and
        // the accept region below. XFSCM(handle) -> XFWRI(12B from SN_REPLY_BUF) -> XFSND|XFSEC(sender magic).
        internal const uint SN_DESC_ARRAY = 0x1d580;
        private const int SN_DESC_COUNT = 3; // XFSCM, XFWRI, XFSND
        private const int SERVER_REPLY_DESC_COUNT = 4; // XFSCM, XFWRI, XFWRI, XFSND - ends at 0x1d5b0 = SN_RECV_BUF
        // The accumulated remote-directory: system numbers the card learned from received [0x0100] node
        // records during the start-net sync. On each [0x0400] query round the card replies with one
        // {0x0102:remoteSysno}{0x0202:ownSysid} pair per known remote (firmware producer/consumer model,
        // POCSPROCES-EVENT-DISPATCH-2026-08-10.md sec 5). COSMOS drives only a handful of remotes per card.
        private const int SN_MAX_REMOTES = 8;
        private readonly ushort[] _snRemotes = new ushort[SN_MAX_REMOTES];
        private int _snRemoteCount;
        // Full-record read buffer for XFREA of a received directory record (accumulation). 64 bytes at
        // 0x1d5b0, ends 0x1d5f0 - clear of SN_DESC_ARRAY (ends 0x1d5a4) and everything below it.
        internal const uint SN_RECV_BUF = 0x1d5b0;
        private const int SN_RECV_MAX = 64;
        // The op1 ACK header: [0x0100] = serial 1 | status 0 (XRSOK). The op1 reply is the received letter
        // echoed with byte 1 (status) cleared to 0 and no new params (firmware tag-0x0A op switch @0xCDC8:
        // op1 = clr.b status, param len 0). Firmware 0xCDC8..0xD1EE (carved 2026-11-23): every reply is the
        // received letter's 4-byte header - status byte cleared, LENGTH WORD LEFT AS RECEIVED - followed by a
        // parameter block of $b8 bytes, sent by 0xBFF8 (header pointer + #4, block pointer + $b8). op1 sets
        // $b8 = 0, so the ack is exactly the 4-byte header. Confirmed on the firmware card: X-C's buffer after
        // the ack holds [0x0100][0x0018] with its 0x27 end mark at byte 4. We XFWRI those 4 bytes at disp 0,
        // which makes the message 4 bytes long, then XFSND it back. An earlier 2-byte write (header word only)
        // left a 2-byte message, and XROUT then kept D2XX with next hop 0. 4 bytes at 0x1d5f0.
        internal const uint SN_ACK_BUF = 0x1d5f0;
        // DEF-NETWORK-CONN route-define reply (op2), from the firmware op switch at 0xCE00: the received
        // letter's 4-byte header with the status byte cleared and the length word left as received, then ONE
        // parameter {tag 0x11, length 2, own sysid (word at 0x1E222)} - $b8 = 4. 8 bytes at 0x1d600 (clear of
        // SN_ACK_BUF at 0x1d5f0). The firmware card's reply as X-C sees it, [0x0400][0x0024][0x1102][0x2648]
        // with the 0x27 end mark at byte 8, matches. (The words after byte 8 in X-C's buffer are left over from
        // earlier letters; an older version of this card copied them into the reply as if they were params.)
        internal const uint ROUTE_REPLY_BUF = 0x1d600;
        private const int ROUTE_REPLY_BYTES = 8;
        // Answer to XROUT's server-parameter letter 0x0081 (firmware class-1 handler 0xD1FC..0xD2F4): the
        // letter's 4-byte header with the status byte cleared (or 0x2B when word 2 is above 0x514), then the
        // 9-byte server name "*XM-ENNS<n>" the firmware keeps at 0x1E210. 13 bytes at 0x1d608.
        internal const uint SERVER_REPLY_BUF = 0x1d608;
        private const int SERVER_REPLY_HEADER_BYTES = 4;
        private const int SERVER_REPLY_NAME_BYTES = 9;
        // Firmware 0xD296: word 2 of the 0x0081 letter is accepted up to this value (0x0270 = 624 in practice).
        private const ushort SERVER_PARAM_WORD2_MAX = 0x0514;
        private const byte XROUT_STATUS_REFUSED = 0x2B; // the status the firmware writes for a refused letter
        private const uint CA_RECV_BUF = 0x1d2f8; // XFRRE receive buffer (reused post-burst-2, same as the drain)
        private const int CA_SETTLE_TICKS = 50000; // yield to the ND-100/XROUT between accept posts (as burst1/2)
        private int _caSettleLeft;
        // Doorbell-driven port-4 listen (2026-08-11). The real 68K card issues an XFRRE(port4) ONLY when
        // the ND-100 rings it (a kick / vector 0x4E), never on a free-running timer - so a whole boot shows
        // only ~6 XFRRE PIL=12 and 80 s of TOTAL SILENCE while the ND is idle. Validated from the oracle:
        // every ND->card doorbell writes the identical mailbox `REQUEST=0 SUBFUNCTION=5`, and ~1 in 6 of
        // them posts an XFRRE; during idle the ND rings ZERO times so the card is silent. Our old Recv
        // re-park on CA_SETTLE_TICKS was an OnClock POLL - it self-posted continuously (2236 XFRRE, 426 of
        // them before start-net even ran, each SCIPping the idle ND awake so it acked and the loop fed
        // itself). These two flags make the Recv listen edge-driven instead: post one XFRRE per FRESH ND
        // doorbell, and swallow the single ack-doorbell that servicing our own empty XFRRE generates so it
        // cannot re-trigger. See HANDOFF-DEF-NETWORK-CONN-2026-08-10.md (ARCHITECTURAL FINDING).
        private bool _caReceiveArmed; // a fresh ND->card doorbell permits ONE port-4 XFRRE (consumed on post)
        private bool _caAckPending;   // we just posted an XFRRE; swallow the next doorbell (its service ack)
        // GENTLE FALLBACK LISTEN POLL (2026-08-11). The doorbell-only listen above is correct for messages
        // the ND-100 hardware-rings us for (the start-net-server engage), but a letter that XROUT simply
        // ROUTES to our server port - most importantly DEFINE-NETWORK-CONNECTION's [0x0441] accept letter -
        // is delivered through the XMSG SOFTWARE wake and rings NO ndint doorbell. Measured 2026-08-11
        // (run-100564): after "ENNS0 started" the card went silent, the DEF-NETWORK-CONN letter was routed
        // to our port 4 with no doorbell, and the command program's XFRCV(port 5) waited forever -> the
        // command never returned Ok. So on top of the prompt doorbell path we keep ONE gentle standing
        // re-poll of the server port: post an XFRRE roughly every CA_IDLE_REPOLL_TICKS even with no doorbell,
        // so a routed letter is picked up within ~1 s. The rate is ~2-3 posts/s (vs the ~1000/s that starved
        // the net-server = the storm this whole edge-driven listen was built to kill), so it re-parks the
        // card WITHOUT re-introducing the flood. This is the HLE stand-in for the real 68K's blocking XFWAK
        // park, which the kernel wakes on delivery; we cannot truly block, so we poll gently.
        private const int CA_IDLE_REPOLL_TICKS = 300_000; // ~0.4 s between fallback listen posts (well below storm rate)
        private int _caIdlePollLeft;  // countdown to the next fallback listen post when no doorbell is pending
        // DEF-NETWORK-CONN route-define (2026-08-11). On the [0x0441] letter the ORACLE card XFMST-accepts and
        // XROUT then emits a [0x0400] positive DIRECTORY reply to the requester (describing the server: sysid
        // 9800, op1); the command program reads that and builds the XSDSY -> [0x0500] OK. Our HLE XROUT does NOT
        // auto-emit that [0x0400], so the card supplies it: XFMST-accept, then XFSND the [0x0400] directory record
        // to the requester magic (the same transport as the start-net directory reply). This flag steers the
        // [0x0441] letter's SnMst -> SnSend to send the [0x0400] record instead of draining.
        private bool _caRouteDefine;  // the letter in flight is a DEF-NETWORK-CONN [0x0441] route-define
        private bool _caServerParams; // the letter in flight is XROUT's 0x0081 server-parameter letter
        private ushort _snLen; // length word of the start-net / route-define letter in flight (kept in the reply)
        private bool _burst2Armed;   // a post-burst1 ND strobe (start-net-server delivery) has triggered burst 2
        private int _burst1DoneTicks; // ticks since burst 1 completed; used to ignore the immediate ack-tail strobe

        // Burst-1 XMSG client + its MBOXH transport (built in the constructor: the transport needs `this`
        // as IMboxhCardMemory). MBOXH_NXPAR is the single reused 6-word param block - the oracle's virgin
        // NXPAR address, clear of the message buffer (0x1d350) and the XFRRE recv buffer (0x1d2f8).
        private const uint MBOXH_NXPAR = 0x1d31a;
        private readonly MboxhTransport _mboxhTransport;
        private readonly XmsgClient _xmsg;
        private bool _burst1Done;    // set when the burst-1 client sequence has posted its last step
        private int _b1Step;         // index into Burst1Seq of the call currently in flight / next to post
        private bool _b1Busy;        // a call has been posted to the transport and not yet reaped
        private ushort _b1Port;      // PORTNO from XFOPN, reused as the send/receive port (default = recorded 4)

        private int _rxReadPos; // next RX descriptor the brain will inspect (tracks the chip)
        private int _txWritePos; // next TX descriptor the brain will fill
        private readonly byte _thumbwheel; // the card's strap (0-3); OwnSysid = 9800 + this (COSMOS 9800-9803)

        /// <summary>Raised for every Ethernet frame that the card has received off the wire and that
        /// passes the receive gates - i.e. a frame the card would deliver up to SINTRAN. In the final
        /// HLE this also copies the frame into a host RX-pool buffer + ready-ring (see
        /// ServiceCommandRing). Exposed so the differential harness / unit tests can observe delivery
        /// without needing the host command channel.</summary>
        public event Action<byte[], int> FrameDeliveredToHost;

        public override Am7990Lance Lance => _lance;

        public NDBusEthernetIIHle(byte thumbwheel, byte maxunits = 1)
            : base(thumbwheel, "Ethernet II HLE", maxunits)
        {
            _thumbwheel = thumbwheel; // OwnSysid = 9800 + thumbwheel (the 0x1E21A identity the firmware stamps)

            // Real Am7990 LANCE. SwapByteLanes=true: this is a big-endian card, so a register word's
            // high byte sits at the even port address (same as the 68K controller - without this the
            // chip never initialises, verified 2026-07-07).
            _lance = new Am7990Lance(LANCE_BASE, 8, "LANCE-HLE");
            _lance.SwapByteLanes = true;
            // The card's handlers and its host link take a sent frame the way a software network
            // carries it, without the 4-byte FCS (the copied chip model handed it over so; the
            // shared chip does when this is off).
            _lance.TransmitEventIncludesFcs = false;
            _lanceClock = new RetroCore.Buses.NDBus.Network.LanceClock(_lance);

            // DMA into the card DRAM (24-bit master; a DMA outside the 512 KB aborts with MERR). The
            // LANCE addresses DRAM 0-based (68K offsets); DeviceRam is 0-based via ReadZ/WriteZ.
            _lance.DmaIn = (addr) =>
            {
                addr &= 0xFFFFFF;
                if (addr + 1 >= DeviceRam.Length) { _lance.SimulateMemoryError(); return 0; }
                return (ushort)((DeviceRam.ReadZ(addr) << 8) | DeviceRam.ReadZ(addr + 1));
            };
            _lance.DmaOut = (addr, data) =>
            {
                addr &= 0xFFFFFF;
                if (addr + 1 >= DeviceRam.Length) { _lance.SimulateMemoryError(); return; }
                DeviceRam.WriteZ(addr, (byte)(data >> 8));
                DeviceRam.WriteZ(addr + 1, (byte)(data & 0xFF));
            };

            // Controller TX/RX counters + recent-frame ring (shared-base plumbing).
            WireLanceStats(_lance);

            // Burst-1 XMSG client over the card-DRAM MBOXH transport. `this` supplies IMboxhCardMemory
            // (explicit impl), so the transport reads/writes card DRAM and rings SCIP through our own
            // verified accessors. Single reused element (0x158e) + param block (0x1d31a), slot 5.
            _mboxhTransport = new MboxhTransport(this, MBOXH_HEAD, MBOXH_ELEM, MBOXH_NXPAR, MBOXH_SLOT,
                                                 nxxtbEstablished: 0x1003, waitTicks: MBOXH_WAIT_TICKS);
            _xmsg = new XmsgClient(_mboxhTransport);

            Reset();
        }

        // ===========================================================================================
        // Card lifecycle (reset / boot / clock) - the brain seam from NDBusEthernetIIShared.
        // ===========================================================================================

        protected override void OnCardReset()
        {
            _lance.Reset();
            _lanceStarted = false;
            _cardStarted = false;
            _rxReadPos = 0;
            _txWritePos = 0;
            _bootPending = false;
            _bootPosted = false;
            _selfTestArmed = false;
            _selfTestPending = false;
            _selfTestDone = false;
            _mboxhArmed = false;
            ResetBurst1();
            _burst2.Reset();
            _drain.Reset();
            _connAcceptArmed = false;
            _caState = ConnAccState.Recv;
            _caBusy = false;
            _caHandle = 0;
            _caReqMagA = 0;
            _caReqMagD = 0;
            _caSettleLeft = 0;
            _caReceiveArmed = false;
            _caAckPending = false;
            _caIdlePollLeft = 0;
            _caRouteDefine = false;
            _caServerParams = false;
            _snLen = 0;
            // Author the two XSLET accept params into card DRAM scratch (read by the XFWRI steps).
            WriteDramWord(CA_ACCEPT_P1 + 0, 0x0102); WriteDramWord(CA_ACCEPT_P1 + 2, 0x0000); // 01 02 0000 (p1=0)
            WriteDramWord(CA_ACCEPT_P2 + 0, 0x0202); WriteDramWord(CA_ACCEPT_P2 + 2, 0x000A); // 02 02 000A (p2=10)
            WriteDramWord(SN_ACK_BUF + 0, 0x0100); // start-net op1 ACK header: serial 1 | status 0 (XRSOK)
            _burst2Armed = false;
            _burst1DoneTicks = 0;
            // While held in reset the card is "not alive": clear the signature + STARTED so the ND-100
            // driver, which clears 0x404 and then waits for a genuine 0 -> 0x5473 edge, sees no stale key.
            WriteDramWord(MB_SIGNATURE, 0);
            WriteDramWord(MB_STARTED, 0);
        }

        protected override void OnResetEnter()
        {
            // Entering reset (control bit 4 rising edge): drop the alive signature + STARTED so the host
            // observes the card go quiet, matching the real firmware which only republishes them on the
            // subsequent boot AFTER release.
            _bootPending = false;
            _bootPosted = false;
            WriteDramWord(MB_SIGNATURE, 0);
            WriteDramWord(MB_STARTED, 0);
        }

        protected override void OnResetExit()
        {
            // Coming out of ND-100 reset: bring the LANCE up IMMEDIATELY (POSU does not care about LANCE
            // timing), but DEFER the firmware-alive signature + boot report by a few clock ticks so the
            // host observes a genuine 0 -> 0x5473 edge AFTER it has cleared 0x404 post-release. Posting
            // it synchronously in this same control-word write let the host's later clear win, so POSU
            // never saw the card come alive and never issued the post-boot doorbell (0x0009). The real
            // 68000 firmware has a ~18 ms post-reset delay that produces exactly this edge (spec sec 5).
            SetupLance();
            _bootPending = true;
            _bootDelayTicks = BOOT_DELAY_TICKS;
        }

        /// <summary>Publishes the firmware-alive signature + STARTED + boot report (postbox code 3 +
        /// SCIP) a few ticks after reset release - the deferred part of the card boot (see OnResetExit).</summary>
        private void PublishBootReport()
        {
            // Lay down the reset-path low-mailbox structure FIRST, then publish the alive signature.
            // The kernel walks the pointer table off the signature edge, so it must already be present.
            WriteResetMailboxImage();

            // Build the LNMAINIT config records (0x19A1E/0x19A66) the low-mailbox longs 0x418/0x41C point
            // to; POSU dereferences 0x41C->0x19A66 during ENNS0 bring-up. Native reimplementation of the
            // firmware builder @0x7BFE (see BuildConfigRecords).
            BuildConfigRecords();

            // Zero the 58-byte nma_stats block (seam contract §3: firmware zeroes it at MA init
            // 0x54B2-0x5506). Without this a re-reset would leave stale counters that READ-STATS
            // would then report, diverging from the oracle.
            for (uint o = NMA_STATS; o < NMA_STATS + NMA_STATS_LEN; o += 2)
                WriteDramWord(o, 0);

            WriteDramWord(MB_SIGNATURE, FW_ALIVE_SIGNATURE); // card is alive ('St' = PRKEY 0x5473 @ word 1002B / 0x404)
            WriteDramWord(MB_STARTED, 1);                    // STARTED = 1
            WriteDramWord(MB_MONITOR_FLAG, 1);               // monitor flag

            // Boot READY report. PARAM(0x40e)=1 - VERIFIED from the working 68K oracle's rt-enns0 mail #1
            // (CODE=3, PARAM=0x0001, STARTED=1). The HLE previously posted PARAM=0, and the ND-100 POSU
            // driver (which reads 0x40e off the READY mail) never latched the card as ready -> it never
            // issued the 0x0005 keepalive doorbells and gave up ("Server not yet started"). The firmware
            // reset path sets 0x40e=1 early (spec section 5) and leaves it for this post.
            _bootPosted = true;
            PostToHost(POST_CODE_STARTED, 1); // 0x40c=3, 0x40e=1, STARTED=1 + SCIP (boot READY)
            Logger.Log("EthII-HLE booted: signature+STARTED published (deferred), boot READY report posted (CODE=3 PARAM=1)", Logger.LogLevel.Device);
        }

        // ---------------------------------------------------------------------------------------------
        // Reset-path low-mailbox image (68K DRAM bytes 0x400-0x4FF) that the resident firmware leaves
        // in place for the ND-100 kernel PIOC driver PISTA (RP-P2-PIOC.NPL @114744) to walk. This is the
        // native high-level-emulation of the firmware routine maybe_startup_check_406 @0x1c6a (called
        // once from reset_entry @0x1cfe) plus the reset init cells around it.
        //
        // WHY IT MATTERS: PISTA reads LPOINT from DRAM word 1001B (byte 0x402) = 0x04CA, then walks a
        // pointer table based at byte 0x4CA whose entries (0x4CC..0x4FF) are IN-WINDOW card-DRAM byte
        // offsets (0x406,0x40A,0x454,...,0x0BB6 KICKP,0x04C2,0x04C6 RTBL,0x0A8E). Every entry MUST be a
        // valid offset (0..0x7FFFF) or PISTA forms an out-of-window pointer and SINTRAN dies in ERRFATAL
        // (level-14 memory-range trap, L-reg 072767). The HLE has no 68K, so this region was zero and we
        // hit exactly that fault for many iterations. All directly-read cells in 0x400-0x500 are in-window
        // here, which is what clears the memory-range trap.
        //
        // BYTES are VERIFIED byte-for-byte against a captured WORKING real-68K oracle run in which ENNS0
        // start-network-server SUCCEEDED ("Network server ENNS0 started, sysid 9800"):
        // scratchpad\oracle-dram-dump.txt, POST-ENNS0 region 0x400-0x500. The pointer table + version
        // strings are reset constants; the four longs at 0x418/0x41C/0x420/0x424 are firmware runtime
        // pointers (into the 0x19A00 config records, the 0x2D350 XMSG port table, the 0x663DC PLANC
        // error-string table) - kept verbatim, all in-window, so no dereference by PISTA can mem-trap.
        // The host-owned request cells (0x406/0x408) and the live postbox (0x40A-0x412, 0x4C0) are
        // re-zeroed / re-driven by PublishBootReport + PostToHost after this image is laid down.
        // ---------------------------------------------------------------------------------------------
        private static readonly byte[] ResetMailboxImage =
        {
            /*0x400*/ 0x00,0x00, 0x04,0xCA, 0x54,0x73, 0x00,0x00, 0x00,0x05, 0x00,0x00, 0x00,0x01, 0x00,0x1E,
            /*0x410*/ 0x00,0x02, 0x00,0x01, 0x55,0x55, 0xAA,0xAA, 0x00,0x01, 0x9A,0x1E, 0x00,0x01, 0x9A,0x66,
            /*0x420*/ 0x00,0x02, 0xD3,0x50, 0x00,0x06, 0x63,0xDC, 0x00,0x00, 0x00,0x00, 0x00,0x00, 0x00,0x00,
            /*0x430*/ 0,0,0,0,0,0,0,0, 0,0,0,0,0,0,0,0,
            /*0x440*/ 0,0,0,0,0,0,0,0, 0,0,0,0,0,0,0,0,
            /*0x450*/ 0,0,0,0,0,0,0,0, 0,0,0,0,0,0,0,0,
            /*0x460*/ 0,0,0,0,0,0,0,0, 0,0,0,0,0,0,0,0,
            /*0x470*/ 0,0,0,0,0,0,0,0, 0,0,0,0,0,0,0,0,
            /*0x480*/ 0,0,0,0,0,0,0,0, 0,0,0,0,0,0,0,0,
            /*0x490*/ 0x00,0x00,0x00,0x00, 0xFF,0xFF,0xFF,0xFF, 0xFF,0xFF,0xFF,0xFF, 0x27,0x08,0x43,0x58,
            /*0x4A0*/ 0x35,0x20,0x41,0x50, 0x52,0x49,0x4C,0x20, 0x32,0x31,0x2C,0x20, 0x31,0x39,0x38,0x36,
            /*0x4B0*/ 0x00,0x00,0x00,0x00, 0x00,0x00,0x00,0x00, 0x26,0x74,0x00,0x00, 0x00,0x00,0x00,0x00,
            /*0x4C0*/ 0x00,0x00,0x00,0x00, 0x00,0x00,0x00,0x00, 0x15,0x8E,0x00,0x00, 0x04,0x06,0x00,0x00,
            /*0x4D0*/ 0x04,0x0A,0x00,0x00, 0x04,0x54,0x00,0x00, 0x04,0x9E,0x00,0x00, 0x04,0xB6,0x00,0x00,
            /*0x4E0*/ 0x04,0xBA,0x00,0x00, 0x04,0xBE,0x00,0x00, 0x04,0xC0,0x00,0x00, 0x0B,0xB6,0x00,0x00,
            /*0x4F0*/ 0x04,0xC2,0x00,0x00, 0x04,0xC6,0x00,0x00, 0x0A,0x8E,0x00,0xFF, 0x00,0x00,0x00,0x64,
        };

        // ---------------------------------------------------------------------------------------------
        // LNMAINIT config records (card DRAM 0x19A1E / 0x19A66) that the firmware routine @0x7BFE builds
        // during networking bring-up (via lnma_build_config_record @0x76C4), and points to from the low
        // mailbox longs 0x418=0x19A1E and 0x41C=0x19A66. The ND-100 POSU driver dereferences 0x41C ->
        // 0x19A66 and polls this record; if it is zero (as it was on the HLE - a runtime structure the
        // firmware builds and we do not) POSU never latches the server ready and ENNS0 fails "Unknown
        // name". Record layout (RE-verified, encos-ser-all-banks-68k.bin): 8-byte header {byte0, byte0,
        // type-word=3, countA-word, countB-word} then 8 x 8-byte entries. The per-entry payload
        // (0x0005/01/06/0xA114/0x0001) is runtime-derived (the exact derivation is not in the image);
        // we replay the exact bytes captured from a WORKING 68K oracle run in which ENNS0 SUCCEEDED
        // (oracle-dram-dump.txt, POST-ENNS0 0x19A00 region). Base of this image = 0x19A1E.
        // ---------------------------------------------------------------------------------------------
        private const uint CONFIG_RECORDS_BASE = 0x19A1E;
        private static readonly byte[] ConfigRecordsImage =
        {
            /*0x19A1E*/ 0x00,0x00,
            /*0x19A20*/ 0x00,0x03,0x00,0x03,0x00,0x03,0x00,0x01, 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x01,
            /*0x19A30*/ 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x01, 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x01,
            /*0x19A40*/ 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x01, 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x01,
            /*0x19A50*/ 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x01, 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x01,
            /*0x19A60*/ 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00, 0x00,0x03,0x00,0x06,0x00,0x06,0x00,0x01,
            /*0x19A70*/ 0x00,0x05,0x01,0x06,0xA1,0x14,0x00,0x01, 0x00,0x05,0x01,0x06,0xA1,0x14,0x00,0x01,
            /*0x19A80*/ 0x00,0x05,0x01,0x06,0xA1,0x14,0x00,0x01, 0x00,0x05,0x01,0x06,0xA1,0x14,0x00,0x01,
            /*0x19A90*/ 0x00,0x05,0x01,0x06,0xA1,0x14,0x00,0x01, 0x00,0x05,0x01,0x06,0xA1,0x14,0x00,0x01,
            /*0x19AA0*/ 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x01, 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x01,
            /*0x19AB0*/ 0x9A,0xC4,0x00,0x00,0x00,0x00,0x00,0x00,
        };

        /// <summary>Writes the LNMAINIT config records at 0x19A1E / 0x19A66 that the low-mailbox longs
        /// 0x418/0x41C point to and the ND-100 POSU driver dereferences. Native reimplementation of the
        /// firmware builder @0x7BFE/@0x76C4 (see ConfigRecordsImage). Called at boot so the records are
        /// present before POSU polls them.</summary>
        private void BuildConfigRecords()
        {
            WriteDramBytes(CONFIG_RECORDS_BASE, ConfigRecordsImage, ConfigRecordsImage.Length);
        }

        /// <summary>Lays the verified reset-path low-mailbox image (0x400-0x4FF) into card DRAM, then
        /// clears the host-owned request cells so the live handshake starts clean (PublishBootReport /
        /// PostToHost re-drive the signature, STARTED and postbox on top). See ResetMailboxImage.</summary>
        private void WriteResetMailboxImage()
        {
            WriteDramBytes(0x400, ResetMailboxImage, ResetMailboxImage.Length);

            // Host-owned / live cells: reset them so the boot handshake is not fooled by the oracle's
            // post-run leftovers (0x408=5 self-test subfunction, 0x40A/0x410 counters, 0x40C/0x40E code).
            WriteDramWord(MB_REQ_BASEPTR, 0); // 0x406
            WriteDramWord(MB_REQUEST, 0);     // 0x408 subfunction (host writes it before a doorbell)
            WriteDramWord(MB_POST_CNT_A, 0);  // 0x40a
            WriteDramWord(MB_POST_CODE, 0);   // 0x40c
            WriteDramWord(MB_POST_PARAM, 0);  // 0x40e
            WriteDramWord(MB_POST_CNT_B, 0);  // 0x410
        }

        /// <summary>
        /// Reproduces the ND-100-facing side effects of the uploaded 68K self-test (which the real
        /// card's 68000 executes on the OPCOM doorbell; the HLE has no 68K). Verified byte-for-byte
        /// against a successful 68K ENNS0-POSU startup (two-node-eth-device.txt):
        ///   - RESULT block left all-zero = "no fault" (driver reads RESULT_FOUND_DATA 0x456 = 0 and
        ///     RESULT_INFO2_0..5 0x458-0x463 = 0 as the pass condition).
        ///   - Second postbox mail: MON_CODE(0x40c)=1, MON_PARAM(0x40e)=0x1E, counters 0x40a/0x410
        ///     advance together (1->2), STARTED(0x4c0) cleared 1->0, + SCIP.
        /// Without this, the driver's self-test-completion path follows a stale pointer into the
        /// uploaded-code window (0x10000+) and SINTRAN faults in ERRFATAL (unmapped read).
        /// </summary>
        private void RunUploadedSelfTest()
        {
            // RESULT block = no fault (all zero).
            WriteDramWord(0x440, 0); // RESULT_SEMAPHORE
            WriteDramWord(0x456, 0); // RESULT_FOUND_DATA = 0 (no fault)
            for (uint o = 0x458; o <= 0x462; o += 2)
                WriteDramWord(o, 0); // RESULT_INFO2_0..5 = 0


            // 68K clears STARTED after the self-test (STARTED 1 -> 0), then posts the self-test mail.
            WriteDramWord(MB_STARTED, 0);
            _cardStarted = false;
            PostToHost(POST_CODE_SELFTEST, SELFTEST_PARAM); // 0x40c=1, 0x40e=0x1E, bumps 0x40a+0x410, SCIP
            Logger.Log("EthII-HLE uploaded self-test result posted (CODE=1 PARAM=0x1E, STARTED cleared)", Logger.LogLevel.Device);

            // Arm the MBOXH XMSG bring-up: the real card's RTCOMMON now runs its network registration
            // conversation over MBOXH. Preload the *XM-ENNS0 message so the XFWRI step has the real name
            // to send to XROUT (see ENNS0-MBOXH-XMSG-BRINGUP.md). Burst 1 is client-driven (reads replies).
            for (int i = 0; i < MboxhMsgEnns0.Length; i++)
                WriteDramWord(MBOXH_MSGBUF + (uint)(i * 2), MboxhMsgEnns0[i]);
            _mboxhArmed = true;
            ResetBurst1();
            _burst2.Reset();
            _drain.Reset();
            _connAcceptArmed = false;
            _caState = ConnAccState.Recv;
            _caBusy = false;
            _caHandle = 0;
            _caReqMagA = 0;
            _caReqMagD = 0;
            _caSettleLeft = 0;
            _caReceiveArmed = false;
            _caAckPending = false;
            _caIdlePollLeft = 0;
            _caRouteDefine = false;
            _caServerParams = false;
            _snLen = 0;
            // Author the two XSLET accept params into card DRAM scratch (read by the XFWRI steps).
            WriteDramWord(CA_ACCEPT_P1 + 0, 0x0102); WriteDramWord(CA_ACCEPT_P1 + 2, 0x0000); // 01 02 0000 (p1=0)
            WriteDramWord(CA_ACCEPT_P2 + 0, 0x0202); WriteDramWord(CA_ACCEPT_P2 + 2, 0x000A); // 02 02 000A (p2=10)
            WriteDramWord(SN_ACK_BUF + 0, 0x0100); // start-net op1 ACK header: serial 1 | status 0 (XRSOK)
            _burst2Armed = false;
            _burst1DoneTicks = 0;
        }

        /// <summary>Reset the burst-1 XMSG client sequencer (call on card reset and when arming). Clears the
        /// step index, the in-flight flag, and resets the transport so its NEXT post is virgin (NXXTB=0).
        /// The port defaults to the recorded oracle value 4 so a missing/garbled XFOPN reply-readback never
        /// regresses the (previously working) registration - it is overridden only by a valid XFOPN reply.</summary>
        private void ResetBurst1()
        {
            _burst1Done = false;
            _b1Step = 0;
            _b1Busy = false;
            _b1Port = 4; // recorded oracle PORTNO; overridden below by a successful XFOPN
            _mboxhTransport.Reset();
        }

        /// <summary>Advance the burst-1 registration one tick, driven through the real XMSG client. Posts the
        /// byte-verified oracle sequence (MboxhBringup / doc §4) one call at a time, waits for the ND-100
        /// kernel's reply via the transport, and threads the runtime PORTNO returned by XFOPN into the calls
        /// that carry it (XFSND/XFRCV/XFRRE, per Burst1PortReg). This is the honest port of RTCOMMON's
        /// LOC-XMSG bring-up: it reacts to real replies instead of replaying recorded runtime values.</summary>
        // Inter-post settle for burst 1 (same rationale as MboxhReplay.INTER_POST_SETTLE_TICKS): the real
        // card spaces its burst-1 posts so XROUT interleaves its own XFRCV(port 1)/XFDCT calls BETWEEN them.
        // Firing burst 1 back-to-back shifted that interleaving (seen as XFRCV/XFDCT reorders in the ND-100
        // XMSG trace diff), which can change the kernel's message-handle allocation order and leave burst-2's
        // handle 0xE39A in the wrong state (XFMST -13). Spacing burst 1 restores the oracle's interleaving.
        private const int BURST1_SETTLE_TICKS = 50000;
        private int _b1SettleLeft;

        private void DriveBurst1Client()
        {
            if (!_b1Busy)
            {
                // Yield to the ND-100 (XROUT) between burst-1 posts to match the real card's spacing.
                if (_b1SettleLeft > 0) { _b1SettleLeft--; return; }

                if (_b1Step >= MBOXH_MAX_STEPS || _b1Step >= MboxhBringup.Length)
                {
                    _burst1Done = true;
                    Logger.Log($"[ETHHLE-MBOXH] burst1 client complete ({_b1Step} calls, *XM-ENNS0 registration sent)", Logger.LogLevel.Device);
                    return;
                }

                // Split the byte-verified func word into function + option flags, and substitute the real
                // opened port into whichever register carries it for this step.
                MboxhStep s = MboxhBringup[_b1Step];
                XmsgFunction func = (XmsgFunction)(s.Func & 0x003F);
                XmsgOptions opts = (XmsgOptions)(s.Func & 0xFFC0);
                ushort a = s.A, x = s.X;
                if (Burst1PortReg[_b1Step] == PortReg.A) a = _b1Port;
                else if (Burst1PortReg[_b1Step] == PortReg.X) x = _b1Port;

                // Publish the per-call NXLB (local bank) so the element carries the SAME bank context the
                // real card used. The oracle uses bank 0x0010 for the buffer-carrying calls (XFOPN/XFGET/
                // XFWRI/XFREA) then 0x0000 for XFSND/XFRCV/XFREL/XFRRE; the change is what makes PDRIV emit
                // the second XFDBK. Hardcoding 0 (old bug) suppressed it and the ENNS0 registration failed.
                _mboxhTransport.CurrentBank = s.Nxlb;
                _xmsg.Post(func, opts, a, s.D, x, s.Uaddr);
                _b1Busy = true;
                return;
            }

            if (!_xmsg.Poll(out XmsgReply reply))
                return; // ND-100 has not executed this call yet

            if (_xmsg.TimedOut)
            {
                Logger.Log($"[ETHHLE-MBOXH] burst1 step {_b1Step} ({(XmsgFunction)(MboxhBringup[_b1Step].Func & 0x3F)}) TIMEOUT - aborting", Logger.LogLevel.Device);
                _burst1Done = true;
                return;
            }

            // XFOPN returns the assigned PORTNO in A. Trust A directly (it is the documented output and
            // the reply-readback delivers it correctly - verified live: A=4 on the recorded boot). Do NOT
            // gate on ISTAT: the PIOC func-slot ISTAT semantics are unconfirmed (it reads 0x0001 here, not
            // 0), so gating on ISTAT==0 wrongly rejected a valid port. Keep the recorded fallback (4) only
            // if A is an implausible zero.
            XmsgFunction done = (XmsgFunction)(MboxhBringup[_b1Step].Func & 0x3F);
            if (done == XmsgFunction.XFOPN)
            {
                if (reply.A != 0)
                {
                    _b1Port = reply.A;
                    Logger.Log($"[ETHHLE-MBOXH] burst1 XFOPN -> port {_b1Port} (from the ND-100 reply)", Logger.LogLevel.Device);
                }
                else
                {
                    Logger.Log($"[ETHHLE-MBOXH] burst1 XFOPN returned port 0 ({reply}) - keeping recorded port {_b1Port}", Logger.LogLevel.Device);
                }
            }

            Logger.Log($"[ETHHLE-MBOXH] burst1 step {_b1Step} ({done}) {reply}", Logger.LogLevel.Device);
            _b1Step++;
            _b1Busy = false;
            _b1SettleLeft = BURST1_SETTLE_TICKS; // let XROUT interleave before the next burst-1 post
        }

        /// <summary>Behavioral connection-accept SERVER (BURST 3) - the model of the 68K ENCOS firmware's
        /// XSLET accept, driven through the real XmsgClient (NOT a replay table). It parks on XFRRE for the
        /// card's server port; when a real ENNS0-server letter arrives (the DEFINE-NETWORK-CONNECTION
        /// *XM-ENNS0 connect), it threads the LIVE message handle and the requester's LIVE MAGNO through
        /// XFMST -> XFSCM -> XFWRI(accept param 1) -> XFWRI(accept param 2, append) -> XFSND(secure), sending
        /// a FRESH accept (01 02 0000 02 02 000A) to the requester so its XFRCV releases and X-C prints "Ok".
        /// Recipe decoded from the oracle XFSMC descriptor (DOCS\ND_EthernetII_HLE_DEFNETCONN_ORACLE_CAPTURE_
        /// 2026-07-31.md). It OVERWRITES the received message body and XFSNDs it - it never XFRTNs, which is
        /// what avoids the XMSG 23B pool corruption the XFRTN attempts hit. Everything runtime is threaded
        /// live from the replies; nothing is hardcoded or replayed.</summary>
        private void DriveConnAcceptServer()
        {
            if (!_caBusy)
            {
                if (_caSettleLeft > 0) { _caSettleLeft--; return; } // yield to XROUT/PIL=1 between posts

                // Recv is the IDLE LISTEN state. Post a port-4 XFRRE only when a fresh ND->card doorbell has
                // armed it (edge-driven, like the real 68K), NEVER on a free-running tick. While the ND is
                // idle no doorbell arrives, so the card stays silent - matching the oracle's 80 s of quiet
                // instead of the old SCIP flood. The other states (Mst/Smc/SnRead/...) are an in-flight
                // accept sequence and run to completion regardless - only the listen edge is gated.
                if (_caState == ConnAccState.Recv)
                {
                    if (_caReceiveArmed)
                    {
                        _caReceiveArmed = false;                 // consume this doorbell (one XFRRE per fresh ring)
                        _caIdlePollLeft = CA_IDLE_REPOLL_TICKS;  // a prompt post resets the fallback timer
                    }
                    else
                    {
                        // No doorbell pending. Fall back to the GENTLE standing poll so a letter that XROUT
                        // merely ROUTED to our server port (DEFINE-NETWORK-CONNECTION's accept letter, which
                        // rings NO ndint doorbell) is still received. Post at most one XFRRE per
                        // CA_IDLE_REPOLL_TICKS - orders of magnitude below the storm rate.
                        if (_caIdlePollLeft > 0) { _caIdlePollLeft--; return; }
                        _caIdlePollLeft = CA_IDLE_REPOLL_TICKS;
                    }
                    _caAckPending = true;        // swallow the ack-doorbell servicing this XFRRE will raise
                }

                switch (_caState)
                {
                    case ConnAccState.Recv:  // park on the card's server port until a message arrives
                        _mboxhTransport.CurrentBank = 0x0000;
                        _xmsg.PostReceiveRead(_b1Port, CA_RECV_BUF, hdrLen: 0x0004, opts: XmsgOptions.XFWAK);
                        break;
                    case ConnAccState.Mst:   // A = live handle -> reply AD = the requester's MAGNO
                        _mboxhTransport.CurrentBank = 0x0000;
                        _xmsg.PostMessageStatus(_caHandle);
                        break;
                    case ConnAccState.Smc:   // ONE XFSMC multicall = the @0xBFF8 accept recipe (XFSCM/XFWRI/XFWRI/XFSND)
                        // Bank 0x10: the two XFWRI descriptors dereference CA_ACCEPT_P1/P2 as user buffers,
                        // exactly as the working sequential XFWRI steps did. XFSCM/XFSND carry no user buffer.
                        _mboxhTransport.CurrentBank = 0x0010;
                        BuildConnAcceptDescriptors(OwnSysid, _caHandle, _caReqMagA, _caReqMagD);
                        // Outer XFSMC: NCALLS in X, array in user32bitAddress (firmware FUN_0000c044 @0xC1B4).
                        // The handle is carried by descriptor #0 (XFSCM), not the outer call.
                        _xmsg.PostMultiCall(CA_DESC_COUNT, CA_DESC_ARRAY);
                        break;
                    case ConnAccState.SnRead:  // start-net: XFREA the whole received node record to accumulate a remote
                        _mboxhTransport.CurrentBank = 0x0000;
                        _xmsg.PostRead(0, SN_RECV_MAX, 0, SN_RECV_BUF); // A=UADD(0), D=NBYTES, X=DISP(0), buf in uaddr
                        break;
                    case ConnAccState.SnMst:   // start-net: get the directory query's sender MAGNO
                        _mboxhTransport.CurrentBank = 0x0000;
                        _xmsg.PostMessageStatus(_caHandle);
                        break;
                    case ConnAccState.SnSend:  // start-net: compose + XFSND one [0x054A]{0x0102:remote}{0x0202:own} reply
                        // Bank 0x10: the XFWRI descriptor dereferences the reply buffer as a user buffer (as the accept does).
                        _mboxhTransport.CurrentBank = 0x0010;
                        if (_caServerParams)
                        {
                            BuildServerParamsReply(_snHdr, _snLen, DebugPeekDramWord(SN_RECV_BUF + 4));
                            BuildServerParamsReplyDescriptors(_caHandle, _snReqMagA, _snReqMagD, _b1Port);
                            _xmsg.PostMultiCall(SERVER_REPLY_DESC_COUNT, SN_DESC_ARRAY);
                            break;
                        }
                        if (_caRouteDefine)
                        {
                            // DEF-NETWORK-CONN: XFSND the [0x0400] directory reply to the requester (its magic
                            // from SnMst's XFMST) so the command program can build its XSDSY.
                            BuildRouteDefineDirectoryReply(_snHdr, _snLen, OwnSysid);
                            BuildRouteReplyDescriptors(_caHandle, _snReqMagA, _snReqMagD);
                        }
                        else
                        {
                            BuildStartNetDirectoryReply(0x054A, SnGetRemote(_snSendCursor), OwnSysid);
                            BuildStartNetReplyDescriptors(_caHandle, _snReqMagA, _snReqMagD);
                        }
                        _xmsg.PostMultiCall(SN_DESC_COUNT, SN_DESC_ARRAY);
                        break;
                    case ConnAccState.SnAck:   // start-net op1: echo the letter with status=0 (XRSOK), no new params
                        // Bank 0x10: the XFWRI descriptor dereferences SN_ACK_BUF as a user buffer.
                        _mboxhTransport.CurrentBank = 0x0010;
                        WriteStartNetOp1Ack(_snHdr, _snLen);
                        BuildStartNetOp1AckDescriptors(_caHandle, _snReqMagA, _snReqMagD);
                        _xmsg.PostMultiCall(SN_DESC_COUNT, SN_DESC_ARRAY);
                        break;
                }
                _caBusy = true;
                return;
            }

            if (!_xmsg.Poll(out XmsgReply reply))
                return; // ND-100 has not executed this call yet

            if (_xmsg.TimedOut)
            {
                Logger.Log($"[ETHHLE-MBOXH] connacc {_caState} TIMEOUT - re-parking", Logger.LogLevel.Device);
                _caState = ConnAccState.Recv;
                _caBusy = false;
                _caSettleLeft = CA_SETTLE_TICKS;
                return;
            }

            switch (_caState)
            {
                case ConnAccState.Recv:
                    // reply: A=RPORT, D=MESAD(handle), X=NBYTES. An empty park returns no real handle
                    // (D < 0x0100); stay in Recv and re-poll. We reply (fresh accept) ONLY to the conn-to
                    // CONNECTION LETTER (0x28 = 40 bytes -> DEFINE-NETWORK-CONNECTION "Ok"). Any other message
                    // (incl. the 0x1C = 28-byte start-net-server delivery) is consumed-and-IGNORED here.
                    // ATTEMPT 2026-08-09 (reverted): widening this gate to 0x14 so the 0x1C start message got
                    // the SAME accept reply produced "Error in communicating with Network Server" - its
                    // XFMST(0xE385) returned garbage (T=0x0009 instead of T=METYP/magic), so the start-net
                    // reply is NOT the conn-to accept and needs its own content (see ETHII-HLE-PROTOCOL-SPEC.md,
                    // "acceptance gate": a positive server reply, type XMTNO=1 + the card's magic). Gated back
                    // to 0x20..0x40 until that reply is built, so start-net drains cleanly (times out at
                    // started=0, no error) - the known-safe state.
                    //
                    // START-NET DIRECTORY RESPONDER - FIRMWARE MODEL FOUND 2026-08-10d (encos-ser-all-banks-68k.bin,
                    // Ghidra plates applied; write-up: SINTRAN\XMSG\DOC\COSMOS-RE\POCSPROCES-EVENT-DISPATCH-2026-08-10.md
                    // section 5, and skill nd-ethernet-ii section 8f). The 0x1C start-net delivery must NOT get the
                    // edit-in-place accept reply - it drives a PRODUCER/CONSUMER directory server, not a single reply:
                    //   POCSPROCES @0xE52E -> CSEVENTS @0xE24E (event bits 24-31) -> P2 @0xcbcc (directory-letter
                    //   processor: reads name/sysnum, updates dir tables 0x2ab5a/0x1e232, enqueues reply elements) ->
                    //   sender A @0xdc5c (queue 0x1e22e) / sender B @0xdeec (queue 0x2ab52, XROUT seq ctr 0x1e1de) ->
                    //   reply-builder @0xBFF8 -> XFSND one 4-byte param record per element, until port 4 drains.
                    // So the real start-net path is: maintain a (name->sysnum) table, drain reply param records with a
                    // per-conversation sequence counter, loop until port 4 empties -> XROUT prints "started, sysid 9800".
                    // Earlier IDs PROCESSXRO/PocsCommandSubprocessMsgLoop were both wrong (PROCESSXRO = XROUT trace/status).
                    // Classify the received message by its XROUT header word0 (the 4-byte XFRRE left it at
                    // CA_RECV_BUF+0). MEASURED 2026-08-10 from the live boot (the boot is our capture instrument
                    // now the wire capture is gone):
                    //   0x0154 = the *XM-ENNS0 XSLET START-SERVER letter (string p1 "*XM-ENNS0", p3 "ENNS0",
                    //            int p10=1 = op1). An XSLET letter's answer is the STANDARD ACCEPT
                    //            {01 02 0000}{02 02 000A} sent from the server's own port - the SAME edit-in-place
                    //            recipe as a conn-to letter (skill xmsg-decode "a letter's two answers"). So it
                    //            goes through the accept path (Mst -> Smc), NOT the fresh-compose directory path.
                    //   conn-to CONNECTION LETTER (0x20..0x40 bytes) = the same accept path.
                    //   0x0100 node record / 0x0400 directory query = the fresh-compose directory path (SnRead).
                    // (The 2026-08-09 attempt to accept the start message failed only because XFMST returned
                    //  garbage T=0x0009 then; it now returns a valid T=0x0001 A=0x0064 D=0x02FE.)
                    ushort rhdr = reply.D >= 0x0100 ? DebugPeekDramWord(CA_RECV_BUF) : (ushort)0;
                    ushort rlen = reply.D >= 0x0100 ? DebugPeekDramWord(CA_RECV_BUF + 2) : (ushort)0;
                    PortLetterKind letterKind = ClassifyPortLetter(reply.D, rhdr, rlen, reply.X);
                    if (letterKind == PortLetterKind.RouteDefine)
                    {
                        // DEF-NETWORK-CONN route-define letter (XSLET op2). ORACLE-VERIFIED (2026-08-11,
                        // oracle-startnet-device.txt): the real card just RECEIVES + ACCEPTS this letter and
                        // re-parks, sending NO reply. The XFMST-accept makes the kernel deliver its [0x0400]
                        // directory ack to the requester, and the PRIVILEGED ND-100 command program then reads
                        // that and itself builds+sends the XSDSY [0x054A]{target}{own} to XROUT -> [0x0500] OK.
                        // A CARD-built XSDSY is unprivileged (XROUT rejects it, XRPRV=0x0A); the conn-to accept
                        // reply makes the command read "Unknown name". So the card must do XFREA (establish the
                        // message) then XFMST (accept) then re-park with NO send. Route through SnRead -> SnMst:
                        // with op2 and no accumulated remote, SnMst drains (re-parks) right after the XFMST. The
                        // XFREA is REQUIRED - a bare XFMST on the poll-received letter returns empty magic
                        // (run-122404: D=0 X=0) so the kernel never fires the ack. Same size (0x28) as a conn-to
                        // letter, so this must match BEFORE isConnectLetter below.
                        _caHandle = reply.D;
                        _caRouteDefine = true;
                        Logger.Log($"[ETHHLE-MBOXH] connacc RECV route-define letter hdr=0x{rhdr:X4} handle=0x{_caHandle:X4} nbytes=0x{reply.X:X4} - XFREA+XFMST-accept then XFSND [0x0400] directory reply", Logger.LogLevel.Device);
                        _caState = ConnAccState.SnRead;
                        _caBusy = false;
                        _caSettleLeft = CA_SETTLE_TICKS;
                        return;
                    }
                    if (letterKind == PortLetterKind.ConnectLetter)
                    {
                        _caHandle = reply.D;
                        Logger.Log($"[ETHHLE-MBOXH] connacc RECV conn-to letter hdr=0x{rhdr:X4} handle=0x{_caHandle:X4} nbytes=0x{reply.X:X4} - building accept", Logger.LogLevel.Device);
                        _caState = ConnAccState.Mst;
                        break;
                    }
                    if (letterKind == PortLetterKind.ServerParams)
                    {
                        // XROUT's server-parameter letter: read it, get the sender magic, answer it (firmware
                        // class-1 handler 0xD1FC: XFREA word 2, XFMST, then the header + name multicall).
                        _caHandle = reply.D;
                        _caServerParams = true;
                        Logger.Log($"[ETHHLE-MBOXH] connacc RECV server-parameter letter hdr=0x{rhdr:X4} handle=0x{_caHandle:X4} nbytes=0x{reply.X:X4} - reading it", Logger.LogLevel.Device);
                        _caState = ConnAccState.SnRead;
                        _caBusy = false;
                        _caSettleLeft = CA_SETTLE_TICKS;
                        return;
                    }
                    if (letterKind == PortLetterKind.StartNetRecord)
                    {
                        // start-net XROUT command/directory letter (0x0154 = *XM-ENNS0 op letter; 0x0100 node
                        // record; 0x0400 query). Read the whole record so SnRead can pull the op selector (int
                        // param 10) and reply per the firmware op-table (op1 -> status-OK echo; op2 -> own sysid;
                        // op0x15 -> directory), decoded from the tag-0x0A op switch @0xCDC8.
                        _caHandle = reply.D;
                        Logger.Log($"[ETHHLE-MBOXH] start-net RECV command/directory msg hdr=0x{rhdr:X4} handle=0x{_caHandle:X4} nbytes=0x{reply.X:X4} - reading full record", Logger.LogLevel.Device);
                        _caState = ConnAccState.SnRead;
                        _caBusy = false;
                        _caSettleLeft = CA_SETTLE_TICKS;
                        return;
                    }
                    if (reply.D >= 0x0100)
                        Logger.Log($"[ETHHLE-MBOXH] start-net drained msg hdr=0x{rhdr:X4} handle=0x{reply.D:X4} nbytes=0x{reply.X:X4} (no action)", Logger.LogLevel.Device);
                    // Empty (or no-action) receive: re-park in Recv and go SILENT. Do NOT re-arm a timer -
                    // the next XFRRE waits for a FRESH ND->card doorbell (edge-driven), so an idle ND leaves
                    // the card quiet instead of the old CA_SETTLE_TICKS self-poll flood. _caReceiveArmed was
                    // already consumed at post; _caAckPending is set, so the ND's ack for THIS empty XFRRE is
                    // swallowed and cannot re-trigger us.
                    _caBusy = false;                 // re-park (state stays Recv)
                    return;
                case ConnAccState.Mst:
                    _caReqMagA = reply.A; // requester MAGNO high (system)
                    _caReqMagD = reply.D; // requester MAGNO low (port-word)
                    Logger.Log($"[ETHHLE-MBOXH] connacc XFMST -> requester MAGNO 0x{reply.A:X4}{reply.D:X4} (nbytes 0x{reply.X:X4})", Logger.LogLevel.Device);
                    _caState = ConnAccState.Smc;
                    break;
                case ConnAccState.Smc:
                    // XFSMC returns T/A/D/X of the LAST executed sub-call (here XFSND|XFSEC); it stops at the
                    // first sub-call returning status <= 0, so a bad reply.T here means an earlier descriptor failed.
                    Logger.Log($"[ETHHLE-MBOXH] connacc XFSMC accept multicall -> dest 0x{_caReqMagA:X4}{_caReqMagD:X4} sysid 0x{OwnSysid:X4} ({reply}); re-parking for the next letter", Logger.LogLevel.Device);
                    _caState = ConnAccState.Recv;
                    break;
                case ConnAccState.SnRead:
                    // reply.D = NBYTES actually read (XFREA). Hex-log the whole record (our capture instrument),
                    // accumulate any remote, pull the op selector (int param 10), then get the sender magic.
                    int snNb = reply.D;
                    Logger.Log($"[ETHHLE-MBOXH] start-net RECORD {snNb} bytes: {SnDumpRecordHex(snNb)}", Logger.LogLevel.Device);
                    ushort snHdr = DebugPeekDramWord(SN_RECV_BUF);
                    // The 0x0081 letter is not in the XROUT parameter layout: never read a remote out of it.
                    bool snAdded = !_caServerParams && SnAccumulateFromRecordDram(snNb);
                    if (snAdded)
                        Logger.Log($"[ETHHLE-MBOXH] start-net accumulated remote (now {_snRemoteCount})", Logger.LogLevel.Device);
                    bool snHasOp = TryReadXroutIntParamDram(10, snNb, out _snOp); // int param 10 (tag 0x0A) = the XROUT op selector
                    _snHdr = snHdr;
                    _snLen = DebugPeekDramWord(SN_RECV_BUF + 2); // the reply keeps the letter's length word
                    // 0x0441 = the DEF-NETWORK-CONN route-define letter (op2). Route it to SnMst so the card does
                    // XFMST-accept; with op2 and no accumulated remote, SnMst drains (re-parks) and sends nothing -
                    // the XFMST-accept alone makes the kernel deliver its [0x0400] ack so the command builds the XSDSY.
                    if (_caServerParams)
                    {
                        Logger.Log($"[ETHHLE-MBOXH] server-parameter letter {SnDumpRecordHex(snNb)} - getting sender magic", Logger.LogLevel.Device);
                        _caState = ConnAccState.SnMst;
                    }
                    else if (snHdr == 0x0400 || snHdr == 0x0441 || (IsXroutRequest(snHdr) && snHasOp))
                    {
                        Logger.Log($"[ETHHLE-MBOXH] start-net LETTER hdr=0x{snHdr:X4} op={_snOp} remotes={_snRemoteCount} - getting sender magic", Logger.LogLevel.Device);
                        _caState = ConnAccState.SnMst;
                    }
                    else
                    {
                        // A node record (0x0100) we just accumulated - no reply needed, re-park.
                        _caState = ConnAccState.Recv;
                    }
                    break;
                case ConnAccState.SnMst:
                    // XFMST reply AD = the letter sender's MAGNO (the XROUT kernel) to XFSND our reply to.
                    _snReqMagA = reply.A;
                    _snReqMagD = reply.D;
                    if (_caServerParams)
                    {
                        Logger.Log($"[ETHHLE-MBOXH] server-parameter letter from MAGNO 0x{reply.A:X4}{reply.D:X4}; sending header + server name", Logger.LogLevel.Device);
                        _caState = ConnAccState.SnSend;
                        break;
                    }
                    if (_caRouteDefine)
                    {
                        // DEF-NETWORK-CONN: XFMST accepted the letter and gave us the requester magic. Now XFSND
                        // the [0x0400] directory reply back to the requester so it can build its XSDSY.
                        Logger.Log($"[ETHHLE-MBOXH] route-define XFMST-accept (requester MAGNO 0x{reply.A:X4}{reply.D:X4}); sending [0x0400] directory reply", Logger.LogLevel.Device);
                        _caState = ConnAccState.SnSend;
                        break;
                    }
                    // Route by the op selector (firmware tag-0x0A op switch @0xCDC8): op1/op3 = a status-OK echo
                    // ack (no params, no remotes needed); other ops = the directory reply per known remote.
                    if (_snOp == 1 || _snOp == 3)
                    {
                        Logger.Log($"[ETHHLE-MBOXH] start-net XFMST -> MAGNO 0x{reply.A:X4}{reply.D:X4}; op{_snOp} -> status-OK ack", Logger.LogLevel.Device);
                        _caState = ConnAccState.SnAck;
                        break;
                    }
                    if (_snRemoteCount == 0)
                    {
                        Logger.Log($"[ETHHLE-MBOXH] start-net op{_snOp} but no remotes known yet - draining (magic 0x{reply.A:X4}{reply.D:X4})", Logger.LogLevel.Device);
                        _caState = ConnAccState.Recv;
                        break;
                    }
                    if (_snSendCursor >= _snRemoteCount) _snSendCursor = 0; // round-robin across successive queries
                    Logger.Log($"[ETHHLE-MBOXH] start-net XFMST -> MAGNO 0x{reply.A:X4}{reply.D:X4}; op{_snOp} replying remote[{_snSendCursor}]=0x{SnGetRemote(_snSendCursor):X4}", Logger.LogLevel.Device);
                    _caState = ConnAccState.SnSend;
                    break;
                case ConnAccState.SnSend:
                    if (_caServerParams)
                    {
                        Logger.Log($"[ETHHLE-MBOXH] server-parameter answer sent -> 0x{_snReqMagA:X4}{_snReqMagD:X4} ({reply}); re-parking", Logger.LogLevel.Device);
                        _caServerParams = false;
                        _caState = ConnAccState.Recv;
                        break;
                    }
                    if (_caRouteDefine)
                    {
                        // [0x0400] directory reply sent to the requester. The command program now builds its XSDSY
                        // ([0x054A]) to XROUT -> [0x0500] OK -> DEFINE-NETWORK-CONNECTION returns "Ok". Re-park.
                        Logger.Log($"[ETHHLE-MBOXH] route-define [0x0400] reply sent -> requester 0x{_snReqMagA:X4}{_snReqMagD:X4} ({reply}); re-parking", Logger.LogLevel.Device);
                        _caRouteDefine = false;
                        _caState = ConnAccState.Recv;
                        break;
                    }
                    // One [0x054A]{0x0102:remote}{0x0202:own} reply sent. Advance the cursor and re-park; the
                    // kernel drives the next query (or acks) - loop until port 4 drains -> "started, sysid 9800".
                    Logger.Log($"[ETHHLE-MBOXH] start-net reply sent remote[{_snSendCursor}]=0x{SnGetRemote(_snSendCursor):X4} own 0x{OwnSysid:X4} -> dest 0x{_snReqMagA:X4}{_snReqMagD:X4} ({reply})", Logger.LogLevel.Device);
                    _snSendCursor++;
                    _caState = ConnAccState.Recv;
                    break;
                case ConnAccState.SnAck:
                    // op1 status-OK ack sent (XFSCM/XFWRI[0x0100]/XFSND). ISTAT>0 = the send succeeded.
                    Logger.Log($"[ETHHLE-MBOXH] start-net op{_snOp} ack sent -> dest 0x{_snReqMagA:X4}{_snReqMagD:X4} ({reply}); re-parking", Logger.LogLevel.Device);
                    _caState = ConnAccState.Recv;
                    break;
            }
            _caBusy = false;
            _caSettleLeft = CA_SETTLE_TICKS;
        }

        /// <summary>The card's OWN COSMOS virtual sysid = 9800 + thumbwheel. COSMOS reserves 9800-9803 for the
        /// Ethernet interfaces (skill nd-ethernet-ii sec 5), so thumbwheel 0 = 9800 = 0x2648. This is the identity
        /// the @0xBFF8 builder stamps into its XFSCM and XFSND descriptors (the 0x1E21A global, written low16 at
        /// @0xC0B0/@0xC1AC), which is exactly what makes the accept node-invariant instead of a node-100 replay.</summary>
        internal ushort OwnSysid => (ushort)(9800 + _thumbwheel);

        /// <summary>Fill the burst-3 XFSMC descriptor array in card DRAM at <see cref="CA_DESC_ARRAY"/> - the
        /// @0xBFF8 firmware accept recipe carved from encos-ser-all-banks-68k.bin (skill nd-ethernet-ii sec 8b).
        /// Four PIOCOS 12-byte blocks [T, A, D, X, user32bitAddress], which is the block format XFSMC documents
        /// (COSMOS Programmer Guide ND-60.164.3 sec 4.2, page 296):
        /// <code>
        ///   #  T                 A       D          X             user32bitAddress
        ///   0  8    XFSCM        handle  0          0             0
        ///   1  7    XFWRI        0       4 (len)    0     (disp)  CA_ACCEPT_P1
        ///   2  7    XFWRI        0       4 (len)    0xFFFF(disp)  CA_ACCEPT_P2
        ///   3  0x020C XFSND|SEC  magHi   magLo      0 (port)      0
        /// </code>
        /// The received letter is the task-current message (XFSCM #0), the two XFWRI edit it in place, and XFSND
        /// SECURE returns it to the requester's live MAGNO - echo everything, overwrite only what the XFWRI cover.
        /// The carve's optional XFREA (its entry 2) is not needed for the accept, so this is a 4-descriptor
        /// instance of the same builder. Exposed internal so a unit test can assert the exact descriptor bytes
        /// against the carve without a 12-minute boot.</summary>
        internal void BuildConnAcceptDescriptors(ushort ownSysid, ushort handle, ushort magA, ushort magD)
        {
            // #0 XFSCM (8): set the received letter as the task-current message (A = the live handle). D and X
            // are 0: the @0xBFF8 firmware stamps identity in D for the CARD's PIOCOS XMSG, but our HLE posts to
            // the ND-100 SINTRAN XMSG which reads D as a port -> D=ownSysid returned XEIPN (-22), MEASURED live
            // 2026-08-10 (the XFSMC stopped at this descriptor, echoing A=handle D=0x2648). The accept content
            // does not carry the sysid anyway ({01 02 0000}{02 02 000A}), so identity is not needed here.
            WriteConnAcceptDesc(0, (ushort)XmsgFunction.XFSCM, handle, 0, 0, 0);
            // #1 XFWRI (7): overwrite accept param 1 (01 02 0000) at displacement 0.
            WriteConnAcceptDesc(1, (ushort)XmsgFunction.XFWRI, 0, 4, 0x0000, CA_ACCEPT_P1);
            // #2 XFWRI (7): append accept param 2 (02 02 000A) at displacement -1 (current displacement).
            WriteConnAcceptDesc(2, (ushort)XmsgFunction.XFWRI, 0, 4, 0xFFFF, CA_ACCEPT_P2);
            // #3 XFSND|XFSEC (0x020C): send the edited message SECURE to the requester's MAGNO. X = the local
            // SENDING port (0 = the task's default port = the port the card opened via XFOPN). It is NOT the
            // identity: the @0xBFF8 firmware recipe stamps identity in X for the CARD's PIOCOS XMSG, but our HLE
            // posts XFSND to the ND-100 SINTRAN XMSG (via MON 200), which reads X as PORTNO - X=ownSysid there
            // returns XEIPN (-22, illegal port number), MEASURED live 2026-08-10 on the *XM-ENNS0 accept.
            WriteConnAcceptDesc(3, XmsgClient.FuncWord(XmsgFunction.XFSND, XmsgOptions.XFSEC), magA, magD, 0, 0);
        }

        /// <summary>Compose the start-net DIRECTORY REPLY record into card DRAM at <see cref="SN_REPLY_BUF"/>
        /// and return its byte length (the XFWRI length the caller sends). Unlike the conn-to accept (which edits
        /// the received message in place, <see cref="BuildConnAcceptDescriptors"/>), the start-net reply is
        /// FRESHLY COMPOSED: the card receives a large 0x0400 directory query and answers with a small, different
        /// 0x054A record written to a SEPARATE buffer (oracle capture: recv @0x1D30 [0x0400][0x0024]{36B} ->
        /// send @0x1E30 [0x054A][0x0008]{12B}). Six 16-bit words, big-endian:
        /// <code>
        ///   word0 = header       XROUT header serial|service; round 1 = 0x054A (serial 5 | service 0x4A XSDSY)
        ///   word1 = 0x0008       param byte length = 8 (two 4-byte int params)
        ///   word2 = 0x0102       param 1, len 2 (int)
        ///   word3 = echoedSysno  the SECOND system's number, echoed verbatim from the received query (e.g. 0x45B8)
        ///   word4 = 0x0202       param 2, len 2 (int)
        ///   word5 = ownSysid     OUR sysid, stamped from identity (9800 + thumbwheel), never hardcoded
        /// </code>
        /// See ETHII-HLE-PROTOCOL-SPEC.md "CORRECTION 2026-08-10d" and skill nd-ethernet-ii sec 8f. Exposed
        /// internal so a unit test can pin the exact record bytes to the capture without a 12-minute boot.</summary>
        internal int BuildStartNetDirectoryReply(ushort header, ushort echoedSysno, ushort ownSysid)
        {
            WriteDramWord(SN_REPLY_BUF + 0, header);       // XROUT header (serial | service)
            WriteDramWord(SN_REPLY_BUF + 2, 0x0008);       // param byte length = 8 (two 4-byte int params)
            WriteDramWord(SN_REPLY_BUF + 4, 0x0102);       // param 1, len 2 (int)
            WriteDramWord(SN_REPLY_BUF + 6, echoedSysno);  // echoed second-system number (verbatim)
            WriteDramWord(SN_REPLY_BUF + 8, 0x0202);       // param 2, len 2 (int)
            WriteDramWord(SN_REPLY_BUF + 10, ownSysid);    // our sysid, stamped from identity
            return SN_REPLY_BYTES;
        }

        /// <summary>Compose the DEF-NETWORK-CONN reply (op2) into <see cref="ROUTE_REPLY_BUF"/> and return its
        /// byte length: the letter's header with the status byte cleared, its length word as received, then the
        /// one parameter the firmware adds at 0xCE10, {0x11: own sysid}. See <see cref="ROUTE_REPLY_BUF"/>.</summary>
        /// <summary>Compose the answer to XROUT's server-parameter letter 0x0081 into
        /// <see cref="SERVER_REPLY_BUF"/> and return its byte length (13). Firmware class-1 handler, carved
        /// 2026-11-23 from encos-ser-all-banks-68k.bin:
        /// <list type="bullet">
        /// <item><description>0xD240: the letter's word 1 (0x2648) is stored at 0x1E222, the own sysid the
        /// route-define reply later carries; this card takes the same value from its thumbwheel
        /// (<see cref="OwnSysid"/>).</description></item>
        /// <item><description>0xD256..0xD290: word 2 is read into 0x1E1DC; 0xD296: if it is at most 0x514 the
        /// status byte is cleared and the server is marked up (0x1E224 = 1), otherwise the status is 0x2B.</description></item>
        /// <item><description>0xD2C2..0xD2E2: the answer is the letter's 4-byte header followed by the 9-byte
        /// server name at 0x1E210 - "*XM-ENNS0" copied from ROM 0x2D282 at 0xCCF0, with the PIOC number added to
        /// the last character at 0xCD26. This card uses its thumbwheel for that number.</description></item>
        /// </list></summary>
        /// <param name="letterHeader">Word 0 of the letter (0x0081).</param>
        /// <param name="letterWord1">Word 1 of the letter, sent back unchanged.</param>
        /// <param name="letterWord2">Word 2 of the letter, checked against 0x514.</param>
        /// <returns>The byte length of the answer.</returns>
        internal int BuildServerParamsReply(ushort letterHeader, ushort letterWord1, ushort letterWord2)
        {
            ushort header = letterWord2 <= SERVER_PARAM_WORD2_MAX
                ? StartNetAckHeader(letterHeader)
                : (ushort)((letterHeader & 0xFF00) | XROUT_STATUS_REFUSED);
            WriteDramWord(SERVER_REPLY_BUF + 0, header);
            WriteDramWord(SERVER_REPLY_BUF + 2, letterWord1);
            // "*XM-ENNS" + ('0' + PIOC number), big-endian bytes as the firmware keeps them at 0x1E210.
            WriteDramWord(SERVER_REPLY_BUF + 4, 0x2A58);  // "*X"
            WriteDramWord(SERVER_REPLY_BUF + 6, 0x4D2D);  // "M-"
            WriteDramWord(SERVER_REPLY_BUF + 8, 0x454E);  // "EN"
            WriteDramWord(SERVER_REPLY_BUF + 10, 0x4E53); // "NS"
            WriteDramWord(SERVER_REPLY_BUF + 12, (ushort)((0x30 + _thumbwheel) << 8)); // '0' + n, then an unsent byte
            return SERVER_REPLY_HEADER_BYTES + SERVER_REPLY_NAME_BYTES;
        }

        /// <summary>Build the multicall that sends the 0x0081 answer, as the firmware's array at 0x1D38A does
        /// (oracle device log 2026-11-23):
        /// <code>
        ///   #  T                 A       D       X          user32bitAddress
        ///   0  8    XFSCM        handle  0       0          0                    the letter, made current
        ///   1  7    XFWRI        0       4       0  (disp)  SERVER_REPLY_BUF     the 4-byte header
        ///   2  7    XFWRI        0       9       0xFFFF     SERVER_REPLY_BUF + 4 the name, appended
        ///   3  0x020C XFSND|SEC  magA    magD    port       0                    back to the sender, from the server port
        /// </code>
        /// The firmware's first XFWRI has A = 0xFFFF; what A means for XFWRI with a 32-bit user address is not
        /// known, so this card keeps the A = 0 its other XFWRI descriptors use.</summary>
        internal void BuildServerParamsReplyDescriptors(ushort handle, ushort magA, ushort magD, ushort sendingPort)
        {
            WriteXfsmcDesc(SN_DESC_ARRAY, 0, (ushort)XmsgFunction.XFSCM, handle, 0, 0, 0);
            WriteXfsmcDesc(SN_DESC_ARRAY, 1, (ushort)XmsgFunction.XFWRI, 0, SERVER_REPLY_HEADER_BYTES, 0x0000, SERVER_REPLY_BUF);
            WriteXfsmcDesc(SN_DESC_ARRAY, 2, (ushort)XmsgFunction.XFWRI, 0, SERVER_REPLY_NAME_BYTES, 0xFFFF, SERVER_REPLY_BUF + SERVER_REPLY_HEADER_BYTES);
            // X = the sending port: the firmware sends this answer from the server port its XFRRE parked on
            // (X=0x0005 in its array, oracle 2026-11-23), not from the task's default port (X=0).
            WriteXfsmcDesc(SN_DESC_ARRAY, 3, XmsgClient.FuncWord(XmsgFunction.XFSND, XmsgOptions.XFSEC), magA, magD, sendingPort, 0);
        }

        internal int BuildRouteDefineDirectoryReply(ushort letterHeader, ushort letterLength, ushort ownSysid)
        {
            WriteDramWord(ROUTE_REPLY_BUF + 0, StartNetAckHeader(letterHeader)); // 0x0441 -> 0x0400: status cleared
            WriteDramWord(ROUTE_REPLY_BUF + 2, letterLength);                    // length word left as received
            WriteDramWord(ROUTE_REPLY_BUF + 4, 0x1102);                          // param tag 0x11, length 2
            WriteDramWord(ROUTE_REPLY_BUF + 6, ownSysid);                        // own sysid
            return ROUTE_REPLY_BYTES;
        }

        /// <summary>Build the start-net XFSMC SEND descriptor array at <see cref="SN_DESC_ARRAY"/> - the transport
        /// for the freshly-composed directory reply (content built by <see cref="BuildStartNetDirectoryReply"/> at
        /// <see cref="SN_REPLY_BUF"/>). Same XFSMC shape as the accept, but ONE XFWRI of the whole 12-byte reply
        /// record (not two 4-byte params), because start-net composes a fresh record and writes it over the
        /// current (received) message before sending. Three PIOCOS 12-byte blocks [T, A, D, X, user32bitAddress]:
        /// <code>
        ///   #  T                 A       D       X             user32bitAddress
        ///   0  8    XFSCM        handle  0       0             0            set the received query current
        ///   1  7    XFWRI        0       12(len) 0     (disp)  SN_REPLY_BUF overwrite it with the composed record
        ///   2  0x020C XFSND|SEC  magA    magD    0             0            send back to the sender magic (XFMST)
        /// </code>
        /// The XFSND word 0x020C matches the firmware @0xBFF8 builder (move.w #$c then bset #9 = XFSND|XFSEC);
        /// the sender magic (magA/magD) is threaded LIVE from XFMST(A=0xFFFF), never hardcoded. Exposed internal
        /// so a unit test can pin the exact descriptor bytes without a 12-minute boot.</summary>
        internal void BuildStartNetReplyDescriptors(ushort handle, ushort magA, ushort magD)
        {
            // #0 XFSCM (8): set the received directory query as the task-current message.
            WriteXfsmcDesc(SN_DESC_ARRAY, 0, (ushort)XmsgFunction.XFSCM, handle, 0, 0, 0);
            // #1 XFWRI (7): overwrite the current message with the whole composed 12-byte reply record at disp 0.
            WriteXfsmcDesc(SN_DESC_ARRAY, 1, (ushort)XmsgFunction.XFWRI, 0, SN_REPLY_BYTES, 0x0000, SN_REPLY_BUF);
            // #2 XFSND|XFSEC (0x020C): send the reply SECURE to the sender magic captured from XFMST(A=0xFFFF).
            WriteXfsmcDesc(SN_DESC_ARRAY, 2, XmsgClient.FuncWord(XmsgFunction.XFSND, XmsgOptions.XFSEC), magA, magD, 0, 0);
        }

        /// <summary>Build the XFSMC SEND descriptor array for the DEF-NETWORK-CONN [0x0400] directory reply -
        /// same shape as <see cref="BuildStartNetReplyDescriptors"/> but XFWRI the 8-byte <see cref="ROUTE_REPLY_BUF"/>
        /// record and XFSND it SECURE to the requester magic (from SnMst's XFMST). XFSCM(handle) makes the received
        /// [0x0441] letter task-current, XFWRI overwrites its body with the [0x0400] reply, XFSND returns it.</summary>
        internal void BuildRouteReplyDescriptors(ushort handle, ushort magA, ushort magD)
        {
            WriteXfsmcDesc(SN_DESC_ARRAY, 0, (ushort)XmsgFunction.XFSCM, handle, 0, 0, 0);
            WriteXfsmcDesc(SN_DESC_ARRAY, 1, (ushort)XmsgFunction.XFWRI, 0, ROUTE_REPLY_BYTES, 0x0000, ROUTE_REPLY_BUF);
            WriteXfsmcDesc(SN_DESC_ARRAY, 2, XmsgClient.FuncWord(XmsgFunction.XFSND, XmsgOptions.XFSEC), magA, magD, 0, 0);
        }

        /// <summary>Read the XROUT record header word (word0 = serial&lt;&lt;8 | service) from a record in
        /// message-buffer form - the form XFWRI/XFREA use: word0 = header, word1 = param byte-length, then the
        /// {tag, value} parameter blocks (COSMOS Programmer Guide ND-60.164.3 app B; xmsg-decode skill). e.g.
        /// 0x054A = serial 5 | service 0x4A (XSDSY), 0x0400 = a directory query, 0x0100 = a node record.</summary>
        internal static ushort ParseXroutHeader(ReadOnlySpan<byte> record)
            => record.Length >= 2 ? (ushort)((record[0] << 8) | record[1]) : (ushort)0;

        /// <summary>Find the first INT parameter numbered <paramref name="paramNum"/> in an XROUT record
        /// (message-buffer form) and return its 16-bit value. A param tag is {byte0 = SIGNED param number
        /// (positive = int, negative = string), byte1 = length in bytes}; an int param is len 2 = one word.
        /// String params (negative number) are skipped with their length rounded up to even (ND word alignment).
        /// Big-endian throughout (the ND-100 is a 16-bit word machine). Returns false if not found/malformed.</summary>
        internal static bool TryGetXroutIntParam(ReadOnlySpan<byte> record, byte paramNum, out ushort value)
        {
            value = 0;
            if (record.Length < 4) return false;
            int byteLen = (record[2] << 8) | record[3];   // word1 = param-section length in bytes
            int end = 4 + byteLen;                          // params run from offset 4 for byteLen bytes
            if (end > record.Length) end = record.Length;   // clamp to what we actually hold
            int pos = 4;
            while (pos + 2 <= end)
            {
                sbyte pnum = (sbyte)record[pos];            // signed: >0 int param N, <0 string param -N
                int plen = record[pos + 1];                 // value length in bytes
                pos += 2;
                if (pnum > 0)                               // INT parameter
                {
                    if ((byte)pnum == paramNum && plen >= 2 && pos + 2 <= end)
                    {
                        value = (ushort)((record[pos] << 8) | record[pos + 1]);
                        return true;
                    }
                    pos += plen;                            // step over the int value (len 2 normally)
                }
                else                                        // STRING parameter - skip, word-aligned
                {
                    pos += (plen + 1) & ~1;                 // round the length up to even
                }
                if (plen == 0) break;                       // guard against a zero-length spin
            }
            return false;
        }

        /// <summary>Record a remote system number learned from a received directory record. Deduplicates,
        /// ignores 0 and our own sysid, and caps at <see cref="SN_MAX_REMOTES"/>. Returns true if newly added.</summary>
        internal bool SnAddRemote(ushort sysno)
        {
            if (sysno == 0 || sysno == OwnSysid) return false;
            for (int i = 0; i < _snRemoteCount; i++)
                if (_snRemotes[i] == sysno) return false;   // already known
            if (_snRemoteCount >= SN_MAX_REMOTES) return false;
            _snRemotes[_snRemoteCount++] = sysno;
            return true;
        }

        /// <summary>Parse a received directory record and, if it carries a remote system number, accumulate it.
        /// A [0x0100] node record carries the remote sysno as INT param 2 (capture:
        /// [0x0100][0x0004]{0x0202:0x45B8} = D2XX). Returns true if a remote was newly added.</summary>
        internal bool SnAccumulateFromRecord(ReadOnlySpan<byte> record)
        {
            if (TryGetXroutIntParam(record, 2, out ushort sysno))
                return SnAddRemote(sysno);
            return false;
        }

        /// <summary>Copy <paramref name="nbytes"/> of a just-XFREA'd record out of card DRAM at
        /// <see cref="SN_RECV_BUF"/> and accumulate any remote sysno it carries. Big-endian words.</summary>
        private bool SnAccumulateFromRecordDram(int nbytes)
        {
            if (nbytes < 4) return false;
            if (nbytes > SN_RECV_MAX) nbytes = SN_RECV_MAX;
            Span<byte> buf = stackalloc byte[SN_RECV_MAX];
            for (int i = 0; i < nbytes; i += 2)
            {
                ushort w = DebugPeekDramWord(SN_RECV_BUF + (uint)i);
                buf[i] = (byte)(w >> 8);
                if (i + 1 < nbytes) buf[i + 1] = (byte)(w & 0xFF);
            }
            return SnAccumulateFromRecord(buf.Slice(0, nbytes));
        }

        /// <summary>Format the first <paramref name="nbytes"/> of the record in <see cref="SN_RECV_BUF"/> as a
        /// hex string (space-separated words) for the device log - the boot's capture of the real wire record.</summary>
        private string SnDumpRecordHex(int nbytes)
        {
            if (nbytes < 0) nbytes = 0;
            if (nbytes > SN_RECV_MAX) nbytes = SN_RECV_MAX;
            System.Text.StringBuilder sb = new System.Text.StringBuilder(nbytes * 3);
            for (int i = 0; i < nbytes; i += 2)
            {
                ushort w = DebugPeekDramWord(SN_RECV_BUF + (uint)i);
                sb.Append(w.ToString("X4"));
                sb.Append(' ');
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>Number of remotes accumulated so far (for the responder to iterate one reply per remote).</summary>
        internal int SnRemoteCount => _snRemoteCount;

        /// <summary>The <paramref name="i"/>-th accumulated remote system number.</summary>
        internal ushort SnGetRemote(int i) => _snRemotes[i];

        /// <summary>Clear the accumulated remote directory (called when a fresh start-net sync begins).</summary>
        internal void SnResetRemotes() => _snRemoteCount = 0;

        /// <summary>Write the 4-byte op1 ack into <see cref="SN_ACK_BUF"/>: the letter's header with the status
        /// byte cleared, and its length word as received (firmware 0xCDF0: clr.b status, no parameters).</summary>
        internal void WriteStartNetOp1Ack(ushort letterHeader, ushort letterLength)
        {
            WriteDramWord(SN_ACK_BUF + 0, StartNetAckHeader(letterHeader));
            WriteDramWord(SN_ACK_BUF + 2, letterLength);
        }

        /// <summary>Build the start-net OP1 ACK XFSMC array at <see cref="SN_DESC_ARRAY"/>. op1's reply is the
        /// received XROUT command letter echoed back with byte 1 (status) cleared to 0 (XRSOK) and no new params
        /// (firmware tag-0x0A op switch @0xCDC8: op1 = clr.b status, param length 0). We XFSCM the received
        /// message current, XFWRI the 4-byte header at disp 0 (the message is then 4 bytes long, no parameters),
        /// then XFSND|XFSEC it back to the sender magic.
        /// <code>
        ///   #  T                 A       D       X          user32bitAddress
        ///   0  8    XFSCM        handle  0       0          0             set the received letter current
        ///   1  7    XFWRI        0       4(len)  0  (disp)  SN_ACK_BUF    [header, status 0][length as received]
        ///   2  0x020C XFSND|SEC  magA    magD    0          0             send the status-OK letter back
        /// </code></summary>
        internal void BuildStartNetOp1AckDescriptors(ushort handle, ushort magA, ushort magD)
        {
            WriteXfsmcDesc(SN_DESC_ARRAY, 0, (ushort)XmsgFunction.XFSCM, handle, 0, 0, 0);
            WriteXfsmcDesc(SN_DESC_ARRAY, 1, (ushort)XmsgFunction.XFWRI, 0, 4, 0x0000, SN_ACK_BUF);
            WriteXfsmcDesc(SN_DESC_ARRAY, 2, XmsgClient.FuncWord(XmsgFunction.XFSND, XmsgOptions.XFSEC), magA, magD, 0, 0);
        }

        /// <summary>Where a message received on the card's server port goes, from the XFRRE reply
        /// (<paramref name="mesad"/> = message handle, <paramref name="nbytes"/> = its length) and the XROUT
        /// header word left in the receive buffer (byte 0 = serial number, byte 1 = service or status).</summary>
        internal enum PortLetterKind { Empty, RouteDefine, ConnectLetter, StartNetRecord, ServerParams, Drain }

        /// <summary>Sort a received message (see <see cref="PortLetterKind"/>). A start-net command letter is
        /// recognised by being a REQUEST (service byte not 0), whatever its serial number and service code:
        /// X-C sends the same op1 START letter as <c>0x0154</c> (serial 1, service 0x54) when the ENNS0 program
        /// was loaded first with RT ENNS0, and as <c>0x0141</c> (serial 1, service 0x41) when START-NETWORK-SERVER
        /// starts the program itself ("will try to start him now"). The real 68000 card answers the 0x0141 letter
        /// (ETHII-ORACLE-STARTNET-CAPTURE-2026-08-09.log, 11:59:49.450: the status-OK echo reaches X-C on its
        /// port 4 and XROUT prints "ENNS0 started"); matching only the literal 0x0154 dropped it, and
        /// START-NETWORK-SERVER waited for ever (BUGS.md, 2026-11-23). Which answer it gets is then chosen
        /// from its op parameter (int param 10), as the firmware's tag-0x0A op switch @0xCDC8 does.
        /// A request is only taken as such a letter when it has the XROUT letter layout: word 1 is the byte
        /// length of the parameters, <paramref name="nbytes"/> - 4 (0x0018 in the 0x1C-byte start letter).
        /// XROUT's own 0x0081 message to the card (<c>0081 2648 0270 00C8 0032</c>, 10 bytes) is not in that
        /// layout (read as a letter, its 0x2648 would be taken as a length). It is the server-parameter letter
        /// the firmware's class-1 handler answers (see <see cref="BuildServerParamsReply"/>): matched by its
        /// service byte 0x81. The firmware selects that handler with <c>byte1 AND 0x0F == 1</c> at 0xD21A;
        /// the dispatch on the upper four bits that tells 0x81 from 0x41 has not been carved.</summary>
        /// <param name="mesad">The message handle from the XFRRE reply (below 0x0100 = nothing received).</param>
        /// <param name="header">Word 0 of the message.</param>
        /// <param name="paramLength">Word 1 of the message (the parameter byte length in an XROUT letter).</param>
        /// <param name="nbytes">The message length from the XFRRE reply.</param>
        /// <returns>Where the message goes.</returns>
        internal static PortLetterKind ClassifyPortLetter(ushort mesad, ushort header, ushort paramLength, ushort nbytes)
        {
            if (mesad < 0x0100) return PortLetterKind.Empty;
            if (header == 0x0441) return PortLetterKind.RouteDefine;
            if (nbytes >= 0x0020 && nbytes <= 0x0040) return PortLetterKind.ConnectLetter;
            if (header == 0x0100 || header == 0x0400) return PortLetterKind.StartNetRecord;
            if (IsXroutRequest(header) && nbytes >= 4 && paramLength == nbytes - 4) return PortLetterKind.StartNetRecord;
            if ((header & 0x00FF) == 0x0081) return PortLetterKind.ServerParams;
            return PortLetterKind.Drain;
        }

        /// <summary>True for an XROUT REQUEST header: byte 1 (service) is not 0. A reply carries its status
        /// there instead, 0 = XRSOK (ETHII-HLE-PROTOCOL-SPEC.md: byte0 = serial, byte1 = service/status).</summary>
        internal static bool IsXroutRequest(ushort header) => (header & 0x00FF) != 0;

        /// <summary>The header of the op1/op3 status-OK answer: the letter's own serial number with the status
        /// byte cleared to 0 (XRSOK), as the firmware's op1 arm does (<c>clr.b status</c>, @0xCDC8). It was a
        /// fixed 0x0100, which is right only for serial 1.</summary>
        internal static ushort StartNetAckHeader(ushort letterHeader) => (ushort)(letterHeader & 0xFF00);

        /// <summary>Read INT parameter <paramref name="paramNum"/> from the record in <see cref="SN_RECV_BUF"/>
        /// (nbytes = the XFREA byte count). False (and 0) if the record has no such parameter.</summary>
        private bool TryReadXroutIntParamDram(byte paramNum, int nbytes, out ushort value)
        {
            value = ReadXroutIntParamDram(paramNum, nbytes, out bool found);
            return found;
        }

        /// <summary>Read INT parameter <paramref name="paramNum"/> from the record in <see cref="SN_RECV_BUF"/>
        /// (nbytes = the XFREA byte count). Returns 0 if absent. Used to pull the op selector (int param 10).</summary>
        private ushort ReadXroutIntParamDram(byte paramNum, int nbytes, out bool found)
        {
            found = false;
            if (nbytes < 4) return 0;
            if (nbytes > SN_RECV_MAX) nbytes = SN_RECV_MAX;
            Span<byte> buf = stackalloc byte[SN_RECV_MAX];
            for (int i = 0; i < nbytes; i += 2)
            {
                ushort w = DebugPeekDramWord(SN_RECV_BUF + (uint)i);
                buf[i] = (byte)(w >> 8);
                if (i + 1 < nbytes) buf[i + 1] = (byte)(w & 0xFF);
            }
            found = TryGetXroutIntParam(buf.Slice(0, nbytes), paramNum, out ushort v);
            return found ? v : (ushort)0;
        }

        /// <summary>Write one PIOCOS 12-byte XFSMC descriptor block [T, A, D, X, user32bitAddress] into the
        /// descriptor array at <paramref name="arrayBase"/> (big-endian words, as both the ND-100 and the card
        /// read card DRAM).</summary>
        private void WriteXfsmcDesc(uint arrayBase, int index, ushort t, ushort a, ushort d, ushort x, uint uaddr)
        {
            uint at = arrayBase + (uint)(index * CA_DESC_STRIDE);
            WriteDramWord(at + 0, t);
            WriteDramWord(at + 2, a);
            WriteDramWord(at + 4, d);
            WriteDramWord(at + 6, x);
            WriteDramWord(at + 8, (ushort)(uaddr >> 16));    // user32bitAddress high word
            WriteDramWord(at + 10, (ushort)(uaddr & 0xFFFF)); // user32bitAddress low word
        }

        /// <summary>Write one PIOCOS 12-byte XFSMC descriptor block into the connection-accept array
        /// (<see cref="CA_DESC_ARRAY"/>). Thin wrapper over <see cref="WriteXfsmcDesc"/> so the accept and
        /// start-net paths share one descriptor writer.</summary>
        private void WriteConnAcceptDesc(int index, ushort t, ushort a, ushort d, ushort x, uint uaddr)
            => WriteXfsmcDesc(CA_DESC_ARRAY, index, t, a, d, x, uaddr);

        /// <summary>Posts one captured MBOXH activation element + its param block and pulses SCIP, so the
        /// ND-100 kernel (PDRIV/DOIT) executes the XMSG via MON 200. If <paramref name="buf"/> is non-null
        /// it is the card-authored message the step carries - written at the step's uaddr before posting.
        /// See ENNS0-MBOXH-XMSG-BRINGUP.md.</summary>
        private void PostMboxhStep(in MboxhStep s, ushort[] buf, string tag, ushort handleOverride = 0, ushort portOverride = 0, PortReg portReg = PortReg.None)
        {
            // Preload the card-authored payload (burst 2 steps) at the step's user address.
            if (buf != null && s.Uaddr != 0)
                for (int i = 0; i < buf.Length; i++)
                    WriteDramWord(s.Uaddr + (uint)(i * 2), buf[i]);

            // A register: normally the recorded literal, but for an XFMST the caller threads the LIVE message
            // handle captured from the preceding XFRRE (handleOverride != 0) so XROUT looks up the actual
            // received message and signals its true sender - see the _lastRxHandle note.
            ushort aReg = handleOverride != 0 ? handleOverride : s.A;
            if (handleOverride != 0)
                Logger.Log($"[ETHHLE-MBOXH] {tag} func=0x{s.Func:X4} handle A: recorded 0x{s.A:X4} -> live 0x{handleOverride:X4}", Logger.LogLevel.Device);

            // Port threading: replace the recorded literal port (4) with the port the card actually opened
            // this boot (portOverride). XFRRE carries it in A (no handle there), XFRTN carries it in X (A is
            // the handle, set above). Without this, a boot that assigned port 6 receives on port 4 -> empty.
            ushort xReg = s.X;
            if (portReg == PortReg.A && portOverride != 0)
            {
                Logger.Log($"[ETHHLE-MBOXH] {tag} func=0x{s.Func:X4} port A: recorded 0x{s.A:X4} -> live 0x{portOverride:X4}", Logger.LogLevel.Device);
                aReg = portOverride;
            }
            else if (portReg == PortReg.X && portOverride != 0)
            {
                Logger.Log($"[ETHHLE-MBOXH] {tag} func=0x{s.Func:X4} port X: recorded 0x{s.X:X4} -> live 0x{portOverride:X4}", Logger.LogLevel.Device);
                xReg = portOverride;
            }

            // 6-word param block at the captured NXPAR address: w0=func(T) w1=A w2=D w3=X w4/w5=uaddr.
            WriteDramWord(s.Nxpar + 0, s.Func);
            WriteDramWord(s.Nxpar + 2, aReg);
            WriteDramWord(s.Nxpar + 4, s.D);
            WriteDramWord(s.Nxpar + 6, xReg);
            WriteDramLong(s.Nxpar + 8, s.Uaddr);

            // Element @0x158E.
            WriteDramLong(MBOXH_ELEM + 0, 0);           // NXMSG link = end (single element)
            WriteDramWord(MBOXH_ELEM + 4, 0);           // NXFNC = new (ND-100 sets bit1 when done)
            WriteDramLong(MBOXH_ELEM + 6, s.Nxpar);     // NXPAR
            WriteDramWord(MBOXH_ELEM + 10, s.Nxxtb);    // NXXTB (0 = virgin)
            WriteDramWord(MBOXH_ELEM + 12, s.Nxlb);     // NXLB
            WriteDramWord(MBOXH_ELEM + 14, MBOXH_SLOT); // NXPNU

            // Link onto the queue head (LIFO) and ring SCIP so PDRIV comes and reads it.
            WriteDramLong(MBOXH_HEAD, MBOXH_ELEM);
            RaiseNdInterrupt();
            Logger.Log($"[ETHHLE-MBOXH] {tag} posted step func=0x{s.Func:X4} nxxtb=0x{s.Nxxtb:X4} nxpar=0x{s.Nxpar:X} uaddr=0x{s.Uaddr:X}", Logger.LogLevel.Device);
        }

        protected override void OnNdInterruptStrobe()
        {
            // Once the *XM-ENNS0 registration (burst 1) is done, the FIRST ND->card doorbell that arrives
            // after a settling gap is START-NETWORK-SERVER delivering its request to the card's *XM-ENNS0
            // port. That is the trigger for burst 2 (the card's interactive server response). The gap gate
            // (_burst1DoneTicks) skips the immediate ack-tail strobe that fires the instant burst 1 ends.
            if (_burst1Done && !_burst2Armed && _burst1DoneTicks > BURST2_TRIGGER_GAP_TICKS)
            {
                _burst2Armed = true;
                _burst2.Reset();
                Logger.Log("[ETHHLE-MBOXH] burst2 ARMED (start-net-server delivery doorbell detected)", Logger.LogLevel.Device);
            }

            // The ND-100 rang the firmware doorbell: this is the SAME edge the real card uses to pace its
            // next MBOXH post (CONTROL NdInterrupt). Release the burst-2 replay's held post so the card is
            // driven by the ND-100 ringing back, exactly like hardware, rather than by our fallback timer.
            if (_burst2Armed && !_burst2.Done)
                _burst2.NotifyNdDoorbell();

            // Edge-drive the port-4 listen (accept server). The real card issues a port-4 XFRRE only in
            // response to an ND ring; it does not self-poll. So a fresh doorbell ARMS one XFRRE - EXCEPT the
            // single ring the ND raises to ack servicing our own just-posted (empty) XFRRE, which we swallow
            // so it cannot feed a loop. Without this swallow, servicing our XFRRE would ring us, we would
            // post again, be serviced, ring again... the exact SCIP flood this change removes.
            if (_connAcceptArmed)
            {
                if (_caAckPending)
                    _caAckPending = false;   // this ring is the ack for our own XFRRE - do not re-arm
                else
                    _caReceiveArmed = true;  // a genuine ND ring: permit one port-4 XFRRE
            }

            // Service the supervisory mailbox request and the networking command ring.
            ServiceMailboxRequest();
            ServiceCommandRing();
        }

        protected override void OnStartOpcom()
        {
            // The FIRST OPCOM doorbell after boot (control 0x0009 = EnableScip|StartOpcom) is the host
            // triggering the uploaded self-test. On the real card the 68K runs it and posts a second
            // mail; here we schedule that native side effect (deferred so it lands after the boot mail
            // is acked). Subsequent OPCOMs are ordinary service kicks.
            if (!_selfTestDone)
            {
                // The ND-100 rings OPCOM (0x0009) after it has read + acked the boot READY mail. Do NOT
                // post the self-test synchronously here: on the real card the 68K takes real time to run
                // its uploaded self-test, so the second mail lands hundreds of ms AFTER the doorbell, not
                // in the same instant. Answering too fast makes POSU miss the edge (the mails burst ~3ms
                // apart vs ~340ms on hardware). So ARM the self-test with a delay countdown and let
                // OnClock post it once the gap has elapsed and the boot report is out.
                _selfTestArmed = true;
                _selfTestDelayTicks = SELFTEST_DELAY_TICKS;
                return;
            }
            ServiceMailboxRequest();
            ServiceCommandRing();
        }

        protected override void OnClock()
        {
            // Deferred boot post: a few ticks after reset release, publish the alive signature + boot
            // report so the host sees a real 0 -> 0x5473 edge (see OnResetExit).
            if (_bootPending)
            {
                _bootDelayTicks--;
                if (_bootDelayTicks <= 0)
                {
                    _bootPending = false;
                    PublishBootReport();
                }
            }

            // Self-test: armed by the OPCOM doorbell. Wait until the boot report is out AND the delay gap
            // has elapsed before posting, so the second mail lands well after POSU's doorbell (matching
            // the real card, where the 68K takes real time to run the uploaded self-test). Posting too
            // fast makes POSU miss the mail edge.
            if (_selfTestArmed && _bootPosted && !_selfTestDone)
            {
                _selfTestDelayTicks--;
                if (_selfTestDelayTicks <= 0)
                {
                    _selfTestArmed = false;
                    _selfTestDone = true;
                    RunUploadedSelfTest();
                }
            }

            // MBOXH. Burst 1: after the card is "started", drive the card XMSG bring-up through the real
            // client so the ND-100 registers *XM-ENNS0 with XROUT (the real card's RTCOMMON does this).
            // Burst 2: once burst 1 is done and the start-net-server delivery doorbell has armed it, replay
            // the card's interactive server response so START-NETWORK-SERVER reaches "started, sysid 9800".
            if (_mboxhArmed && !_burst1Done)
            {
                DriveBurst1Client();
            }
            else if (_burst1Done)
            {
                _burst1DoneTicks++; // age since burst 1 completed

                // UNIFORM SERVER LOOP (2026-08-09, from the oracle capture ETHII-HLE-PROTOCOL-SPEC.md).
                // After burst 1 (name registration) the real card parks on its port and answers EACH
                // incoming letter with a FRESH positive reply (XFRRE -> XFMST -> ... -> XFSND to the
                // requester's magic) - the start-net-server delivery (which makes XROUT print
                // "ENNS0 started, sysid 9800") and the later conn-to letter are the SAME pattern, differing
                // only in size (0x1C vs 0x28). The old XFRTN "burst 2" is REMOVED: the oracle issues NO
                // XFRTN anywhere (capture 2026-08-09), and the XFRTN of a received block was exactly what
                // left the 0xE39A residue that corrupted the registration and crashed XMSG with 23B. Burst 1
                // (the green *XM-ENNS0 registration) is untouched, so the fenced path stays safe.
                // The accept server parks on an XFWAK XFRRE, so it simply waits until the start-net delivery
                // arrives - no fallback timer needed.
                if (!_connAcceptArmed)
                {
                    _connAcceptArmed = true;
                    _caState = ConnAccState.Recv;
                    _caBusy = false;
                    Logger.Log("[ETHHLE-MBOXH] server loop ARMED after burst 1 (uniform: reply positively to each letter)", Logger.LogLevel.Device);
                }
                DriveConnAcceptServer();
            }

            // Clock the LANCE (drains its RX queue -> descriptor rings, polls TX on demand), then walk
            // our RX ring for freshly delivered frames and reclaim completed TX descriptors.
            // (old: _lance.Clock(_lanceIrqInfo) - the old chip base class's clock call; the LANCE never
            // used the interrupt record. The shared chip's clock call is Tick.)
            // The chip gets its own 10 MHz here, not one clock for each call of the card.
            _lanceClock.Clock();
            PollReceiveRing();
        }

        // ===========================================================================================
        // Mailbox (supervisory) channel - spec section 1a / 5. Layer 1, fully native.
        // ===========================================================================================

        private void ServiceMailboxRequest()
        {
            ushort req = ReadDramWord(MB_REQUEST);
            switch (req)
            {
                case REQ_INITIATE:
                    // INITIATE: only acts if not already started (firmware tests 0x4c0==0).
                    if (ReadDramWord(MB_STARTED) == 0)
                    {
                        WriteDramWord(MB_STARTED, 1);
                        _cardStarted = true;
                    }
                    PostToHost(POST_CODE_STARTED, 0);
                    break;

                case REQ_STOP:
                    WriteDramWord(MB_STARTED, 0);
                    _cardStarted = false;
                    PostToHost(POST_CODE_STOP_ACK, 0);
                    break;

                case REQ_SELFTEST:
                    // POSU self-test (SUBFUNCTION=5, REQUEST/CMD_TEST_NUM=1): the ENNS0 network server
                    // startup handshake. The 68K card answers MON_CODE=1, MON_PARAM=0x1E + counter bump
                    // + SCIP; POSU reads the bumped counter/code and proceeds. Verified from a captured
                    // successful 68K ENNS0-POSU startup. Without this answer POSU reports "No answer
                    // from interface".
                    WriteDramWord(MB_STARTED, 0); // 68K clears STARTED after the self-test (match RunUploadedSelfTest)
                    _cardStarted = false;
                    PostToHost(POST_CODE_SELFTEST, SELFTEST_PARAM);
                    break;

                default:
                    if (req > 5)
                    {
                        // Out of range -> error code -2 (firmware 0x1bfc).
                        PostToHost(POST_CODE_RANGE_ERR, 0);
                    }
                    else
                    {
                        // Requests 2..4 map to firmware legs whose bodies are not yet RE'd (spec [U]).
                        // Acknowledge without action for now so the host does not hang; flagged.
                        Logger.Log($"EthII-HLE mailbox subfunction {req} not yet implemented (spec [U]); ack only", Logger.LogLevel.Device);
                        PostToHost(POST_CODE_STARTED, 0);
                    }
                    break;
            }
        }

        /// <summary>Writes a postbox response (code + param), bumps the two postbox counters and rings
        /// the ND-100 SCIP doorbell - the firmware's post_and_signal_nd100_scip (spec section 3/4).</summary>
        private void PostToHost(ushort code, ushort param)
        {
            WriteDramWord(MB_POST_CODE, code);
            WriteDramWord(MB_POST_PARAM, param);
            WriteDramWord(MB_POST_CNT_A, (ushort)(ReadDramWord(MB_POST_CNT_A) + 1));
            WriteDramWord(MB_POST_CNT_B, (ushort)(ReadDramWord(MB_POST_CNT_B) + 1));
            RaiseNdInterrupt();
        }

        /// <summary>Bumps a 16-bit nma_stats counter, SATURATING at 0xFFFF (seam contract §2.4 - the
        /// firmware does `cmp.w #-1 ; bcc ; addq #1`, so a maxed counter sticks and never wraps to 0).
        /// READ-STATS copies the block verbatim, so getting the saturation right matters for parity.</summary>
        private void BumpStat(uint statOffset)
        {
            ushort v = ReadDramWord(statOffset);
            if (v != 0xFFFF)
                WriteDramWord(statOffset, (ushort)(v + 1));
        }

        // ===========================================================================================
        // Networking command ring (host <-> card) - spec section 1b. GATED on the node-layout RE.
        // ===========================================================================================

        private void ServiceCommandRing()
        {
            // The per-packet command channel walks a linked list of host command nodes off
            // host_cmd_ring @ 0x18848 (a posi struct) and threads completions onto host_ready_ring
            // @ 0x188d6. This mirrors host_cmd_dispatch @0x6aca (spec section 1b / 6).

            // POSIGETALL: the head is only valid when the posi magic word is present (spec @0x1199e).
            if (ReadDramWord(HOST_CMD_RING) != HOST_CMD_MAGIC)
                return;

            // Steal the whole chain: take the head @ +4 and clear it (firmware clears +4 to 0).
            uint node = ReadDramLong(HOST_CMD_HEAD);
            WriteDramLong(HOST_CMD_HEAD, 0);
            if (node == 0)
                return;

            int completed = 0;

            // Walk the stolen chain via next@0. Bounded to guard against a corrupt/cyclic list.
            for (int guard = 0; node != 0 && guard < 4096; guard++)
            {
                // Capture next BEFORE we touch this node (we re-thread node->next onto the ready ring).
                uint next = ReadDramLong(node + NODE_NEXT);

                int opcode = (ReadDramWord(node + NODE_OPCODE) >> 10) & 0x3f;
                bool appendToReady = DispatchCommandNode(node, opcode);

                // A POST-RX-BUFFER node is CONSUMED by the rx pool (it becomes a free buffer and only
                // reaches the ready ring LATER, when a received frame is delivered into it). Only
                // immediate-completion commands (TRANSMIT / ENABLE-POOL / SET-* / READ-STATS) are
                // threaded onto the ready ring here. Appending a pooled buffer to the ready ring too
                // would put the same node on two lists via the single next@0 link and corrupt both.
                if (appendToReady)
                {
                    WriteDramLong(node + NODE_NEXT, 0); // detach (clean tail)
                    PlancAppend(HOST_READY_RING, node);
                    completed++;
                }

                node = next;
            }

            // One SCIP for the whole batch (firmware raises SCIP once at loop end - spec section 4).
            if (completed > 0)
                RaiseNdInterrupt();
        }

        /// <summary>Dispatches a single host command node by opcode. TRANSMIT is recognised by
        /// node type==1 (the verified discriminator) when no known opcode matches. Returns true if the
        /// node should be threaded onto the host ready ring now (immediate completion); false if the
        /// node is CONSUMED by the card (POST-RX-BUFFER -> rx pool) and will reach the ready ring later
        /// via RX delivery.</summary>
        private bool DispatchCommandNode(uint node, int opcode)
        {
            switch (opcode)
            {
                case OP_POST_RX_BUFFER:
                    // POST-RX-BUFFER: append this host buffer node to the rxpool free list. Sole
                    // producer of RX pool buffers (data plane @0x6cee). A posted buffer means the pool
                    // has capacity, so ensure the availability gate is at least 1. The node is now owned
                    // by the pool - it must NOT also go on the ready ring (return false); RX delivery
                    // moves it there when a frame is received into its buffer.
                    PlancAppend(RXPOOL_FREEHEAD, node);
                    if (ReadDramWord(RXPOOL_COUNT) == 0)
                        WriteDramWord(RXPOOL_COUNT, 1);
                    return false;

                default:
                    // TRANSMIT carries type==1 (verified discriminator - DATASERVIC TX handler @0x6B9E
                    // does cmpi.l #1,(0x14,A0)); dispatch it here so it works regardless of the
                    // (runtime-built @0x189E0) data code the host may set.
                    if (ReadDramLong(node + NODE_TYPE) == 1)
                    {
                        HandleTransmit(node);
                    }
                    else
                    {
                        Logger.Log($"EthII-HLE unknown data command opcode 0x{opcode:X2} - error completion", Logger.LogLevel.Device);
                        WriteDramLong(node + NODE_RESULT, 0);
                        SetNodeCompletion(node, CMPL_ERR);
                    }
                    return true;
            }
        }

        /// <summary>TRANSMIT (node.type==1): the host pre-built the whole frame (dst/src MAC + type/len
        /// + payload) into the pool buffer at descriptor.base; hand it to the LANCE (spec @0x6b9e).</summary>
        private void HandleTransmit(uint node)
        {
            uint bufBase = ReadDramLong(node + NODE_DESCR_BASE);
            int totalLen = ReadDramWord(node + NODE_TOTALLEN);
            // hdrlen is informational here (0xe Ether II / 0xc 802.3); the frame is already assembled.

            if (bufBase == 0 || totalLen <= 0)
            {
                Logger.Log("EthII-HLE TRANSMIT: empty/invalid descriptor - error completion", Logger.LogLevel.Device);
                WriteDramLong(node + NODE_RESULT, 0);
                SetNodeCompletion(node, CMPL_ERR);
                return;
            }

            // TX-enable is a soft gate here: log if disabled but still submit (the LANCE path is what
            // we validate against). Firmware would instead queue onto txretry_list @0x188d2.
            if (ReadDramLong(TX_ENABLE) == 0)
                Logger.Log("EthII-HLE TRANSMIT while TX-enable(0x18408)==0 - submitting anyway", Logger.LogLevel.Device);

            byte[] frame = ReadDramBytes(bufBase, totalLen);
            SubmitTransmitFrame(frame, totalLen);

            WriteDramLong(node + NODE_RESULT, 0);
            SetNodeCompletion(node, CMPL_TX_OK);
        }

        /// <summary>SET-STATION-ADDRESS (CMDSERVICE code 0 @0x65F8): copy the 6-byte station MAC from
        /// the command block at +0x14 into the card's station-MAC cell (0x1885E) and re-init the LANCE
        /// with it. DECODED: the handler does `A0 = cmd+0x14 ; A2 = 0x1885E ; move.w+move.l` (6 bytes),
        /// so the MAC lives at command +0x14 - NOT the delivery-node dst-MAC field (+0x22). The real
        /// handler also errors -0xA when 0x18880 (busy) or 0x18866 (MA active) is set; the HLE has no
        /// MA-active gate yet, so it programs unconditionally. Completion tag applied by the caller.</summary>
        private void HandleSetStationAddress(uint node)
        {
            const uint CMD_MAC = 0x14; // command-block MAC offset (decoded @0x6634: lea (0x14,A1),A0)
            byte[] mac = ReadDramBytes(node + CMD_MAC, 6);
            WriteDramBytes(STATION_MAC, mac, 6); // publish into the card's station MAC cell 0x1885E

            bool promisc = ReadDramWord(PROMISC_FLAG) != 0;
            bool mode8023 = ReadDramWord(MODE8023_FLAG) != 0;
            ConfigureStation(mac, promisc, mode8023); // re-init the LANCE with the new MAC

            WriteDramLong(node + NODE_RESULT, 0);
        }

        /// <summary>ENABLE-RX-POOL (CMDSERVICE code 8 @0x67DA): enable the receive pool and record the
        /// negotiated buffer size from the command param word. Completion tag applied by the caller.</summary>
        private void HandleEnableRxPool(uint node)
        {
            WriteDramWord(RXPOOL_COUNT, 1);
            WriteDramWord(RXPOOL_BUFSIZE, ReadDramWord(node + NODE_PARAM));
            WriteDramLong(node + NODE_RESULT, 0);
        }

        /// <summary>SET-MODE-FLAGS: copy the three mode words from the node into the station-mode cells
        /// and restart the LANCE MA engine with the updated flags (spec @0x6786).</summary>
        private void HandleSetMode(uint node)
        {
            // Spec: node.word[0x14/0x16/0x18] -> 0x18886 / 0x18888(promisc) / 0x1888a(mode-8023).
            ushort groupWord = ReadDramWord(node + 0x14);
            ushort promiscWord = ReadDramWord(node + 0x16);
            ushort mode8023Word = ReadDramWord(node + 0x18);

            WriteDramWord(MODE_GROUP, groupWord);
            WriteDramWord(PROMISC_FLAG, promiscWord);
            WriteDramWord(MODE8023_FLAG, mode8023Word);

            // Re-init the LANCE with the updated flags (keep the current station MAC).
            ConfigureStation(_stationMac, promiscWord != 0, mode8023Word != 0);

            WriteDramLong(node + NODE_RESULT, 0);
            // Completion tag applied uniformly by DispatchCommandNode: (code 6 + 1)<<10 = 0x1C00.
        }

        /// <summary>READ-STATS: copy the 58-byte nma_stats_block into the host buffer at
        /// descriptor.base (spec @0x6a2c).</summary>
        private void HandleReadStats(uint node)
        {
            uint bufBase = ReadDramLong(node + NODE_DESCR_BASE);
            if (bufBase != 0)
            {
                byte[] stats = ReadDramBytes(NMA_STATS, NMA_STATS_LEN);
                WriteDramBytes(bufBase, stats, NMA_STATS_LEN);
            }
            WriteDramLong(node + NODE_RESULT, 0);
            // Completion tag applied uniformly by DispatchCommandNode: (code 22 + 1)<<10 = 0x5C00.
        }

        /// <summary>PLANC_APPD @0x134e6: generic singly-linked TAIL append with the next link at
        /// offset 0. <paramref name="headCellOff"/> is the DRAM offset of the head-pointer cell.
        /// Bounded walk to guard against a corrupt/cyclic chain (spec section 6).</summary>
        private void PlancAppend(uint headCellOff, uint node)
        {
            if (node == 0)
                return;

            uint cur = ReadDramLong(headCellOff);
            if (cur == 0)
            {
                WriteDramLong(headCellOff, node); // empty list -> node becomes the head
                return;
            }

            // Walk to the tail (bounded), then link the node on.
            uint nxt;
            int guard = 0;
            while ((nxt = ReadDramLong(cur)) != 0 && guard < 4096)
            {
                cur = nxt;
                guard++;
            }
            WriteDramLong(cur, node);
        }

        /// <summary>Writes a completion code into node.word[0xa]: preserve the low 10 bits (seq/id),
        /// set the top 6 bits from <paramref name="code"/> (already a &lt;&lt;10 form, e.g. 0x4c00).</summary>
        private void SetNodeCompletion(uint node, ushort code)
        {
            ushort w = ReadDramWord(node + NODE_OPCODE);
            w = (ushort)((w & 0x03FF) | (code & 0xFC00));
            WriteDramWord(node + NODE_OPCODE, w);
        }

        /// <summary>RCVCOMPLETE delivery leg (spec @0x5c42): when a received frame passes the gates and
        /// the rxpool has a free buffer, pop it, copy the frame into descriptor.base, fill the delivery
        /// node fields, TAIL-append to host_ready_ring and raise SCIP. Returns false (frame dropped, no
        /// free buffer / pool disabled) so the caller keeps the legacy behaviour.</summary>
        private bool DeliverFrameToHost(byte[] frame, int len)
        {
            if (ReadDramWord(RXPOOL_COUNT) == 0)
                return false; // pool disabled -> nothing to deliver into

            uint node = ReadDramLong(RXPOOL_FREEHEAD);
            if (node == 0)
                return false; // no free buffer -> drop (legacy behaviour preserved by caller)

            // Pop the free node: freehead = node->next; clear the node's link.
            WriteDramLong(RXPOOL_FREEHEAD, ReadDramLong(node + NODE_NEXT));
            WriteDramLong(node + NODE_NEXT, 0);

            // Copy the frame bytes into this node's pool buffer.
            uint bufBase = ReadDramLong(node + NODE_DESCR_BASE);
            if (bufBase != 0)
                WriteDramBytes(bufBase, frame, len);

            // Fill the delivery node: 2's-comp length, frame type, dst/src MAC, cleared result, OK.
            WriteDramWord(node + NODE_DESCR_LEN, (ushort)(-len));
            WriteDramLong(node + NODE_TYPE, 1);
            if (len >= 12)
            {
                byte[] dst = new byte[6];
                byte[] src = new byte[6];
                Array.Copy(frame, 0, dst, 0, 6);
                Array.Copy(frame, 6, src, 0, 6);
                WriteDramBytes(node + NODE_DSTMAC, dst, 6);
                WriteDramBytes(node + NODE_SRCMAC, src, 6);
            }
            WriteDramLong(node + NODE_RESULT, 0);
            SetNodeCompletion(node, CMPL_OK);

            PlancAppend(HOST_READY_RING, node);
            RaiseNdInterrupt();
            BumpStat(STAT_RX_FRAMES_DELIVERED); // "frames received and given to user" (saturating)
            return true;
        }

        // ===========================================================================================
        // LANCE bring-up + servicing (wire path) - native, fully working + unit-tested.
        // ===========================================================================================

        /// <summary>Configures the station MAC / mode and (re)initialises the LANCE. Called by the
        /// SET-STATION-ADDRESS / SET-MODE commands (once the command channel lands) and directly by
        /// tests. Idempotent - re-inits the chip with the new address.</summary>
        public void ConfigureStation(byte[] mac, bool promisc, bool mode8023)
        {
            if (mac != null && mac.Length >= 6)
                Array.Copy(mac, _stationMac, 6);
            _promisc = promisc;
            _mode8023 = mode8023;
            SetupLance();
        }

        private void SetupLance()
        {
            BuildInitBlock();
            BuildReceiveRing();
            BuildTransmitRing();
            _rxReadPos = 0;
            _txWritePos = 0;

            // STOP first: the Am7990 only latches CSR1-3 + a fresh init block on the INIT that
            // follows a STOP. Without this, a SECOND SetupLance (e.g. ConfigureStation re-setting the
            // station MAC after the card already booted+STRT'd) is ignored - INIT while running is a
            // no-op, so the card keeps its old (empty) MAC and the receiver filters every frame.
            SetCsr(0, CSR0_STOP);

            // Program CSR1/CSR2 with the init-block address, then INIT (loads the block) and STRT.
            SetCsr(1, (ushort)(LANCE_INIT_BLOCK & 0xFFFF));
            SetCsr(2, (ushort)((LANCE_INIT_BLOCK >> 16) & 0xFFFF));
            // CSR3.BSWP: this is a BIG-ENDIAN 68000-style card, so the LANCE must byte-swap DMA buffer
            // accesses to match the byte order the host/brain writes frames in. Without it the LANCE
            // packs frame bytes little-endian into memory words, swapping every byte pair on the wire
            // (dst MAC arrives mangled -> the receiver's address filter drops the frame). Distinct from
            // SwapByteLanes, which only affects the RDP/RAP register ports, not buffer DMA.
            SetCsr(3, CSR3_BSWP);
            SetCsr(0, CSR0_INIT);
            SetCsr(0, (ushort)(CSR0_STRT | CSR0_INEA));
            _lanceStarted = true;
            Logger.Log($"EthII-HLE LANCE initialised (MAC {_stationMac[0]:X2}:{_stationMac[1]:X2}:{_stationMac[2]:X2}:{_stationMac[3]:X2}:{_stationMac[4]:X2}:{_stationMac[5]:X2} promisc={_promisc} 8023={_mode8023})", Logger.LogLevel.Device);
        }

        private void BuildInitBlock()
        {
            // Am7990 initialization block (12 words, big-endian in DRAM):
            //   [0]   MODE (bit15 PROM = promiscuous)
            //   [1-3] PADR - 6-byte station MAC (word = lo | hi<<8)
            //   [4-7] LADRF - logical address filter (unused -> 0)
            //   [8-9] RDRA - RX ring base + RLEN (log2 count in bits 13-15 of word 9)
            //   [10-11] TDRA - TX ring base + TLEN
            ushort modeWord = (ushort)(_promisc ? 0x8000 : 0x0000);
            WriteDramWord(LANCE_INIT_BLOCK + 0, modeWord);
            WriteDramWord(LANCE_INIT_BLOCK + 2, (ushort)(_stationMac[0] | (_stationMac[1] << 8)));
            WriteDramWord(LANCE_INIT_BLOCK + 4, (ushort)(_stationMac[2] | (_stationMac[3] << 8)));
            WriteDramWord(LANCE_INIT_BLOCK + 6, (ushort)(_stationMac[4] | (_stationMac[5] << 8)));
            WriteDramWord(LANCE_INIT_BLOCK + 8, 0);   // LADRF
            WriteDramWord(LANCE_INIT_BLOCK + 10, 0);
            WriteDramWord(LANCE_INIT_BLOCK + 12, 0);
            WriteDramWord(LANCE_INIT_BLOCK + 14, 0);
            WriteDramWord(LANCE_INIT_BLOCK + 16, (ushort)(RX_RING & 0xFFFF));                               // RDRA low
            WriteDramWord(LANCE_INIT_BLOCK + 18, (ushort)(((RX_RING >> 16) & 0xFF) | (RX_RING_LOG2 << 13))); // RDRA high + RLEN
            WriteDramWord(LANCE_INIT_BLOCK + 20, (ushort)(TX_RING & 0xFFFF));                               // TDRA low
            WriteDramWord(LANCE_INIT_BLOCK + 22, (ushort)(((TX_RING >> 16) & 0xFF) | (TX_RING_LOG2 << 13))); // TDRA high + TLEN
        }

        private void BuildReceiveRing()
        {
            // Give every RX descriptor a fresh 2 KB buffer, OWNed by the LANCE (ready to receive).
            for (int i = 0; i < RX_RING_COUNT; i++)
            {
                uint desc = RX_RING + (uint)(i * 8);
                uint buf = RX_BUF_BASE + (uint)i * BUF_SIZE;
                WriteDramWord(desc + 0, (ushort)(buf & 0xFFFF));                    // RMD0 buffer addr low
                WriteDramWord(desc + 2, (ushort)(MD_OWN | ((buf >> 16) & MD_HADR))); // RMD1 OWN + HADR
                WriteDramWord(desc + 4, unchecked((ushort)(-(int)BUF_SIZE)));       // RMD2 BCNT (2's comp)
                WriteDramWord(desc + 6, 0);                                         // RMD3 MCNT
            }
        }

        private void BuildTransmitRing()
        {
            // TX descriptors start host-owned (OWN=0); the brain fills one per TRANSMIT.
            for (int i = 0; i < TX_RING_COUNT; i++)
            {
                uint desc = TX_RING + (uint)(i * 8);
                uint buf = TX_BUF_BASE + (uint)i * BUF_SIZE;
                WriteDramWord(desc + 0, (ushort)(buf & 0xFFFF));
                WriteDramWord(desc + 2, (ushort)((buf >> 16) & MD_HADR)); // OWN=0
                WriteDramWord(desc + 4, unchecked((ushort)(-(int)BUF_SIZE)));
                WriteDramWord(desc + 6, 0);
            }
        }

        /// <summary>Walks the RX ring for descriptors the LANCE has filled (OWN cleared), delivers the
        /// frame if it passes the receive gates, then re-arms the descriptor for reuse.</summary>
        private void PollReceiveRing()
        {
            // The chip advances its own rxRingPos in step; _rxReadPos tracks it (both start at 0 and
            // advance one per received frame, and we always re-arm in order).
            for (int guard = 0; guard < RX_RING_COUNT; guard++)
            {
                uint desc = RX_RING + (uint)(_rxReadPos * 8);
                ushort rmd1 = ReadDramWord(desc + 2);
                if ((rmd1 & MD_OWN) != 0)
                    break; // still owned by the LANCE -> nothing new here

                // Only a completed (ENP) error-free descriptor carries a full frame.
                bool error = (rmd1 & MD_ERR) != 0;
                if (!error && (rmd1 & MD_ENP) != 0)
                {
                    int mcnt = ReadDramWord(desc + 6) & MCNT_MASK;
                    int frameLen = mcnt - 4; // MCNT includes the 4-byte FCS (Am7990 convention)
                    if (frameLen > 0)
                    {
                        uint buf = RX_BUF_BASE + (uint)_rxReadPos * BUF_SIZE;
                        byte[] frame = ReadDramBytes(buf, frameLen);
                        if (PassesReceiveGates(frame, frameLen))
                        {
                            // Firmware delivery: hand the frame to a host RX-pool buffer + ready-ring
                            // (RCVCOMPLETE @0x5c42). If no free pool buffer exists it returns false and
                            // the frame is simply dropped - the legacy path (event only) still fires.
                            // §2.2: RX-pool exhaustion is a SILENT drop - bump the counter, tell the host
                            // NOTHING (an error report here would be MORE helpful than the real card and
                            // would diverge from the oracle).
                            if (!DeliverFrameToHost(frame, frameLen))
                                BumpStat(STAT_RX_DROPPED_NO_POOL); // "received and dropped" (saturating)
                            // Keep the observation event for the differential harness / unit tests.
                            FrameDeliveredToHost?.Invoke(frame, frameLen);
                        }
                    }
                }

                // Re-arm this descriptor (fresh buffer ownership back to the LANCE).
                WriteDramWord(desc + 6, 0);
                WriteDramWord(desc + 2, (ushort)(MD_OWN | (rmd1 & MD_HADR)));
                _rxReadPos = (_rxReadPos + 1) & (RX_RING_COUNT - 1);
            }
        }

        /// <summary>The card's 802.3 length-consistency gate (RCVCOMPLETE gate 2). Mirrors the firmware:
        /// in 802.3 mode a frame longer than 60 bytes must have its length field == payload length.
        /// The LANCE already did the MAC address filter (gate 1) and pool check (gate 3).</summary>
        private bool PassesReceiveGates(byte[] frame, int len)
        {
            if (!_mode8023 || len < 14)
                return true;
            if (len <= 60)
                return true; // firmware passes short frames via the <=60 shortcut

            // FAITHFUL to the ENCOS firmware (seam contract §2.1): the mode word 0x1888a is a GLOBAL
            // flop, not a per-frame discriminator. While it is set the card validates bytes 12-13 as an
            // 802.3 LENGTH for EVERY frame and drops any whose value != payload length. A DIX/Ethernet II
            // frame carries an EtherType there (>= 0x0600), which never equals the payload length, so it
            // is dropped - this is exactly why TCP/IP requires the host to CLEAR 0x1888a first (which
            // takes the !_mode8023 early-out above). We deliberately do NOT special-case EtherType here:
            // dual-stack coexistence is an unsettled question (DIX plan §4), so the HLE stays a faithful
            // oracle of the flop until that is decided with real evidence.
            int lengthField = (frame[12] << 8) | frame[13];
            if (len - 14 == lengthField)
                return true;

            BumpStat(STAT_RX_8023_LEN_MISMATCH); // "bad MA length field" (§2.1 gate 2, saturating)
            Logger.Log($"EthII-HLE RX gate2 drop: 802.3 len field {lengthField} != payload {len - 14}", Logger.LogLevel.Device);
            return false;
        }

        /// <summary>Queues an already-built Ethernet frame (dst/src MAC + type/len + payload, NO FCS)
        /// for transmission via the LANCE. This is what the TRANSMIT command will call once the
        /// command channel lands; exposed for TX unit tests meanwhile.</summary>
        public bool SubmitTransmitFrame(byte[] frame, int len)
        {
            if (frame == null || len <= 0 || len > (int)BUF_SIZE)
                return false;

            uint desc = TX_RING + (uint)(_txWritePos * 8);
            ushort tmd1 = ReadDramWord(desc + 2);
            if ((tmd1 & MD_OWN) != 0)
            {
                Logger.Log("EthII-HLE TX ring full (descriptor still owned by LANCE)", Logger.LogLevel.Device);
                return false;
            }

            uint buf = TX_BUF_BASE + (uint)_txWritePos * BUF_SIZE;
            WriteDramBytes(buf, frame, len);
            WriteDramWord(desc + 0, (ushort)(buf & 0xFFFF));
            WriteDramWord(desc + 4, (ushort)(-len));  // BCNT = frame length (2's comp)
            WriteDramWord(desc + 6, 0);               // TMD3 status
            // OWN + STP + ENP (single-buffer frame), keep the HADR bits.
            WriteDramWord(desc + 2, (ushort)(MD_OWN | MD_STP | MD_ENP | ((buf >> 16) & MD_HADR)));
            _txWritePos = (_txWritePos + 1) & (TX_RING_COUNT - 1);

            // Kick the transmitter (TDMD makes the LANCE poll the TX ring on the next Clock).
            SetCsr(0, (ushort)(CSR0_TDMD | CSR0_INEA));
            BumpStat(STAT_TX_FRAMES_OK); // "frames transmitted successfully" (saturating)
            return true;
        }

        // ---- LANCE register helper -----------------------------------------------------------------

        /// <summary>Writes a 16-bit CSR through the byte-latched RDP/RAP ports. With SwapByteLanes the
        /// even port carries the high byte and the odd port triggers the write, so we always write
        /// even(high) then odd(low). Setting RAP first selects which CSR the RDP write targets.</summary>
        private void SetCsr(int csrIndex, ushort value)
        {
            LanceWordWrite(LANCE_RAP, (ushort)csrIndex);
            LanceWordWrite(LANCE_RDP, value);
        }

        private void LanceWordWrite(uint portEven, ushort value)
        {
            _lance.Write(portEven, (byte)(value >> 8));       // even = high byte (latched)
            _lance.Write(portEven + 1, (byte)(value & 0xFF)); // odd = low byte (triggers)
        }
    }
}
