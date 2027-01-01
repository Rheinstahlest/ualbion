bash rundos.sh; sleep 14; python3 hook.py; . ./d.sh; dx mousemove 400 300; dx click 1; sleep .5; timeout 60 python3 -c "
from ctl import *
start(); print(dlog.state()['pos'])"
