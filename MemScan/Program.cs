using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

// Quet bo nho nightreign.exe (CHI DOC) de tim dia chi chua anim ID cua boss + float thoi gian anim.
// Cach dung: MemScan <cXXXX> [giay_quet=90]
// Trong luc quet: danh boss do, de no ra nhieu don khac nhau.
string chr = args.Length > 0 ? args[0] : "c2130";
int seconds = args.Length > 1 ? int.Parse(args[1]) : 90;
// boss_attacks.json: tim o thu muc cha gan nhat (tinh tu exe, roi tu thu muc hien tai)
string FindData()
{
    foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "boss_attacks.json");
            if (File.Exists(p)) return p;
        }
    return "boss_attacks.json";
}
var db = JsonDocument.Parse(File.ReadAllText(FindData())).RootElement;
if (!db.TryGetProperty(chr, out var boss)) { Console.WriteLine($"Khong co {chr} trong boss_attacks.json"); return; }
var all = boss.GetProperty("all_anim_ids").EnumerateArray().Select(x => x.GetInt64()).Where(v => v <= int.MaxValue).Select(v => (int)v).ToHashSet();
var attack = boss.GetProperty("attacks").EnumerateObject().Select(p => int.Parse(p.Name.Substring(1, 3)) * 1000000 + int.Parse(p.Name.Split('_')[1])).ToHashSet();
// bo cac gia tri nho/qua pho bien de giam nhieu
var valid = all.Where(v => v >= 1000).ToHashSet();
Console.WriteLine($"{chr} {boss.GetProperty("name").GetString()}: {valid.Count} anim ID, {attack.Count} don parry duoc");

var proc = Process.GetProcessesByName("nightreign").OrderByDescending(p => p.PrivateMemorySize64).FirstOrDefault();
if (proc == null) { Console.WriteLine("Chua thay nightreign.exe dang chay."); return; }
var h = Native.OpenProcess(0x0010 | 0x0400, false, proc.Id); // VM_READ | QUERY_INFORMATION
if (h == IntPtr.Zero) { Console.WriteLine($"OpenProcess loi {Marshal.GetLastWin32Error()} (game dang bat EAC hoac can quyen admin)"); return; }
Console.WriteLine($"Da gan vao PID {proc.Id}");

// ---- Pha 1: chup nhieu lan trong 40s; giu dia chi dang chua MA DON TAN CONG (boss dang ra don) ----
bool Ok(int v) => all.Contains(v) || (v >= -1 && v < 1000); // cho phep dung yen/di lai/khong co anim
var regions = new List<(long b, long s)>();
long addr = 0;
while (Native.VirtualQueryEx(h, (IntPtr)addr, out var mbi, (uint)Marshal.SizeOf<Native.MBI>()) != 0)
{
    long b = (long)mbi.BaseAddress, s = (long)mbi.RegionSize;
    if (mbi.State == 0x1000 && (mbi.Protect & 0x04) != 0 && (mbi.Protect & 0x100) == 0 && mbi.Type == 0x20000) regions.Add((b, s)); // MEM_COMMIT, PAGE_READWRITE, !GUARD, MEM_PRIVATE
    addr = b + s;
    if (addr >= 0x7FFFFFFF0000) break;
}
Console.WriteLine($"Vung nho RW: {regions.Count}, {regions.Sum(r => r.s) / 1048576} MB");
var seen = new Dictionary<long, HashSet<int>>();
var changes = new Dictionary<long, int>();
var last = new Dictionary<long, int>();
var buf = new byte[1 << 24];
var sw = Stopwatch.StartNew();
int snap = 0;
while (sw.Elapsed.TotalSeconds < 40)
{
    snap++; int added = 0;
    foreach (var (b, s) in regions)
        for (long off = 0; off < s; off += buf.Length)
        {
            int len = (int)Math.Min(buf.Length, s - off);
            if (!Native.ReadProcessMemory(h, (IntPtr)(b + off), buf, len, out var rd)) continue;
            for (int i = 0; i + 4 <= (int)rd; i += 4)
            {
                int v = BitConverter.ToInt32(buf, i);
                if (!attack.Contains(v)) continue;
                long a = b + off + i;
                if (!seen.TryGetValue(a, out var hs)) { seen[a] = hs = new HashSet<int>(); changes[a] = 0; added++; }
                if (last.TryGetValue(a, out var pv) && pv != v) changes[a]++;
                last[a] = v; hs.Add(v);
            }
        }
    Console.WriteLine($"[{sw.Elapsed.TotalSeconds:F0}s] chup #{snap}: +{added}, tong {seen.Count}; tot nhat {(seen.Count > 0 ? seen.Max(x => x.Value.Count) : 0)} don");
    Thread.Sleep(2000);
}

