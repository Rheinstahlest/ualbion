import json
from why import *
def final():
    R={}
    for f in('/tmp/exits.jsonl','/tmp/exits2.jsonl','/tmp/rest7878.jsonl','/tmp/rest7879.jsonl'):
        for l in open(f):
            d=json.loads(l)
            for e in d.get('exits',[]): R.setdefault((d['num'],e['x'],e['y']),dict(num=d['num'],x=e['x'],y=e['y'],t=e['t'],goal=e['goal'],gxy=e['gxy'],got=e['got'],ok=e['ok'],how=[]))
    for f in('/tmp/again0.jsonl','/tmp/again1a.jsonl','/tmp/again2a.jsonl','/tmp/again1.jsonl','/tmp/again3.jsonl','/tmp/again3b.jsonl'):
        try: 
            for l in open(f):
                d=json.loads(l); r=R[(d['num'],d['x'],d['y'])]
                if not r['ok']: r.update(ok=d['ok'],got=d.get('got'),how=d.get('how',[]),said=d.get('said'))
        except FileNotFoundError: pass
    return R
if __name__=='__main__':
    R=final(); print(len(R),sum(r['ok'] for r in R.values()))
    for k,r in sorted(R.items()):
        if not r['ok']: print(k,r['t'],r['goal'][4:],r['got'],r['how'],str(r.get('said'))[:150],[c for c,_ in why(*k)][:2])
