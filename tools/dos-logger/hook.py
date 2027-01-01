# Puts a logger into the running original: every map event and script command goes to a ring buffer in guest memory
from g import *
RING=0x120100; N=900; IDX=0x1200f0
CAVE=CL+0xd06e0
MB=0x120080  # mailbox: +0 command (1 = run the event at +32, 2 = trigger the tile), +4 x, +8 y, +12 trigger, +16 value, +48 armed
T=tabl; S=0x13ed48-180+DL    # event table, table of script commands (45)
p=lambda x:struct.pack('<I',x&0xffffffff)
def main():
    assert not any(rd(CAVE,0x700)),'already hooked?'
    assert not any(rd(0x120000,0x10000)),"ring memory in use"
    old=[struct.unpack('<I',rd(T+4*k,4))[0] for k in range(30)]; olds=[struct.unpack('<I',rd(S+4*k,4))[0] for k in range(45)]
    assert olds[5]==0x6ac27+CL,hex(olds[5])
    OT=CAVE; OS=CAVE+120; c=CAVE+320; code=b''
    # event: on entry eax = type*4
    head=b'\x9c\x60'                                   # pushfd pushad
    slot=(b'\x8b\x1d'+p(IDX)+b'\xff\x05'+p(IDX)         # mov ebx,[IDX]; inc [IDX]
       +b'\x89\xd8\x31\xd2\xb9'+p(N)+b'\xf7\xf1'        # mov eax,ebx; xor edx,edx; mov ecx,N; div ecx
       +b'\xc1\xe2\x06\x8d\xba'+p(RING)                 # shl edx,6; lea edi,[edx+RING]
       +b'\x89\x1f')                                    # mov [edi],ebx
    # an injected event replaces the one that would have been run
    body=(b'\xc7\x05'+p(MB+48)+p(0)+b'\x0f\xb7\x05'+p(0x13d70a+DL)+b'\x6b\xc0\x32\x8d\xb8'+p(0x153160+0x18+DL)
       +b'\xbe'+p(MB+32)+b'\xb9\x0c\x00\x00\x00\xfc\xf3\xa4'       # edi=event of the frame, copy 12 bytes
       +b'\x0f\xb6\x05'+p(MB+32)+b'\xc1\xe0\x02\x89\x44\x24\x1c')   # eax of the caller = type*4
    inj=b'\x83\x3d'+p(MB+48)+b'\x00\x74'+bytes([len(body)])+body
    ev=head+slot+(b'\x0f\xb7\x05'+p(0x13d70a+DL)        # movzx eax,word[depth]
       +b'\x89\x47\x04'+b'\x6b\xc0\x32\x8d\xb0'+p(0x153160+DL) # mov [edi+4],eax; imul eax,50; lea esi,[eax+frames]
       +b'\x83\xc7\x08\xb9\x32\x00\x00\x00\xfc\xf3\xa4' # edi+=8; ecx=50; cld; rep movsb
       +inj+b'\x61\x9d\xff\xa0'+p(OT))                      # popad popfd jmp [eax+OT]
    evA=c; code+=ev
    scA=c+len(code)                                     # script command: number pushed by the stub, eax = parameters
    code+=head+b'\x89\xc6'+slot+(b'\x8b\x44\x24\x24'    # mov esi,eax; ...; mov eax,[esp+36] (number)
       +b'\x0d\x00\x00\x01\x00\x89\x47\x04\x83\xc7\x08' # or eax,0x10000; mov [edi+4],eax; edi+=8
       +b'\x85\xf6\x74\x08\xb9\x32\x00\x00\x00\xfc\xf3\xa4' # test esi; jz; ecx=50; cld; rep movsb
       +b'\x61\x9d')
    # jz skips mov ecx(5)+cld(1)+rep movsb(2) = 8
    # stack: number. replace it by the handler: xchg eax,[esp]; mov eax,[eax*4+OS]; xchg eax,[esp]; ret
    code+=b'\x87\x04\x24\x8b\x04\x85'+p(OS)+b'\x87\x04\x24\xc3'
    stubs=[]
    for k in range(45):
        a=c+len(code); stubs.append(a); code+=b'\x6a'+bytes([k])+b'\xe9'+p(scA-(a+7))
    assert 320+len(code)<0x400
    # called once per frame by the 2D and 3D maps
    fn=lambda a:a+CL
    def tick(at,ptrs):
        c2=b'';
        def call(t): return b'\xe8'+p(fn(t)-(at+len(c2)+5))
        c2+=head+b'\xa1'+p(MB)+b'\xc7\x05'+p(MB)+p(0)+b'\x83\xf8\x02'
        tile=b'\xff\x35'+p(MB+16)+b'\xa1'+p(MB+4)+b'\x8b\x15'+p(MB+8)+b'\xbb\xff\xff\x00\x00\x8b\x0d'+p(MB+12)
        c2+=b'\x75'+bytes([len(tile)+5]); c2+=tile; c2+=call(0x317d1)   # runTile takes its last parameter off the stack itself?
        fix=len(c2)
        c2+=b'\xa1'+p(MB+52)+b'\x83\xf8\x01'
        E=lambda reg_off,src:b'\xa1'+p(src)+b'\x89\x46'+bytes([reg_off])
        W=lambda off,v:b'\x66\xc7\x46'+bytes([off])+struct.pack('<H',v)
        X=lambda off,src:b'\x66\xa1'+p(src)+b'\x66\x89\x46'+bytes([off])
        rest=(b'\x89\xc6'+b'\x66\xc7\x06\x00\x00'+E(4,0x147980+DL)+E(8,0x14797c+DL)+W(12,0)+W(14,0)+W(16,0)+X(18,0x14798e+DL)+E(20,0x14796c+DL)
            +b'\xc7\x46\x24'+p(fn(0x32d5c))+X(0x28,0x153b32+DL)+X(0x2a,MB+12)+X(0x2c,MB+16)+X(0x2e,MB+4)+X(0x30,MB+8)
            +b'\xc7\x05'+p(MB+48)+p(1))
        n=10+5+len(rest)+5
        c2+=b'\x0f\x85'+p(n); c2+=b'\xc7\x05'+p(MB+52)+p(0); c2+=call(0x3150d); c2+=rest; c2+=call(0x312c2)
        c2+=b'\x61\x9d\xe9'; c2+=p(ptrs-(at+len(c2)+4)); return c2
    a1=CAVE+0x400
    for q in (0x134c42,0x134d4e):
        o=struct.unpack('<I',rd(q+DL,4))[0]; k=tick(a1,o); wr(a1,k); wr(q+DL,p(a1)); print('tick',hex(q),hex(o-CL),len(k)); a1+=len(k)+8
    wr(MB,bytes(64)); assert a1<CAVE+0x900
    wr(OT,b''.join(p(x) for x in old)+bytes(80-0)); 
    wr(OS,b''.join(p(x) for x in olds)); wr(c,code); wr(IDX,p(0))
    wr(S,b''.join(p(s) for s in stubs)); wr(T,b''.join(p(evA if o else 0) for o in old)); print('hooked',len(code))
if __name__=='__main__': main()
