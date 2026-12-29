# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/TDV2200/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help tdv2200 start`.
<!--/-->

## Start it

Choose "Tandberg TDV 2200/9 S" in the machine list and press Start. In the console: `machine.start tdv2200`. The screen
stays empty: that is right.

## The set-up menu

Press **Ctrl+F11** twice. Up and Down choose a page or a line, and Left and Right a value. Enter on the number pad, or Alt+Enter, opens it or takes the value. Escape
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
| MODE | Ctrl+F11 |
| HJELP, SLUTT | F11, F12 |
| P1 to P8 | F1 to F8 |
| LOKAL | Pause |
| ROLL UP, ROLL DOWN | Page Up, Page Down |
| ENTER | Enter on the number pad, or Alt+Enter |

F11 belongs to the terminal: full screen is on **Ctrl+Alt+Enter**.
