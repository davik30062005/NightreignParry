using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// AutoParry cho Elden Ring Nightreign — CHI DUNG OFFLINE (EAC tat). Chi DOC bo nho game; gui phim parry bang SendInput.
// Phim: F10 bat/tat | F5 doi ho so khien | F6/F7 lech -/+5ms (luu theo ho so) | F9 quet lai ngay | --dry = chi ghi log, khong bam
// Moi loi (ke ca crash) deu duoc in ra, ghi vao autoparry.log va cho bam phim -> cua so khong tu tat ma khong ro ly do.
AppDomain.CurrentDomain.UnhandledException += (_, e) => Fail($"Loi khong mong muon: {e.ExceptionObject}");
bool dry = args.Contains("--dry");
var cfgPath = Path.Combine(AppContext.BaseDirectory, "config.json");
if (!File.Exists(cfgPath)) Fail($"Khong tim thay {cfgPath}\nHay giai nen CA thu muc Release (AutoParry.exe, config.json, boss_attacks.json phai nam cung mot cho).");
JsonObject cfg;
try { cfg = JsonNode.Parse(File.ReadAllText(cfgPath))!.AsObject(); }
catch (Exception ex) { Fail($"config.json bi loi: {ex.Message}"); return; }
int scancode = (int)cfg["parry_scancode"]!, holdMs = (int)cfg["hold_ms"]!, rescanS = (int)cfg["rescan_seconds"]!;
var profiles = cfg["profiles"]!.AsArray();
int prof = (int)cfg["active_profile"]!;
int LeadMs() => (int)profiles[prof]!["lead_ms"]!;
long vtOff = Convert.ToInt64((string)cfg["vtable_offset"]!, 16);
int offAnim = (int)cfg["off_anim"]!, offOwner = (int)cfg["off_owner"]!, offName = (int)cfg["off_name"]!;
var onlyChr = cfg["only_chr"]!.AsArray().Select(x => (string)x).ToHashSet();
void SaveCfg() { cfg["active_profile"] = prof; File.WriteAllText(cfgPath, cfg.ToJsonString(new JsonSerializerOptions { WriteIndented = true })); }

// ---- Bang TAE: chr -> animId -> cac khung parry (giay) ----
var table = new Dictionary<string, (string name, Dictionary<int, double[]> win)>();
var dataFile = (string)cfg["data_file"]!;
if (!Path.IsPathRooted(dataFile)) dataFile = Path.Combine(AppContext.BaseDirectory, dataFile);
if (!File.Exists(dataFile)) Fail($"Khong tim thay {dataFile}\nKiem tra \"data_file\" trong {cfgPath} (ban phat hanh dung \"boss_attacks.json\").");
Console.Title = "AutoParry Nightreign - F10 bat/tat | F5 khien | F6/F7 lech chung | Shift+F6/F7 lech rieng | F9 quet lai";
foreach (var c in JsonDocument.Parse(File.ReadAllText(dataFile)).RootElement.EnumerateObject())
{
    var w = new Dictionary<int, double[]>();
    foreach (var a in c.Value.GetProperty("attacks").EnumerateObject())
    {
        int id = int.Parse(a.Name.Substring(1, 3)) * 1_000_000 + int.Parse(a.Name.Split('_')[1]);
        w[id] = a.Value.GetProperty("parry").EnumerateArray().Select(p => p[0].GetDouble()).ToArray();
    }
    table[c.Name] = (c.Value.GetProperty("name").GetString(), w);
}
var logPath = Path.Combine(AppContext.BaseDirectory, "autoparry.log");
var logQ = new BlockingCollection<string>();
new Thread(() => { using var lw = new StreamWriter(logPath, true) { AutoFlush = true }; foreach (var l in logQ.GetConsumingEnumerable()) { lw.WriteLine(l); Console.WriteLine(l); } }) { IsBackground = true }.Start();
void Log(string s) => logQ.Add($"{DateTime.Now:HH:mm:ss.fff} {s}");
Log($"AutoParry {(dry ? "[DRY - khong bam phim]" : "")} | {table.Count} nhan vat | ho so: {profiles[prof]!["name"]} lech {LeadMs()}ms");

