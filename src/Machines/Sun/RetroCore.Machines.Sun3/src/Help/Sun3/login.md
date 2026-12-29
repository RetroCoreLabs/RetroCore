# Log in

At `login:` type `root`.

The windows of SunView start with:

```
sunview
```

Turn the option `host-cursor` off for SunView. Then the first click gives the mouse to the machine, and
**Ctrl+Alt+G** gives it back.

## Stop SunOS before you close the program

SunOS keeps disk blocks in memory. Closing the program without `halt` makes it check the disk at the next start.

```
halt
```

Not tested on this machine; on the SPARCstations it is.
