import sys; sys.argv=['x']
from exam import *
EV={0:'Script/None',1:'teleport',2:'door',3:'chest',4:'text',5:'spinner',6:'trap',7:'?',8:'datachange',9:'changeicon',10:'encounter',11:'place_action',12:'query',13:'modify',14:'action',15:'signal',16:'clone_automap',17:'sound',18:'dialogue',19:'createtrans',20:'execute',21:'removeparty',22:'enddialogue',23:'wipe',24:'playanim',25:'offset',26:'npc',27:'pause',28:'simplechest',29:'askSurrender',30:'doscript'}
def chains():
    R={}
    for i,m in maps():
        try: w,h,a,z,ev=zones(m)
        except Exception as e: print('bad',i,m[2],len(m)); continue
        n={0:32,0x40:96}.get(m[1],m[1]); S={}
        for x,y,tr,e in z:
            if e==65535: continue
            for b in range(16):
                if tr>>b&1: S.setdefault((e,b),(x+1,y+1) if y or x else (0,0))
        N={}
        for k in range(n):
            r=m[10+10*k:20+10*k]; e,=struct.unpack('<H',r[2:4]); t,=struct.unpack('<H',r[8:10])
            if r[0]: N[k]=(r[0],r[6],r[7],e,t)
        R[i]=dict(d3=m[2]==1,w=w,h=h,z=S,npc=N,ev=ev,nz=len(z))
    return R
if __name__=='__main__':
    R=chains(); T=collections.Counter(b for r in R.values() for e,b in r['z']); print(len(R),sum(len(r['z']) for r in R.values()),'unique starts',len({(i,e) for i,r in R.items() for e,b in r['z']}),sorted(T.items()))
    print('events',sum(len(r['ev']) for r in R.values()),sorted(collections.Counter(EV.get(e[0],e[0]) for r in R.values() for e in r['ev']).items(),key=lambda x:-x[1]))
    print('npc with chain',sum(1 for r in R.values() for v in r['npc'].values() if v[3]!=65535), 'npcs',sum(len(r['npc']) for r in R.values()))
