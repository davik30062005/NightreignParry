using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// Do tim offset TOA DO: tim (module i, offset o) trong ChrIns->modules ma tai do la vec4 (x,y,z,1.0) hop ly voi nguoi choi va nhieu nhan vat khac.
var proc = Process.GetProcessesByName("nightreign").OrderByDescending(p => p.PrivateMemorySize64).First();
var h = OpenProcess(0x0010 | 0x0400, false, proc.Id);
long exe = proc.MainModule.BaseAddress.ToInt64();
byte[] Rd(long a, int n) { var b = new byte[n]; return a > 0x10000 && ReadProcessMemory(h, (IntPtr)a, b, n, out var r) && (int)r == n ? b : null; }
long Q(long a) { var b = Rd(a, 8); return b == null ? 0 : BitConverter.ToInt64(b); }
string Name(long c) { var b = Rd(c + 2480, 10); if (b == null) return null; var s = Encoding.Unicode.GetString(b); return Regex.IsMatch(s, @"^c\d{4}$") ? s : null; }
const int MODS = 0x40, SZ = 0x400;
long wc = Q(exe + 0x3C0F0A8), player = Q(wc + 0x174E8);
long beg = Q(wc + 0x17B98), end = Q(wc + 0x17BA0); int n = (int)((end - beg) / 8);
var chrs = MemoryMarshal.Cast<byte, long>(Rd(beg, n * 8)).ToArray().Where(c => c != 0 && c != player && Name(c) != null).Distinct().ToList();
long lk = Q(player + 0x768); long target = chrs.FirstOrDefault(c => Q(c + 8) == lk);
Console.WriteLine($"player=0x{player:X} chrs={chrs.Count} lock=0x{lk:X} target=0x{target:X} {(target != 0 ? Name(target) : "")}");
// doc cac module cua 1 nhan vat
Dictionary<int, byte[]> Mods(long c)
{
    var d = new Dictionary<int, byte[]>(); var mb = Rd(Q(c + 0x1B8), MODS * 8); if (mb == null) return d;
    for (int i = 0; i < MODS; i++) { long m = BitConverter.ToInt64(mb, i * 8); var b = Rd(m, SZ); if (b != null) d[i] = b; }
    return d;
}
bool Vec(byte[] b, int o, out float x, out float y, out float z)
{
    x = BitConverter.ToSingle(b, o); y = BitConverter.ToSingle(b, o + 4); z = BitConverter.ToSingle(b, o + 8);
    float w = BitConverter.ToSingle(b, o + 12);
    return w == 1f && float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z) && Math.Abs(x) < 1e5 && Math.Abs(y) < 1e5 && Math.Abs(z) < 1e5
        && (Math.Abs(x) > 0.5 ? 1 : 0) + (Math.Abs(y) > 0.5 ? 1 : 0) + (Math.Abs(z) > 0.5 ? 1 : 0) >= 2;
}
var pm = Mods(player);
var sample = chrs.Take(120).Select(c => (c, m: Mods(c))).ToList();
var tm = target != 0 ? Mods(target) : null;
var cands = new List<(int i, int o)>();
foreach (var (i, b) in pm)
    for (int o = 0; o + 16 <= SZ; o += 4)
    {
        if (!Vec(b, o, out var px, out var py, out var pz)) continue;
        var set = new HashSet<(float, float, float)>(); int okc = 0;
        foreach (var s in sample) if (s.m.TryGetValue(i, out var cb) && Vec(cb, o, out var x, out var y, out var z)) { okc++; set.Add((x, y, z)); }
        if (okc < sample.Count * 0.8 || set.Count < okc * 0.5) continue;
        cands.Add((i, o));
        string td = "";
        if (tm != null && tm.TryGetValue(i, out var tb) && Vec(tb, o, out var tx, out var ty, out var tz))
            td = $" | target ({tx:F1},{ty:F1},{tz:F1}) cach {Math.Sqrt((tx - px) * (tx - px) + (ty - py) * (ty - py) + (tz - pz) * (tz - pz)):F2}";
        Console.WriteLine($"[mods+0x{i * 8:X}]+0x{o:X}: player ({px:F2},{py:F2},{pz:F2}) ok {okc}/{sample.Count} khac nhau {set.Count}{td}");
    }
// theo doi 6s: ung vien nao thay doi theo thoi gian
for (int t = 0; t < 6; t++)
{
    Thread.Sleep(1000); var m2 = Mods(player); var tm2 = target != 0 ? Mods(target) : null;
    Console.WriteLine($"-- t+{t + 1}s");
    foreach (var (i, o) in cands.Take(12))
    {
        if (!m2.TryGetValue(i, out var b) || !Vec(b, o, out var px, out var py, out var pz)) continue;
        string td = "";
        if (tm2 != null && tm2.TryGetValue(i, out var tb) && Vec(tb, o, out var tx, out var ty, out var tz))
            td = $" cach target {Math.Sqrt((tx - px) * (tx - px) + (ty - py) * (ty - py) + (tz - pz) * (tz - pz)):F2}";
        Console.WriteLine($"   [mods+0x{i * 8:X}]+0x{o:X}: ({px:F2},{py:F2},{pz:F2}){td}");
    }
}
[DllImport("kernel32")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
[DllImport("kernel32")] static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, int size, out IntPtr read);
