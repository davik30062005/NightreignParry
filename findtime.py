import ctypes, struct, sys, time
k=ctypes.WinDLL('kernel32',use_last_error=True)
k.OpenProcess.restype=ctypes.c_void_p
k.ReadProcessMemory.argtypes=[ctypes.c_void_p,ctypes.c_void_p,ctypes.c_void_p,ctypes.c_size_t,ctypes.POINTER(ctypes.c_size_t)]
pid=int(sys.argv[1]); a=int(sys.argv[2],16); dur=float(sys.argv[3]); W=0x800
h=k.OpenProcess(0x10|0x400,False,pid)
def rd(addr,n):
    b=ctypes.create_string_buffer(n); r=ctypes.c_size_t()
    k.ReadProcessMemory(h,ctypes.c_void_p(addr),b,n,ctypes.byref(r)); return b.raw
N=2*W//4; score=[[0,0,0] for _ in range(N)]  # inc, reset_on_change, bad
prev=None; pid_=None; tp=time.perf_counter(); t0=tp; trans=[]
while time.perf_counter()-t0<dur:
    blk=rd(a-W,2*W); now=time.perf_counter(); dt=now-tp; tp=now
    fl=struct.unpack(f'<{N}f',blk); aid=struct.unpack_from('<i',blk,W)[0]
    ch = pid_ is not None and aid!=pid_
    if ch: trans.append((round(now-t0,2),pid_,aid))
    if prev:
        for i in range(N):
            d=fl[i]-prev[i]; s=score[i]
            if d>0 and abs(d-dt)<max(0.012,dt*0.35): s[0]+=1
            elif ch and fl[i]<prev[i] and 0<=fl[i]<0.15: s[1]+=1
            elif d!=0: s[2]+=1
    prev=fl; pid_=aid
    time.sleep(0.016)
print("chuyen anim:",len(trans), trans[:25])
best=sorted(range(N),key=lambda i:-(score[i][1]*20+score[i][0]-score[i][2]*2))[:8]
for i in best:
    off=i*4-W; print(f"offset {'-' if off<0 else '+'}0x{abs(off):X}: tang={score[i][0]} reset={score[i][1]} sai={score[i][2]} gia_tri_cuoi={prev[i]:.3f}")
