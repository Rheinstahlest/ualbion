from agent import *; a=A(); a.trace='-v' in sys.argv; T0=time.time(); a.fast()
def P(*x): print('   ..',*x,flush=True)
a.e('load_game 33'); time.sleep(2); a.pump(); 
P(a.talk(17),a.said[-2:]); a.pump(150); a.ok('Council','the guard takes the party to the town hall (57,33)',a.pos()==('Map.JirinaarTownHall',57,33))
g0=a.g('/inventory')['totalGold']; a.reach(57,31); a.act(57,30); P(a.reach(57,22)); 
P(a.talk('Sebainah',10,10,10,10,10,10)); g=a.g('/inventory')['totalGold']; a.ok('Council','Sebainah: 35 gold and the invitation',g-g0==350,f'gold {g0}->{g}')
P(a.said[-2:]); a.e('save_game 34 Council'); P(a.g('/quest'))
print(round(time.time()-T0))
