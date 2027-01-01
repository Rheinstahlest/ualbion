from agent import *; a=A(); a.fast(); a.trace='-v' in sys.argv; P=lambda *x: print('  ..',*x,flush=True); T=time.time()
a.e('load_game 33'); time.sleep(2.5); a.pump(); a.reach(58,17); a.pump(150)
a.reach(57,31); a.act(57,30); a.reach(57,22)
N=[(n['n'],n['id'],n['x'],n['y']) for n in a.g('/npcs')['npcs'] if abs(n['x']-57)<6 and abs(n['y']-20)<5]; P(N)
g0=a.g('/inventory')['totalGold']; k=[n for n in N if n[2:]==(57,20)] or N; P(a.talk(k[0][0],*[10]*8)); g=a.g('/inventory')['totalGold']
a.ok('Council','council leader: 35 gold and the invitation',g-g0==350,f'gold {g0}->{g}'); P([x[:90] for x in a.said[-3:]]); a.e('save_game 34 Council')
for i in range(6):
    a.hours(8); P(a.pos(),a.g('/clock')['time'],a.party(),a.log)
    if 'Drirr' in a.party(): break
a.ok('Festival','festival runs, Drirr joins at 166,8',a.party()==['Tom','Rainer','Drirr'] and a.pos()[1:]==(166,8)); P([x[:90] for x in a.said[-2:]]); a.e('save_game 35 Festival'); P(round(time.time()-T))