// ---- Gan vao game ----
Process proc = null;
while ((proc = Process.GetProcessesByName("nightreign").OrderByDescending(p => p.PrivateMemorySize64).FirstOrDefault()) == null)
{ Console.WriteLine("Cho nightreign.exe..."); Thread.Sleep(3000); }
var h = W.OpenProcess(0x0010 | 0x0400, false, proc.Id);
if (h == IntPtr.Zero)
{
    int err = Marshal.GetLastWin32Error();
    Fail($"Khong mo duoc nightreign.exe (OpenProcess loi {err}).\n" + (err == 5
        ? "Bi tu choi truy cap: game dang bat Easy Anti-Cheat (phai choi OFFLINE), hoac game chay bang quyen Administrator\n-> chuot phai AutoParry.bat > Run as administrator."
        : "Hay tat EAC va chay lai tool bang quyen Administrator."));
}
long exeBase;
try { exeBase = proc.MainModule!.BaseAddress.ToInt64(); }
catch (Exception ex) { Fail($"Khong doc duoc module cua game ({ex.Message}).\nGame dang bat EAC hoac can chay tool bang quyen Administrator."); return; }
long VT = exeBase + vtOff;
Log($"Gan PID {proc.Id}, exe 0x{exeBase:X}");

// ---- Quet heap tim obj (luong nen) ----
// 2 tang: QUET DAY DU (moi rescan_seconds / F9, da luong) ghi lai cac "cum nong" 16MB co chua obj cung vtable;
// QUET NHANH (moi fast_scan_ms) chi doc lai cac cum nong do -> quai/boss moi sinh ra duoc nhan dien trong ~0.5s
// thay vi phai doi quet day du (~30s + 60s).
int fastMs = (int?)cfg["fast_scan_ms"] ?? 400;
int scanThreads = Math.Clamp((int?)cfg["scan_threads"] ?? 4, 1, 16);
const int Chunk = 1 << 24;
var objs = new ConcurrentDictionary<long, string>(); // obj -> chr
var rescanNow = new ManualResetEventSlim(false); // danh sach tinh se kich quet heap neu no khong dung duoc
bool listOk = false;
var fullScanning = 0;
(long a, int n)[] hot = Array.Empty<(long, int)>(); // cac cum co obj vtable (cap nhat sau moi lan quet day du)
var nameCache = new ConcurrentDictionary<long, (long own, string chr)>(); // obj -> owner + ket qua (null = khong theo doi)
string ReadName(long own)
{
    var b = new byte[10];
    if (!W.Read(h, own + offName, b)) return null;
    var s = System.Text.Encoding.Unicode.GetString(b);
    return Regex.IsMatch(s, @"^c\d{4}$") ? s : null;
}
string Classify(long obj, byte[] ownBuf)
{
    if (!W.Read(h, obj + offOwner, ownBuf)) return null;
    long own = BitConverter.ToInt64(ownBuf);
    if (nameCache.TryGetValue(obj, out var c) && c.own == own) return c.chr;
    var chr = ReadName(own);
    if (chr != null && (!table.ContainsKey(chr) || (onlyChr.Count > 0 && !onlyChr.Contains(chr)))) chr = null;
    if (chr != null || own != 0) nameCache[obj] = (own, chr); // owner = 0: obj chua khoi tao xong, lan sau doc lai
    return chr;
}
// Doc cac cum song song; tra ve obj tim thay + cac cum co vtable
(Dictionary<long, string> found, List<(long, int)> hotOut) ScanChunks(IReadOnlyList<(long a, int n)> chunks, int threads, ThreadPriority prio)
{
    var found = new ConcurrentDictionary<long, string>(); var hotC = new ConcurrentBag<(long, int)>();
    int idx = -1;
    var ts = Enumerable.Range(0, Math.Min(threads, Math.Max(1, chunks.Count))).Select(_ => new Thread(() =>
    {
        var buf = new byte[Chunk]; var ownBuf = new byte[8];
        int k;
        while ((k = Interlocked.Increment(ref idx)) < chunks.Count)
        {
            var (a, n) = chunks[k];
            if (!W.ReadProcessMemory(h, (IntPtr)a, buf, n, out var rd)) continue;
            var span = MemoryMarshal.Cast<byte, long>(buf.AsSpan(0, (int)rd & ~7));
            int i = span.IndexOf(VT);
            if (i >= 0) hotC.Add((a, n));
            while (i >= 0)
            {
                long obj = a + i * 8L;
                var chr = Classify(obj, ownBuf);
                if (chr != null) found[obj] = chr;
                int nx = span.Slice(i + 1).IndexOf(VT); i = nx < 0 ? -1 : i + 1 + nx;
            }
        }
    }) { IsBackground = true, Priority = prio }).ToList();
    ts.ForEach(t => t.Start()); ts.ForEach(t => t.Join());
    return (new Dictionary<long, string>(found), hotC.ToList());
}
List<(long, int)> AllChunks()
{
    var list = new List<(long, int)>(); long addr = 0;
    while (W.VirtualQueryEx(h, (IntPtr)addr, out var m, (uint)Marshal.SizeOf<W.MBI>()) != 0)
    {
        long b = (long)m.BaseAddress, s = (long)m.RegionSize;
        if (m.State == 0x1000 && (m.Protect & 0x04) != 0 && (m.Protect & 0x100) == 0 && m.Type == 0x20000)
            for (long off = 0; off < s; off += Chunk) list.Add((b + off, (int)Math.Min(Chunk, s - off)));
        addr = b + s; if (addr >= 0x7FFFFFFF0000) break;
    }
    return list;
}
string Names(IEnumerable<string> c) => string.Join(",", c.Distinct().Take(12).Select(x => table.TryGetValue(x, out var t) ? $"{x} {t.name}" : x));
// Quet day du
new Thread(() =>
{
    while (true)
    {
        rescanNow.Wait(TimeSpan.FromSeconds(rescanS)); rescanNow.Reset();
        if (proc.HasExited) return;
        if (Volatile.Read(ref listOk)) continue; // danh sach tinh dang chay -> khong can quet heap
        var sw = Stopwatch.StartNew();
        var before = objs.Keys.ToHashSet();
        Interlocked.Exchange(ref fullScanning, 1);
        var chunks = AllChunks();
        var (found, hotOut) = ScanChunks(chunks, scanThreads, ThreadPriority.BelowNormal);
        Interlocked.Exchange(ref fullScanning, 0);
        foreach (var k in before.Where(k => !found.ContainsKey(k))) { objs.TryRemove(k, out _); nameCache.TryRemove(k, out _); }
        foreach (var kv in found) objs[kv.Key] = kv.Value;
        Volatile.Write(ref hot, hotOut.OrderBy(x => x.Item1).ToArray());
        long hotMb = hotOut.Sum(x => (long)x.Item2) >> 20, allMb = chunks.Sum(x => (long)x.Item2) >> 20;
        Log($"Quet day du {sw.Elapsed.TotalSeconds:F1}s ({scanThreads} luong, {allMb} MB): theo doi {found.Count} ke dich ({Names(found.Values)}) | cum nong {hotOut.Count} = {hotMb} MB");
    }
}) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
// Quet nhanh cac cum nong -> bat quai/boss moi sinh
new Thread(() =>
{
    while (!proc.HasExited)
    {
        Thread.Sleep(fastMs);
        var hs = Volatile.Read(ref hot);
        if (hs.Length == 0 || Volatile.Read(ref fullScanning) == 1 || Volatile.Read(ref listOk)) continue;
        var sw = Stopwatch.StartNew();
        var (found, _) = ScanChunks(hs, 2, ThreadPriority.Normal);
        var added = found.Where(kv => objs.TryAdd(kv.Key, kv.Value)).Select(kv => kv.Value).ToList();
        if (added.Count > 0) Log($"Quet nhanh {sw.Elapsed.TotalMilliseconds:F0}ms: +{added.Count} ke dich moi ({Names(added)})");
    }
}) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();

