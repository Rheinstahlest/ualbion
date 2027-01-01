from graph import *; import sys
def walk(E,i,h,d=0,seen=None):
    seen=seen if seen is not None else set()
    while i!=65535 and i<len(E):
        if i in seen: print(' '*d+f'^{i}'); return
        seen.add(i); t,b,x=E[i]
        if t==12:
            f=u(b,7); print(' '*d+f'? {cond(b,h)}')
            if f!=65535: print(' '*d+' else:'); walk(E,f,h,d+4,seen)
            i=x; continue
        if t==4: print(' '*d+'"'+txt(h,b[4])[:260])
        else:
            r=eff(t,b,h)
            if r: print(' '*d+'* '+r)
        i=x
for a in (sys.argv[1:] if __name__=="__main__" else []):
    n=int(a); c,E=S[n]; print('=====',n,ESET.get(n))
    for j in c:
        if j<len(E):
            t,b,x=E[j]; print(f'-- act{b[0]} block{b[1]} text{b[3]}|{b[4]} val{u(b)} {WORD.get(u(b),"") if b[0]==0 else ITEM.get(u(b),"") if b[0]==1 else ""}'); walk(E,x,('set',n),2)
