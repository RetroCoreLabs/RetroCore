# Changelog — RetroCore.Chips.VirtIO

## Unreleased

- The chip tools show the 32-bit registers whole, and the configuration space of the kind of device that is fitted.

## 0.4.0 — chip browser metadata

- `VirtioMmioRegister`: the version 2 register map for the chip browser, with the bit enums
  `VirtioStatusBits` and `VirtioInterruptBits`. QueueNum and the queue address registers are
  write-only in the spec and listed read-write, because this model reads them back.
- `VirtioMmio` and `VirtioGpu` name their year (2014, the VIRTIO 1.0 spec; 2019, VIRTIO 1.1).
- `VirtioGpu`: the display statistics measure the frame rate with a `FrameRateTracker`
  instead of reporting the nominal refresh rate.
- `RegisterMapTests`: 3 tests.

## 0.3.0 — entropy, input and GPU devices

- `VirtioRng`: the entropy device (device ID 4), one request queue, every writable byte of a
  chain filled from a `VirtioEntropySource` (the host's cryptographic generator by default).
- `VirtioInput`: the input device (device ID 18) with its configuration space (name, serial,
  device IDs, property and event bitmaps, absolute axis ranges). Events go out one per
  eventq buffer; `Commit` closes an update with EV_SYN and queues it whole or drops it whole
  when the 256-event ring is full. statusq writes (LEDs) raise `OnStatus`.
  `CreateKeyboard` and `CreateTablet` build the two usual devices.
- `EvdevKeyMap`: host keys to Linux evdev key codes by position on a PC keyboard.
- `VirtioGpu`: the 2D GPU device (device ID 16), one scanout, as an `IDisplayChip`. Display
  info, 2D resources in the eight formats, backing pages, transfers, set-scanout, flush and
  the cursor (update and move, 64x64, blended at flush); fences echoed; resources over
  64 MiB refused with OUT_OF_MEMORY.
- `VirtioQueueWaiting` is shared by the net and input devices.
- 27 new tests (62 in all).

## 0.2.0 — virtio-net

- `VirtioNet`: the network device (VIRTIO 1.2 section 5.1), one receive and one transmit
  queue, features VERSION_1, MAC and STATUS (link always up), no offloads. A 12-byte packet
  header with VERSION_1, 10 bytes without; received frames get num_buffers 1. It is an
  `IEthernetController`, so it joins a machine's Ethernet manager and its host backend.
- Received frames wait in a ring of 64; a receive buffer is filled when a frame waits and
  otherwise left on the available ring. A frame too short, too long (over 1518 bytes), too
  big for the buffer, or arriving with the ring full is dropped and counted.
- `VirtioMmio.NotNow`: a device's `Process` can return it to leave a chain on the available
  ring; `VirtioMmio.ServeQueue` walks a queue again when the device has data. A walk that is
  asked for while one is running (a frame answered during a transmit) runs after it, never
  inside it.
- `VirtioMmio` refuses a device with more than 32 queues (ArgumentException).
- 10 new tests (35 in all): identity and configuration space, header lengths, transmit,
  receive into a waiting buffer, a buffer waiting for a frame, drops, the answer that
  arrives during a transmit.

## 0.1.0 — virtio-mmio and virtio-blk

- `VirtioMmio`: register layout version 2, split virtqueues, device status and feature
  handshake (FEATURES_OK refused for a bit the device did not offer), queue registers fixed
  while the queue is ready, interrupt status and acknowledge, no shared memory regions,
  configuration space at 0x100. Device ID 0 when the slot is empty.
- Errors set DEVICE_NEEDS_RESET and raise the configuration-change interrupt after
  DRIVER_OK: a descriptor index past the queue, a chain longer than the queue, an indirect
  descriptor, a readable buffer after a writable one, a failed DMA.
- `VirtioBlk`: IN, OUT, FLUSH, GET_ID (zero serial); IOERR for a partial sector, a transfer
  past the end, a write to a read-only disk, or no disk; UNSUPP for other types. Features
  VERSION_1, FLUSH, and RO for a read-only mount. Configuration space: capacity.
- 25 tests: identity, empty slot, feature handshake, queue registers, read, write, framing
  independent of descriptor layout, errors, two requests per notify, NO_INTERRUPT.
