import sys,re; sys.path.insert(0,'/home/claude')
from h import *
D=[(0,-1),(1,0),(0,1),(-1,0)]
def q0(s,n): return bool(s.ans.get(n))
class A(H):
    def __init__(s,p=7878): super().__init__(p); s.ans={}; s.yes={}; s.log=[]; s.fights=[]; s.said=[]; s.trace=False; s.win=True; s.maps=[]; s.res=[]; s.errs=set()
    def st(s): return s.g('/state')
    def pos(s):
        d=s.st(); l=d.get('leader') or {}; m=d.get('map')
        if not s.maps or s.maps[-1]!=m: s.maps.append(m)
        if d.get('mapType')=='ThreeD': return m,int(l.get('x',-1)//1),int(l.get('z',-1)//1)
        return m,round(l.get('x',-1)),round(l.get('y',-1))
    def party(s): return [p['id'].split('.')[1] for p in s.st().get('party',[])]
    def sw(s,n): return s.g(f'/switch?id={n}')
    def els(s): return s.g('/ui')['elements']
    @staticmethod
    def words(l): return ' '.join(re.findall(r'UiTextBlock:\["(.*?)" Ink',l or ''))
    def buttons(s,el=None):
        el=el or s.els(); by={e['id']:e for e in el}; r=[]
        for e in el:
            if e['kind']=='UiTextLine':
                p=e
                for _ in range(8):
                    p=by.get(p['parentId'])
                    if not p: break
                    if p['kind']=='Button': r.append((p['id'],s.words(e['label']))); break
        return r
    def key(s,k,f=2): s.o.open(urllib.request.Request(s.b+'/key',data=json.dumps({'key':k,'frames':f}).encode(),method='POST'),timeout=30).read()
    def bye(s,ops):
        b=[o for o in ops if 'nice talking' in o['text'].lower()] or ops[-1:]; s.e(f"respond {b[0]['n']}"); time.sleep(.4)
    def lock(s,n):
        # opens a lock like a player: takes the key from the backpack and clicks the lock with it
        for _ in range(4): s.e('dismiss_message'); time.sleep(.05)
        k=re.search(r'(Item\.\w+)',n); k=k[1] if k else None; inv=s.g('/inventory')['members']
        for i,m in enumerate(inv):
            for it in m['items']:
                if it['item'] in (k,'Item.Lockpick') and it['slot'].isdigit():
                    s.e(f"inv:swap {m['id']} Slot{it['slot']}"); time.sleep(.2); el=s.els(); lp=[e['id'] for e in el if e['kind']=='InventoryLockPane'][0]; by={e['id']:e for e in el}
                    for e in el:
                        if e['kind']!='Button': continue
                        p=e
                        for _ in range(8):
                            p=by.get(p['parentId'])
                            if not p: break
                            if p['id']==lp: s.click(e['id']); time.sleep(.4); s.unlocked=getattr(s,'unlocked',[])+[(k,it['item'])]; return
        s.log.append(f'locked, no key: {n[:110]}'); s.e('inv:close'); time.sleep(.3)
    def click(s,i): 
        try: s.o.open(urllib.request.Request(s.b+'/click',data=json.dumps({'id':i}).encode(),method='POST'),timeout=30).read(); return True
        except Exception as e: return False
    def pump(s,maxs=60,quiet=5):
        t=time.time(); calm=0; last=None; same=0; used=None; since=0
        while time.time()-t<maxs:
            c=s.g('/conversation')
            if c.get('active'):
                calm=0; npc=(c.get('npc') or {}).get('id','').split('.')[-1]; txt=c.get('text') or ''
                if txt and (not s.said or s.said[-1]!=txt): s.said.append(txt)
                ops=[o for o in c.get('options') or [] if o['text']]
                key=(npc,txt,len(ops)); same=same+1 if key==last else 0; last=key
                if s.trace and same==0: print('  ',npc,'|',txt[:80].replace('\n',' '),[(o['text'][:34],o['block']) for o in ops])
                if ops and [o['text'] for o in ops]==used:
                    if time.time()-since<1.5: ops=[]
                    elif any(o['block'] is None for o in ops): s.ans[npc]=[]  # nothing new to say
                    used=used if not ops else None
                if ops:
                    q=s.ans.setdefault(npc,[])
                    if q:
                        a=q[0]
                        if str(a).startswith('item:') or str(a).startswith('word:'):
                            # over the menu, like a player: choose the line, then the item or word in the list
                            m=[o for o in ops if ('this item' if a[0]=='i' else 'know about...') in o['text']]
                            if m:
                                q.pop(0); s.e(f"respond {m[0]['n']}"); time.sleep(.5); b=[x for x in s.buttons() if a[5:].lower() in x[1].lower()]
                                if b: s.click(b[0][0]); time.sleep(.5)
                                else: s.log.append(f'{npc}: {a} not in the list {[x[1] for x in s.buttons()][:40]}'); s.e('dismiss_message')
                                same=0; continue
                        m=[o for o in ops if (str(a) in re.findall(r'\d+',o['block'] or '') if isinstance(a,int) else a.lower() in o['text'].lower())]
                        if m:
                            q.pop(0); s.e(f"respond {m[0]['n']}"); used=[o['text'] for o in ops]; since=time.time()
                            continue
                        elif all(o['block'] is None for o in ops):
                            # the ordinary menu
                            if a==10 or a==''or same>3: 
                                if a not in(10,''): s.log.append(f'{npc}: "{a}" not offered: {[o["text"][:40] for o in ops]}')
                                s.ans[npc]=[]; s.bye(ops)
                        elif same>12: s.log.append(f'{npc}: "{a}" not offered: {[(o["block"],o["text"][:40]) for o in ops]}'); s.ans[npc]=[]
                    elif any('nice talking' in o['text'].lower() for o in ops): s.bye(ops)
                    elif same>12: s.log.append(f'{npc}: no answer planned: {[(o["block"],o["text"][:50]) for o in ops]}'); s.e(f"respond {ops[0]['n']}"); same=0
                s.e('dismiss_message')
                if same>30: s.log.append(f'conversation stuck: {npc} {txt[:80]}'); s.e('end_dialogue'); same=0
                time.sleep(.1); continue
            if s.g('/combat').get('active'):
                calm=0; s.fights.append(s.pos()); time.sleep(.6); s.e('end_combat Victory' if s.win else 'end_combat Retreat')
                for _ in range(40):
                    time.sleep(.15); s.e('dismiss_message')
                    if not s.g('/combat').get('active'): break
                continue
            s.e('dismiss_message')
            ch=s.g('/chains').get('chains',[]); sc=s.g('/clock').get('activeScene','')
            if ch or not sc.startswith('World'):
                calm=0; el=s.els(); bs=s.buttons(el); names=[b[1] for b in bs]
                w=' '.join(s.words(e['label']) for e in el if e['kind']=='UiTextLine').strip()
                if w and any(e['kind']=='TextDialog' for e in el) and (not s.said or s.said[-1]!=w): s.said.append(w)
                if s.trace and 'update' not in str(ch): print('   chain',[c['node'] for c in ch][:2],sc,names[:8])
                n=' '.join(c['node'] for c in ch)
                if 'prompt_player' in n and len(bs)>=2:
                    k=re.search(r'prompt_player (\d+)',n); v=s.yes.get(int(k[1]) if k else 0,True)
                    if 'numeric' in n: s.log.append('numeric prompt '+n[:120])
                    two=bs[-2:]; s.click(two[0 if v else 1][0]); time.sleep(.2)
                elif re.search(r'pause 0\b',n): s.key('Space')
                elif sc=='Inventory' and re.search(r': (door|chest)',n) and any(e['kind']=='InventoryLockPane' for e in s.els()): s.lock(n)
                elif sc=='Inventory': 
                    [(s.e('dismiss_message'),time.sleep(.05)) for _ in range(5)]; [s.click(b[0]) for b in s.buttons() if b[1]=='Take all'][:1]; time.sleep(.25); s.e('inv:close'); time.sleep(.2)
                    b=[x for x in s.buttons() if x[1].lower().startswith('yes')]
                    if b: s.click(b[0][0])
                elif sc not in('World2D','World3D') and not ch: s.e('close_window')
            else: calm+=1
            if calm>=quiet: return True
            time.sleep(.06)
        s.log.append('not calm after %ds: %s'%(maxs,[c['node'] for c in s.g('/chains')['chains']])); return False
    def fast(s):
        s.e('set Game.UI.FastSceneKey true'); s.key('V',9999999)
    def errors(s):
        r=[]
        for m in s.g('/log?level=err&n=60')['messages']+s.g('/log?level=crit&n=60')['messages']:
            k=m['text'][:220]
            if k not in s.errs: s.errs.add(k); r.append(k)
        return r
    def go(s,x,y,near=0,maxs=25):
        """walks like a click; when there is no way: jumps beside the goal and steps onto it"""
        m0,px,py=s.pos(); t=time.time(); last=None; still=0; s.e(f'party_goto {x} {y}')
        while time.time()-t<maxs:
            time.sleep(.12); m,px,py=s.pos()
            if m!=m0: s.pump(); return 'map'
            if max(abs(px-x),abs(py-y))<=near and still>1: s.pump(); return 'walk'
            if s.g('/chains')['chains'] or s.g('/combat').get('active') or s.g('/conversation').get('active'):
                q=len(s.said); s.pump(); m,a,b=s.pos()
                if m!=m0: return 'map'
                if max(abs(a-px),abs(b-py))>3: return 'moved by the scene'
                if (a,b)!=(x,y): s.e(f'party_goto {x} {y}')
            still=still+1 if (px,py)==last else 0; last=(px,py)
            if still>10: break
        return 'blocked@%d,%d'%(px,py)
    def jump(s,x,y): s.e(f'teleport {s.pos()[0]} {x} {y} Unchanged 255 0'); time.sleep(.5); s.pump()
    def reach(s,x,y,near=0):
        r=s.go(x,y,near)
        if r.startswith('blocked'):
            m0=s.pos()[0]
            for dx,dy in D+[(2,0),(0,2),(-2,0),(0,-2)]:
                s.jump(x+dx,y+dy)
                if s.pos()[0]!=m0: return 'jump+map'
                if near: return 'jump ('+r+')'
                q=s.go(x,y,0,6)
                if not q.startswith('blocked'): return 'jump ('+r+')'+(' map' if q=='map' else '')
            s.jump(x,y); return 'jump on it ('+r+')'
        return r
    def zones(s,x=None,y=None,r=2,t=''): return [z for z in s.g('/zones?trigger='+t)['zones'] if x is None or abs(z['x']-x)<=r and abs(z['y']-y)<=r]
    def act(s,x,y,t='Manipulate'): s.e(f'trigger_tile {t} {x} {y}'); time.sleep(.25); s.pump()
    def npc(s,name): return [n for n in s.g('/npcs')['npcs'] if n['id'].split('.')[-1]==name]
    def talk(s,name,*ans):
        n=s.npc(name) if isinstance(name,str) else [n for n in s.g('/npcs')['npcs'] if n['n']==name]
        if not n: return 'nobody'
        n=n[0]; s.ans[n['id'].split('.')[-1]]=list(ans); r=s.reach(n['x'],n['y'],2); k=len(s.said)
        try: s.g(f"/npctalk?n={n['n']}")
        except Exception as ex: return 'npctalk '+str(ex)
        time.sleep(.3); s.pump(120); return r if len(s.said)>k or s.log else r+' (said nothing)'
    def item(s,x): return sum(i.get('amount',i.get('count',1)) for m in s.g('/inventory')['members'] for i in m['items'] if i['item'].split('.')[-1]==x)
    def items(s): return sorted({i['item'].split('.')[-1] for m in s.g('/inventory')['members'] for i in m['items']})
    def meet(s,name,*ans): return s.talk(name,*ans)
    def give(s,x,n=1): s.e(f'change_item Target.Leader Item.{x} AddAmount {n}'); time.sleep(.2); return s.item(x)
    def lead(s,n): s.e(f'set_party_leader PartyMember.{n}'); time.sleep(.2)
    def hours(s,n):
        for _ in range(n): s.e('modify_hours AddAmount 1'); time.sleep(.12); s.pump()
    def ok(s,seg,what,cond,how=''):
        e=s.errors(); s.res.append(dict(seg=seg,what=what,ok=bool(cond),how=how,pos=s.pos(),log=s.log[:],err=e)); 
        print(('OK  ' if cond else 'BAD ')+f'{seg:12} {what} [{how}] at {s.pos()} party={len(s.party())}',s.log or '',e[:3] or '',flush=True); s.log=[]