// ---- DANH SACH NHAN VAT TINH (nhanh nhat): [exe+chr_list_static] + chr_list_off = {begin,end} mang ChrIns*
// ChrIns -> [+chr_modules_off] -> [+modules_anim_off] = module -> [+module_obj_off] = obj anim (cung obj quet heap tim ra).
// Doc ca danh sach ~0.1ms -> quai/boss moi duoc nhan dien trong vai ms. Neu chuoi hong (ban va game) -> tu quay ve quet heap.
long Hex(string k, long d) => cfg[k] is JsonNode n ? Convert.ToInt64((string)n, 16) : d;
long listStatic = Hex("chr_list_static", 0x3C0F0A8), listOff = Hex("chr_list_off", 0x17B98);
long chrModOff = Hex("chr_modules_off", 0x1B8), modAnimOff = Hex("modules_anim_off", 0x18), modObjOff = Hex("module_obj_off", 0x18);
int listPollMs = Math.Max(1, (int?)cfg["list_poll_ms"] ?? 5);
bool useList = (bool?)cfg["use_chr_list"] ?? true;
new Thread(() =>
{
    var known = new Dictionary<long, long>(); // ChrIns -> obj (0 = khong theo doi)
    var retry = new Dictionary<long, int>();  // ChrIns chua doc duoc chuoi/ten -> so lan thu
    var miss = new Dictionary<long, int>();   // ChrIns vua vang mat khoi danh sach -> so lan lien tiep
    var q8 = new byte[8]; var lb = new byte[8 * 4096];
    long Q(long a) => a > 0x10000 && W.Read(h, a, q8) ? BitConverter.ToInt64(q8) : 0;
    var lastOk = Stopwatch.StartNew(); var nowSw = Stopwatch.StartNew(); double sinceLast = 0; bool first = true; int polls = 0, resolvedTotal = 0;
    if (!useList) { Log("use_chr_list = false -> dung quet heap"); rescanNow.Set(); return; }
    while (!proc.HasExited)
    {
        sinceLast = nowSw.Elapsed.TotalMilliseconds; nowSw.Restart();
        bool ok = false; int n = -1;
        long wc = Q(exeBase + listStatic);
        long beg = Q(wc + listOff), end = Q(wc + listOff + 8);
        if (wc != 0 && end >= beg && (end - beg) / 8 <= 65536 && (beg != 0 || end == 0))
        {
            n = (int)((end - beg) / 8);
            if (lb.Length < n * 8) lb = new byte[n * 16];
            if (n == 0 || (W.ReadProcessMemory(h, (IntPtr)beg, lb, n * 8, out var rd) && (long)rd == n * 8L))
            {
                ok = true;
                // game dang cap phat lai danh sach giua chung -> bo qua lan doc nay
                if (Q(wc + listOff) != beg || Q(wc + listOff + 8) != end) { Thread.Sleep(1); continue; }
                var cur = new HashSet<long>(); var added = new List<string>();
                foreach (long c in MemoryMarshal.Cast<byte, long>(lb.AsSpan(0, n * 8)))
                {
                    if (c == 0 || !cur.Add(c) || known.ContainsKey(c)) continue;
                    long obj = Q(Q(Q(c + chrModOff) + modAnimOff) + modObjOff);
                    string chr = obj != 0 && Q(obj) == VT && Q(obj + offOwner) == c ? ReadName(c) : null;
                    if (chr == null) // vua sinh ra, chua khoi tao xong -> thu lai ~1s
                    {
                        int t = retry.GetValueOrDefault(c) + 1;
                        if (t * listPollMs < 1000) retry[c] = t; else { retry.Remove(c); known[c] = 0; }
                        continue;
                    }
                    retry.Remove(c); resolvedTotal++;
                    bool want = table.ContainsKey(chr) && (onlyChr.Count == 0 || onlyChr.Contains(chr));
                    known[c] = want ? obj : 0;
                    if (want) { objs[obj] = chr; added.Add(chr); }
                }
                // chi bo nhan vat khi vang mat lien tuc >= ~50ms (tranh doc trung luc game dang sua mang)
                foreach (var c in known.Keys.Where(k => !cur.Contains(k)).ToList())
                {
                    int m = miss.GetValueOrDefault(c) + 1;
                    if (m * listPollMs < 50) { miss[c] = m; continue; }
                    miss.Remove(c); if (known[c] != 0) objs.TryRemove(known[c], out _); known.Remove(c);
                }
                foreach (var c in miss.Keys.Where(cur.Contains).ToList()) miss.Remove(c);
                foreach (var c in retry.Keys.Where(k => !cur.Contains(k)).ToList()) retry.Remove(c);
                // moi ~2s: obj da bi vong chinh go (doi tuong doi dia chi) -> cho giai lai
                if (++polls % Math.Max(1, 2000 / listPollMs) == 0)
                {
                    var lost = known.Where(kv => kv.Value != 0 && !objs.ContainsKey(kv.Value)).Select(kv => kv.Key).ToList();
                    foreach (var c in lost) known.Remove(c);
                    if (lost.Count > 0) Log($"Giai lai {lost.Count} nhan vat bi vong chinh go");
                }
                if (added.Count > 0) Log($"Danh sach{(first ? "" : $" ({sinceLast:F1}ms tu lan doc truoc)")}: +{added.Count} ke dich moi ({Names(added)}) | dang theo doi {objs.Count}");
                // co nhieu nhan vat ma khong giai duoc chuoi nao trong 3s -> offset sai
                if (n > 20 && resolvedTotal == 0 && polls * listPollMs > 3000) ok = false;
            }
        }
        if (ok)
        {
            lastOk.Restart();
            if (!listOk) { Volatile.Write(ref listOk, true); Log($"Dung DANH SACH TINH (exe+0x{listStatic:X}): {n} nhan vat, doc moi {listPollMs}ms — khong can quet heap"); }
        }
        else if (first || (listOk && lastOk.ElapsedMilliseconds > 3000))
        {
            if (listOk || first) Log("Khong doc duoc danh sach tinh (dang o menu/man hinh tai, hoac ban va game doi offset) -> dung quet heap");
            Volatile.Write(ref listOk, false); rescanNow.Set();
        }
        first = false;
        Thread.Sleep(listPollMs);
    }
}) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();

