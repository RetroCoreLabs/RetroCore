# RetroCore.Chips.NorskData

Norsk Data custom chips and gate arrays for the RetroCore emulator.

## Chips

### NDOBCON — the OCTObus adapter gate array

`src/OBCON/NDOBCON.cs`

The OBCON gate array is the heart of the OCTObus Adapter (OBA) used by the Samson
ACCP (ND-324716) and the DIOC. Naming comes from ND-14001-1-EN chapter 4: *"An
OCTObus Adapter (OBA) is implemented on the DIOC. Its design is centred upon the
OBCON gate array chip."* — which settles the NDOBCON-vs-OCTC question.

Software sees a **16-bit frame** in each direction, not the 32-bit wire frame:

```
 15   14   13........8   7..............0
| C | B  |  Dest/Src   |   Information   |
```

`C` = the information byte is a control byte (clear = kick/data).
`B` = broadcast, so the address field is a node *type* rather than a node number.

**Registers are spread across several chip selects**, so the chip does not
implement `IMemoryDevice` itself. Attach it with:

```csharp
NDOBCON obcon = new NDOBCON();
builder.Memory()
    .Device(obcon.CreateTransmitPort(0x00770004), "OBCON-TX")
    .Device(obcon.CreateStatusPort(0x00770007), "OBCON-STATUS")
    .Device(obcon.CreateReceivePort(0x00880000), "OBCON-RX");
```

## Transmission is faked — deliberately

There is no peer on the bus in the current build. Transmitted frames are counted,
recorded in a ring for tests, and dropped, and the transmitter always reports
ready.

That is not laziness: the ACCP firmware's transmit ready-poll
(`OctobusTransmitWord` @0x7890) is an unbounded `beq` spin with **no timeout**, so
a transmitter that ever reports busy hangs the card outright — exactly as real
hardware would with a dead bus. Reporting ready is what lets the ACCP boot.

Reception is not faked. Frames only appear if something calls
`QueueReceiveFrame`; with an empty queue the receive-available flag stays clear,
which is what a quiet bus looks like. Nothing is invented on the receive side.

To bridge to a real peer, handle `OnFrameTransmitted`.
