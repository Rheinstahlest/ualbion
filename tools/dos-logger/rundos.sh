pkill -x dosbox; pkill -f 'Xvfb :77'; sleep .5
Xvfb :77 -screen 0 800x600x24 >/dev/null 2>&1 & sleep 1
DISPLAY=:77 SDL_AUDIODRIVER=dummy nohup dosbox -conf /home/claude/dos/db.conf -noconsole > /home/claude/dos/db.log 2>&1 &
