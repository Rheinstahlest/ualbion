# Logger for the original Albion (DOS)

Runs the original in DOSBox on Linux and logs every map event, script command and changed switch.
Made for the test machine of Claude (paths start with /home/claude), not needed for the game.

- `up.sh` starts DOSBox, installs the logger and loads save game 1
- `dlog.py 10` shows what happens for 10 seconds
- `ctl.py`: `teleport(map, x, y)`, `tile(x, y, trigger, value)` and `event(bytes)` control the original
- `t1.py` asks the original how its queries work

How it works: MAIN.EXE calls its events through a table (image address 0x13da7c, script commands 0x13ec94). `hook.py` points
the table of the running game to a small piece of code that copies each event to a ring buffer, `dlog.py` reads it from outside.
The files of the original are not changed.
Zones of the map data are at (x, y), the original counts from 1, so they are triggered with (x + 1, y + 1).
