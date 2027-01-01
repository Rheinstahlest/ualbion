# m.py x y [button] [hold]: moves the mouse pointer of the original to a game position (360x240) and clicks
from g import *; import subprocess,time,sys
def pos(): return struct.unpack('<H',rd(0x13b000+0x17d0da,2))[0],struct.unpack('<H',rd(0x13b000+0x17d0d8,2))[0]
def xd(*a): subprocess.run(['xdotool',*map(str,a)],env={'DISPLAY':':77','PATH':os.environ['PATH']})
def mv(x,y):
    for _ in range(12):
        a,b=pos(); dx,dy=x-a,y-b
        if abs(dx)<2 and abs(dy)<2: return True
        s=lambda v:max(-50,min(50,v)); xd('mousemove_relative','--',s(dx),s(dy)); time.sleep(.12)
    return False
def click(x,y,b=1,hold=.12):
    r=mv(x,y); xd('mousedown',b); time.sleep(hold); xd('mouseup',b); time.sleep(.3); return r
if __name__=='__main__':
    a=sys.argv; r=click(int(a[1]),int(a[2]),int(a[3]) if len(a)>3 else 1) if len(a)<5 else mv(int(a[1]),int(a[2])); print(r,pos())
