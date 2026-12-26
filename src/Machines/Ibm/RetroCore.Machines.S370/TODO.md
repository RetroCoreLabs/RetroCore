# RetroCore.Machines.S370 - what is left

```status
package: RetroCore.Machines.S370
phase: IN PROGRESS - generic System/360 and System/370 machines (storage size, model and CPU id are settings, 16 MB by default) with channels and devices from the device list; a .core/.bin storage image loads at 0 and starts from the PSW at 0, or IPL from a device
boots: TK5 (MVS 3.8J) to "system initialization complete" with SNASOL up, instructions-per-second=full (measured by hand in retrocore-cli 2026-12-02, no test holds it). Channels and devices come from the device list settings (device0-15: 3215/3210/1052 consoles, 3270 displays, 2311/2314/3330/3330-11/3340/3350/3350-on-3830-2/3375/3380/3390 disks, 2401/3420 tape, 2540/3505 readers, 2540/3525 punches, 1403/3211/3287 printers, 3088 CTC, 3705 communications controller (no ROM file supplied with it; its lines can carry SNA 3274s whose displays are on the shared 3270 server), 2703 transmission control (Teletype and 2741 lines with telnet terminals; binary synchronous lines with TCP line ends); default one 3215 at 009). Clock setting machine|host and time-zone; operator keys as s370.* host commands. Stand-alone programs run to their wait PSW and can be stepped in the debugger (2026-12-01: retrocore-cli --machine s370-generic --dap, three instructions stepped, registers read, wait state reported)
tests: 202 / 202 green (2026-12-03, whole machine test project, explicit tests not counted)
blocker: with 3705 mode ncp-hle (high-level emulation of NCP, allowed 2026-12-03) VTAM activates N07-N15, TCAM F TP,ACTIV=T07 completes and a TN3270 client reaches the logon screen on 660 ([Explicit] Boot_TK5_with_the_NCP_high_level_emulation); TSO logon HERC01 reaches the TSO welcome through the 3705 (the 3274 answers TSO's query out of turn, Ronny's choice 2026-12-04). In the real mode the 3705s are not loaded (no real NCP in TK5). Plan in docs/architecture/s370-3705-2703-plan.md
```

## Next

0. Mode ncp-hle: the 1 in about 7 TK5 runs with no BIND after RSP(ACTLU), and SNASOL's X'979000' (BUGS.md). Later: real NCP, plan section 10.
1. Operator panel: address compare STOP and the interval timer DISABLE switch (the CPU has
   neither yet; the drawn panel dims both and says so).
2. Per-model machines (real storage sizes, CPU id for STIDP).
3. Open defects seen while stepping in the debugger (2026-12-01):
   - `machine.load` in a `--script` file did not load the image (storage stayed zero);
     cause not found yet.
   - the debugger's disassembly shows only the first byte of the LAST instruction in a
     request (seen on LPSW at 0x206: "82" instead of "82 00 02 10"); cause not found yet.
4. Device list leftovers (2026-12-02):
   - `Problems` now gets the posted problems, but no host shows the list to the user yet.
   - the punch's start key is pressed at the
     first run, a reader's at its first tick after a deck arrives.
