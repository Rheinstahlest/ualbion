from ctl import *
SAFE={}
def query(t,op,imm,arg,trig=0,val=0,safe=None):
    L=[]; n=struct.unpack('<I',rd(0x1200f0,4))[0]
    event(struct.pack('<6BHH',12,t,op,imm,0,0,arg,safe),trig,val); time.sleep(.12)
    from hook import RING,N
    m=struct.unpack('<I',rd(0x1200f0,4))[0]
    R=[dlog.rec(rd(RING+i%N*64,64))[1] for i in range(n,m)]
    return not any(r[0]=='E' and r[2]==safe for r in R[1:]),R
