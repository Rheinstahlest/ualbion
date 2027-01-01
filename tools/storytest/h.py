import json,urllib.request,time,os
os.environ['NO_PROXY']='localhost,127.0.0.1'
class H:
    def __init__(s,p=7878): s.b=f'http://localhost:{p}'; s.o=urllib.request.build_opener(urllib.request.ProxyHandler({}))
    def g(s,p,t=30):
        r=s.o.open(s.b+p,timeout=t).read()
        return json.loads(r,strict=False)
    def e(s,x,t=60):
        try: return s.o.open(urllib.request.Request(s.b+'/event/raw',data=x.encode(),method='POST'),timeout=t).read().decode()
        except urllib.error.HTTPError as ex: return 'ERR '+ex.read().decode()[:300]
    def shot(s,f): open(f,'wb').write(s.o.open(urllib.request.Request(s.b+'/screenshot',data=b'',method='POST'),timeout=60).read())
