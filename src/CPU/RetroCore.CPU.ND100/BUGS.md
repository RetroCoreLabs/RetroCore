# BUGS - ND-100 conversion to the NuGet packages

Faults that were found and fixed in the legacy ND-100 code (`Emulated.HW`, `Emulated.Tests`,
`Emulated.Tests.ND100`) and that the NuGet version of the same code must not bring back.

Read this before converting the HDLC card, its TCP line (the "modem"), or the Telnet line classes.
Each entry says what went wrong, what the fix is, where it is in the legacy tree, and which test
proves it. When a piece is converted, convert its test with it and see the test fail without the
fix before trusting it.

All fixes below are in commit `2d26e4f9d` (work of 2026-12-23). File paths are from the root of the
legacy repository.

## To carry over during the conversion

### 1. One client per TCP line - the port must be closed while a client is served

- **Fault:** the line server kept its listening port open while it served a client. Windows then
  completed a second connection by itself (listen backlog). That second client believed it was
  connected and sent into a socket nobody read. When the first client left, everything the second
  one had sent was delivered in one burst.
- **Seen as:** an ESP32 gateway box had connected first to the HDLC port of one SINTRAN machine
  (D100). A second machine (D103) then "connected" and sent an hour of link-start frames (3525
  SABM) that all arrived at once when the box went away. The XMSG link was left half up: visible
  in `LIST-LINKS`, no route.
- **Fix:** the server closes its listener as soon as it accepts a client, and opens it again when
  that client is gone. A second caller is refused by the operating system at once. If the port
  cannot be opened again, it retries at most once a second.
- **Where:** `Emulated.HW/Common/Telnet/TelnetServer.cs` (`TryAccept`, `StopListening`,
  `StartListen`, and the "client is gone" path).
- **Test:** `Emulated.Tests/Telnet/TelnetModemLineDropTests.cs`,
  `SecondClient_IsRefusedWhileTheFirstIsServed_AndTheNextOneGetsInAfterItLeaves`.
- **Also checked on running machines:** a second connection to the port was refused while the first
  stayed up.

### 2. Carrier must follow the TCP connection

- **Fault:** the TCP modem switched carrier (signal detector, CCITT circuit 109) on once at start
  and never off. The HDLC card, and SINTRAN behind it, could not see that the line had dropped, so
  links were not hung up when the TCP connection went away.
- **Fix:** carrier is on while there is a TCP connection and off while there is none, on both the
  listening and the connecting side. Carrier changes before "connected" is reported, so a listener
  that reads the pins in its connected handler already sees the new value. Data set ready (DSR)
  is still on from start: it says the modem is there, not that the far end is.
- **Where:** `Emulated.HW/Common/Telnet/TelnetModem.cs` (`SetConnected`, `StartModem`).
- **Tests:** `TelnetModemLineDropTests.cs`,
  `Carrier_IsOffWithNobodyConnected_OnWhileConnected_OffAgainWhenTheClientLeaves` and
  `Carrier_OnTheConnectingSide_FollowsTheConnectionToo`.
- **Keep with it (older fix, same method):** bytes sent while nobody is connected are lost, and the
  send buffer is emptied when the line goes up or down. A real line does not deliver them later.

### 3. The HDLC card must act on a carrier change

- **Fault:** with carrier always on, nothing in the card depended on it changing. Once carrier
  followed the connection, the request-to-send gate did not follow its signal-detector input.
- **Fix:** on a signal-detector change the card updates the receiver status bit (IOX+10, carrier
  bit 0o40), recomputes the request-to-send gate (the signal detector is one of its three inputs,
  ND-12.018.01 page A-19), and raises the modem-status interrupt on level 13.
- **Where:** `Emulated.HW/ND/CPU/NDBUS/NDBusHDLC.cs` (`Modem_OnSignalDetector`, `UpdateRQTS`).
- **Tests:** `Emulated.Tests/NDBusDevices/TestNDHDLCDefects.cs`,
  `CarrierDropsAndReturns_RaisesLevel13EachTime_AndReceiverStatusFollows` and
  `RequestToSend_FollowsTheCarrier_WhenTheControlBitIsSet`.

