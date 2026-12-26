# HANDOFF - ND-100 TCP terminals: TAD login port and line menu (2026-12-09)

**Start this when the ND-100 machine has been ported to the NuGet packages**
(`src/Machines/NorskData/RetroCore.Machines.ND100`, deferred today). Nothing here is to be built in
the old `Emulated.*` code. Decided by Ronny, 2026-12-09.

Read first:
- `architecture/serial-port-shared-server-design.md` - the shared serial/TCP server these items
  belong to, and Ronny's ND-100 decisions of 2026-12-06 and 2026-12-09.
- `DOCS/ND100-TCP-Terminals.md` (repository root) - how the ND-100 telnet lines behave today,
  for users.

## Rules that hold for both items

1. **The hardware emulation never reads SINTRAN's internal tables.** A version that found each
   line's datafield in memory and read its state word was built, proved live and removed on
   Ronny's order (RetroCore b582cbaa1, removed in 45c231aae). Do not bring it back in any form.
2. A hang-up that leaves the user logged in is accepted on a hard-wired line: it is what a real
   ND does with default settings. Measured on a D100 copy 2026-12-09:
   - the terminal card reports the lost carrier (status bit 11 in the input and output status,
     kept through a device clear - RetroCore c5ee43834, nd100x 8f6ac68);
   - SINTRAN's driver restarts the waiting program with an I/O error after 2 seconds
     (`MP-P2-TERM-DRIV.NPL` TIAPD, `XC-P2-1.NPL` ITTOMR in NDInsight `SINTRAN/NPL-SOURCE/NPL`);
   - QED kept running; with `@TERMINAL-MODE,,,,YES` the same hang-up logged the user out.
     Login resets that answer to NO.
3. LOGOUT gives no hardware signal on a terminal line. Every control register write to
   TERMINAL 5 was logged through login and LOGOUT: nothing at logout means "hang up" (only output
   control bit 2, which ND-06.016.01 calls unused, also written at login). A hard-wired line
   therefore cannot close its connection on logout.
4. Every new option gets an `.ini` line and a help line in the same commit (RetroCore CLAUDE.md).

## C. A TCP port that gives a TAD login

**Why:** SINTRAN itself sets "log out on missing carrier" for every TAD line (remote terminals
that come in over XMSG/COSMOS): `MAKETDFS` in `PH-P2-OPPSTART.NPL`, comment "ALWAYS LOGOUT ON
MISSING CARRIERE". So a telnet user on a TAD gets what a hard-wired line cannot give: a hang-up
logs out, and the session ends at LOGOUT. Ronny wants this IN ADDITION to the hard-wired lines,
chosen per port.

Todo:
1. Find out how a TAD session is started from outside the machine: what goes over the HDLC or
   Ethernet line (XMSG) to get an ENTER prompt, and what ends it. Start from the `xmsg-decode`
   and `xmsg-protocol` skills and the TAD code in NDInsight (`MP-P2-TAD.NPL`, `RP-P2-TAD.NPL`).
   Measure on a private D100 copy (the rules in `D100-QUEUE.md`, kept beside the RCL repositories, outside this one), never on the real D100.
2. Design the setting: each TCP port is either "terminal line" (today) or "TAD login". Write the
   `.ini` command and its help text.
3. Build it in the shared serial server, not in the machine.
4. Test live on a D100 copy: a hang-up logs the user out (TERMINAL-STATUS no longer lists it),
   and LOGOUT closes the TCP connection.
5. Add it to `DOCS/ND100-TCP-Terminals.md` (or its NuGet successor).

## D. The line menu in the shared serial server

From Ronny's decisions of 2026-12-06 (see the design doc): the server's own menu, not a second
one like nd100x's (`src/ndlib/telnetserver.c`).

Todo:
1. List free and busy lines when a client connects; a busy line is refused.
2. The `B` key lists the busy lines and who holds them (for debugging).
3. Open: how "busy" is known without reading SINTRAN (rule 1). Today a line is busy only while
   it has a TCP client. Propose the answer to Ronny before building; do not decide it alone.
4. Test with the same live steps as today's work: QED left running, drop, reconnect.

## Done already (do not redo)

- Disconnecting a line from the UI or debugger closes the TCP client (RetroCore 45c231aae,
  test `TcpTerminalDisconnectTests`).
- `NetworkServer.SendData(int, string)` sends (same commit).
- Carrier bit 11 in both status registers, kept through a device clear, in RetroCore and nd100x.
