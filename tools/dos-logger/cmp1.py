from q import *; from hook import RING,N; import json,urllib.request,glob,re
def orig(f,sec=1.2):
    n=struct.unpack('<I',rd(IDXA,4))[0]; s=dlog.state(); f(); time.sleep(sec); m=struct.unpack('<I',rd(IDXA,4))[0]
    return [ (r[2],)+r[3][:2] for r in (dlog.rec(rd(RING+i%N*64,64))[1] for i in range(n,m)) if r[0]=='E'], list(dlog.diff(s,dlog.state()))
IDXA=0x1200f0
def ev(x):
    r=urllib.request.Request('http://localhost:8099/event/raw',x.encode(),method='POST')
    try: urllib.request.urlopen(r,timeout=8).read()
    except Exception as e: print('ERR',x,e)
L=sorted(glob.glob('/home/claude/game/logs/*/'))[-1]+'game.txt'
def remake(x,sec=1.2):
    n=len(open(L,encoding='utf-8',errors='replace').read()); ev(x); time.sleep(sec); return open(L,encoding='utf-8',errors='replace').read()[n:]
