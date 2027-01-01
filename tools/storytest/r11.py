from agent import *; a=A(); a.fast(); P=lambda *x: print('  ..',*x,flush=True); T=time.time()
def S(k): return [x[:90].replace('\n',' ') for x in a.said[k:]]
def N(w): return [n for n in a.g('/npcs')['npcs'] if w in n['id']]
a.e('load_game 52'); time.sleep(2.5); a.pump(); a.jump(30,6); k=len(a.said); a.act(30,5); a.pump(200); P(S(k)); P(a.pos(),a.items(),a.party()); a.ok('Drinno','ladder up: Bero, amulet of strength (switch 174)',a.item('StrengthAmulet')==1 and a.sw(174)['value']); a.e('save_game 53 Amulet')
P([ (z['x'],z['y'],z['goesTo']) for z in a.zones() if z.get('goesTo')][:14]); P(a.reach(5,6),a.pos()); 
if 'Arjano' in a.pos()[0]: P(a.reach(17,24),a.pos())
P(a.reach(34,190),a.pos()); f=N('harnos'); k=len(a.said); P(f and a.talk('Tharnos','item:Amulet'),S(k)); a.ok('Gratogel','Tharnos takes the amulet and gives the permit',a.item('TharnossPermit')==1)
a.reach(23,24); P(a.pos()); a.e('modify_gold AddAmount 2500'); a.reach(21,191); P(a.pos()); f=N('arris'); P(f); g=a.g('/inventory')['totalGold']; k=len(a.said); P(f and a.talk(f[0]['n'],10,10)); a.pump(200); P(S(k)); a.ok('Maini','Garris: 200 gold, the ship to Beloveno',a.pos()[0]=='Map.Beloveno',f"gold {g}->{a.g('/inventory')['totalGold']} {a.pos()}"); a.e('save_game 54 Beloveno'); P(round(time.time()-T))
