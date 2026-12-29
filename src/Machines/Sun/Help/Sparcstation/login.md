# Log in

At `login:` type `root`. There is no password unless you gave one during the installation.

## SunView

Type `sunview`. It is on the disk after a Full_install.

- Click once in the picture of the machine. RetroCore then takes the mouse; **Ctrl+Alt+G** gives it back.
- Move the mouse for a second after SunView starts. SunOS finds the speed of the mouse line first, so the pointer
  stands still at the beginning.
- The right button opens the menu. The middle button on the title bar of a window moves the window.
- What you type goes to the window under the pointer.

## OpenWindows

Sun's newer window system is on the disk after a Full_install too. The right button on the background opens its menu.

```
/usr/openwin/bin/openwin
```

## Stop SunOS before you close the program

```
halt
```

Wait for "Halted" and the prompt of the ROM (`ok` or `>`), then close the program. It takes about 15 seconds, longer on
a busy computer. If you close the program before that, SunOS repairs the disk at the next start.

Next: [Network](../Sun/network.md).
