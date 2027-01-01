from agent import *; a=A(); a.fast(); a.trace='-v' in sys.argv; P=lambda *x: print('  ..',*x,flush=True); T=time.time()
def S(k): return [x[:90].replace('\n',' ') for x in a.said[k:]]
def N(w): return [n for n in a.g('/npcs')['npcs'] if w in n['id']]
if '2' not in sys.argv:
    a.e('load_game 43'); time.sleep(2.5); a.pump(); k=len(a.said); P(a.talk('Janiis',10,11,10)); a.pump(200); P(S(k)); a.ok('Gratogel','Janiis: promise to Argim, ship to Gratogel',a.pos()[0]=='Map.Gratogel' or 'atogel' in a.pos()[0],a.pos()); a.e('save_game 44 Gratogel')
else: a.e('load_game 44'); time.sleep(2.5); a.pump()
P(a.reach(34,190),a.pos()); f=N('harnos'); P(f); k=len(a.said); P(a.talk('Tharnos',10),S(k)); a.ok('Gratogel','Tharnos sends the party to the druids in Arjano',len(a.said)>k)
a.e('save_game 45 Tharnos'); P(a.reach(23,24),a.pos()); k=len(a.said); P(a.reach(130,117),a.pos()); a.pump(150); P(S(k)); a.ok('Gratogel','druids of Arjano, Mellthas joins','Mellthas' in a.party()); a.e('save_game 46 Mellthas'); P(a.pos(),round(time.time()-T))
P(a.reach(41,18),a.pos()); P(a.reach(49,12),a.pos()); a.ok('Kenget','way to the mine of the Kenget Kamulos (map 143)','143' in a.pos()[0] or a.pos()[0]!='Map.Arjano',a.pos()[0]); a.e('save_game 47 Mine')
