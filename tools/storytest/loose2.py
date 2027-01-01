import sys; sys.path.insert(0,'/home/claude'); sys.argv=['x']
from loose import *
import re
allref=set()
def ok(t):
    c=clean(t); return len(c)>25 and not re.search(r'Places? for|dummy|SCRIPT|empty|reserved|Cutmap',c,re.I)
cnt={}
def go(n,show):
    r,ur,_=used_map(n); s=script_ids(n); T=MT.get(n,[]); l=[(i,'(dead)' if i in ur else '',clean(t)[:300]) for i,t in enumerate(T) if ok(t) and i not in r and i not in s]
    cnt[n]=len(l)
    if show and l:
        print('=====',n,MAP.get(n)); [print(*x) for x in l]
for n in (150,111,123,110,113,114,115,116,122,200,164): go(n,True)
# event sets: texts never used
print('##### SETS')
for n,(c,E) in S.items():
    T=ET.get(n,[]); us=set()
    for t,b,x in E:
        if t==4: us.add(b[4])
        if t==12 and b[0]==0x1f: us.add(u(b))
        if t==14: us|={b[1],b[4],b[3]}
    l=[(i,clean(t)[:260]) for i,t in enumerate(T) if ok(t) and i not in us]
    if l and (100<=n<=140 or 180<=n<=195 or n in(982,983,984,981)): print('--',n,ESET.get(n),len(T)); [print('  ',*x) for x in l[:9]]
