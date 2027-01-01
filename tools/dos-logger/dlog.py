# Reads the ring buffer: python3 dlog.py [seconds] ; prints new records and changes of the state
from g import *; import time
from hook import RING,N,IDX
NM=['party_jump','party_move','npc_jump','npc_move','show_map','do_event_chain','show_pic','sound_fx_off','song','ambient','set_quest_bit','clear_quest_bit','npc_on','npc_off','npc_lock','npc_unlock','change_icon','wipe','play_anim','text','party_member_text','npc_text','active_member_text','pause','fill_screen','start_anim','play','stop_anim','load_pal','party_turn','npc_turn','camera_lock','camera_unlock','camera_jump','camera_move','update','fade_to_black','fade_to_white','fade_from_black','fade_from_white','party_on','party_off','party_awaken','party_activate','sound']
FL={'switch':(0x153d9a,1024),'door':(0x159537,999),'chest':(0x1594ba,999),'npcoff':(0x157c9a,0xc000),'chainoff':(0x153e1a,0x1f400)}
def state():
    s={k:img(a,(n+7)//8) for k,(a,n) in FL.items()}; h=struct.unpack('<8H',img(0x153b2e,16)); s['pos']=h[2:5]; return s
def diff(a,b):
    for k in FL:
        if a[k]!=b[k]:
            for i,(x,y) in enumerate(zip(a[k],b[k])):
                for j in range(8):
                    if (x^y)>>j&1: yield f'{k}[{i*8+j}]={y>>j&1}'
def rec(r):
    q,kind=struct.unpack('<II',r[:8])
    if kind>>16: return q,('S',NM[kind&0xff],r[8:58].split(b'\r')[0].split(b'\n')[0].split(b'\0')[0].decode('cp850'))
    f=r[8:58]; e=struct.unpack('<6B3H',f[0x18:0x24]); return q,('E',kind,struct.unpack('<H',f[0x10:0x12])[0],e,struct.unpack('<6H',f[0x26:0x32]),struct.unpack('<H',f[:2])[0])
def follow(sec,out=print):
    n=struct.unpack('<I',rd(IDX,4))[0]; s=state(); t=time.time()
    while time.time()-t<sec:
        m=struct.unpack('<I',rd(IDX,4))[0]
        while n<m:
            q,r=rec(rd(RING+n%N*64,64)); out(r); n+=1
        z=state()
        for d in diff(s,z): out(('F',d))
        if z['pos'][2]!=s['pos'][2]: out(('M',z['pos']))
        s=z; time.sleep(.02)
if __name__=='__main__': print(state()['pos']); follow(float(sys.argv[1]) if len(sys.argv)>1 else 5)
