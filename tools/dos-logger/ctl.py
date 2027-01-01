# Remote control for the original
from g import *; import time,sys
from hook import MB
from m import click,mv,xd
import dlog
def wait(cond,t=8):
    e=time.time()+t
    while time.time()<e:
        if cond(): return True
        time.sleep(.03)
    return False
def done(a,n=12):
    for _ in range(n): # a window may be open: click it away
        if wait(lambda: rd(a,4)==b'\0\0\0\0',.7): return True
        xd('click',1)
    return False
def event(b,trig=0,val=0):
    assert len(b)==10; wr(MB+32,b+b'\xff\xff'); wr(MB+12,p(trig)); wr(MB+16,p(val)); wr(MB+52,p(1)); return done(MB+52)
def tile(x,y,trig=0,val=0):
    wr(MB+4,p(x)+p(y)+p(trig)+p(val)); wr(MB,p(2)); return done(MB)
p=lambda x:struct.pack('<I',x)
def teleport(m,x,y,d=2): # type 1: x y dir ff fade, map
    r=event(struct.pack('<6BHH',1,x,y,d,255,0,m,0)); wait(lambda: dlog.state()['pos'][0]==m); time.sleep(1.5); return r,dlog.state()['pos']
def start():
    import hook
    click(180,88) ; click(180,88); time.sleep(1); click(100,86); wait(lambda: dlog.state()['pos'][0]!=0,20); time.sleep(3)
