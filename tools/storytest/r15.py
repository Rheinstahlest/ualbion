import sys
s=open('/home/claude/r14.py').read(); s=s[:s.index("\nif part<=1:")]; exec(s)
if part<=1:
    load(69); go(19,6); go(20,43); on('Maini','back in Maini'); go(53,133); go(53,136); k=len(a.said); a.go(53,137,0,8); a.pump(60,6); P(a.pos(),tk(),[x[:120] for x in a.said[k:]][-6:]); f=[n for n in a.g('/npcs')['npcs'] if abs(n['x']-53)<=1 and abs(n['y']-137)<=1]; P(f)
    if tk()<8 and f: slot(f[0]['n'])
    a.ok('Maini','the document is read to the crowd, counter 8',tk()==8,str(tk())); save(70,'Crowd')
if part<=2:
    load(70); P(a.reach(47,136),a.pos()); walk('w'); on('IskaiHolySite','into the shrine'); go(19,8); P(a.pos()); go(30,35); P(a.pos()); go(31,33); P(a.pos()); P(a.g('/npcs')['npcs'][:4]); P('fights',a.fights); f=[n for n in a.g('/npcs')['npcs']]
    if f: a.reach(f[0]['x'],f[0]['y'],0); a.pump(20,4)
    a.ok('Maini','Kontos in the shrine: fight',len(a.fights)>0,str(a.fights)); save(71,'Shrine')
