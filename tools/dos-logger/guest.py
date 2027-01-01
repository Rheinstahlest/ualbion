import os,subprocess
pid=int(subprocess.check_output(['pgrep','-x','dosbox']).split()[0])
fd=os.open('/proc/%d/mem'%pid,os.O_RDWR)
SIG=b''
def guestbase():
    for l in open('/proc/%d/maps'%pid):
        f=l.split(); a,b=[int(x,16) for x in f[0].split('-')]
        if b-a>=8<<20 and 'rw' in f[1]:
            d=os.pread(fd,b-a,a); i=d.find(SIG)
            if i>=0: return a,b,i,d
