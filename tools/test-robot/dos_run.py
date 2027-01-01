import sys,os
from df0 import *
# run the plan in the original
P=[l.rstrip('\n').split('|') for l in open('/home/claude/crawl/plan.txt')]; out='/home/claude/crawl/dos.txt'
done=set('|'.join(l.split('|')[1:7]) for l in open(out)) if os.path.exists(out) else set()
f=open(out,'a',buffering=1)
if rd(STUB,1)!=b'\xc3': wr(STUB,b'\xc3')
SW=0x153d9a
OTold={}
def types(on):
    for t in (2,3,4,5,6,8,9,10,11,15,17,18,20,21,23,24,26,27,28,29):
        if on: wr(CAVE+4*t,p(STUB))
types(True)
TP=le.mem[0x13da7c+4:0x13da7c+8]; tele=p(struct.unpack('<I',bytes(TP))[0]+CL)
def calm():
    for k in range(96):
        if img(0x159c5c+128*k,1)[0]==2: wr(0x159c6f+128*k+DL,b'\0\0')
def go(m):
    wr(CAVE+4,tele); r=teleport(m,30,30); time.sleep(.3); wr(CAVE+4,p(STUB)); calm(); return dlog.state()['pos'][0]==m
def depth(): return struct.unpack('<H',img(0x13d70a,2))[0]
for q in (31,43): wr(CL+0x3ca53+4*q,p(0x3d965+CL))
if depth(): click(275,115); time.sleep(.5)
print('depth',depth())
wr(CL+0x43901,b'\xc3')
slow=0; import collections
BAD={166,249}|{m for m,c in collections.Counter(int(l.split('|')[1]) for l in open(out) if 'NOMAP' in l).items() if c>1}; cur=0; bad=0
for l in P:
    k='|'.join(l[:6])
    if k in done: continue
    m=int(l[0])
    if m in BAD: continue
    if m!=cur or dlog.state()['pos'][0]!=m:
        if not go(m): print('no map',m,dlog.state()['pos']); f.write('T|'+k+'|NOMAP\n'); cur=0; BAD.add(m) if dlog.state()['pos'][0] else sys.exit(1); bad+=1; assert bad<30; continue
        cur=m; bad=0; print(m,time.strftime('%T'),flush=True)
    for a in filter(None,l[6].split(',')):
        n,v=map(int,a.split('=')); b=img(SW+n//8,1)[0]; b=b|1<<n%8 if v else b&~(1<<n%8); wr(SW+n//8+DL,bytes([b]))
    T0=time.time(); n0=ix(); wr(MB+4,p(int(l[1]))+p(int(l[2]))+p(int(l[3]))+p(0)); wr(MB,p(2)); t=time.time()
    while rd(MB,4)!=b'\0\0\0\0' and time.time()-t<8:
        time.sleep(.004)
        if time.time()-t>.5: xd('click',1); time.sleep(.25)
        if time.time()-t>2: click(215,150); time.sleep(.3)
    time.sleep(.02); t=time.time(); busy=''
    while depth()!=0:
        if time.time()-t>.6: xd('click',1); busy='|BUSY'; time.sleep(.25)
        if time.time()-t>8: break
        time.sleep(.01)
    r=[dlog.rec(rd(RING+i%N*64,64))[1] for i in range(n0,ix())]
    if time.time()-T0>7: slow+=1
    else: slow=0
    if slow: print('stuck',k); f.write('T|'+k+'|NOMAP\n'); sys.exit(1)
    f.write('T|'+k+'|'+','.join(str(x[2]) for x in r if x[0]=='E')+busy+'\n')
print('ALLDONE')
