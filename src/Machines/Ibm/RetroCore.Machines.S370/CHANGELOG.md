# Changelog

## Unreleased

- The initial program loading reads the PSW and stores the device address over the bus.

- A 3270 with its own port (2026-12-10): the listen value of the device entry takes `all` (the
  default), `local`, a network card's name or an IPv4 address (`3270:0C0:3270:2:all`).

- 3270 greeting screen: a TN3270 client that connects to a 3270 is shown
  RetroCore's version, this computer, the date and time, the server and client addresses, the
  machine and the device number, with TK5's greeting picture (herclogo.txt) below. Settings
  `tn3270-greeting` (default `true`) and `tn3270-greeting-file` (default `auto`: herclogo.txt beside
  the IPL disk image or in the folder above it). The system in the machine sees no difference.

- Full speed: the interval timer no longer wakes an idle machine every 1/300 s. A waiting CPU
  updates location 80 late (GA22-7000-4 page 49) and sleeps to the interruption itself; a channel
  that touches the word sees the exact count. Idle test machine: about 3 host wake-ups in 300 ms
  instead of 90. Idle TK5 at full speed: 9-11 % of one core, no better than before (7.7-8.3 %),
  because MVS itself still runs about 400,000 instructions a second when idle.

- Full speed: a CPU in the enabled wait lets the host thread sleep until the next device or timer event,
  100 ms at most, instead of 1 ms at most. Outside work ends the sleep at once through the scheduler's wake
  bell (`DeviceScheduler.Bell`): a key, a deck, a TN3270 client or record, a stop request, a host command.
  An idle TK5 woke the host about 1,000 times a second, of which about 40 found an interruption; the
  card reader, the 3270s and the 3287 looked for host input once a millisecond. They now ring their host
  wake. The stopped state and the IPL still sleep a millisecond at most. README says so.

- `disk-speed` setting: `instant` (default) or `real` disk drive timing. Instant runs the same drive model
  with no machine time for seeks, rotation and transfer, and fixes the SNASOL U0006 start-up race of
  MVS 3.8J turnkey 5. Help, settings window and README say so.

- A 3705 line file's `station=hdlc` gives an SDLC line a far end as byte-stuffed HDLC frames over TCP
  (the stream of nd100x `--hdlc` and the HDLC gateway), listening or calling; the 3705 service starts
  it like any TCP far end. README says so.

