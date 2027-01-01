from graph import *; import sys
def entries():
    for n,m in M.items():
        if n<110 or 290<=n<=299: continue
        d={}
        for z in m['glob']+m['zones']:
            if z[3]!=65535: d.setdefault(z[3],(z[0],z[1],z[2]))
        for q in m['npcs']:
            if q[1] and q[4]!=65535: d[q[4]]=(f'npc{q[0]}',q[7])
        for c,w in d.items(): yield ('map',n),f'{n} {MAP.get(n)} {w}',m['events'],c
    for n,(c,E) in S.items():
        for j in c:
            if j<len(E): b=E[j][1]; yield ('set',n),f'SET{n} {ESET.get(n)} act{b[0]}/{u(b)}',E,j
def reach(E,i):
    s=[];st=[i]
    while st:
        i=st.pop()
        if i==65535 or i>=len(E) or i in s: continue
        s.append(i); t,b,x=E[i]; st.append(x)
        if t==12: st.append(u(b,7))
    return s
def first(E,i,h):
    k=0
    while i!=65535 and i<len(E) and k<12:
        t,b,x=E[i]
        if t==4: return txt(h,b[4])[:130]
        if t==12 and b[0]==0x1f: return 'ASK '+txt(h,u(b))[:130]
        i=x;k+=1
    return ''
ALL=list(entries())
if __name__=='__main__':
    for v in map(int,sys.argv[1:]):
        print('###',sw(v)); seen=set()
        for h,l,E,c in ALL:
            for i in reach(E,c):
                t,b,x=E[i]
                if t in(12,13) and b[0]==0 and u(b)==v and (h,i) not in seen:
                    seen.add((h,i)); print('  ',('ask' if t==12 else ['clear','SET','toggle'][b[1]]),l,'| T:',first(E,x,h), ('| F: '+first(E,u(b,7),h)) if t==12 else '')