// ---- Vong lap chinh ~1ms ----
W.timeBeginPeriod(1);
System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
Thread.CurrentThread.Priority = ThreadPriority.Highest;
var clock = Stopwatch.StartNew();
var lastAnim = new Dictionary<long, int>();
var pending = new List<(long obj, double at, string desc, string key)>(); // thoi diem bam (giay, theo clock)
// Lech rieng tung don: "cXXXX:anim:nhat" -> ms (cong them vao lech ho so; duong = bam som hon)
var perPath = Path.Combine(AppContext.BaseDirectory, "per_attack_offsets.json");
var perAtk = File.Exists(perPath) ? JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(perPath)) : new Dictionary<string, int>();
void SavePer() => File.WriteAllText(perPath, JsonSerializer.Serialize(new SortedDictionary<string, int>(perAtk), new JsonSerializerOptions { WriteIndented = true }));
string lastKey = null; string lastDesc = null;
void AdjustLast(int d)
{
    if (lastKey == null) { Log("Chua co don nao vua parry de chinh"); return; }
    perAtk[lastKey] = perAtk.GetValueOrDefault(lastKey) + d; SavePer();
    Log($"Chinh RIENG {lastDesc}: {(perAtk[lastKey] >= 0 ? "+" : "")}{perAtk[lastKey]}ms ({(d > 0 ? "som hon" : "muon hon")})"); W.Beep(d > 0 ? 1500u : 700u, 50);
}
bool enabled = true;
// ---- Chi parry khi tay trai cam khien parry duoc ----
// [exe+chr_list_static] -> WorldChr; [+player_off] = PlayerIns; [+gamedata_off] = PlayerGameData;
// +weapons_off: 6 int ID vu khi xen ke Trai1,Phai1,Trai2,Phai2,Trai3,Phai3. ID khien: 30xxxxxx nho, 31xxxxxx vua, 32xxxxxx khien lon.
// left_slot_off (tuy chon): int chi so o tay trai dang cam (0..2). Neu chua co -> chap nhan neu BAT KY o trai nao la khien parry.
bool needShield = (bool?)cfg["require_parry_shield"] ?? true;
long playerOff = Hex("player_off", 0x174E8), gdOff = Hex("gamedata_off", 0x5A0), wpnOff = Hex("weapons_off", 0x30C);
long leftSlotOff = cfg["left_slot_off"] is JsonNode lsn && !string.IsNullOrWhiteSpace((string)lsn) ? Convert.ToInt64((string)lsn, 16) : -1;
var parryRanges = (cfg["parry_weapon_ranges"]?.AsArray().Select(x => (string)x) ?? new[] { "30000000-31999999" })
    .Select(s => s.Split('-')).Select(a => (lo: long.Parse(a[0]), hi: long.Parse(a[^1]))).ToList();