- Lines can call out to their far end: a 3705 line file's `call=HOST:PORT`, and a `bsc` 2703 entry's
  last value `call` (`2703:670:bsc:4:37670:othermachine:2400:leased:call`: LISTEN is then the far
  end's host, PORT its port). It calls again every second while the far end is not there. The 3705
  service starts any TCP far end (`ITcpLineEnd`); `s370.line-status` says `calls HOST:PORT`. Help
  text and README say so. Test `A_2703_binary_synchronous_line_can_call_its_far_end`.

- 3705 entries take a mode: `real` (default) or `ncp-hle`, a high-level emulation of NCP, allowed for NCP only: `3705:660:II:128:*:*:ncp-hle:N07:N08:7:8:00017:4`. The switched
  3274's displays are in the shared 3270 server as group `NCP660` (`IBM-3278-2@NCP660`). Help text and
  README say so. [Explicit] `S370Tk5TpLinesTests.Boot_TK5_with_the_NCP_high_level_emulation`.
- `Tn3270SharedEndpoint` (Display3270) queues a client's departure for the device before it frees the
  station; the other order failed `A_tn3270_client_reaches_the_machines_3270_...` in full runs.

- Setting `coprocessor-run-behind` (microseconds, 0 = exact, the default; MachineBase's shared setting):
  how far the 3705s may run behind the CPU, at most 32 us each. `Time_TK5_with_3705s` takes it as a fourth
  value (cases 8 3705s with the ROS at 32 us). Test `Coprocessor_run_behind_is_a_setting_in_microseconds`
  (seen red with the setting not applied).

- Explicit test `Time_TK5_with_3705s` times an IPL of TK5 plus 30 or 640 million slots with 0, 1 or 8
  3705s, with and without IBM's ROS, and prints the 3705 instructions per machine second. Numbers in
  s370-3705-2703-plan.md section 1.2c. `BootTk5` takes the number of 3705s.

- The explicit test `Boot_TK5_and_connect_tn3270_clients_to_0C0_and_3C0` now presses ENTER on each
  empty screen after the connect, types `LOGON HERC01` and the password at 0C0, and writes each screen
  to the S370 screenshots folder. Measured: TK5's VTAM and TCAM write to a 3270 again after an Attention,
  not after the Device End of the connect; the TSO logon reaches the TK5R welcome screen, and 3C0 gives
  `IKJ54012A ENTER LOGON -`. The instruction trace now starts only at the connect's Device End.

- The explicit TK5 TP test (`S370Tk5TpLinesTests`) also configures the tape at 480, the VTAM 3270s at
  0C0-0C6 and the 3287 at 0C7, as TK5's configuration has them. Measured with it: job TP allocates and
  starts, enables its 2703 lines and opens its 3270s; only its 3705s fail (no ROS file). README "Target
  MVS system: TK5" says which devices TK5's jobs need.

- Device type `2703`, kind `bsc`: binary synchronous lines are built (`RetroCore.Devices.S370.Tcu2703`), and
  each line's far end is a TCP line end (`TcpLineStation`) on PORT + n, started and closed with the
  machine's host services; `2703:670:bsc:4:37670:127.0.0.1:2400:leased` in the help text and README.
  `s370.line-status` shows a bsc line's character phase, transparent mode and TCP port.

- Device type `2703` (`S370Tcu2703DeviceType`): a 2703 line set with one device address per line and
  telnet terminals, `2703:ADDRESS:KIND:LINES:PORT:LISTEN:SPEED:LINE`; in the config window's choices and
  the help text. An entry may now take several addresses (`IS370DeviceTypeAddressCount`,
  `S370InstalledDevice.MoreDevices`); the device list refuses overlaps and sets that run past a channel's
  end. `s370.line-status` shows a 2703's lines.
- A 3705's line file with `lus=` gives SNA 3274 displays, each offered through the shared 3270 server as
  `<3705>-<line>-<LU>`, such as `660-020-02`.
- The channel test of device end after its machine time runs at a fixed 1,000,000 instructions a second:
  at full speed machine time follows the host clock, and the test depended on how busy the host was.
- Device type `3705`: communications controller with a type 2 channel adapter, its read-only storage from a
  file; keys with `s370.button`, `s370.3705-status`. A line file gives it a type 2 scanner with lines;
  `s370.line-status`.
- Full speed: a waiting CPU sleeps until the next device or timer event, a millisecond at most and to
  about half a millisecond (was `Thread.Sleep(1)`); the time executing and waiting is counted
  (`MachineBase.HostSpeedMeter`).
- An idle machine wakes the host less often: the 3270 displays, the 3287 and the card readers look for
  host events on the same millisecond of machine time (was about 1,390 sleeps a second with TK5's
  15 displays, about 1,100 now). No device event moves (`S370SleepTests`).

- The Model 50 and Model 65 panels are drawn in the proportions of IBM's figures, with every key, switch,
  lamp and roller legend; lamps whose state the machine has follow it while running (storage address
  and data, PSW, D and E registers, channels, interruption requests). PSW RESTART works on both.
  Model 65 roller lamps are in the places of Y25-0501-2 (a parity lamp before each byte).

- `console-speed` setting: `instant` (default) or `real` printing on the 3215, 3210 and 1052.
- `instructions-per-second=full` is the new default: the CPU runs as fast as the host can and machine
  time is real time (`S370MachineBase.HostSpeed.cs`, `MachineBase.RunsAtHostSpeed`). Numbers are still
  accepted as before.
- Device and idle time is skipped, not clocked: the devices and the channels sleep until their next
  event, and the slots of a wait, the stopped state and an IPL go by in one step. Nothing the guest
  sees changes (`S370SleepTests`).

- Generic System/360 and System/370 machines: 16 MB storage, load a storage image and start from the PSW at 0.
