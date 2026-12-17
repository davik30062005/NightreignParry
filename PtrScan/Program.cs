using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

// PtrScan (CHI DOC): tim danh sach nhan vat cua game.
//   PtrScan chars            -> liet ke ChrIns + cum con tro toi ChrIns
//   PtrScan range lo hi ...  -> tim qword co gia tri trong [lo,hi] (nhieu cap)
var proc = Process.GetProcessesByName("nightreign").OrderByDescending(p => p.PrivateMemorySize64).First();
var h = N.OpenProcess(0x0010 | 0x0400, false, proc.Id);
long EB = proc.MainModule.BaseAddress.ToInt64(), ES = proc.MainModule.ModuleMemorySize;
long VT = EB + 0x2C10360;
string Loc(long a) => a >= EB && a < EB + ES ? $"exe+0x{a - EB:X}" : $"0x{a:X}";
var regions = new List<(long b, long s, uint type)>();
{
    long addr = 0;
    while (N.VirtualQueryEx(h, (IntPtr)addr, out var m, (uint)Marshal.SizeOf<N.MBI>()) != 0)
    {
        long b = (long)m.BaseAddress, s = (long)m.RegionSize;
        if (m.State == 0x1000 && (m.Protect & 0x101) == 0 && (m.Protect & 0xEE) != 0) regions.Add((b, s, m.Type));
        addr = b + s; if (addr >= 0x7FFFFFFF0000) break;
    }
}
var buf = new byte[1 << 24];
void Scan(Func<uint, bool> regionFilter, Action<long, long> onQword, Func<long, bool> quick)
{
    foreach (var (b, s, t) in regions)
    {
        if (!regionFilter(t)) continue;
        for (long off = 0; off < s; off += buf.Length)
        {
            int len = (int)Math.Min(buf.Length, s - off);
            if (!N.ReadProcessMemory(h, (IntPtr)(b + off), buf, len, out var rd)) continue;
            var sp = MemoryMarshal.Cast<byte, long>(buf.AsSpan(0, (int)rd & ~7));
            for (int i = 0; i < sp.Length; i++) { long v = sp[i]; if (quick(v)) onQword(b + off + i * 8L, v); }
        }
    }
}
byte[] Rd(long a, int n) { var x = new byte[n]; return N.ReadProcessMemory(h, (IntPtr)a, x, n, out var r) && (int)r == n ? x : null; }
var sw = Stopwatch.StartNew();
if (args[0] == "range")
{
    var rs = new List<(long lo, long hi)>();
    for (int i = 1; i + 1 < args.Length; i += 2) rs.Add((Convert.ToInt64(args[i], 16), Convert.ToInt64(args[i + 1], 16)));
    long mn = rs.Min(r => r.lo), mx = rs.Max(r => r.hi);
    var hits = new List<(long a, long v)>();
    Scan(_ => true, (a, v) => { foreach (var r in rs) if (v >= r.lo && v <= r.hi) { hits.Add((a, v)); break; } }, v => v >= mn && v <= mx);
    Console.WriteLine($"{hits.Count} ket qua ({sw.Elapsed.TotalSeconds:F0}s)");
    foreach (var x in hits.OrderByDescending(x => x.a >= EB && x.a < EB + ES).Take(60)) Console.WriteLine($"  {Loc(x.a)} -> 0x{x.v:X}");
    return;
}
// chars
var chr = new Dictionary<long, string>();
var objs = new List<long>();
Scan(t => t == 0x20000, (a, v) => objs.Add(a), v => v == VT);
foreach (var o in objs)
{
    var ob = Rd(o + 0x18, 8); if (ob == null) continue; long own = BitConverter.ToInt64(ob);
    var nb = Rd(own + 0x9B0, 10); if (nb == null) continue;
    var nm = System.Text.Encoding.Unicode.GetString(nb);
    if (Regex.IsMatch(nm, @"^c\d{4}$")) chr[own] = nm;
}
Console.WriteLine($"ChrIns: {chr.Count} ({sw.Elapsed.TotalSeconds:F0}s): " + string.Join(" ", chr.GroupBy(c => c.Value).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}x{g.Count()}")));
foreach (var c in chr.Where(c => c.Value != "c1000").Take(12)) Console.WriteLine($"  {c.Value} ChrIns=0x{c.Key:X} vt={Loc(BitConverter.ToInt64(Rd(c.Key, 8)))}");
if (chr.Count == 0) { Console.WriteLine("Khong co nhan vat nao (game dang o menu/man hinh cho?)"); return; }
long cmin = chr.Keys.Min(), cmax = chr.Keys.Max();
var refs = new Dictionary<long, long>();
Scan(_ => true, (a, v) => { if (chr.ContainsKey(v)) refs[a] = v; }, v => v >= cmin && v <= cmax);
Console.WriteLine($"Con tro toi ChrIns: {refs.Count} ({sw.Elapsed.TotalSeconds:F0}s); trong exe: {string.Join(", ", refs.Where(r => r.Key >= EB && r.Key < EB + ES).Select(r => $"{Loc(r.Key)}->{chr[r.Value]}"))}");
// cum theo buoc deu
var runs = new List<(long start, int stride, int n, int distinct)>();
foreach (int st in new[] { 8, 0x10, 0x18, 0x20, 0x28, 0x30, 0x38, 0x40 })
    foreach (var a in refs.Keys)
    {
        if (refs.ContainsKey(a - st)) continue;
        int n = 0; var ds = new HashSet<long>(); long c = a; int gap = 0;
        while (gap <= 2) { if (refs.TryGetValue(c, out var v)) { n++; ds.Add(v); gap = 0; } else gap++; c += st; }
        if (ds.Count >= 3) runs.Add((a, st, n, ds.Count));
    }
foreach (var r in runs.OrderByDescending(r => r.distinct).ThenBy(r => r.stride).Take(25))
{
    var names = new List<string>(); long c = r.start;
    for (int i = 0; i < Math.Min(r.n + 4, 14); i++, c += r.stride) names.Add(refs.TryGetValue(c, out var v) ? chr[v] : "-");
    Console.WriteLine($"  cum @{Loc(r.start)} buoc 0x{r.stride:X}: {r.n} muc, {r.distinct} ChrIns khac nhau [{string.Join(",", names)}]");
}
Console.WriteLine($"xong {sw.Elapsed.TotalSeconds:F0}s");

static class N
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MBI { public IntPtr BaseAddress, AllocationBase; public uint AllocationProtect; public ushort PartitionId; public IntPtr RegionSize; public uint State, Protect, Type; }
    [DllImport("kernel32", SetLastError = true)] public static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32", SetLastError = true)] public static extern int VirtualQueryEx(IntPtr h, IntPtr addr, out MBI mbi, uint len);
    [DllImport("kernel32", SetLastError = true)] public static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, int size, out IntPtr read);
}
