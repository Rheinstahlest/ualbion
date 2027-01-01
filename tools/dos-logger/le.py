import struct,capstone
b=open('/mnt/user-data/uploads/ualbion/ALBION/MAIN.EXE','rb').read()
L=0x2a50; g=lambda o:struct.unpack('<I',b[L+o:L+o+4])[0]
D=0x2e000; mem=bytearray(0x1c0000); objs=[]
for k in range(g(0x44)):
    vs,ba,fl,pi,pc,_=struct.unpack('<6I',b[L+g(0x40)+24*k:L+g(0x40)+24*k+24]); objs.append((vs,ba,pi,pc))
    for p in range(pc):
        o=D+(pi-1+p)*4096; mem[ba+p*4096:ba+p*4096+4096]=b[o:o+4096].ljust(4096,b'\0')
fpt=L+g(0x68); frt=L+g(0x6c); refs={}
for vs,ba,pi,pc in objs:
    for p in range(pc):
        s,e=struct.unpack('<II',b[fpt+4*(pi-1+p):fpt+4*(pi-1+p)+8]); q=frt+s;e+=frt
        while q<e:
            t,f=b[q],b[q+1];q+=2
            if t&0x20: n=b[q];q+=1; so=None
            else: so=struct.unpack('<h',b[q:q+2])[0];q+=2
            if f&0x40: ob=struct.unpack('<H',b[q:q+2])[0];q+=2
            else: ob=b[q];q+=1
            if (t&15)!=2:
                if f&0x10: to=struct.unpack('<I',b[q:q+4])[0];q+=4
                else: to=struct.unpack('<H',b[q:q+2])[0];q+=2
            else: to=0
            ss=[so]
            if t&0x20: ss=[struct.unpack('<h',b[q+2*i:q+2*i+2])[0] for i in range(n)];q+=2*n
            for so in ss:
                if (t&15)==7:
                    a=ba+p*4096+so; v=objs[ob-1][1]+to
                    if a>=0: mem[a:a+4]=struct.pack('<I',v); refs.setdefault(v,[]).append(a)
md=capstone.Cs(capstone.CS_ARCH_X86,capstone.CS_MODE_32)
def dis(a,n=60,stop=True):
    for i in md.disasm(bytes(mem[a:a+n*12]),a):
        print('%x: %s %s'%(i.address,i.mnemonic,i.op_str)); n-=1
        if n<=0 or (stop and i.mnemonic=='ret'): break
def callers(t):
    r=[]
    for a in range(0x10000,0xd06d0):
        if mem[a] in(0xe8,0xe9) and (a+5+struct.unpack('<i',mem[a+1:a+5])[0])&0xffffffff==t: r.append(hex(a))
    return r
d=lambda a:struct.unpack('<I',mem[a:a+4])[0]
