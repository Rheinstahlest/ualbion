import json,re,glob,os
from openpyxl import Workbook
from openpyxl.styles import PatternFill,Alignment,Font
from openpyxl.worksheet.table import Table
from openpyxl.worksheet.datavalidation import DataValidation
from ev import *; from story import *
def enum(f):
    r={}
    for l in open(f'/home/claude/full/src/Base/{f}.cs',encoding='utf-8-sig',errors='replace'):
        m=re.match(r'\s*(\w+)\s*=\s*(\d+)\s*,',l)
        if m: r.setdefault(int(m[2]),m[1])
    return r
MAP,NPCN,SW,ITEM=enum('Map'),enum('NpcSheet'),enum('Switch'),enum('Item')
sp=lambda s: re.sub(r'(?<=[a-z])(?=[A-Z0-9])',' ',s or '')
ids=[n for n in sorted(M) if n>=110 and not 290<=n<=299 and MAP.get(n)]
from final import final
EX={}
for r in final().values(): EX.setdefault(r['num'],[]).append(r)
wb=Workbook(); wb.remove(wb.active); G=PatternFill('solid',fgColor='F3F3F3')
def sheet(name,head,rows,widths):
    w=wb.create_sheet(name); w.append(head)
    for r in rows: w.append(r)
    for i,x in enumerate(widths): w.column_dimensions[chr(65+i)].width=x
    for c in w[1]: c.fill=G
    for row in w.iter_rows(min_row=2):
        for c in row:
            c.alignment=Alignment(wrap_text=True,vertical='top')
    w.auto_filter.ref=f'A1:{chr(64+len(head))}{len(rows)+1}'; return w
# --- exits
BY={(113,165,16):('Works','Only once, seen in the story run'),(140,17,20):('Works','Only once, seen in the story run'),(149,12,18):('Works','Only once, seen in the story run'),(201,16,195):('Works','Only once, the ship to Beloveno. Seen in the story run'),
(300,26,71):('Works','Asks first. Seen in the story run'),(300,166,56):('Open','Only for a certain person'),(152,16,22):('Works','Leads to map 301 or 305, a switch decides'),(205,131,117):('Works','The scene goes on to Dji Cantos'),(219,56,65):('Works','Capture by the shuttle, goes on to map 304'),(219,60,75):('Works','The scene goes on into the cave'),
(304,139,35):('Works','With switch 32. The scenes go on to Dji Cantos'),(301,23,50):('Works','Asks first'),(305,26,70):('Works','Ending, then the menu'),(235,17,11):('Works','Only at night, closed between 3 a.m. and 6 p.m.'),(244,25,16):('Works','Only with Look at'),
(159,17,21):('Not used','The original has no way to start it'),(122,85,11):('Open','Only a sound here, the way out is after the fight with Argim'),(200,109,76):('Open','Map after a fight with Argim, else map 122'),(167,13,6):('Open','Only with five people and after questions of the trainer'),(203,47,135):('Open','Gate, depends on Herras'),(278,8,6):('Open','Depends on Herras'),(230,24,3):('Open','Door needs the key of the workshop')}
rows=[]; rmap={v:k for k,v in MAP.items()}
for n in ids:
    for e in EX.get(n,[]):
        st,note=('Works','') if e['ok'] else BY.get((n,e['x'],e['y']),('Look at it',''))
        w=[h for h in e['how'] if h.startswith('with ')] if e['ok'] else []
        if e['ok'] and w: note='Item used like a player: '+w[0][5:].replace('GoddesssAmulet','Goddess amulet').lower()
        elif e['ok'] and any('switch' in h for h in e['how']): note='After '+[h for h in e['how'] if 'switch' in h][0]
        e['st']=st; g=rmap.get(e['goal'][4:]); rows.append([n,sp(MAP[n]),e['x'],e['y'],e['t'],g,sp(e['goal'][4:]),st,note])
exits=rows
# --- maps
reached={110,111,113,114,116,122,143,144,145,146,147,148,141,142,201,200,283,300}
def cnt(n,f): return sum(1 for e in M[n]['events'] if f(e))
mr=[]
for n in ids:
    m=M[n]; ex=EX.get(n); P=[q for q in m['npcs'] if q[1]]; ok=sum(e['st']=='Works' for e in ex) if ex else 0
    st='Partly' if n in reached else ('Started' if m['events'] else 'Open')
    mr.append([n,sp(MAP[n]),'3D' if m['type']==1 else '2D',st,f'{ok} of {len(ex)}' if ex else ('none'),
      sum(1 for q in P if q[2]!=2),sum(1 for q in P if q[2]==2),len(m['zones']),len([c for c in m['chains'] if c!=65535]),
      cnt(n,lambda e:e[0]==3),cnt(n,lambda e:e[0]==2),cnt(n,lambda e:e[0]==7) if False else cnt(n,lambda e:e[0]==9),'Yes' if n in reached else 'No',''])
# --- people
def talkers():
    r={}
    for n in ids:
        for q in M[n]['npcs']:
            if q[1] and q[2]==1 and not q[3]: r.setdefault(q[1],[]).append((n,)+q[7])
    return r
