# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/TDV2215/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help tdv2215 start`.
<!--/-->

## Start it

Choose "Tandberg TDV 2215" in the machine list and press Start. In the console: `machine.start tdv2215`. The screen stays
empty: that is right.

## The set-up menu

Press **Alt+M** twice. Up and Down choose a page or a line, and Left and Right a value. Enter opens it or takes the value. Escape
goes back. On the way out choose "Make Switches Permanent": the terminal then keeps the settings.

## Connect it to a computer

The host line is `serial0`. Menu Machine, "Serial Ports…", chooses a serial port of this computer. In the console:

```
console.attach serial0 serial:COM11:9600:7E1
console.attach serial0 tcp:client:127.0.0.1:9000
```

A Norsk Data computer sends 7 data bits, even parity and 1 stop bit: 7E1. The terminal must have the same in its set-up
menu, page "Communication Switches". Not tested by hand.

## Keys

| Terminal | PC |
|---|---|
| MODE | Alt+M |
| ENTER | Enter |
| RETURN | Shift+Enter |
| P1 to P8 | F1 to F8 |
| BREAK | Pause |
