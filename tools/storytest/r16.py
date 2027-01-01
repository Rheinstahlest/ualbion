import sys
s=open('/home/claude/r14.py').read(); s=s[:s.index("\nif part<=1:")]; exec(s)
if part<=1:
    load(72); P(a.pos()); 
    if a.pos()[0]=='Map.IskaiHolySite': go(19,20); walk('s') if a.pos()[0]=='Map.IskaiHolySite' else 0
    P(a.pos()); 

    on('Maini','out of the shrine'); go(133,139); walk('s'); go(133,102); on('Beloveno','Beloveno'); go(51,26); P(a.pos()); on('BelovenoHostel','hostel'); go(46,28); P(a.pos()); f=N=[n for n in a.g('/npcs')['npcs'] if 'Frill' in n['id']]; P(f)
    meet(242,10,10); P(a.pos(),a.party()); k=len(a.said)
    if a.pos()[0]!='Map.CantosHouse': meet(242,10,10); a.pump(60,8)
    a.ok('Maini','Frill: voyage, Sira and Mellthas stay behind',a.pos()[0]=='Map.CantosHouse' and 'Sira' not in a.party(),str((a.pos(),a.party(),a.maps[-5:]))); save(75,'Cantos')
if part<=2:
    load(75); go(82,6); a.pump(40,8); P(a.pos(),a.party(),[x[:90] for x in a.said[-3:]]); a.ok('DjiCantos','Rainer stays with the scholars',a.pos()[0]=='Map.DjiCantosCave' and 'Rainer' not in a.party(),str(a.party())); save(76,'Cave')
if part<=3:
    load(76); P([z for z in a.zones(18,12,2)][:5]); a.trace=True; a.reach(18,12); a.pump(40,8); P(a.pos(),a.maps[-4:]); a.ok('Umajo','light of the Animebona to Umajo',a.pos()[0] in('Map.UmajoCave','Map.Umajo3','Map.Umajo4'),str(a.pos())); save(77,'Umajo')
