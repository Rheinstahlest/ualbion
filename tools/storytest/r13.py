import sys
s=open('/home/claude/r12.py').read(); exec(s[:s.index("a.e('load_game 54')")]+s[s.index("MV=dict"):s.index("go(16,32)")])
def slot(n,*an):
    k=len(a.said); r=a.talk(n,*an); P('person',n,r,[x[:140].replace('\n',' ') for x in a.said[k:]][-4:],a.log); a.log=[]
def ticker(n=225): return a.g(f'/ticker?id={n}')
def load(n): a.e(f'load_game {n}'); time.sleep(2.5); a.pump()
def save(n,t): a.e(f'save_game {n} {t}'); time.sleep(.3); print('   saved',n,t,a.pos(),round(time.time()-T),flush=True)
def on(m,w): a.ok('Maini',w,a.pos()[0]=='Map.'+m,str(a.pos()))
def sw(*n): return all(a.sw(i)['value'] for i in n)
part=int(sys.argv[1])
if part<=1:
    load(62); go(13,23); go(16,7); walk('www'); go(158,124); slot(0); a.ok('Maini','Darios greets Mellthas, switch 416',sw(416)); go(19,20); P(a.pos()); save(63,'Darios')
if part<=2:
    load(63); go(81,52); on('Srimalinar','mountain way to Srimalinar'); go(11,10); P(a.pos()); meet(228); a.ok('Maini','Arrim tells the rumours, switch 427',sw(427)); go(34,36); P(a.pos()); go(20,20); P(a.pos()); g=a.g('/inventory')['totalGold']; meet(229,14); P('gold',g,a.g('/inventory')['totalGold']); go(19,6); P(a.pos()); save(64,'Plot')

if part<=3:
    load(64); go(20,43); on('Maini','back over the mountain'); go(133,139); walk('s') if a.pos()[0]=='Map.Maini' else 0; on('Maini3','way to Beloveno'); go(133,102); on('Beloveno','Beloveno'); go(35,21); meet(232,'word:information','word:assassination'); a.ok('Maini','Kariah names Gard and Riko, switch 460',sw(460))
    go(1,5); go(20,22); go(26,67); meet(224,'word:assassination',11,10); a.ok('Maini','Herras believes the warning, switch 432',sw(432)); save(65,'Warned')
if part<=4:
    load(65); go(26,4); go(30,2); go(133,1); go(158,124); slot(0); go(19,20); P('408',sw(408),a.said[-2:]); a.ok('Maini','Darios tells of the attempt, Herras lives',not sw(408)); save(66,'Attempt')
