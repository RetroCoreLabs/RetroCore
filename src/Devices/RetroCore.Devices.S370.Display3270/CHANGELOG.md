# Changelog

## Unreleased

- Greeting file: a text that does not fit on its row is cut there, and one right of the last column
  is left out, instead of running on into the next row; both are reported through `Problem`.

- Where a 3270's own TN3270 server listens (2026-12-10): `Ibm3270Settings.ListenAddress` takes `all`
  (every network card, now the default), `local` (this computer only), a network card's name (its
  IPv4 addresses) or an IPv4 address (`HostListenAddresses` in Emulation.Abstractions).

- A display takes the client's model (2026-12-09): a channel-attached 3270 runs at the model the
  TN3270 client names (2 to 5) while it is connected, its alternate screen that model's size, and
  goes back to its own model when the client goes, as a local 3270 on the reference mainframe
  emulator does. Before, a 3278-3 or -4 client on TK5's model 2 displays was refused.
  `Tn3270SessionOptions.TakeClientModel`, `Tn3270ServerSession.Model`, `IDisplayStationPeer.Model`.

- Greeting screen: `Ibm3270Display.Greeting` shows a client that connects
  RetroCore's block (version, host, date and time, server and client address, machine, device
  number and terminal type) and TK5's greeting file (herclogo.txt) below it, its own information
  block left out. Only the client sees it; the device screen and the Device End are as before.
  `IDisplayStationPeer`: the TN3270 links give their addresses and terminal type.

- A Select RM in Normal state no longer sends the client a Read Modified (2026-12-07). TK5's VTAM
  chains Select RM in front of plain writes (at the TSO `***` screens among others), so the client
  was asked for its buffer before each of those writes and the chain waited for the answer. Device
  end now comes after the immediate command time; a Read Modified chained right after asks the
  client.

- The display works like the reference local 3270 (2026-12-07): a key no longer makes the device
  ask the client for its whole buffer; the client's inbound record is the enter data, unchanged. A
  Read Buffer, a Read Modified with nothing waiting and a Select RM ask the client and end when its
  record comes. A Read Partition Query goes to the client and its Query Reply is what the program
  reads. The device's own screen model stays, for stream checks and to send a lost screen again.

- `Tn3270SharedEndpoint` takes any display station (`IStationDevice`) with a model, group and name, for
  the displays of the SNA 3274 on a 3705's lines. `Ibm3270Records.FullWrite` builds the write that puts a
  Read Buffer reply back on a client, shared by both kinds of 3274.
- A display without a TN3270 client is switched off: every command but Sense gets unit check with
  Intervention Required (GA23-0061-2 Figures 1-19, 3-4). A client that goes loses the screen, the
  fields, the keyboard lock and the read state; the next one starts with an empty, unlocked screen
  and the program gets Device End (Figure 3-6 part 1).

- Sleeps on the scheduler (`IWakeableDevice`) until its next event; the machine time of every event
  is unchanged. A station event from the host (a client, a record, a negative response) rings the
  device's host wake (`IWakeableDevice.AttachHostWake`, 2026-12-05) and the machine thread takes it at
  its next tick; until 2026-12-05 the 3270 and 3287 looked for one once a millisecond of machine time.

- System reset (`IS370ResettableDevice`, GA22-7000-4 page 195, GA23-0061-2 page 1-20) for the
  display (the 3287 printer already had it).

- 3270 display station on a local 3274 D unit: channel commands, sense, local read states,
  attention through the channel signals, TN3270 server over TCP.
- IBM 3287 printer on a local 3274 D unit (`Ibm3287Printer`): write, Start Print, formatted and
  unformatted printouts to a host text file, channel end then device end, busy while printing,
  not ready without an output; offered to TN3270 printer clients (IBM-3287-1) through
  `Tn3270SharedEndpoint`.
- Display writes (Write, Erase/Write, Erase/Write Alternate, Write Structured Field, the Write
  after Select RMP/RBP) end with channel end alone; device end follows after the buffer transfer
  (GA23-0061-2 page 3-7, pages 1-71, 1-72), timed from when the channel takes the channel end.
  New setting `Ibm3270Settings.TransferNanoseconds` (default 0). A refused display write or WSF
  ends CE, then DE with unit check, sense Operation Check (Figure 3-6 part 2, page 3-10). The
  printer's position write does the same.
- Both devices take `IS370CommandChainingDevice`: a command chained after a Write Structured
  Field or after a write with Start Print gives unit check, sense Operation Check, on the write's
  own device end, which ends the chain; the printer drops the held print (Figure 3-6 part 2,
  page 3-10; Figure 1-19). The two "not modeled" throws for it are gone.
- A Read Partition Query sent to the 3287 is answered: device end, Attention, Data Pending Read;
  Read Modified gets AID X'88', Usable Area with the 3287 values and Implicit Partition in its
  printer form (pages 1-35, 1-49 to 1-58, 1-60, 1-64, 1-65). The throw for it is gone.
- Display: a key from the client while the device keyboard holds System Lock in Normal state is
  taken after a reset, as the client's RESET key (never sent) cleared it there (GA23-0059-4 pages
  2-9, 3-21; GA23-0061-2 Figure 1-16 part B).
