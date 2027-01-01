from agent import *; a=A(); a.trace='-v' in sys.argv; T0=time.time(); a.fast()
def P(*x): print('   ..',*x,flush=True)
a.e('load_game 31'); time.sleep(2); a.pump(); a.ok('Giria','saved game loads at 69,34',a.pos()==('Map.HunterClan',69,34))
a.reach(66,41); a.act(66,42); a.pump(150); P(a.pos()); a.ans['SebaiLiWrinn']=['']*2+[10]*8
P(a.reach(33,40))
inv=json.dumps(a.g('/inventory')); a.ok('Giria','Wrinn: key for the gate',a.pos()[1:]==(30,15) and 'Key' in inv, str(re.findall(r'Item\.(\w+)',inv)))
P(len(a.said),a.ans); a.e('save_game 32 AfterWrinn'); print(round(time.time()-T0))
P(a.reach(72,65)); a.act(74,65); a.ok('Jirinaar','gate opens with the key of Wrinn, arrival at 56,16',a.pos()==('Map.Jirinaar',56,16))
print([(n['n'],n['id'],n['x'],n['y']) for n in a.g('/npcs')['npcs']][:12]); print(a.said[-2:]); a.e('save_game 33 Jirinaar'); print(round(time.time()-T0))
