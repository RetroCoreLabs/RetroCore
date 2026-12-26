# NOTIS-BG draws the chart frame but no curve - how to reproduce and debug

Written 2026-12-11 for the next session (human or LLM) that takes over this bug. Every step
below was run on 2026-12-11 unless it says **NOT TESTED**. Facts are marked as measured;
guesses are marked **GUESS**.

## 1. The bug in one paragraph

NOTIS-BG (Norsk Data business graphics, ND-100 program, version C04) runs on SINTRAN III in the
nd100x emulator, with a TDV 2200/9 S graphics terminal on a serial line. A line chart of the
sample data `BG-EX06-EN-C04:DABG` draws its frame, its axes, the tick marks and the axis titles,
but **no curve line**. The data form shows the right numbers (category 1.0 .. 9.0, value set 1
32.4, 39.8, 43.5, ...).

What has been measured so far:

- With the axis limits left empty ("computed from data", manual ND-863033-2-NO p.36) the category
  axis came out as -1 .. 1. That is what a set of categories that are all 0 would give.
- With the category limits typed in by hand as `1.0 9.0`, the frame and axes draw right
  (category 1..9, value 30..48) and **still no curve**. So the automatic axis computation is not
  the fault: the category values reach the drawing code outside 1..9.
- **GUESS, NOT VALIDATED:** the category values reach the plot as 0 (or some other value outside
  the range), so every point is clipped away.
- The value sets read right (the value axis follows them).
- The nd100x float routines `float_do_dnz` / `float_do_nlz` (`~/repos/nd100x/src/cpu/float.c`,
  around line 404-500) were checked by hand: DNZ gives 1..9 for 1.0..9.0. Smoothing was ruled
  out the same way. That does not rule out another DNZ/NLZ scale value, or another instruction.

The terminal side is ruled out, and the curve IS sent. **MEASURED 2026-12-11** by decoding, in
order, every graphics byte of the recorded chart
(the file `notis-bg-ex05-ex06.bin`, 14,785 bytes: the host bytes of the recorded EX05/EX06 session. It is
NOTIS-BG's own output and is kept outside the repository; the picture drawn from it is
`src/Machines/NorskData/RetroCore.Machines.TDV2200/screenshots/notis-bg/notis-bg-ex05-ex06.png`. From the last
`ESC "5;1h` to the end; the vector addresses are Tektronix style: GS starts a line, then
high Y `20-3F`, low Y `60-7F`, high X `20-3F`, low X `40-5F`):

- The chart frame is X 87..589, Y 75..228, with grid lines at Y 114, 152 and 190.
- After the frame comes ONE line of 801 points. Every point has X = 338, the exact middle of
  the frame (category 0 on the -1..1 axis). Y runs 79..216.
- Points number 0, 100, 200 .. 800 of that line have Y = 79, 150, 185, 193, 172, 135, 196,
  216, 205. On a 32..48 value axis that is 32.4, 39.8, 43.5, 44.3, 42.1, 38.3, 44.7, 46.8,
  45.6: the nine values of the data table, with 100 smoothing steps between each pair.

So NOTIS-BG computes the whole smoothed curve, and the Y of every point is right. Only the X
of all nine data points is the same number (0). The fault is in how a numeric category becomes
X, before the smoothing, on the ND side. The plan for finding it is in
`NOTIS-BG-NO-CURVE-DEBUG-PLAN.md` beside this file.

## 2. What you need

| Thing | Where | Note |
|---|---|---|
| nd100x | WSL `~/repos/nd100x`, binary `build/bin/nd100x` | Read `REPOS.md` at the RetroCore repo root before editing it. |
| The SINTRAN disk | `BIGDISK0-K-102.IMG` (75 MB), the D102 test machine's disk, from Ronny's RetroCore test folder `HDLC2-TDV` | Ask Ronny where it is if you cannot find it. **Always work on a COPY.** Never touch the real D100/D102 machines (see D100-QUEUE.md in the RCL folder beside the repositories). |
| A TDV 2200/9 S terminal | RetroCore's TDV 2200 model in `retrocore-cli` (the one used on 2026-12-11) | Package `src/Machines/NorskData/RetroCore.Machines.TDV2200`. |
| RetroTerm (optional) | RetroTerm's TDV mode | **NOT TESTED** for this bug: nobody has checked that RetroTerm draws TDV 2200 graphics for NOTIS-BG. Use RetroCore's model first. |
| A DAP client | any; nd100x's debug port is TCP 4711 | See the trap in 2.1. |

