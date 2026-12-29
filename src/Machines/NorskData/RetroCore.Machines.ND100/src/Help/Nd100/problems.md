# Problems

## `device.boot` says there is no card or no file

Put the card in with `device.add` and the image with `device.attach`, before `device.boot`.

## The year is 28 years behind

SINTRAN III without corrections does not take years from 2000 on. So the clock of the machine runs 28 years behind. The
weekdays are right.

## The console shows nothing after the start

Press Escape. SINTRAN writes `ENTER` when somebody presses it on a terminal where nobody is logged in.
