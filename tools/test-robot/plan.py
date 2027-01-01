import sys; sys.argv=['x']; sys.path.insert(0,'/home/claude')
from ch0 import *
import random
STOPQ={17,31,43}
nx=0; R=chains(); L=[]; random.seed(7)
for m,r in sorted(R.items()):
    ev=r['ev']
    w,h,a,z,_=zones(dict(maps())[m])
    done=set()
    for x,y,tr,e in z:
        if e==65535 or e>=len(ev) : continue
        for t in range(16):
            if not tr>>t&1 or (e,t) in done: continue
            done.add((e,t)); seen=set(); st=[e]; sw=set(); q=False; X=False
            while st:
                k=st.pop()
                if k==65535 or k in seen or k>=len(ev): continue
                seen.add(k); E=ev[k]; st.append(E[8]); X|=E[0]==13 and E[1] in(5,6,11,15,16,18,26,27,30)
                if E[0]==12:
                    st.append(E[7]); 
                    if E[1]!=20: q=True
                    if E[1]==0: sw.add(E[6])
            if X or ev[e][0]==25: nx+=1; continue
            for s in range(4 if len(sw)>1 else 2 if sw else 1): L.append((m,x,y+1,t,e,s,','.join(f'{k}={random.randint(0,1) if s>1 else s}' for k in sorted(sw))))
open('/home/claude/crawl/plan.txt','w').write(''.join('|'.join(map(str,l))+'\n' for l in L)); print(len(L),sum(bool(l[6]) for l in L)); print([l for l in L if l[0]==111][:5],[l for l in L if l[4]==598 and l[0]==111])

print('excluded',nx)
