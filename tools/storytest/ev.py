from data import *
M=maps(); S=sets()
def scan(f):
    for n,(c,E) in S.items():
        for j,e in enumerate(E):
            if f(e): print('set',n,j,e[0],e[1].hex(' '),e[2])
    for n,m in M.items():
        for j,e in enumerate(m['events']):
            if f(e): print('map',n,j,e[0],e[1].hex(' '),e[2])
def show(E,i,d=0,seen=None):
    seen=seen if seen is not None else set()
    while i!=65535 and i not in seen:
        seen.add(i); t,b,x=E[i]; f=struct.unpack('<H',b[7:9])[0]; print(' '*d,i,t,b.hex(' '),'->',x, ('else %d'%f if t==12 else ''))
        if t==12 and f!=65535: show(E,f,d+4,seen)
        i=x
def at(n,x,y,r=0):
    for z in M[n]['zones']:
        if abs(z[0]-x)<=r and abs(z[1]-y)<=r: print(n,z[:2],hex(z[2]),z[3]); show(M[n]['events'],z[3],2)
