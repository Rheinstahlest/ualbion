from q import *
print(teleport(111,30,20)); S=35
hr=[a for a in range(24) if query(0x12,3,24,a,safe=S)[0]]; print('hour',hr); h=hr[0]
for op in range(1,6): print('hour op',op,'h-1,h,h+1 ->',[query(0x12,op,24,h+d,safe=S)[0] for d in(-1,0,1)])
print('0xE: value 7, asked 7/8 ->',query(14,0,0,7,1,7,S)[0],query(14,0,0,8,1,7,S)[0],'; value 0 asked 0',query(14,0,0,0,1,0,S)[0])
print('npc on map, enabled ->',query(4,0,5,111,safe=S)[0]); 
event(struct.pack('<6BHH',13,4,1,5,0,0,111,0)); print('  switched off ->',query(4,0,5,111,safe=S)[0]); event(struct.pack('<6BHH',13,4,0,5,0,0,111,0)); print('  on again ->',query(4,0,5,111,safe=S)[0])
print('chain enabled ->',query(1,0,200,111,safe=S)[0]); event(struct.pack('<6BHH',13,1,1,200,0,0,111,0)); print('  switched off ->',query(1,0,200,111,safe=S)[0])
for t,a in ((0x22,0),(0xa,0),(0x23,0),(0x28,0),(0x9,0),(5,1),(5,2),(0x1a,1),(0x15,1)): print(hex(t),a,query(t,0,0,a,safe=S)[0])
