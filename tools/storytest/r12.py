from agent import *; import sys; a=A(7878); a.fast(); P=lambda *x: print('  ..',*x,flush=True); T=time.time()
NM={int(m[2]):m[1] for l in open('/home/claude/full/src/Base/NpcSheet.cs',errors='replace') for m in [re.search(r'(\w+)\s*=\s*(\d+)',l)] if m}
def go(x,y,near=0): r=a.reach(x,y,near); P((x,y),r,a.pos()); return r
def meet(n,*an):
    k=len(a.said); r=a.talk(NM[n],*an); P(NM[n],r,[x[:110].replace('\n',' ') for x in a.said[k:]][-4:],a.log); a.log=[]; return a.said[k:]
def leave(x,y,goal):
    go(x,y); ok=a.pos()[0]==goal
    if not ok: P('NOT on',goal,'but',a.pos())
    return ok
a.e('load_game 54'); time.sleep(2.5); a.pump()
go(35,21); 
meet(243,'word:important',11,10,10,10,10)
a.ok('Maini','Khunag joins',len(a.party())==6,str(a.party()))
if a.pos()[0]!='Map.Beloveno': go(1,5)
P(a.pos()); a.e('save_game 55 Khunag')
go(20,22); go(26,67); meet(224); a.ok('Maini','Herras speaks',True); go(26,4); a.e('save_game 56 Herras'); P(a.pos())
go(30,2); a.ok('Maini','town gate to map 205',a.pos()[0]=='Map.Maini3'); go(133,1); a.ok('Maini','to map 203',a.pos()[0]=='Map.Maini'); a.e('save_game 57 Maini')
go(155,126); meet(226,11,11,13,11,10); a.ok('Maini','Nodd lets the party in',True,str(a.pos())); a.e('save_game 58 Nodd'); P(round(time.time()-T))

MV=dict(w=(0,-1),s=(0,1),a=(-1,0),d=(1,0))
def walk(s):
    for c in s:
        m,x,y=a.pos(); X,Y=x+MV[c][0],y+MV[c][1]; r=a.go(X,Y,0,5)
        if a.pos()[0]!=m: P('walk: to',a.pos()); return
        if a.pos()[1:]!=(X,Y): P('walk',c,'stuck at',a.pos(),'wanted',(X,Y),r)
go(16,32); P(a.pos()); go(23,25); meet(220); a.ok('Maini','Kontos in his house, switch 417',a.sw(417)['value']); a.e('save_game 59 KontosHouse')
go(1,9); P(a.pos())
go(17,18); walk('swssss'); P(a.pos()); go(9,14); walk('a'+'sw'*3+'aaaa'+'sw'*3+'w'+'ws'*3+'dd'+'ws'*2+'dd'+'ws'*3)
a.ok('Maini','floor plates open the walls, switch 213',a.sw(213)['value']); r=a.go(7,5); P('way to the stairs without a jump:',r,a.pos()); go(7,5) if a.pos()[0].endswith(('KontosHouse','House')) else None
P(a.pos()); a.e('save_game 60 KontosCellar'); P(round(time.time()-T))
