import sys; from agent import *; from ev import *; from why import why
port,part=int(sys.argv[1]),int(sys.argv[2]); a=A(port); a.fast(); out=open(f'/tmp/again{part}.jsonl','w')
IT={}
for l in open('/home/claude/full/src/Base/Item.cs',errors='replace'):
    m=re.search(r'(\w+)\s*=\s*(\d+)',l)
    if m: IT[int(m[2])]=m[1]
L=[]
for f in('/tmp/exits.jsonl','/tmp/exits2.jsonl'):
    for l in open(f):
        d=json.loads(l)
        for e in d.get('exits',[]):
            if not e['ok']: L.append((d['num'],d['name'],e))
ONLY=[l for l in L if l[2]['t']=='UseItem' and why(l[0],l[2]['x'],l[2]['y'])]
for num,n,e in (ONLY if part==2 else [l for l in L if l not in ONLY][int(sys.argv[3]):] if part==3 else L[part::2]):
    x,y=e['x'],e['y']; W=why(num,x,y); how=[]
    try:
        a.e('load_game 54'); time.sleep(1.2); a.pump(8,2); a.log=[]; a.yes={}
        conds=W[0][0] if W else []
        for c in conds:
            if c[0]==0: a.e(f'switch Set Switch.{c[1]}' ); how.append(f'switch {c[1]} set')
            if c[0]=='not' and c[1]==0: a.e(f'switch Clear Switch.{c[2]}')
        item=next((c[1] for c in conds if c[0]==7),None)
        if item: a.give(IT[item]); how.append('with '+IT[item])
        zz=[(x+dx,y+dy) for dx,dy in D]
        a.e(f'teleport {n} {x+1} {y} Unchanged 255 0'); time.sleep(1.5); a.pump(10,2)
        if a.pos()[0]!=n: a.e(f'teleport {n} {x-1} {y} Unchanged 255 0'); time.sleep(1.5); a.pump(10,2)
        start=a.pos()
        if e['t']=='UseItem':
            a.e(f'use_item_on_map {x} {y}'); time.sleep(.8)
            ld=a.st()['leader']; lid=ld.get('id'); inv=a.g('/inventory')['members']; me=next((m for m in inv if m['id']==lid),inv[0])
            its=[]; 
            for q in sorted(me['items'],key=lambda q:(q['slot'].isdigit(),int(q['slot']) if q['slot'].isdigit() else 0)):
                if q['item'] not in its: its.append(q['item'])
            B=[q['id'] for q in a.els() if q['kind']=='Button']; want='Item.'+IT.get(item,'?')
            if want in its and len(B)==len(its)+1: a.click(B[its.index(want)])
            else: how.append(f'{want} not found, {len(B)} buttons, {its}')
        elif e['t']=='Normal': how.append(a.reach(x,y))
        else: a.e(f"trigger_tile {e['t']} {x} {y}")
        time.sleep(.5); a.pump(70,8); p=a.pos()
        r=dict(num=num,x=x,y=y,goal=e['goal'],got=p,start=start,ok=p[0]==e['goal'],how=how,said=a.said[-2:],log=a.log[:3],err=a.errors()[:2]); 
    except Exception as ex: r=dict(num=num,x=x,y=y,goal=e['goal'],ok=False,exc=repr(ex))
    a.said=[]; out.write(json.dumps(r)+'\n'); out.flush(); print(num,x,y,r['ok'],r.get('got'),how,r.get('exc',''),r.get('err'),r.get('log'),flush=True)
print('fertig')
