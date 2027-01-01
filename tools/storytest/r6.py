from agent import *; a=A(); a.fast(); a.trace='-v' in sys.argv; P=lambda *x: print('  ..',*x,flush=True); T=time.time()
a.e('load_game 36'); time.sleep(2.5); a.pump(); a.reach(62,6)
k=len(a.said); r=a.talk(18); a.ok('Murder','the Stiriik in the street tells of the murderer (switch 579)',a.sw(579)['value'],r); P([x[:150] for x in a.said[k:]]); a.e('save_game 37 Stiriik')
P(a.reach(45,55),a.pos()); a.ok('Murder','gate of Jirinaar leads outside',a.pos()[0]!='Map.Jirinaar'); a.e('save_game 38 Outside')
n=[n for n in a.g('/npcs')['npcs'] if n['n']==84]; P('Krondir',n); f=len(a.fights)
if n:
    a.jump(n[0]['x']+1,n[0]['y']); 
    for i in range(8):
        a.pump(8); 
        if len(a.fights)>f: break
        q=a.g('/npcs')['npcs']; q=[z for z in q if z['n']==84]; P(q,a.pos()); a.go(q[0]['x'],q[0]['y'],0,5)
P(a.fights[f:],a.items()); a.ok('Murder','Krondir hunted, meat in the backpack',any('eat' in x for x in a.items()))
a.e('save_game 39 Meat'); P(round(time.time()-T))
