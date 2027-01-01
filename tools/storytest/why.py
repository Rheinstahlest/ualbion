from ev import *
Q={7:'the right item in the hand',20:'a check of the event before',11:'a yes',31:'a yes',3:'a certain amount',0:'a switch',4:'a door or chest state',5:'a person in the party',6:'an item carried',10:'a random or time check'}
def why(n,x,y):
    "conditions in front of the teleport of this tile"
    r=[]
    for z in M[n]['zones']:
        if z[0]==x and z[1]==y and z[3]!=65535:
            E=M[n]['events']; i=z[3]; seen=set(); st=[(i,[])]
            while st:
                i,c=st.pop()
                if i==65535 or i in seen or i>=len(E): continue
                seen.add(i); t,b,nx=E[i]
                if t==1: r.append((c,b.hex(' '))); continue
                if t==12:
                    st.append((nx,c+[(b[0],struct.unpack('<H',b[5:7])[0])])); f=struct.unpack('<H',b[7:9])[0]; st.append((f,c+[('not',b[0],struct.unpack('<H',b[5:7])[0])]))
                elif t==13 and b[0]==1: st.append((nx,c+[('once',)]))
                else: st.append((nx,c))
    return r
if __name__=='__main__':
    import json
    for f in('/tmp/exits.jsonl','/tmp/exits2.jsonl'):
        for l in open(f):
            d=json.loads(l)
            for e in d.get('exits',[]):
                if not e['ok']: print(d['num'],e['x'],e['y'],e['t'],e['goal'][4:],'got',e['got'][0][4:],[c for c,_ in why(d['num'],e['x'],e['y'])],e['err'][:1])
