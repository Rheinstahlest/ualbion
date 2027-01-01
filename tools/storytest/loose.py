import sys; sys.argv=['x']
from graph import *; from xref import ALL,reach
from data import xld
import re
# scripts: which texts do they use
SC={}
for h in '02':
    try:
        for i,b in enumerate(xld(f'SCRIPT{h}.XLD')):
            if b: SC[int(h)*100+i]=b.decode('cp850','replace')
    except Exception: pass
def used_map(n):
    m=M[n]; E=m['events']; r=set(); ur=set(); reachd=set()
    for h,l,EE,c in ALL:
        if h==('map',n): reachd|=set(reach(EE,c))
    for c in m['chains']:
        if c!=65535: reachd|=set(reach(E,c))
    for i,(t,b,x) in enumerate(E):
        ids=[b[4]] if t==4 else [u(b)] if t==12 and b[0]==0x1f else [b[6-2]] if False else []
        for k in ids: (r if i in reachd else ur).add(k)
        if t in(2,3) : r|={b[3],b[4]}
    for q in m['npcs']:
        if q[1] and q[3]: r.add(q[1])
    return r,ur,reachd
def script_ids(n):
    r=set()
    for k,s in SC.items():
        nm=SCR.get(k,'')
        if f'_{n}' in SCR.get(k+1,'')+nm: 
            for l in s.splitlines():
                m=re.match(r'\s*(?:npc_text|party_member_text|active_member_text|text)\s+(.*)',l)
                if m: r.add(int(m[1].split()[-1])) if m[1].split()[-1].isdigit() else 0
    return r
if __name__=='__main__':
    for n in (300,150,165,166):
        if n not in M: continue
        r,ur,_=used_map(n); s=script_ids(n); T=MT.get(n,[])
        print('=====',n,MAP.get(n),'texts',len(T),'used',len(r))
        for i,t in enumerate(T):
            if clean(t) and i not in r and i not in s: print(i,'(dead event)' if i in ur else '',clean(t)[:330])
    print('##### switches of Toronto')
    A={};B={}
    for h,l,E,c in ALL:
        for i in reach(E,c):
            t,b,x=E[i]
            if t in(12,13) and b[0]==0: (B if t==12 else A).setdefault(u(b),set()).add(h)
    for v,hs in sorted(A.items()):
        if any(h in(('map',300),('map',150),('map',165)) or h[0]=='set' and 183<=h[1]<=193 for h in hs): print(sw(v),'set by',sorted(hs)[:4],'asked by',sorted(B.get(v,[]))[:6])
