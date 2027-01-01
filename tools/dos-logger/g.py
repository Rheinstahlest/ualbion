import sys; sys.path[:0]=['/home/claude/dos','/home/claude']
import guest,struct,os
import numpy as np
import le
mem=bytes(le.mem)
guest.SIG=mem[0x81eba:0x81ed2]
import json
C='/tmp/g_%d.json'%guest.pid
if os.path.exists(C): CL,DL,G0,tabl=json.load(open(C))
else:
    A,B,i,d=guest.guestbase(); D=A+i-0x81eba       # host address of code image 0
    u=lambda a:struct.unpack('<I',d[a-A:a-A+4])[0]
    tabl=u(D+0x31391)                              # guest linear address of the event table
    hl=[struct.unpack('<I',mem[0x13da7c+4*k:0x13da80+4*k])[0] for k in range(30)]
    w=np.frombuffer(d[:len(d)//4*4],'<u4')
    def find():
        for off in range(4):
            w=np.frombuffer(d[off:off+(len(d)-off)//4*4],'<u4').astype(np.int64)
            c=np.where((w[2:-3]-w[1:-4]==hl[2]-hl[1])&(w[3:-2]-w[2:-3]==hl[3]-hl[2]))[0]
            for q in c: return off+4*int(q),int(w[q+1])
    tb,h1=find()
    CL=h1-hl[1]            # linear = image + CL for code
    G0=A+tb-tabl           # host address of guest linear 0
    DL=tabl-0x13da7c       # linear = image + DL for data
    assert G0+CL==D,(hex(G0+CL),hex(D))

    json.dump([CL,DL,int(G0),tabl],open(C,'w'))
rd=lambda lin,n:os.pread(guest.fd,n,G0+lin)
wr=lambda lin,b:os.pwrite(guest.fd,b,G0+lin)
img=lambda a,n:rd(a+DL,n)
if __name__=='__main__':
    print('code',hex(CL),'data',hex(DL),'guest0',hex(G0)); print('map ids',struct.unpack('<8H',img(0x153b2e,16)))
    print('cave',set(rd(CL+0xd06d9,0x900)))
    full=rd(0,32<<20); nz=[p for p in range(0,32<<20,1<<16) if any(full[p:p+65536])]; print('used up to',hex(max(nz)), 'free gaps',[hex(p) for p in range(0,32<<20,1<<16) if p not in nz][-3:])
