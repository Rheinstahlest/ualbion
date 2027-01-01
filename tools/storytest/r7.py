from agent import *; a=A(); a.fast(); a.trace='-v' in sys.argv; P=lambda *x: print('  ..',*x,flush=True); T=time.time()
def S(k): return [x[:110].replace('\n',' ') for x in a.said[k:]]
a.e('load_game 38'); time.sleep(2.5); a.pump()
P(a.reach(116,72)); a.ok('Murder','a Krondir on the map starts a fight, it is gone after the victory',len(a.fights)==1); P('meat by cheat',a.give('PieceOfMeat'))
P(a.reach(109,77),a.pos()); a.ok('Argim','entrance of the old Former building',a.pos()[0]=='Map.OldFormerBuilding' or 'ormer' in a.pos()[0]); a.e('save_game 39 Argim')
k=len(a.said); P(a.reach(81,11),a.pos(),S(k)); a.ok('Argim','the jaws take the piece of meat',a.item('PieceOfMeat')==0)
k=len(a.said); a.lead('Drirr'); a.ans['Argim']=[10,10,10,12,10,13,10]; a.act(80,11); P(S(k)); a.ok('Argim','Drirr talks with the consciousness (switch 559)',a.sw(559)['value'])
a.lead('Tom'); P(a.reach(77,11),a.pos()); k=len(a.said); a.act(76,11,'Examine'); P(S(k)); a.ok('Argim','dagger of the second murderer',a.item('FineIskaiDagger')==1)
a.e('save_game 41 Dagger'); P(round(time.time()-T))
