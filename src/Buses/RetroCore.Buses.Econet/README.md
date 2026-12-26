# RetroCore.Buses.Econet

Acorn **Econet** network emulation for the RetroCore ecosystem.

Econet is Acorn's cheap LAN: each station has a Motorola 6854 ADLC (HDLC frame
controller) on a shared two-wire bus, and stations exchange frames with a four-way
handshake. A file server (station 254) serves disc over the net via the ANFS ROM on
each client.

This package provides the **frame-routed** Econet bus for HLE:

- `EconetBus` — routes whole frames between stations by the frame's destination-station
  byte (1-254 unicast, 255 broadcast), with a low-level `OnFrameRouted` hook and an
  optional high-level `IEconetBusMonitor` sniffer.
- `EconetDevice` — abstract station base (`StationNumber`, `SendFrame`, `OnFrameReceived`).
- `EconetController` + `IEconetHostAdapter` — the host station a machine wires its MC6854
  ADLC to (`adlc.OnFrameTransmitted -> controller.Transmit`,
  `controller.OnFrameForHost -> adlc.InjectFrame`).
- `EconetBusSniffer` / `IEconetBusMonitor` — passive frame decoder (src/dst/port/control).

It mirrors the `Buses.IEC` two-tier debug-hook pattern (named delegates, no `EventArgs`).
The four-way handshake itself is driven by the BBC's NFS/ANFS ROM through the faithful
ADLC; the bus only routes each frame. A later LLE pass can add the bit-level wired-AND
CLK/DATA wire beside this frame router. AUN-over-UDP bridging is a separate transport
layer.