// ---- Pha 2: theo doi lien tuc; chi loai dia chi khi gia tri la rac (ngoai tap anim) ----
void Report(string title)
{
    var tp = seen.Where(x => x.Value.Count >= 2).OrderByDescending(x => x.Value.Count).ThenByDescending(x => changes[x.Key]).Take(15).ToList();
    Console.WriteLine($"\n== {title} ({tp.Count}) ==");
    foreach (var t in tp) Console.WriteLine($"0x{t.Key:X}  don={t.Value.Count} doi={changes[t.Key]}  [{string.Join(",", t.Value.OrderBy(v => v))}]");
}
int round = 0;
var page = new byte[4096];
while (sw.Elapsed.TotalSeconds < seconds && seen.Count > 0)
{
    round++;
    var dead = new List<long>();
    foreach (var g in seen.Keys.GroupBy(a => a & ~0xFFFL))
    {
        if (!Native.ReadProcessMemory(h, (IntPtr)g.Key, page, 4096, out _)) { dead.AddRange(g); continue; }
        foreach (var a in g)
        {
            int v = BitConverter.ToInt32(page, (int)(a - g.Key));
            if (!Ok(v)) { dead.Add(a); continue; }
            if (attack.Contains(v)) seen[a].Add(v);
            if (last.TryGetValue(a, out var pv) && pv != v) changes[a]++;
            last[a] = v;
        }
    }
    foreach (var a in dead) { seen.Remove(a); changes.Remove(a); last.Remove(a); }
    if (round % 20 == 0) { Console.WriteLine($"[{sw.Elapsed.TotalSeconds:F0}s] con {seen.Count} ung vien; tot nhat: {(seen.Count > 0 ? seen.Max(x => x.Value.Count) : 0)} don"); }
    if (round % 100 == 0) Report("TAM THOI");
    Thread.Sleep(seen.Count > 20000 ? 100 : 15);
}
var top = seen.Where(x => x.Value.Count >= 2).OrderByDescending(x => x.Value.Count).ThenByDescending(x => changes[x.Key]).Take(15).ToList();
Console.WriteLine($"\n== KET QUA anim ID ({top.Count}) ==");
foreach (var t in top) Console.WriteLine($"0x{t.Key:X}  don={t.Value.Count} doi={changes[t.Key]}  [{string.Join(",", t.Value.OrderBy(v => v))}]");

// ---- Pha 3: quanh moi ung vien tot, tim float tang theo thoi gian thuc va reset khi doi anim ----
Console.WriteLine("\n== Tim float thoi gian anim (20s, tiep tuc danh boss) ==");
var best = top.Take(5).Select(t => t.Key).ToList();
const int W = 0x400;
var fscore = new Dictionary<(long, int), (int inc, int reset, int bad)>();
var prevF = new Dictionary<(long, int), float>();
var prevId = new Dictionary<long, int>();
var tPrev = sw.Elapsed.TotalSeconds;
var end = sw.Elapsed.TotalSeconds + 20;
var win = new byte[2 * W];
while (sw.Elapsed.TotalSeconds < end)
{
    var now = sw.Elapsed.TotalSeconds; var dt = now - tPrev; tPrev = now;
    foreach (var a in best)
    {
        if (!Native.ReadProcessMemory(h, (IntPtr)(a - W), win, win.Length, out _)) continue;
        int id = BitConverter.ToInt32(win, W);
        bool animChanged = prevId.TryGetValue(a, out var pid) && pid != id; prevId[a] = id;
        for (int o = 0; o < win.Length; o += 4)
        {
            float f = BitConverter.ToSingle(win, o); var k = (a, o - W);
            if (prevF.TryGetValue(k, out var pf))
            {
                fscore.TryGetValue(k, out var sc);
                float d = f - pf;
                if (d > 0 && Math.Abs(d - dt) < Math.Max(0.02, dt * 0.5)) sc.inc++;
                else if (animChanged && f < pf && f < 0.2f) sc.reset++;
                else if (d != 0 || float.IsNaN(f)) sc.bad++;
                fscore[k] = sc;
            }
            prevF[k] = f;
        }
    }
    Thread.Sleep(16);
}
foreach (var x in fscore.Where(x => x.Value.inc > 50 && x.Value.reset >= 2).OrderByDescending(x => x.Value.reset * 10 + x.Value.inc - x.Value.bad * 3).Take(10))
    Console.WriteLine($"anim@0x{x.Key.Item1:X} offset {(x.Key.Item2 < 0 ? "-" : "+")}0x{Math.Abs(x.Key.Item2):X}: tang={x.Value.inc} reset={x.Value.reset} sai={x.Value.bad}");
Console.WriteLine("XONG");

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MBI { public IntPtr BaseAddress, AllocationBase; public uint AllocationProtect; public ushort PartitionId; public IntPtr RegionSize; public uint State, Protect, Type; }
    [DllImport("kernel32", SetLastError = true)] public static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32", SetLastError = true)] public static extern int VirtualQueryEx(IntPtr h, IntPtr addr, out MBI mbi, uint len);
    [DllImport("kernel32", SetLastError = true)] public static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, int size, out IntPtr read);
}
