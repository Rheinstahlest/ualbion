import re,struct,glob
from ev import *; from data import xld
def enum(f):
    r={}
    for l in open(f'/home/claude/full/src/Base/{f}.cs',encoding='utf-8-sig',errors='replace'):
        m=re.match(r'\s*(\w+)\s*=\s*(\d+)',l)
        if m: r.setdefault(int(m[2]),m[1])
    return r
MAP,SW,ITEM,NPCN,PM,WORD,SCR,ESET,MG,CHEST,DOOR=map(enum,('Map','Switch','Item','NpcSheet','PartyMember','Word','Script','EventSet','MonsterGroup','Chest','Door'))
def strs(b):
    if len(b)<4: return []
    n=struct.unpack('<H',b[:2])[0]; L=struct.unpack('<%dH'%n,b[2:2+2*n]); o=2+2*n; r=[]
    for l in L: r.append(b[o:o+l].split(b'\0')[0].decode('cp850','replace')); o+=l
    return r
MT={};ET={}
for h in '123':
    for i,b in enumerate(xld(f'ENGLISH/MAPTEXT{h}.XLD')): MT[int(h)*100+i]=strs(b)
for h in '01239':
    for i,b in enumerate(xld(f'ENGLISH/EVNTTXT{h}.XLD')): ET[int(h)*100+i]=strs(b)
u=lambda b,o=5: struct.unpack('<H',b[o:o+2])[0]
sw=lambda v: f'S{v}'+(f'({SW[v]})' if v in SW and not SW[v].startswith('Switch') else '')
OP={0:'!=0',1:'<=',2:'!=',3:'==',4:'>=',5:'>',6:'<'}
clean=lambda s: re.sub(r'\s+',' ',re.sub(r'\{[^}]*\}','',s)).strip()
def cond(b,here):
    q,op,i,v=b[0],b[1],b[2],u(b)
    return {0:lambda:sw(v),1:lambda:f'chain{i}@{v or "here"} active',4:lambda:f'npc{i}@{v or "here"} active',5:lambda:f'has {PM.get(v,v)}',6:lambda:f'item {ITEM.get(v,v)} {OP.get(op)}{i}',7:lambda:f'uses {ITEM.get(v,v)}',9:lambda:'ok',0xe:lambda:f'npc{v} active',0xf:lambda:f'gold {OP.get(op)}{v}',0x12:lambda:f'hour {OP.get(op)}{v}',0x14:lambda:f'verb{v}',0x15:lambda:f'{PM.get(v,v)} conscious',0x1a:lambda:f'leader {PM.get(v,v)}',0x1c:lambda:f'T{v}{OP.get(op)}{i}',0x1d:lambda:f'map {v}',0x1f:lambda:f'YES to "{txt(here,v)[:90]}"',0x22:lambda:'usedBefore'}.get(q,lambda:f'q{q:x}:{op},{i},{v}')()
def txt(h,i):
    T=(MT if h[0]=='map' else ET).get(h[1],[]); return clean(T[i]) if i<len(T) else f'?{i}'
