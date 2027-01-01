from agent import *; from ev import *; a=A(); a.fast(); out=open('/tmp/exits.jsonl','w'); T=time.time()
def tele(n,x,y): 
    a.e(f'teleport {n} {x} {y} Unchanged 255 0'); 
    for _ in range(20):
        time.sleep(.12)
        if a.pos()[0]==n and a.g('/clock')['loaded']: return True
def quiet():
    a.win=False; a.pump(7,2); a.log=[]; a.said=[]
names={}
for l in open('/home/claude/full/src/Base/Map.cs',errors='replace'):
    m=re.search(r'(\w+)\s*=\s*(\d+)',l)
    if m: names[int(m[2])]='Map.'+m[1]
for num in [x for x in sorted(M) if x>=110 and not 290<=x<=299]:
    n=names.get(num)
    if not n: continue
    m=M[num]; 
    try:
        a.e('load_game 54'); time.sleep(1.2); quiet()
        w,h=m['w'],m['h']; tele(n,max(2,w//2),max(2,h//2)); quiet()
        if a.pos()[0]!=n: tele(n,2,2)
        zs=a.g('/zones')['zones'] if a.pos()[0]==n else []
        seen=set(); res=[]
        for z in zs:
            if not z.get('goesTo') or z['chain'] in seen or 'None ' in z['goesTo']: continue
            seen.add(z['chain'])
            if len(seen)>14: break
            goal,gxy=z['goesTo'].split(' '); trig='Normal' if 'Normal' in z['trigger'] else z['trigger'].split(', ')[-1]
            if a.pos()[0]!=n: tele(n,max(2,w//2),max(2,h//2)); quiet()
            if a.pos()[0]!=n: a.e('load_game 54'); time.sleep(1.2); quiet(); tele(n,z['x'],max(1,z['y']))
            if a.pos()[0]==n:
                if trig=='Normal': a.e(f"teleport {n} {z['x']} {z['y']} Unchanged 255 0"); 
                a.e(f"trigger_tile {trig} {z['x']} {z['y']}") if trig!='Normal' else None
                for _ in range(12):
                    time.sleep(.15)
                    if a.pos()[0]!=n: break
                p=a.pos()
                if p[0]==n: quiet(); p=a.pos()
            else: p=a.pos()
            time.sleep(.2); p=a.pos(); res.append(dict(x=z['x'],y=z['y'],t=trig,goal=goal,gxy=gxy,got=p,ok=p[0]==goal,err=a.errors())); print(num,z['x'],z['y'],p[0]==goal,round(time.time()-T),flush=True); (p[0]!=goal or a.g('/chains')['chains'] or a.g('/conversation').get('active')) and quiet()
        out.write(json.dumps(dict(num=num,name=n,loaded=bool(zs) or a.pos()[0]==n,exits=res))+'\n'); out.flush()
    except Exception as ex:
        out.write(json.dumps(dict(num=num,name=n,error=repr(ex)))+'\n'); out.flush()
        try: a.g('/healthz',5)
        except Exception: import subprocess; subprocess.run(['bash','/home/claude/restart.sh']); a=A(); a.fast()
print('fertig',time.time()-T)
