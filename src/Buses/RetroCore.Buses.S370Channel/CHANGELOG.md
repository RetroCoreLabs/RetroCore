# Changelog

## Unreleased

- A channel program that reads or stores the interval timer word (location 80) through a data
  transfer, a CCW fetch or an IDAW fetch asks the CPU to bring it up to date first
  (`S370Cpu.IntervalTimerWordUse`), since a waiting CPU updates it late (GA22-7000-4 page 49).

- `IS370InterruptionSignal`: the subsystem raises a flag while an interruption condition may be
  pending, so the CPU does not call it between every two instructions.

- `ActivityOf(channel)`: what a channel is doing now (working, command, flags, status, interruption
  pending), read by the operator panel's lamps.

- The channel subsystem sleeps on the scheduler (`IWakeableDevice`) until it has work. The machine
  time of every event is unchanged.

- No channel program or I/O instruction throws "not modeled yet" any more: the 13 cases left to
  the model have one documented answer each (README, "Chosen answers").

- CAW, CCW and CSW formats, unit status and channel status bits (GA22-7000-4).
- Devices on two paths: `IS370MultiPathDevice`, `S370DevicePath` and
  `S370ChannelSubsystem.Attach(address, device, path)` (GA22-7000-4 pages 186, 191). Each path
  has its own signals, subchannel, interruption conditions, busy, operational state and system
  reset; the paths may be on two subsystems.
- `IS370SelectionRefusedDevice`: the device is told when the channel refused a selection with
  busy for it (page 205 conditions 4 and 5, page 208).
- Status a device raises on its own stays in the device until the CPU accepts the interruption
  (page 226). START I/O to such a device now gives condition code 1 with busy and the status
  instead of condition code 2.