### 2.1 Traps that cost time on 2026-12-11

- **nd100x's debug port serves ONE client per run.** In libdap
  (`~/repos/libdap/libdap/src/dap_server.c`, `dap_server_run`) the server stops when the first
  client leaves. A second client then hangs. Open ONE long-lived DAP connection and keep it for
  the whole run (a small loop that reads requests from a file and writes the replies worked).
- **The CPU trace ring holds 65536 instructions** (`CPU_RING_CAPACITY`,
  `~/repos/nd100x/src/cpu/cpu_types.h:1072`). A bigger `ringCapacity` is not honoured. Turning
  tracing off empties the ring. The chart is computed right after the draw key, in far more
  than 65536 instructions, so a plain "trace everything" run only shows the last moment.
- **The `pcFilter` argument records only instructions at EXACTLY that PC**
  (`~/repos/nd100x/src/cpu/cpu.c:1029`). It is a single address, not a range, and the address is
  the 16-bit program address (no page-table bank). Good for "how often and with what registers
  does this one instruction run".
- **nd100x's telnet line menu drops or delays the first keys** typed after connecting, even with
  only one connection. Read the screen after every send; never trust that a key arrived.
- **One connection per serial port.** If the terminal program reconnects by itself (an old
  saved port setting), you get two connections on one line and garbage. Detach and attach once.
- **Without the line set-up in 4.2, NOTIS-BG's output is broken by XON/XOFF characters.**

## 3. Start the machine

```bash
# in WSL; RUN is a work folder of your own (not a drive root), holding a COPY of the disk
cp <path-to>/BIGDISK0-K-102.IMG $RUN/SMD0.IMG
touch $RUN/empty.ini
cd $RUN && tail -f /dev/null | ~/repos/nd100x/build/bin/nd100x --pipe --config=empty.ini \
    --boot=smd --smd0=SMD0.IMG --cputype=ND120CX --fpp=48 --telnet=9000 \
    --debugger-no-pause --port=4711 > console.log 2>&1
```

- `--fpp=48` matters: the NOTIS-BG on this disk is the 48-bit float version
  (manual `10724B_NOTIS-BG_for_ND-100_Business_Graphics_48_bits_floating_format`).
- `tail -f /dev/null |` keeps the console's input open so `--pipe` does not see end of file.
- Telnet 9000 is the line menu for the terminal lines. **Terminal 39 = SINTRAN logical device
  47 (octal).** Terminal 49 = ldn 61.
- Wait for SINTRAN to come up (`console.log` shows the boot).

## 4. Connect the TDV and log in

### 4.1 The terminal

In `retrocore-cli` (it has an MCP server; commands go through `cli_run`):

```
machine.start tdv2200
console.attach serial0 tcp:client:127.0.0.1:9000
```

Pick Terminal 39 in the line menu, then press Escape (repeat until `ENTER` shows: the first keys
may be lost). Commands that were used throughout:

- `kb.queue <text>` types text (`\r` = carriage return).
- `kb.keys <Key>` presses one key, for example `kb.keys Escape`, `kb.keys Enter`,
  `kb.keys "SHIFT|ALT|P"`.
- Read the screen through the MCP screen text, or `host.screenshot <file.png>`. Screenshots
  are what show whether the curve is there. One `host.screenshot` failed once with DEVICELOST;
  try again.

### 4.2 Set up the line once per boot (ldn 47)

NOTIS-BG needs an 8-bit line with no XON/XOFF. As user SYSTEM:

```
SYSTEM<CR><CR>                (name, then empty password, in ONE send)
SINTRAN-SERVICE<CR>
CHANGE-DATA 47,I,Y,Y,N<CR>
DFLAG/      -> type 1000<CR>
CNTREG/     -> type 44005<CR>   (the screen then shows: CNTREG/ 044205  044005  44005)
<Escape>
LOGOUT<CR>
<Escape>
```

## 5. Draw the chart

