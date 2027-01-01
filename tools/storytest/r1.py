from agent import *; a=A(); a.trace='-v' in sys.argv; T0=time.time()
a.e('new_game Map.TorontoBegin 31 76'); time.sleep(1.5); a.pump()
a.ok('Toronto','new game starts at 31,76',a.pos()==('Map.TorontoBegin',31,76))
a.yes[168]=False; a.hours(14); a.ok('Toronto','announcement can be declined, still on board',a.pos()[0]=='Map.TorontoBegin')
a.yes[168]=True; a.hours(2)
if a.pos()[0]=='Map.TorontoBegin': a.act(26,71); 
a.pump(240); a.ok('Crash','flight, crash, waking up at the Iskai',a.pos()[0]=='Map.HunterClan' and a.pos()[1:]==(69,34))
a.ok('Crash','Rainer has joined',a.party()==['Tom','Rainer']); print('maps',a.maps,round(time.time()-T0)); a.e('save_game 31 AfterCrash')
