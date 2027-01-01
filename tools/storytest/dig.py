import sys
A=sys.argv[1:]; sys.argv=['x']
from graph import *
import graph
graph.OP={0:'no',1:'<',2:'<=',3:'==',4:'>=',5:'>',6:'no'}
from xref import ALL,reach
SETS={};ASK={}
for h,l,E,c in ALL:
    for i in reach(E,c):
        t,b,x=E[i]
        if t in(12,13) and b[0]==0: (ASK if t==12 else SETS).setdefault(u(b),set()).add(h)
link={v for v in SETS if v in ASK and len(SETS[v]|ASK[v])>1}
def keep(e):
    if e.startswith(('JOIN','LEAVES','FIGHT','SCENE','T','talk to','gold','item','npc','GO','change eventset')): return True
    m=re.match(r'(?:SET|clear|toggle) S(\d+)',e); return bool(m) and int(m[1]) in link or 'door' in e
def dig(label,E,i,h):
    out=[]
    for e,l in paths(E,i,h,1500).items():
        e2=[re.sub(r'mode3 target5/0 ','',x) for x in e if keep(x)]
        if not e2 or all(x.startswith('GO') for x in e2) and not l[0][0]: continue
        com=set(l[0][0]); [com.intersection_update(c) for c,_ in l]
        o=[('' if y else 'NOT ')+k for k,y in l[0][0] if (k,y) in com and 'conscious' not in k]
        out.append('  '+(' & '.join(o)[:170] or '-')+' => '+'; '.join(e2)[:230]+' | '+(l[0][1] or '')[:85])
    out=list(dict.fromkeys(out))
    if out: print('#',label); print('\n'.join(out[:7]))
for a in A:
    n=int(a[1:])
    if a[0]=='m':
        m=M[n]; h=('map',n); print('=====',n,MAP.get(n)); d={}
        for z in m['glob']+m['zones']:
            if z[3]!=65535: d.setdefault(z[3],(z[0],z[1],z[2]))
        for q in m['npcs']:
            if q[1] and q[4]!=65535: d[q[4]]=(f'npc{q[0]}',q[7])
        for c,w in d.items(): dig(w,m['events'],c,h)
    elif n in S:
        c,E=S[n]; print('=====SET',n,ESET.get(n))
        for j in c:
            if j<len(E): b=E[j][1]; dig(f'act{b[0]}/{WORD.get(u(b)) if b[0]==0 else ITEM.get(u(b)) if b[0]==1 else u(b)}/b{b[2]}',E,j,('set',n))
