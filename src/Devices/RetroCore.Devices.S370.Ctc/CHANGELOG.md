# Changelog

## 0.1.0 (unreleased)

- Sleeps on the scheduler (`IWakeableDevice`) until its next event; the machine time of every event
  is unchanged. The link is looked at once a millisecond, every 100 microseconds while a read or write waits, and on every clock during a transfer.

- First version: both sides of the System/370 channel-to-channel adapter (GA22-6983-0) over a
  TCP link between two emulators; all Figure 1 commands, attention, compatibility and extended
  modes, halt, system reset, sense adapter state.
- High-speed data mode, the I/O interface switch with its indicator (offline to the Y side), a lost
  link taken as a system reset of the Y side (GA22-6974-4 page 24); wire protocol version 2.
- Status the adapter raises stays in the adapter until the CPU accepts it (channel change,
  GA22-7000-4 page 226). An X halt now resets an attention for Y that Y has not taken (page 13);
  the indicator test expects device end alone for Y.
