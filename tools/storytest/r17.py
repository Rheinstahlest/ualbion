import sys
s=open('/home/claude/r14.py').read(); s=s[:s.index("\nif part<=1:")]; exec(s)
if part<=1:
    load(75); P(a.pos()); 
    if 0: go(19,20); walk('s')
    P(a.pos()); 

    on('BelovenoHostel','hostel');  k=len(a.said); slot(12); a.ans['Frill3']=[10,10]; slot(12); a.pump(110,8); P(a.pos(),a.party(),a.maps[-5:],[x[:80] for x in a.said[-3:]],a.log)
    a.ok('Maini','Frill: voyage, Sira and Mellthas stay behind',a.pos()[0]=='Map.CantosHouse' and 'Sira' not in a.party(),str((a.pos(),a.party(),a.maps[-5:]))); save(78,'Cantos')
if part<=2:
    load(78); go(82,6); a.pump(40,8); P(a.pos(),a.party(),[x[:90] for x in a.said[-3:]]); a.ok('DjiCantos','Rainer stays with the scholars',a.pos()[0]=='Map.DjiCantosCave' and 'Rainer' not in a.party(),str(a.party())); save(76,'Cave')
if part<=3:
    load(76); P([z for z in a.zones(18,12,2)][:5]); a.trace=True; a.reach(18,12); a.pump(40,8); P(a.pos(),a.maps[-4:]); a.ok('Umajo','light of the Animebona to Umajo',a.pos()[0] in('Map.UmajoCave','Map.Umajo3','Map.Umajo4'),str(a.pos())); save(77,'Umajo')
