"""Phan tich cau truc quanh dia chi anim ID (CHI DOC bo nho).
python structscan.py <pid> <anim_addr hex> <exe_base hex> <exe_size hex>
1) Lui ve truoc tim qword tro vao nightreign.exe (vtable) -> dau module + offset anim ID.
2) Dem so doi tuong cung vtable trong heap; in anim ID cua tung doi tuong.
3) Tim con tro owner (ChrIns) va chuoi ten 'cXXXX' gan ChrIns.
"""
import ctypes, struct, sys, re
k = ctypes.WinDLL('kernel32', use_last_error=True)
k.OpenProcess.restype = ctypes.c_void_p
k.ReadProcessMemory.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
k.VirtualQueryEx.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t]
class MBI(ctypes.Structure):
    _fields_ = [('BaseAddress', ctypes.c_uint64), ('AllocationBase', ctypes.c_uint64), ('AllocationProtect', ctypes.c_uint32),
                ('PartitionId', ctypes.c_uint16), ('RegionSize', ctypes.c_uint64), ('State', ctypes.c_uint32), ('Protect', ctypes.c_uint32), ('Type', ctypes.c_uint32)]
pid = int(sys.argv[1]); A = int(sys.argv[2], 16); EB = int(sys.argv[3], 16); ES = int(sys.argv[4], 16)
h = k.OpenProcess(0x10 | 0x400, False, pid)
def rd(addr, n):
    b = ctypes.create_string_buffer(n); r = ctypes.c_size_t()
    ok = k.ReadProcessMemory(h, ctypes.c_void_p(addr), b, n, ctypes.byref(r)); return b.raw[:r.value] if ok else b''
def q(addr):
    d = rd(addr, 8); return struct.unpack('<Q', d)[0] if len(d) == 8 else 0
in_exe = lambda v: EB <= v < EB + ES

# 1) vtable lui ve truoc
blk = rd(A - 0x1000, 0x1000)
vt = [(A - 0x1000 + i, struct.unpack_from('<Q', blk, i)[0]) for i in range(0, len(blk), 8) if in_exe(struct.unpack_from('<Q', blk, i)[0])]
print("anim id hien tai:", struct.unpack('<i', rd(A, 4))[0])
print("qword tro vao exe truoc anim (gan nhat cuoi):")
for a, v in vt[-6:]:
    print(f"  obj@0x{a:X} vtable=exe+0x{v-EB:X}  -> anim offset +0x{A-a:X}")
if not vt: sys.exit("khong thay vtable")

# 2) quet heap dem doi tuong cung vtable (thu 3 ung vien gan nhat)
regions = []; addr = 0; m = MBI()
while k.VirtualQueryEx(h, ctypes.c_void_p(addr), ctypes.byref(m), ctypes.sizeof(m)):
    if m.State == 0x1000 and (m.Protect & 0x04) and not (m.Protect & 0x100) and m.Type == 0x20000:
        regions.append((m.BaseAddress, m.RegionSize))
    addr = m.BaseAddress + m.RegionSize
    if addr >= 0x7FFFFFFF0000: break
for objA, v in reversed(vt[-3:]):
    off = A - objA; pat = struct.pack('<Q', v); hits = []
    for b, s in regions:
        for o in range(0, s, 1 << 24):
            d = rd(b + o, min(1 << 24, s - o))
            for mt in re.finditer(re.escape(pat), d):
                if mt.start() % 8 == 0: hits.append(b + o + mt.start())
    ids = [struct.unpack('<i', rd(x + off, 4))[0] for x in hits[:400]]
    print(f"\nvtable exe+0x{v-EB:X} (anim +0x{off:X}): {len(hits)} doi tuong; anim ids mau: {ids[:40]}")
    # 3) owner: cac qword dau module tro vao heap; tim chuoi 'c\x00N\x00N\x00N\x00N\x00' gan doi tuong owner
    if len(hits) and objA in hits:
        for po in range(8, 0x40, 8):
            own = q(objA + po)
            if own < 0x10000 or in_exe(own): continue
            d = rd(own, 0x2000)
            for mt in re.finditer(rb'c\x00[0-9]\x00[0-9]\x00[0-9]\x00[0-9]\x00', d):
                print(f"  owner @module+0x{po:X} -> 0x{own:X}; chuoi '{d[mt.start():mt.start()+10].decode('utf-16le')}' tai owner+0x{mt.start():X}")
                break
            # con tro tu owner nguoc lai module (owner -> modules -> module)
