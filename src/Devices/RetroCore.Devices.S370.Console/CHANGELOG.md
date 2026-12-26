# Changelog

## Unreleased

- A key from a transport's thread only rings the console's host wake (`IWakeableDevice.AttachHostWake`,
  2026-12-05); the machine thread takes the keys in the console's clock at its next tick, so a waiting read
  ends on the machine thread. It used to end on the thread the byte came on. A console with no scheduler
  (driven by hand) takes keys at once as before.

- 3215 / 3210 / 1052 console printer-keyboard: write, write with carrier return, read, sense,
  no-op, alarm, request key, ready key, code page 037, 3215 timing (GA24-3550-1, GA24-3557-3).
- A typed line shows as it is typed and presses REQUEST by itself; backspace; `InstantPrinting`.
- END and CANCEL as keys of their own (`PressEndKey`, `PressCancelKey`), and `LineBegun` /
  `LineWaiting` so a host can show which key has an effect.