MODE={0:'min',1:'max',2:'?2',3:'set',4:'+',5:'-',6:'+%',7:'-%'}
def eff(t,b,h):
    if t==13:
        s,o,i,v=b[0],b[1],b[2],u(b)
        if s==0: return f"{['clear','SET','toggle'][o]} {sw(v)}"
        if s==1: return f"chain{i}@{v or 'here'} {['on','off','toggle'][o]}" if v else None
        if s==4: return f"npc{i}@{v or 'here'} {['on','off','toggle'][o]}"
        if s==5: return f'JOIN {PM.get(v,v)}'
        if s==6: return f'item {ITEM.get(v,v)} {MODE.get(o)}{i}'
        if s==8: return f'learn word {WORD.get(v,v)}'
        if s==0xf: return f'gold {MODE.get(o)}{v}'
        if s==0x12: return f'hours {MODE.get(o)}{v}'
        if s==0x1a: return f'leader {PM.get(v,v)}'
        if s==0x1c: return f'T{v} {MODE.get(o)}{i}'
    if t==1: return f'GO {MAP.get(u(b),u(b))} {b[0]}/{b[1]}' if u(b) else f'move {b[0]}/{b[1]}'
    if t==10: return f'FIGHT {MG.get(u(b),u(b))}'
    if t==29: return f'SCENE {SCR.get(u(b),u(b))}'
    if t==18: return f'talk to {ESET.get(u(b),u(b))}'
    if t==21: return f'LEAVES {PM.get(b[0],b[0])}'
    if t==3: return f'chest {CHEST.get(u(b),u(b))} key {ITEM.get(u(b,3+0) if 0 else 0,"")}'
    if t==2: return f'door {DOOR.get(b[3+1] if 0 else u(b),u(b))}'
    if t==8:
        p={0xc:'eventset',0xd:'wordset',2:'language',0xa:'item',5:'?'}.get(b[0],f'prop{b[0]:x}'); return f'change {p} mode{b[1]} target{b[2]}/{b[3] if len(b)>3 else ""} id{b[4]} val{u(b)} {u(b,7)}' if b[0] in(0xc,0xd,2,0xa) else None
def paths(E,i,h,limit=4000):
    out=[]; st=[(i,(),(),None,frozenset())]
    while st and len(out)<limit:
        i,c,e,tx,seen=st.pop()
        while True:
            if i==65535 or i>=len(E) or i in seen: out.append((c,e,tx)); break
            seen=seen|{i}; t,b,x=E[i]
            if t==12:
                k=cond(b,h); f=u(b,7)
                known=[y for z,y in c if z==k]
                if known: i=x if known[-1] else f; continue
                if b[0] in(9,0x14,0x22): # local
                    st.append((f,c,e,tx,seen)); i=x; continue
                st.append((f,c+((k,False),),e,tx,seen)); c=c+((k,True),); i=x; continue
            if t==4 and tx is None: tx=txt(h,b[4])[:110]
            r=eff(t,b,h)
            if r: e=e+(r,)
            i=x
    d={}
    for c,e,tx in out: d.setdefault(e,[]).append((c,tx))
    return d
def pr(label,E,i,h,all=False):
    d=paths(E,i,h); 
    if not all and not any(d): return
    print('##',label)
    for e,l in d.items():
        if not e: continue
        # conditions that all paths with this effect share
        com=set(l[0][0]); [com.intersection_update(c) for c,_ in l]; o=[x for x in l[0][0] if x in com]
        print('  IF',' & '.join(('' if y else 'NOT ')+k for k,y in o) or '-','=>',' ; '.join(e),'|',(l[0][1] or '')[:100])
if __name__=='__main__':
    import sys
    for a in sys.argv[1:]:
        k,n=a[0],int(a[1:])
        if k=='m':
            m=M[n]; h=('map',n); print('=====',n,MAP.get(n)); done={}
            for z in m['glob']+m['zones']:
                if z[3]!=65535: done.setdefault(z[3],[]).append((z[0],z[1],z[2]))
            for q in m['npcs']:
                if q[1] and q[4]!=65535: done.setdefault(q[4],[]).append((f'npc{q[0]}',q[7],q[6]))
            for c,w in done.items(): pr(f'chain@{c} {w[:3]}{"+%d"%(len(w)-3) if len(w)>3 else ""}',m['events'],c,h)
        else:
            c,E=S[n]; h=('set',n); print('=====SET',n,ESET.get(n))
            for j in c:
                if j<len(E): t,b,x=E[j]; pr(f'action{b[0]} arg{b[1]} val{u(b)} {WORD.get(u(b),"") if b[0]==0 else ""} {ITEM.get(u(b),"") if b[0] in(2,3,4) else ""}'+(' "'+txt(h,b[1])[:0]+'"' if 0 else ''),E,j,h)
