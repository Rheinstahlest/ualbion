import struct,os
X='/home/claude/game/ALBION/CD/XLDLIBS/'
def xld(p):
    d=open(X+p,'rb').read(); n=struct.unpack('<H',d[6:8])[0]; L=struct.unpack('<%dI'%n,d[8:8+4*n]); o=8+4*n; r=[]
    for l in L: r.append(d[o:o+l]); o+=l
    return r
def evs(d,o,n): return [(d[o+12*j],d[o+12*j+1:o+12*j+10],struct.unpack('<H',d[o+12*j+10:o+12*j+12])[0]) for j in range(n)]
def sets():
    R={}
    for h in '01239':
        for i,s in enumerate(xld(f'EVNTSET{h}.XLD')):
            if len(s)<4: continue
            c,n=struct.unpack('<HH',s[:4]); R[int(h)*100+i]=(struct.unpack('<%dH'%c,s[4:4+2*c]),evs(s,4+2*c,n))
    return R
def maps():
    """number: dict(type,w,h,npcs[(i,id,type,simple,event,sprite,trig,(x,y))],zones[(x,y,trig,ev)],glob,events,chains)"""
    R={}
    for h in '123':
        for i,m in enumerate(xld(f'MAPDATA{h}.XLD')):
            if len(m)<20: continue
            k=96 if m[1]&0x40 else 32; w,hh=m[4],m[5]; o=10; N=[]
            for j in range(k):
                r=m[o:o+10]; o+=10; ev,spr,fl,tr=struct.unpack('<HHHH',r[2:]); N.append([j,r[0],r[6]&3|(r[6]&4),bool(r[6]&16),ev,spr,tr,(0,0),r[7]&15])
            t=m[2]; o+= w*hh*3 if t in(1,2) else 0
            if t not in (1,2): continue
            Z=[]; g=struct.unpack('<H',m[o:o+2])[0]; o+=2; G=[]
            for _ in range(g): x,u,tr,ev=struct.unpack('<BBHH',m[o:o+6]); o+=6; G.append((x,0,tr,ev))
            for y in range(hh):
                c=struct.unpack('<H',m[o:o+2])[0]; o+=2
                for _ in range(c): x,u,tr,ev=struct.unpack('<BBHH',m[o:o+6]); o+=6; Z.append((x,y+1,tr,ev))
            if o+2>len(m): R[int(h)*100+i]=dict(type=t,w=w,h=hh,npcs=N,zones=Z,glob=G,events=[],tail=0,flags=m[0],chains=[]); continue
            n=struct.unpack('<H',m[o:o+2])[0]; o+=2; E=evs(m,o,n); o+=12*n
            for q in N:
                if q[1]==0: continue
                L=0x480 if q[8] in(0,4) else 1
                q[7]=(m[o],m[o+1]) if o+1<len(m) else (0,0); o+=2*L
            if t==1:
                c=struct.unpack('<H',m[o:o+2])[0]; o+=2+(19*c if c!=0xffff else 0)+64
            c=min(64 if t==1 else 250,(len(m)-o)//2); ch=[x for x in struct.unpack('<%dH'%c,m[o:o+2*c])]; o+=2*c
            R[int(h)*100+i]=dict(type=t,w=w,h=hh,npcs=N,zones=Z,glob=G,events=E,tail=len(m)-o,flags=m[0],chains=ch)
    return R
