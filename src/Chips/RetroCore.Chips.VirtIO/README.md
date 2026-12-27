# RetroCore.Chips.VirtIO

VirtIO devices for the RetroCore ecosystem, following Virtual I/O Device (VIRTIO)
Version 1.2 (the entropy, input and GPU devices from Version 1.4):

- **`VirtioMmio`**: the virtio-mmio transport, register layout version 2 (no legacy
  interface), with split virtqueues. A slot with no device answers with device ID 0, as
  QEMU's empty slots do.
- **`VirtioBlk`**: the virtio-blk block device. It holds no image: it reads and writes
  through the block callbacks of the machine's storage manager (`IStorageCallbackReceiver`).
  IN, OUT, FLUSH and GET_ID; capacity in the configuration space; read-only when the image
  is mounted read-only.
- **`VirtioNet`**: the virtio-net network device, one queue pair, MAC and link status in the
  configuration space, no offloads. It is an `IEthernetController`: register it with the
  machine's Ethernet manager, and have its `OnQueueWaiting` event call the slot's
  `ServeQueue` so a frame from the wire finds a receive buffer.
- **`VirtioRng`**: the entropy device. Every writable byte of a request is filled from a
  `VirtioEntropySource`, the host's cryptographic generator unless the machine gives another.
- **`VirtioInput`**: the input device, with its configuration space (name, IDs, event
  bitmaps, absolute axes). `Send` and `Commit` queue an update of Linux evdev events closed
  by EV_SYN; `OnQueueWaiting` asks for the slot's `ServeQueue`, as with the network card.
  `CreateKeyboard` and `CreateTablet` build the usual two. `EvdevKeyMap` turns host keys
  into evdev key codes by position.
- **`VirtioGpu`**: the 2D GPU device with one scanout, as an `IDisplayChip`: resources,
  backing pages, transfers, scanout, flush and a 64x64 cursor. No 3D, no EDID.

Guest memory is reached through two delegates the machine supplies, `VirtioDmaRead` and
`VirtioDmaWrite`. Every register takes byte accesses, as the bus delivers them; a 32-bit
store arrives as four bytes, lowest address first.

A request is served when the driver's store to QueueNotify retires, then the used-buffer
interrupt is raised (unless the driver asked for none). A malformed chain or a failed DMA
sets DEVICE_NEEDS_RESET.

Not modelled: indirect descriptors and event indexes (not offered), packed virtqueues,
and announcing a disk mounted while the guest runs.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.VirtIO.html) for the full surface area exposed by this NuGet package.

## Installation

```bash
dotnet add package RetroCore.Chips.VirtIO
```

## Usage

```csharp
using RetroCore.Chips.VirtIO;

VirtioBlk disk = new VirtioBlk();
machine.AddController("vda", disk);   // wires the storage manager's block callbacks
VirtioMmio slot = new VirtioMmio(0x1000_1000, disk, ReadRam, WriteRam);
slot.OnInterruptChanged += high => plic.SetLine(1, high);
```

`RetroCore.Machines.RiscV` (`RiscVVirt`) wires eight slots: disk, network
card and entropy source in the first three, and on a desktop machine the GPU, keyboard and
tablet in the next three.

## License

MIT License — see [LICENSE](LICENSE).
