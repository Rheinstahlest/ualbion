from agent import *; a=A(); a.fast(); P=lambda *x: print('  ..',*x,flush=True); T=time.time()
def S(k): return [x[:90].replace('\n',' ') for x in a.said[k:]]
def N(w): return [n for n in a.g('/npcs')['npcs'] if w in n['id']]
def J(x,y,want,seg='Drinno'):
    m0=a.pos(); a.jump(x+1,y) ; r='jump+map' if a.pos()[0]!=m0[0] else a.reach(x,y); a.pump(100); a.ok(seg,f'{m0[0][4:]} {x}/{y} leads to {want}',want in a.pos()[0],r)
a.e('load_game 47'); time.sleep(2.5); a.pump(); a.win=True
a.act(2,12,'Take'); P(a.items()); a.jump(56,22); a.act(56,21,'Take'); P(a.items())
J(67,26,'Drinno3'); P(a.pos()); 
for i,(x,y) in enumerate(((34,30),(5,27),(25,7),(8,8),(39,43))):
    P([ (z['x'],z['y'],z['goesTo']) for z in a.zones() if z.get('goesTo')][:14]); J(x,y,'Drinno'); a.e(f'save_game {48+i} Drinno{i}')
k=len(a.said); a.jump(30,6); a.reach(30,5); a.pump(200); P(S(k)); a.ok('Drinno','Bero: amulet of strength (switch 174)',a.item('StrengthAmulet')==1 and a.sw(174)['value']); P(a.pos(),a.party()); a.e('save_game 53 Amulet'); P(round(time.time()-T))
