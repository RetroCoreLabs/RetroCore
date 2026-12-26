# ADR 0006 - One connection per serial port

**Status:** Decided by Ronny.
**Date:** 2026-12-11.
**Code:** `RetroCore.Machines.Base/src/Console/CharacterDeviceManager.cs` (commit cbc98412a),
`RetroCore.Hosting.Machines/src/Console/ConsoleCommandModule.cs` (the refusal text, in c75fbab1b).

## Decision

A serial port (any character device: a machine's serial line, terminal line or console) has
**at most one connection at a time**. A second attach is refused, and the message names the
connection that is already there:

    'serial0' already has a connection (tcp:client:127.0.0.1:9000:raw). Run console.detach serial0 first.

This holds for every way a connection is made:

 - `console.attach` by hand: refused with the message above.
 - A saved port setting (the port's own connection, made at machine start): refused beside a
   hand-attached connection, written to the log as an error.
 - The shared serial server (one TCP port that offers several lines): it already refused a busy
   line; if an attach is ever refused there, it is logged and that client is closed.
 - Recording a line to a file (`file-write`): allowed, but not at the same time as another
   connection on the same port.

To change a port's connection: `console.detach <port>`, then attach the new one.

## Why

Before this, attaching simply added another connection to the port's list. On 2026-12-11 a TDV
2200 on nd100x got two connections on serial0 (the saved port setting made one at start, a
`console.attach` added a second). Every typed byte went to both, both hosts' output was mixed
on one screen: every character showed twice, escape sequences showed as text, and the terminal
lost 1231 received bytes.

Ronny had earlier agreed on one connection; a later suggestion to allow two (for recording
beside a live line) was dropped. The question whether the 3270 display stations need two was
checked: they use their own path (`OfferBlockTerminal`) and never attach to a serial port, so
they are not affected.

## Tests

`RetroCore.Machines.Base/tests/Console/CharacterDeviceManagerTests.cs`:
`Attach_PortThatAlreadyHasATransport_IsRefused_AndTheFirstStays` (failed before the change),
`Attach_AfterDetach_IsAllowedAgain`, `SetConnection_WhileAHandAttachedTransportIsOn_MakesNoSecondOne`,
`PostedAttach_ToAPortWithAConnection_IsRefused_AndClosed`.
