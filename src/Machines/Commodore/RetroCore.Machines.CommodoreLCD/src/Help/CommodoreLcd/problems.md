# Problems

## The machine does not come back to the application picker

It resumes where you left it. Press the `OTHER APP` soft key (F7) to reach the other built-in applications.

To force a cold start, delete the file `nvram.bin` in the machine's `Nvram` folder.

## TERMINAL has nothing to talk to

There is no modem attached. The serial port is there and its interrupt works, which is what lets TERMINAL run at all,
but the line is idle.
