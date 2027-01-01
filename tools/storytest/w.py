from dlg import *; import sys
def m(n,c,l=''):
    print('#####',n,MAP.get(n),c,l); walk(M[n]['events'],c,('map',n),1)
def npc(n,k): q=M[n]['npcs'][k]; m(n,q[4],f'npc{k} {q[7]}')
