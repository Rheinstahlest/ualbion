exec(open('/home/claude/v1.py').read().split("import sys")[0])
load(31); a.trace=False; print(a.reach(66,41)); k=len(a.said); a.ans['SebaiLiWrinn']=['',11,11,11,11]; a.act(66,42); a.pump(90,10)
print('A',a.pos(),'504',a.sw(504)['value'],[x[:110] for x in a.said[k:]][-4:],a.log[:3])
if a.pos()[0]=='Map.HunterClan' and not a.sw(504)['value']:
    a.reach(33,40); a.pump(60,10); print('A2',a.pos(),'504',a.sw(504)['value'],[x[:110] for x in a.said[k:]][-4:],a.log[:3])
if a.sw(504)['value']:
    a.e('save_game 80 Expelled'); print(a.pos(),a.items()); g=a.g('/inventory')['totalGold']; a.reach(58,17); a.pump(60,8); print(a.pos()); 
    if a.pos()[0]!='Map.JirinaarTownHall': tele('JirinaarTownHall',57,31)
    k=len(a.said); a.talk('Janiis',10,10,10); print('Janiis',[x[:160] for x in a.said[k:]],'gold',g,a.g('/inventory')['totalGold'],'577',a.sw(577)['value'])
