import sys
s=open('/home/claude/r13.py').read(); part=0
exec(s[:s.index("if part<=1")].replace("part=int(sys.argv[1])","part=int(sys.argv[1])"))
tk=lambda: a.g('/ticker?id=Ticker.Ticker225')['value']
if part<=1:
    load(66); go(133,139); walk('s'); go(133,102); on('Beloveno','back in Beloveno'); go(51,26); P(a.pos()); meet(230); go(49,25); on('Beloveno','out of the hostel'); a.jump(22,24); go(20,22); P(a.pos()); go(26,67); meet(221); meet(224,'word:reward'); a.ok('Maini','Herras alive, treasury key, switches 428 to 430',sw(428,429,430),str(a.items())); go(26,4); go(30,2); on('Maini3','out of town'); a.pump(5,3); a.ok('Maini','counter of the chapter 5',tk()==5,str(tk())); save(67,'Rescued')
if part<=2:
    load(67); go(133,1); go(81,52); go(20,20); meet(229,'word:evidence'); a.ok('Maini','Edjirr hands over the other half',any(i.startswith('DocumentPart') and i!='DocumentPart3' for i in a.items()),str([i for i in a.items() if 'Doc' in i])); save(68,'Halves')

if part<=3:
    load(68)
    for i,m in enumerate(a.g('/inventory')['members']):
        for it in m['items']:
            if it['item'].endswith('DocumentPart3') or 'Part' in it['item'] and 'Doc' in it['item']: print('   half',m['id'],it)
