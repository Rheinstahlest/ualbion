from agent import *; a=A(7878); a.fast(); P=lambda *x: print('  ..',*x,flush=True); T=time.time()
def load(n): a.e(f'load_game {n}'); time.sleep(2.5); a.pump(12,3); a.log=[]
def tele(m,x,y): a.e(f'teleport Map.{m} {x} {y} Unchanged 255 0'); time.sleep(2); a.pump(12,3)
import sys
w=sys.argv[1:]
if 'A' in w: # rude to Wrinn
    load(31); a.reach(66,41); a.act(66,42); a.ans['SebaiLiWrinn']=['',11,11,11,11]; a.pump(100,8); a.said=a.said
    print('A Wrinn rude:',a.pos(),'504',a.sw(504)['value'],a.items()[:12],[x[:120] for x in a.said[-3:]],a.log[:3]); a.e('save_game 80 Expelled')
if 'B' in w: # old building before the murder: wall?
    load(33); a.e('switch Set Switch.577'); tele('Nakiridaani',109,79); a.go(109,77,0,8); a.pump(6,3); print('B in building?',a.pos(),'525',a.sw(525)['value'])
    for x,y in((42,21),(43,21),(42,22),(41,21)): print('  tile',x,y,str(a.g(f'/tile?x={x}&y={y}'))[:200],a.g(f'/collide?x={x}.5&y={y}.5').get('blocked'))
    load(38); tele('Nakiridaani',109,79); a.go(109,77,0,8); a.pump(6,3); print('  after the murder',a.pos(),'525',a.sw(525)['value'],[a.g(f'/collide?x={x}.5&y={y}.5').get('blocked') for x,y in((42,21),(43,21))])
if 'C' in w: # Tom attacks Argim
    load(39); a.e('set_party_leader PartyMember.Tom'); tele('OldFormerBuilding',81,11); k=len(a.said); a.fights=[]; a.yes={}; a.act(80,11); a.pump(40,6); print('C',a.pos(),a.fights,'564',a.sw(564)['value'],[x[:140] for x in a.said[k:]][-3:],a.errors()[:2]); a.e('save_game 81 ArgimDead')
    tele('OldFormerBuildingPostFight',77,11) if 'Post' not in a.pos()[0] else a.jump(77,11); a.act(76,11,'Examine'); a.act(76,11); print('  dagger',a.item('FineIskaiDagger'),a.pos())
if 'D' in w: # dagger straight to Bradir, without Frill
    load(41); tele('DjiFadhGuild',54,18); k=len(a.said); a.fights=[]; r=a.talk('Bradir','item:Dagger'); a.pump(60,8); print('D',r,a.pos(),a.fights,'502',a.sw(502)['value'],a.party(),a.log[:3])