var noParry = (cfg["no_parry_weapons"]?.AsArray().Select(x => (long)x) ?? Enumerable.Empty<long>()).ToHashSet(); // ID goc (bo hau to thuoc tinh)
// left_slot_fixed: chi xet 1 o trai co dinh (1 = o dau tien, 2, 3); 0 = bat ky o trai nao
int leftSlotFixed = ((int?)cfg["left_slot_fixed"] ?? 1) - 1;
var wb = new byte[24]; var q8m = new byte[8]; int[] lastLeft = null;
long QM(long a) => a > 0x10000 && W.Read(h, a, q8m) ? BitConverter.ToInt64(q8m) : 0;
bool IsParryShield(int id) => id > 0 && parryRanges.Any(r => id >= r.lo && id <= r.hi) && !noParry.Contains(id - id % 10000) && !noParry.Contains(id);
bool HoldingParryShield(out string why)
{
    long g = QM(QM(QM(exeBase + listStatic) + playerOff) + gdOff);
    if (g == 0 || !W.Read(h, g + wpnOff, wb)) { why = "khong doc duoc trang bi"; return false; }
    var left = new[] { BitConverter.ToInt32(wb, 0), BitConverter.ToInt32(wb, 8), BitConverter.ToInt32(wb, 16) };
    if (lastLeft == null || !left.SequenceEqual(lastLeft)) { lastLeft = left; Log($"Tay trai: {string.Join(" / ", left.Select(x => $"{x}{(IsParryShield(x) ? " [khien parry]" : "")}"))}"); }
    if (leftSlotOff >= 0)
    {
        var ib = new byte[4];
        int idx = W.Read(h, g + leftSlotOff, ib) ? BitConverter.ToInt32(ib) : -1;
        if (idx is < 0 or > 2) { why = $"chi so o tay trai la {idx}"; return false; }
        why = $"tay trai cam {left[idx]}, khong phai khien parry";
        return IsParryShield(left[idx]);
    }
    if (leftSlotFixed is >= 0 and <= 2)
    {
        why = $"o trai {leftSlotFixed + 1} la {left[leftSlotFixed]}, khong phai khien parry";
        return IsParryShield(left[leftSlotFixed]);
    }
    why = $"tay trai khong co khien parry ({string.Join("/", left)})";
    return left.Any(IsParryShield);
}
if (needShield) Log(HoldingParryShield(out var w0) ? "Che do: chi parry khi cam khien parry - DANG cam khien" : $"Che do: chi parry khi cam khien parry - hien {w0}");
// ---- Chi parry MUC TIEU DANG LOCK-ON ----
// PlayerIns + lock_target_off = handle (8 byte) cua nhan vat dang bi lock; khong lock -> khong trung handle nao.
// ChrIns + chr_handle_off = handle cua chinh no. obj anim -> [obj+off_owner] = ChrIns.
bool lockOnly = (bool?)cfg["lock_on_only"] ?? true;
long lockOff = Hex("lock_target_off", 0x768), chrHandleOff = Hex("chr_handle_off", 0x8);
long LockHandle() { long p = QM(QM(exeBase + listStatic) + playerOff); return p == 0 ? 0 : QM(p + lockOff); }
long ObjHandle(long obj) { long c = QM(obj + offOwner); return c == 0 ? 0 : QM(c + chrHandleOff); }
bool IsLockTarget(long obj) { long lk = LockHandle(); return lk != 0 && lk != -1 && ObjHandle(obj) == lk; }
long lastLock = 0; double lockPollAt = 0;
void PollLock(double now) // ghi log khi doi muc tieu lock (moi ~50ms) de de kiem tra
{
    if (now < lockPollAt) return; lockPollAt = now + 0.05;
    long lk = LockHandle(); if (lk == lastLock) return; lastLock = lk;
    string who = null;
    foreach (var kv in objs) if (ObjHandle(kv.Key) == lk) { who = $"{kv.Value} {table[kv.Value].name}"; break; }
    if (who != null) Log($"Lock-on: {who}");
    else if (((lk >> 56) & 0xFF) is 0 or 0xFF) Log("Lock-on: khong");
    else Log($"Lock-on: 0x{lk:X} (khong co trong bang don parry)");
}
Log(lockOnly ? "Che do: CHI parry muc tieu dang lock-on" : "Che do: parry moi ke dich (lock_on_only = false)");
// ---- Chi parry khi DUNG GAN ke dich ----
// ChrIns -> [+chr_modules_off] -> [+modules_phys_off] = module vat ly; +phys_pos_off = toa do x,y,z (float, met).
// max_parry_distance: khoang cach toi da (met, tinh tu tam nguoi choi den tam ke dich); 0 = khong gioi han.
double maxDist = (double?)cfg["max_parry_distance"] ?? 6.0;
long modPhysOff = Hex("modules_phys_off", 0x68), physPosOff = Hex("phys_pos_off", 0x70);
var pb = new byte[12];
bool Pos(long chr, out float x, out float y, out float z)
{
    x = y = z = 0; long ph = chr == 0 ? 0 : QM(QM(chr + chrModOff) + modPhysOff);
    if (ph == 0 || !W.Read(h, ph + physPosOff, pb)) return false;
    x = BitConverter.ToSingle(pb, 0); y = BitConverter.ToSingle(pb, 4); z = BitConverter.ToSingle(pb, 8);
    return float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z);
}
double Dist(long obj) // khoang cach nguoi choi <-> chu cua obj; -1 = khong doc duoc
{
    if (!Pos(QM(QM(exeBase + listStatic) + playerOff), out var px, out var py, out var pz) || !Pos(QM(obj + offOwner), out var x, out var y, out var z)) return -1;
    return Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py) + (z - pz) * (z - pz));
}
Log(maxDist > 0 ? $"Che do: chi parry khi ke dich cach <= {maxDist:0.#}m (max_parry_distance)" : "Che do: khong gioi han khoang cach");
var keyPrev = new Dictionary<int, bool>();
bool Pressed(int vk) { bool d = (W.GetAsyncKeyState(vk) & 0x8000) != 0; keyPrev.TryGetValue(vk, out var p); keyPrev[vk] = d; return d && !p; }
var rb = new byte[24];
double releaseAt = -1;
Console.WriteLine("F10 bat/tat | F5 doi khien | F6/F7 lech chung -/+5ms | Shift+F6/F7 chinh RIENG don vua parry -/+10ms | F9 quet lai");
while (!proc.HasExited)
{
    double now = clock.Elapsed.TotalSeconds;
    // phim tat
    if (Pressed(0x79)) { enabled = !enabled; pending.Clear(); Log(enabled ? "BAT" : "TAT"); W.Beep(enabled ? 1200u : 500u, 80); }
    if (Pressed(0x74)) { prof = (prof + 1) % profiles.Count; SaveCfg(); Log($"Ho so: {profiles[prof]!["name"]} lech {LeadMs()}ms"); W.Beep(900, 60); }
    bool shift = (W.GetAsyncKeyState(0x10) & 0x8000) != 0;
    if (Pressed(0x75)) { if (shift) AdjustLast(-10); else { profiles[prof]!["lead_ms"] = LeadMs() - 5; SaveCfg(); Log($"Lech chung {LeadMs()}ms (giam = bam muon hon)"); } }
    if (Pressed(0x76)) { if (shift) AdjustLast(+10); else { profiles[prof]!["lead_ms"] = LeadMs() + 5; SaveCfg(); Log($"Lech chung {LeadMs()}ms (tang = bam som hon)"); } }
    if (Pressed(0x78)) { rescanNow.Set(); Log("Quet lai..."); }
    if (lockOnly) PollLock(now);

    // doc anim cua cac obj
    foreach (var kv in objs)
    {
        if (!W.Read(h, kv.Key, rb) || BitConverter.ToInt64(rb, 0) != VT) { objs.TryRemove(kv.Key, out _); lastAnim.Remove(kv.Key); continue; }
        int anim = BitConverter.ToInt32(rb, offAnim);
        bool had = lastAnim.TryGetValue(kv.Key, out var pa);
        if (had && pa == anim) continue;
        lastAnim[kv.Key] = anim;
        pending.RemoveAll(p => p.obj == kv.Key); // boss doi don / bi ngat -> huy lich cu
        if (!enabled || !had) continue; // lan dau thay obj: khong biet don da chay bao lau -> bo qua
        var (name, win) = table[kv.Value];
        if (!win.TryGetValue(anim, out var starts)) continue;
        for (int n = 0; n < starts.Length; n++)
        {
            var st = starts[n]; var key = $"{kv.Value}:{anim}:{n}";
            int extra = perAtk.GetValueOrDefault(key);
            double at = now + st - (LeadMs() + extra) / 1000.0;
            pending.Add((kv.Key, at, $"{kv.Value} {name} don {anim} nhat {n + 1} khung {st:F3}s{(extra != 0 ? $" (rieng {extra:+0;-0}ms)" : "")}", key));
        }
        if (!lockOnly || IsLockTarget(kv.Key)) Log($"{kv.Value} ra don {anim}: parry tai {string.Join(", ", starts.Select(s => $"{s:F3}s"))}");
    }
    // den gio bam
    for (int i = pending.Count - 1; i >= 0; i--)
    {
        if (pending[i].at > now) continue;
        var p = pending[i]; pending.RemoveAt(i);
        if (lockOnly && !IsLockTarget(p.obj)) continue; // khong phai muc tieu dang lock-on (xet luc bam: doi lock giua don van dung)
        double dist = Dist(p.obj);
        if (maxDist > 0 && dist > maxDist) { Log($"  khong bam (xa {dist:F1}m > {maxDist:0.#}m): {p.desc}"); continue; }
        lastKey = p.key; lastDesc = p.desc;
        if (now - p.at > 0.05) { Log($"  bo qua (tre {((now - p.at) * 1000):F0}ms): {p.desc}"); continue; }
        if (needShield && !HoldingParryShield(out var why)) { Log($"  khong bam ({why}): {p.desc}"); continue; }
        if (!dry && W.IsGameForeground(proc.Id) && releaseAt < 0) { W.Key(scancode, true); releaseAt = now + holdMs / 1000.0; }
        Log($"  PARRY{(dry ? " (dry)" : "")}: {p.desc}{(dist >= 0 ? $" | cach {dist:F1}m" : "")}");
    }
    if (releaseAt >= 0 && now >= releaseAt) { W.Key(scancode, false); releaseAt = -1; }
    Thread.Sleep(1);
}
Log("Game da tat.");

