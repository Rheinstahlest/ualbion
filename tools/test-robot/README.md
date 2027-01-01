# Test robot

Only for testing, not part of the game.

- `Crawler.cs.txt`: runs inside the remake. Starts every event chain of every map and stands on every trigger tile, then checks
  that the chain has ended, the clock runs, the keys work and nothing was repeated or logged as an error.
- `plan.py`: writes the list of chains with switch settings (`map|x|y|trigger|event|variant|switches`).
- `Tracer.cs.txt` / `dos_run.py`: run this list in the remake / in the original (see `../dos-logger`) and write down which events were run.
- `cmpt.py`: compares both.
