import sys,collections
sys.argv=['x']; sys.path.insert(0,'/home/claude')
from ch0 import *
R=chains()
def rd_(f):
    D={}
    for l in open(f):
        if l.startswith('T|'):
            q=l.rstrip('\n').split('|'); D['|'.join(q[1:7])]=([int(x) for x in q[7].split(',') if x and x not in('NOMAP',)],q[7]=='NOMAP',len(q)>8)
    return D
A=rd_('/home/claude/crawl/dos.txt'); B=rd_('/home/claude/crawl/out3.txt'); plan={'|'.join(l.split('|')[:6]):l.rstrip().split('|')[6] for l in open('/home/claude/crawl/plan.txt')}
ok=0; diff=collections.defaultdict(list); nomap=set()
for k,(b,_,bb) in B.items():
    if k not in A: continue
    a,no,ab=A[k]; m=int(k.split('|')[0]); 
    if no: nomap.add(m); continue
    ev=R[m]['ev']
    def cut(x):
        r=[]
        for n in x:
            if n<0: break
            r.append(n)
            if n<len(ev) and ev[n][0]==12 and ev[n][1] in(17,31,43): break
        return r
    a,b=cut(a),cut(b)
    if a==b: ok+=1; continue
    i=next((i for i,(p,q) in enumerate(zip(a,b)) if p!=q),min(len(a),len(b))); last=a[i-1] if i else None
    E=ev[last] if last is not None and last<len(ev) else None
    diff[('query %d'%E[1] if E and E[0]==12 else (EV.get(E[0],E[0]) if E else 'start'))].append((k,plan[k],a[:12],b[:12],E))
if __name__=='__main__':
    print('same',ok,'nomap',sorted(nomap)); 
    for k,v in sorted(diff.items(),key=lambda x:-len(x[1])):
        print(k,len(v)); 
        for x in v[:4]: print('   ',x)