// In loi, ghi vao autoparry.log, cho bam phim roi thoat (khong de cua so tu tat ma khong thay loi).
[System.Diagnostics.CodeAnalysis.DoesNotReturn]
static void Fail(string msg)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("\n[LOI] " + msg);
    Console.ResetColor();
    try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "autoparry.log"), $"{DateTime.Now:HH:mm:ss.fff} [LOI] {msg}{Environment.NewLine}"); } catch { }
    if (!Console.IsInputRedirected) { Console.WriteLine("\nBam phim bat ky de thoat..."); Console.ReadKey(true); }
    Environment.Exit(1);
}

static class W
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MBI { public IntPtr BaseAddress, AllocationBase; public uint AllocationProtect; public ushort PartitionId; public IntPtr RegionSize; public uint State, Protect, Type; }
    [DllImport("kernel32", SetLastError = true)] public static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32", SetLastError = true)] public static extern int VirtualQueryEx(IntPtr h, IntPtr addr, out MBI mbi, uint len);
    [DllImport("kernel32", SetLastError = true)] public static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, int size, out IntPtr read);
    [DllImport("kernel32")] public static extern bool Beep(uint f, uint ms);
    [DllImport("winmm")] public static extern uint timeBeginPeriod(uint ms);
    [DllImport("user32")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }
    public static bool Read(IntPtr h, long addr, byte[] buf) => ReadProcessMemory(h, (IntPtr)addr, buf, buf.Length, out var r) && (int)r == buf.Length;
    public static bool IsGameForeground(int pid) { GetWindowThreadProcessId(GetForegroundWindow(), out var p); return p == pid; }
    public static void Key(int scan, bool down)
    {
        var inp = new INPUT { type = 1, ki = new KEYBDINPUT { wScan = (ushort)scan, dwFlags = 0x0008u | (down ? 0u : 0x0002u) } }; // SCANCODE | KEYUP
        SendInput(1, new[] { inp }, Marshal.SizeOf<INPUT>());
    }
}
