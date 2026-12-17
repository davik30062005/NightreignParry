"""Kiem tra cau truc (CHI DOC): moi obj co vtable exe+VT -> anim@+0x10, owner@+0x18 -> ten cXXXX @owner+0x9B0.
Sau do lay mau obj cua boss <chr> de tim float thoi gian anim.
python verify.py <pid> <exe_base hex> <chr> <giay>"""
import ctypes, struct, sys, re, time
k = ctypes.WinDLL('kernel32', use_last_error=True)
k.OpenProcess.restype = ctypes.c_void_p
k.ReadProcessMemory.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
k.VirtualQueryEx.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t]
class MBI(ctypes.Structure):
    _fields_ = [('BaseAddress', ctypes.c_uint64), ('AllocationBase', ctypes.c_uint64), ('AllocationProtect', ctypes.c_uint32),
                ('PartitionId', ctypes.c_uint16), ('RegionSize', ctypes.c_uint64), ('State', ctypes.c_uint32), ('Protect', ctypes.c_uint32), ('Type', ctypes.c_uint32)]
pid = int(sys.argv[1]); EB = int(sys.argv[2], 16); CHR = sys.argv[3]; DUR = float(sys.argv[4])
VT = EB + 0x2C10360; OFF_ANIM = 0x10; OFF_OWN = 0x18; OFF_NAME = 0x9B0
h = k.OpenProcess(0x10 | 0x400, False, pid)
def rd(addr, n):
    b = ctypes.create_string_buffer(n); r = ctypes.c_size_t()
    ok = k.ReadProcessMemory(h, ctypes.c_void_p(addr), b, n, ctypes.byref(r)); return b.raw[:r.value] if ok else b''
def q(a):
    d = rd(a, 8); return struct.unpack('<Q', d)[0] if len(d) == 8 else 0
def name(own):
    d = rd(own + OFF_NAME, 10)
    try:
        s = d.decode('utf-16le')
        return s if re.fullmatch(r'c\d{4}', s) else None
    except Exception: return None
t = time.time(); regions = []; addr = 0; m = MBI()
while k.VirtualQueryEx(h, ctypes.c_void_p(addr), ctypes.byref(m), ctypes.sizeof(m)):
    if m.State == 0x1000 and (m.Protect & 0x04) and not (m.Protect & 0x100) and m.Type == 0x20000:
        regions.append((m.BaseAddress, m.RegionSize))
    addr = m.BaseAddress + m.RegionSize
    if addr >= 0x7FFFFFFF0000: break
pat = struct.pack('<Q', VT); objs = []
for b, s in regions:
    for o in range(0, s, 1 << 24):
        d = rd(b + o, min(1 << 24, s - o))
        for mt in re.finditer(re.escape(pat), d):
            if mt.start() % 8 == 0: objs.append(b + o + mt.start())
named = [(x, name(q(x + OFF_OWN))) for x in objs]
good = [(x, n) for x, n in named if n]
print(f"quet heap {time.time()-t:.1f}s: {len(objs)} obj vtable, {len(good)} co ten cXXXX hop le")
from collections import Counter
print("nhan vat:", Counter(n for _, n in good).most_common(30))
mine = [x for x, n in good if n == CHR]
print(f"{CHR}: {[hex(x) for x in mine]}")
if not mine: sys.exit()
O = mine[0]; W = 0x400; N = 2 * W // 4
sc = [[0, 0, 0] for _ in range(N)]; prev = None; pa = None; tp = time.perf_counter(); t0 = tp; tr = []
while time.perf_counter() - t0 < DUR:
    blk = rd(O - W, 2 * W)
    if len(blk) < 2 * W: break
    now = time.perf_counter(); dt = now - tp; tp = now
    fl = struct.unpack(f'<{N}f', blk); a = struct.unpack_from('<i', blk, W + OFF_ANIM)[0]
    ch = pa is not None and a != pa
    if ch: tr.append((round(now - t0, 2), a))
    if prev:
        for i in range(N):
            d = fl[i] - prev[i]; s = sc[i]
            if d > 0 and abs(d - dt) < max(0.012, dt * 0.35): s[0] += 1
            elif ch and fl[i] < prev[i] and 0 <= fl[i] < 0.15: s[1] += 1
            elif d != 0: s[2] += 1
    prev = fl; pa = a; time.sleep(0.016)
print("chuyen anim:", len(tr), tr[:30])
for i in sorted(range(N), key=lambda i: -(sc[i][1] * 20 + sc[i][0] - sc[i][2] * 2))[:6]:
    off = i * 4 - W
    print(f"float obj{'-' if off < 0 else '+'}0x{abs(off):X}: tang={sc[i][0]} reset={sc[i][1]} sai={sc[i][2]}")