T_OK={'SebaiLiWrinn','Janiis','Frill2','Bradir','Argim','Tharnos','Garris','Giria'}
pr=[]
for i,l in sorted(talkers().items()):
    nm=NPCN.get(i,str(i)); c,E=S.get(i,((),[])); ans=sum(1 for e in E if e[0]==14 and e[1][0]==8); words=sum(1 for e in E if e[0]==14 and e[1][0]==0)
    where=', '.join(sorted({f'{a} {sp(MAP[a])}' for a,*_ in l})); a,x,y=l[0]
    pr.append([i,sp(nm),where,f'{x} / {y}' if (x,y)!=(0,0) else 'by the clock',ans,words,'Partly' if nm in T_OK else 'Open','Story talk only, not every word' if nm in T_OK else ''])
# --- switches
SETS={};ASK={}
def reg(o,t,b):
    v=struct.unpack('<H',b[5:7])[0]
    if t==13 and b[0]==0: SETS.setdefault(v,set()).add(o)
    if t==12 and b[0]==0: ASK.setdefault(v,set()).add(o)
for n,m in M.items():
    if n<110 or 290<=n<=299: continue
    for t,b,x in m['events']: reg(f'map {n}',t,b)
for n,(c,E) in S.items():
    for t,b,x in E: reg(f'talk {sp(NPCN.get(n,str(n)))}' if n<256 else f'party set {n}',t,b)
lst=lambda s: ', '.join(sorted(s)[:6])+(f' and {len(s)-6} more' if len(s)>6 else '')
sr=[]
for v in sorted(set(SETS)|set(ASK)):
    if v==0: continue
    a,b=SETS.get(v,set()),ASK.get(v,set())
    sr.append([v,sp(SW.get(v,'')) if not SW.get(v,'').startswith('Switch') else '',lst(a),lst(b),'No event sets it, only asked' if not a else 'Set, but nobody asks' if not b else 'Links two places' if a!=b else 'Only inside one place'])
# --- overview
w=wb.create_sheet('Overview'); B=Font(bold=True)
L=[['Albion tests','What is proven, and what is not',None,None,None,None],['State','29 December 2026. Tested with the version of this day in a copy without the player',None,None,None,None],[None]*6,
 ['Part','Works','Partly','Started','Look at it','Open']]
CS={'Story':'G','Variants':'D','Features':'C','Maps':'D','Exits':'H','People':'G'}
for k,c in CS.items(): L.append([k]+[f"=COUNTIF('{k}'!{c}2:{c}2000,\"{s}\")" for s in('Works','Partly','Started','Look at it','Open')])
L+=[[None]*6,['Status','What it means',None,None,None,None],['Works','Done in the running game with the right result. In Story also in the right order',None,None,None,None],['Partly','A part of it works. Maps: the story run went through, but not every tile was tried',None,None,None,None],['Started','Robot of 24 December: all events were started one by one without a crash. Says nothing about the right order',None,None,None,None],['Look at it','The result was not the expected one. Often a condition of the game, has to be checked',None,None,None,None],['Open','Nobody has tried it yet',None,None,None,None],['Not used','Is in the data, but the original can not start it either',None,None,None,None],
 [None]*6,['Sources','Data of the original game. The order and the coordinates of the later chapters come from Albion Web by LorDOniX (MIT)',None,None,None,None],['Exits','About 15 more tiles jump inside the same map. They are not in the list and not tried',None,None,None,None]]
for r in L: w.append(r)
for r in (1,4,12): 
    for c in w[r]: c.font=B
for i,x in enumerate((14,14,10,10,12,10)): w.column_dimensions[chr(65+i)].width=x
for c in w[4]: c.fill=G
D='"Works,Partly,Started,Look at it,Open,Not used,See Exits"'
def dv(w,col,n):
    v=DataValidation(type='list',formula1=D,allow_blank=True); w.add_data_validation(v); v.add(f'{col}2:{col}{n+1}')
rows=[[i+1,c,x,n,sp(MAP.get(n,'')),(f'{a} / {b}' if a is not None else ''),s,h,nt] for i,(c,x,n,a,b,s,h,nt) in enumerate(STORY)]
dv(sheet('Story',['Nr','Chapter','What should happen','Map','Name','X / Y','Status','Tested by','Note'],rows,[6,17,48,7,22,11,12,14,52]),'G',len(rows))
V=[[q,wh,ex,s,nt.replace('CHECKED2D','Checked on maps 110, 111, 112, 114 and 115')] for q,wh,ex,s,nt in VAR]
dv(sheet('Variants',['What if ...','Where','What should happen','Status','Note'],V,[42,20,52,12,50]),'D',len(V))
dv(sheet('Features',['Area','What','Status','Tested by','Note'],[list(x) for x in FEAT],[20,48,12,22,46]),'C',len(FEAT))
dv(sheet('Maps',['Map','Name','Type','Status','Exits that work','People','Monsters','Trigger tiles','Event chains','Chests','Doors','Traps and changes','In the story run','Note'],mr,[7,28,7,12,15,9,10,13,13,9,8,17,16,30]),'D',len(mr))
dv(sheet('Exits',['Map','Name','X','Y','How','To map','Name of the goal','Status','Note'],exits,[7,26,6,6,12,9,26,12,50]),'H',len(exits))
dv(sheet('People',['Nr','Name','Where','X / Y','Answers','Words and actions','Status','Note'],pr,[6,22,44,14,10,18,12,34]),'G',len(pr))
sheet('Switches',['Switch','Name','Set by','Asked by','Meaning'],sr,[9,34,50,50,40])
wb.save('/mnt/user-data/outputs/w18/Albion-tests.xlsx'); print({s.title:s.max_row for s in wb}, 'maps with exits run',len(EX),'of',len(ids)); print([r for r in exits if r[7]!='Works'][:40]); print(sum(1 for r in sr if 'Never' in r[4]))