### 4. A peer that goes away without closing must be found (TCP keep-alive)

- **Fault:** a peer that loses power or has its cable pulled sends no close. With no traffic the
  operating system keeps the connection "established" for ever, and the line looks up.
- **Fix:** keep-alive is switched on for every line socket, on the accepted client and on the
  connecting side: first probe after 5 seconds of silence, then one every second, broken after 3
  unanswered probes. The line code then sees the drop the same way as a normal close (fix 2).
- **Where:** `Emulated.HW/Common/Telnet/TcpKeepAlive.cs`, called from `TelnetServer.cs` and
  `TelnetClient.cs`.
- **Test:** `TelnetModemLineDropTests.cs`, `KeepAlive_IsSwitchedOnWithTheStatedTimes`.
- **Also checked on a running machine:** a silent connection whose packets were then dropped was
  let go 5.4 seconds later and the port opened again.

### 5. The line I/O loop must wait for data and keep the byte order

- **Fault:** `NetworkIOThread` (the I/O class behind `TelnetServerV2` / `TelnetClientV2`, used by
  tests only at the time) never waited for data: it asked "anything there?" in a tight loop, and
  it handed received data on through `Task.Run`, which does not keep order. Measured on the old
  code: one idle connection used 1.7 processors, and numbers sent 0, 1, 2, ... arrived with 2 as 3.
- **Fix:** two loops. The receive loop awaits the socket and raises the data event itself, in
  order. The send loop awaits the queue and sends each buffer whole. A full send queue makes the
  sender wait; it does not start a task. "Connection lost" is raised once.
- **Where:** `Emulated.HW/Common/Telnet/NetworkIOThread.cs`, `TelnetServerV2.cs`,
  `TelnetClientV2.cs` (both now use the in-order event), `TelnetBase.cs` (warning comment on the
  event method that does not keep order).
- **Tests:** `Emulated.Tests/Telnet/TelnetV2LineBehaviourTests.cs`,
  `BytesArriveInTheOrderTheyWereSent` and `IdleConnection_UsesNoProcessorTime`.
- **Rule for the NuGet version:** never hand received bytes of one line to `Task.Run` or the
  thread pool one buffer at a time. HDLC frames out of order look like line faults to SINTRAN.

### 6. A test must wait for a TCP connection on the clock, not on emulator ticks

- **Fault:** the two-machine HDLC tests waited for the TCP connection by counting emulator ticks.
  On a fast PC the count was over in about 40 ms, before the host threads had connected, and the
  test failed now and then with "Machines failed to connect in time".
- **Fix:** wait on the host clock (up to 10 seconds), ticking the machines while waiting.
- **Where:** `Emulated.Tests.ND100/HDLCTests.cs` (`WaitForMachinesToConnect`).
- **Rule for the NuGet tests:** anything done by host threads (connect, accept, close) is waited
  for on the host clock. Emulator ticks measure emulated time only.

## Still open in the legacy code - do not copy these as they are

Read in the code, not fixed, and not seen to fail. Also listed in `Nuget/BUGS.md`.

- **`TelnetModemV2.SendByte` / `SendBytes`:** when the send queue is full they start a `Task.Run`
  to send later. Two such tasks can finish in either order, so buffers can go out reordered.
  Mended in this repository 2026-12-29; the old repository still has it.
- **`TelnetServerV2`:** never closes the socket of a client it has accepted.
  Mended in this repository 2026-12-29; the old repository still has it.
- **`DMA_BLAST_MultiBuffer_LargeTransfer(TCP_LEGACY)`:** uses a fixed tick budget for a transfer
  that goes over TCP (same kind of fault as entry 6). It passed in 20 of 20 runs; not changed there.
  Here (2026-12-29) the test waits for the transfer itself, and `DMA_TenKilobytes_EveryByteArrivesInOrder`
  checks every byte of ten kilobytes; the old test only prints whether its data is right.