```
NOTIS<CR><CR>                 log in as user NOTIS, empty password
NOTIS-BG<CR>
terminal type?  -> 93<CR>     (TDV 2200/9 S)
wait for "version C04"
A  F                          Fetch drawer
SINTRAN<CR>  NOTIS<CR>  BG-EX05-EN-C04:CDBG<CR>     chart description: "Chart description fetched"
A  F  Enter  Enter  then Delete 22 times            clear the file name
BG-EX06-EN-C04:DABG<CR>       data: wait for "Value set 1"
Shift+Alt+P                   wait for "Display drawer"
Enter (six times, a few seconds apart)              draws the chart
```

The chart is drawn when the serial line goes quiet (`console.stats serial0`, "RX acc" stops
growing). Then take a screenshot: frame, axes, ticks and titles are there, the curve is not.

### 5.1 Moving around in the NOTIS-BG forms (measured on the emulated TDV)

| Key on the PC | TDV key | What it does in NOTIS-BG |
|---|---|---|
| Home | HOME (B48) | toggles between the menu and the form |
| Tab or Alt+T | tab right (A49) | next field in a form (PC Tab = A49 since 2026-12-11) |
| Alt+G | C49 | next form |
| Up / Down | | move between rows |
| Enter | | in a form: back to the first row |
| End | SLUTT (G54) | leave NOTIS-BG (answer N to keep the files) |
| | ANGRE | cancel; a wrong value in a choice field says "Invalid way to fill out field. Press CANCEL" |

To set the axis limits by hand (the 1..9 test): open the chart description's Axis form, move
with Tab to "Axis limits (lower upper)" of the category axis and type `1.0` and `9.0`. Do not
type digits into a choice field such as Axis style.

## 6. Debugging - find what the CPU really does

The goal is the place where NOTIS-BG reads a numeric category from the data table and turns it
into a plot coordinate, and to see the value there.

### 6.1 First: are the curve bytes sent at all?

Log the bytes on the serial line while the chart draws (RetroCore: the console byte trace of
`serial0`; nd100x: a trace of terminal 39). Decode the TDV graphics commands in order (RULE #0b:
read every byte, do not search for what you expect). If line commands for the curve are there
with coordinates outside the frame, the fault is in the coordinate maths. If there are none,
NOTIS-BG decided the points are out of range or there are no points.

### 6.2 The programs

NOTIS-BG is ND-100 `:PROG` files under user NOTIS: `BG-PR0-EN-C04` .. `BG-PR3-EN-C04`,
`BG-UI0` .. `BG-UI2`, `BG-RAST-C04`, `NOTIS-BG-SW-B02`. Read them off the disk copy with the
norskdata-ndfs Python library (`read_file(path, parity='none')`; see the `ndfs-images` skill)
and load them into Ghidra (`nd100-ghidra` skill) to find the code.

Facts found so far:

- DNZ (float to integer with scale) is opcode 152000 octal, NLZ (integer to float) 151400, mask
  FF00 (`~/repos/nd100x/src/cpu/cpu_instr.c` line 8003-8004). The low byte is the scale.
- `DNZ -16` (low byte 360 octal) occurs 71 times in PR1, PR2 and SW. These are candidate places
  where a float becomes a screen coordinate.

### 6.3 Ways to look

1. **One instruction at a time with `pcFilter`:** `setCpuTracing {"enabled":true,"pcFilter":<pc>}`
   records only that PC; after the draw, `getCpuTraceRing {"maxEntries":0}` gives every hit with
   its registers. Try the DNZ -16 sites one by one: the one that runs once per data point with
   the category in the float registers is the one to follow. Note which program segment is
   loaded when you read a hit: the same 16-bit address exists in several of the programs.
2. **A breakpoint** on that site, then step and read memory (the data table, the float
   registers) with the DAP `readMemory` / `variables` requests.
3. **The 1..9 test as a probe:** set the category limits to `-1 9` instead. If the points then
   appear at category 0, the categories really are 0. **NOT TESTED yet.**
4. **Compare instructions with the manual:** if one instruction gives the wrong answer, check it
   against the ND-100 reference manual (ND-06.014) - not against another emulator. A
   differential test only shows that two emulators agree.

When the cause is found, fix it at its root in nd100x (follow the nd100x / ndmonlib rules in
`REPOS.md`: root repo, commit, push, then move the submodule references) with a unit test that
fails before the fix.

## 7. Clean up

Stop nd100x and your DAP client by the PIDs you started; delete the disk copy and any trace
files you wrote. Never kill a process by name.
