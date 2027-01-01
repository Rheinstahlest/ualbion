# Story test

Python scripts that play UAlbion through its HTTP harness and check the story, the exits and the people.
They were written for a Linux copy of the game; the paths at the top of each file have to be changed for another place.

- `h.py`, `agent.py`: the player (walk, talk, use, wait, open locks)
- `r1.py` ... : the story, chapter by chapter, each starts from the saved game of the one before
- `data.py`, `ev.py`: read maps, people and events from the original data (not included)
- `exits.py`, `again.py`, `why.py`, `final.py`: try every exit and name its conditions
- `story.py`, `mkx.py`: build the list "Albion tests"

Order and coordinates of the later chapters: Albion Web by LorDOniX (MIT), `tests/adventure.test.mjs`.
