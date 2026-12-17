import ctypes, struct, sys, time
k=ctypes.WinDLL('kernel32',use_last_error=True)
k.OpenProcess.restype=ctypes.c_void_p
k.ReadProcessMemory.argtypes=[ctypes.c_void_p,ctypes.c_void_p,ctypes.c_void_p,ctypes.c_size_t,ctypes.POINTER(ctypes.c_size_t)]
pid=int(sys.argv[1]); a=int(sys.argv[2],16); dur=float(sys.argv[3]) if len(sys.argv)>3 else 10
h=k.OpenProcess(0x10|0x400,False,pid)
def rd(addr,n):
    b=ctypes.create_string_buffer(n); r=ctypes.c_size_t()
    k.ReadProcessMemory(h,ctypes.c_void_p(addr),b,n,ctypes.byref(r)); return b.raw
t0=time.time(); last=None
while time.time()-t0<dur:
    blk=rd(a-0x80,0x100)
    aid=struct.unpack_from('<i',blk,0x80)[0]; f=struct.unpack_from('<f',blk,0x80-0x4C)[0]
    line=f"{time.time()-t0:5.2f}s anim={aid:6d} t(-0x4C)={f:7.3f}"
    print(line); time.sleep(0.1)
