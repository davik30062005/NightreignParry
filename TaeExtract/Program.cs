using System.Reflection;
using System.Text.Json;
using Andre.Core;
using Andre.IO.VFS;
using SoulsFormats;

// Trich xuat khung parry (TAE ev0 FlagType=5 "Get-Parried Window") + khung gay sat thuong (ev1 AttackBehavior)
// tu chr/cXXXX.anibnd.dcx cua Nightreign. Chi doc file game, khong ghi.
// Duong dan (doi bang bien moi truong):
//   NIGHTREIGN_GAME = thu muc Game cua Nightreign (mac dinh: duong dan Steam mac dinh)
//   SMITHBOX_DIR    = thu muc Smithbox (chua Libs va Assets) (mac dinh: ../GameTextExtract/Smithbox canh repo)
// Thu muc goc repo = thu muc cha gan nhat co boss_attacks.json hoac dict/ (tinh tu exe, roi tu thu muc hien tai).
string RepoRoot()
{
    foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "boss_attacks.json")) || Directory.Exists(Path.Combine(d.FullName, "dict")))
                return d.FullName;
    return Directory.GetCurrentDirectory();
}
string repoRoot = RepoRoot();
string smithbox = Environment.GetEnvironmentVariable("SMITHBOX_DIR")
    ?? Path.GetFullPath(Path.Combine(repoRoot, "..", "GameTextExtract", "Smithbox"));
string Libs = Path.Combine(smithbox, "Libs");
string Assets = Path.Combine(smithbox, "Assets");
string GameRoot = Environment.GetEnvironmentVariable("NIGHTREIGN_GAME")
    ?? @"C:\Program Files (x86)\Steam\steamapps\common\ELDEN RING NIGHTREIGN\Game";
bool diag = args.Length > 1 && args[0] == "diag";
string outPath = !diag && args.Length > 0 ? args[0] : Path.Combine(repoRoot, "boss_attacks.json");

AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
{
    var p = Path.Combine(Libs, new AssemblyName(e.Name).Name + ".dll");
    return File.Exists(p) ? Assembly.LoadFrom(p) : null;
};
NativeLibraryHelper.Setup(GameRoot);

// Ten nhan vat
var names = new Dictionary<string, string>();
foreach (var c in JsonDocument.Parse(File.ReadAllText(Path.Combine(Assets, @"Aliases\NR\Characters.json"))).RootElement.EnumerateArray())
    names[c.GetProperty("ID").GetString()] = c.GetProperty("Name").GetString();

// Andre.IO doc dictionary dang txt (moi dong 1 path) -> tao tu NR-File-Dictionary.json
var dictDir = Path.Combine(repoRoot, "dict");
Directory.CreateDirectory(dictDir);
var dictTxt = Path.Combine(dictDir, "EldenRingNightreignDictionary.txt");
if (!File.Exists(dictTxt))
{
    var paths = JsonDocument.Parse(File.ReadAllText(Path.Combine(Assets, @"File Dictionaries\NR-File-Dictionary.json")))
        .RootElement.GetProperty("Entries").EnumerateArray().Select(e => e.GetProperty("Path").GetString());
    File.WriteAllLines(dictTxt, paths);
}
using var vfs = ArchiveBinderVirtualFileSystem.FromGameFolder(GameRoot, Game.NR, dictDir);
var files = vfs.GetFileNamesMatching("/chr", @"c\d{4}\.anibnd\.dcx$").OrderBy(x => x).ToList();
Console.WriteLine($"anibnd: {files.Count}");

if (args.Length > 0 && args[0] == "which")
{
    // liet ke anibnd co / khong co TAE, va file trong chrbnd/behbnd co nhac den chr khac
    foreach (var f in files)
    {
        var id = Path.GetFileName(f).Substring(0, 5);
        if (args.Length > 1 && !id.StartsWith(args[1])) continue;
        var bnd = BND4.Read(DCX.Decompress(vfs.ReadFileOrThrow(f)));
        var taes = bnd.Files.Where(b => b.Name.EndsWith(".tae", StringComparison.OrdinalIgnoreCase)).Select(b => Path.GetFileName(b.Name)).ToList();
        string extra = "";
        if (taes.Count == 0)
        {
            foreach (var ext in new[] { ".behbnd.dcx", ".chrbnd.dcx" })
            {
                var g = f.Replace(".anibnd.dcx", ext);
                try
                {
                    var b2 = BND4.Read(DCX.Decompress(vfs.ReadFileOrThrow(g)));
                    var refs = new SortedSet<string>();
                    foreach (var x in b2.Files)
                    {
                        refs.Add(Path.GetFileName(x.Name));
                        var txt = System.Text.Encoding.ASCII.GetString(x.Bytes.ToArray()) + System.Text.Encoding.Unicode.GetString(x.Bytes.ToArray());
                        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(txt, @"c\d{4}")) if (m.Value != id) refs.Add("ref:" + m.Value);
                    }
                    extra += $" | {ext}: {string.Join(" ", refs.Take(25))}";
                }
                catch (Exception e) { extra += $" | {ext}: loi {e.GetType().Name}"; }
            }
        }
        Console.WriteLine($"{id}: tae=[{string.Join(",", taes)}]{extra}");
    }
    return;
}
if (diag)
{
    foreach (var want in args.Skip(1))
    {
        var f = files.FirstOrDefault(x => x.EndsWith(want + ".anibnd.dcx"));
        if (f == null) { Console.WriteLine($"{want}: khong co anibnd"); continue; }
        var bnd = BND4.Read(DCX.Decompress(vfs.ReadFileOrThrow(f)));
        Console.WriteLine($"== {want}: {bnd.Files.Count} file trong anibnd");
        foreach (var bf in bnd.Files) Console.WriteLine($"   {bf.Name} ({bf.Bytes.Length} B)");
        foreach (var bf in bnd.Files.Where(b => b.Name.EndsWith(".tae", StringComparison.OrdinalIgnoreCase)))
        {
            TAE tae; try { tae = TAE.Read(bf.Bytes); } catch (Exception e) { Console.WriteLine($"   loi doc {bf.Name}: {e.Message}"); continue; }
            Console.WriteLine($"  {Path.GetFileName(bf.Name)}: {tae.Animations.Count} anim");
            var a0 = tae.Animations.FirstOrDefault(a => a.ID % 1000000 >= 3000 && a.ID % 1000000 < 3100) ?? tae.Animations.FirstOrDefault();
            if (a0 != null)
            {
                Console.WriteLine($"    vi du anim {a0.ID}: {a0.Events.Count} event; thanh vien: " + string.Join(", ", a0.GetType().GetProperties().Select(p => $"{p.Name}={p.GetValue(a0)}")));
                var hp = a0.GetType().GetProperties().Select(p => p.GetValue(a0)).FirstOrDefault(v => v != null && v.GetType().Name.Contains("Header"));
                if (hp != null) Console.WriteLine("    header: " + hp.GetType().Name + " " + string.Join(", ", hp.GetType().GetProperties().Select(p => $"{p.Name}={p.GetValue(hp)}")));
                foreach (var ev in a0.Events.Take(12)) { var pb = ev.GetParameterBytes(false); Console.WriteLine($"      ev type {ev.Type} {ev.StartTime:F3}-{ev.EndTime:F3} p0={(pb.Length >= 4 ? BitConverter.ToInt32(pb, 0) : -1)}"); }
            }
            var atk = tae.Animations.Where(a => a.ID % 1000000 >= 3000 && a.ID % 1000000 < 3100).ToList();
            Console.WriteLine($"    anim tan cong 3000-3099: {atk.Count}, co event: {atk.Count(a => a.Events.Count > 0)}, co flag parry(type0 p0=5): {atk.Count(a => a.Events.Any(e => e.Type == 0 && e.GetParameterBytes(false) is var b && b.Length >= 4 && BitConverter.ToInt32(b, 0) == 5))}");
        }
    }
    return;
}
var result = new SortedDictionary<string, object>();
int ok = 0, fail = 0;
var parsed = new Dictionary<string, (SortedDictionary<string, object> anims, SortedSet<long> ids)>(); // chr co TAE
var noTae = new List<string>();
foreach (var f in files)
{
    var id = Path.GetFileName(f).Substring(0, 5);
    if (id == "c0000" || id.StartsWith("c00")) continue; // nguoi choi
    try
    {
        var bnd = BND4.Read(DCX.Decompress(vfs.ReadFileOrThrow(f)));
        var anims = new SortedDictionary<string, object>();
        var allIds = new SortedSet<long>();
        foreach (var bf in bnd.Files.Where(b => b.Name.EndsWith(".tae", StringComparison.OrdinalIgnoreCase)))
        {
            TAE tae;
            try { tae = TAE.Read(bf.Bytes); } catch { continue; }
            foreach (var a in tae.Animations)
            {
                allIds.Add(a.ID);
                var parry = new List<double[]>();
                var hits = new List<double[]>();
                foreach (var ev in a.Events)
                {
                    if (ev.Type == 0)
                    {
                        var pb = ev.GetParameterBytes(false);
                        if (pb.Length >= 4 && BitConverter.ToInt32(pb, 0) == 5)
                            parry.Add(new[] { Math.Round(ev.StartTime, 4), Math.Round(ev.EndTime, 4) });
                    }
                    else if (ev.Type == 1)
                        hits.Add(new[] { Math.Round(ev.StartTime, 4), Math.Round(ev.EndTime, 4) });
                }
                if (parry.Count == 0) continue;
                long full = a.ID;
                var key = $"a{full / 1_000_000:D3}_{full % 1_000_000:D6}";
                anims[key] = new { parry = parry.OrderBy(p => p[0]), hits = hits.OrderBy(h => h[0]) };
            }
        }
        if (allIds.Count > 0) parsed[id] = (anims, allIds); else noTae.Add(f);
        if (anims.Count > 0)
            result[id] = new { name = names.GetValueOrDefault(id, "?"), attacks = anims, all_anim_ids = allIds };
        ok++;
    }
    catch (Exception ex) { fail++; Console.WriteLine($"  loi {id}: {ex.GetType().Name}: {ex.Message}"); }
}
// Bien the (anibnd khong co TAE) dung animation cua nhan vat goc: uu tien cXXX0, roi cac chr ma chrbnd nhac den
int variants = 0;
foreach (var f in noTae)
{
    var id = Path.GetFileName(f).Substring(0, 5);
    var cands = new List<string> { id[..4] + "0" };
    try
    {
        var cb = BND4.Read(DCX.Decompress(vfs.ReadFileOrThrow(f.Replace(".anibnd.dcx", ".chrbnd.dcx"))));
        foreach (var x in cb.Files)
        {
            var txt = System.Text.Encoding.ASCII.GetString(x.Bytes.ToArray());
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(txt, @"c\d{4}")) if (m.Value != id) cands.Add(m.Value);
        }
    }
    catch { }
    // theo ten: "Exile Soldier (Large)" -> nhan vat co ten "Exile Soldier"
    var nm = System.Text.RegularExpressions.Regex.Replace(names.GetValueOrDefault(id, ""), @"\s*\(.*\)$", "");
    if (nm.Length > 0) cands.AddRange(names.Where(kv => kv.Key != id && kv.Value == nm).Select(kv => kv.Key).OrderBy(x => x));
    var bas = cands.FirstOrDefault(c => c != id && parsed.ContainsKey(c));
    if (bas == null) { Console.WriteLine($"  {id} ({names.GetValueOrDefault(id, "?")}): khong tim duoc nhan vat goc"); continue; }
    if (parsed[bas].anims.Count == 0) continue;
    result[id] = new { name = names.GetValueOrDefault(id, "?"), base_chr = bas, attacks = parsed[bas].anims, all_anim_ids = parsed[bas].ids };
    variants++;
}
Console.WriteLine($"bien the dung animation nhan vat goc: {variants}");
File.WriteAllText(outPath, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"xong: {ok} ok, {fail} loi, {result.Count} nhan vat co don parry duoc -> {outPath}");

static class NativeLibraryHelper
{
    // oo2core (Oodle) can de giai nen DCX: chep tu thu muc game neu chua co canh exe
    public static void Setup(string gameRoot)
    {
        var dst = Path.Combine(AppContext.BaseDirectory, "oo2core_9_win64.dll");
        var src = Path.Combine(gameRoot, "oo2core_9_win64.dll");
        if (!File.Exists(dst) && File.Exists(src)) File.Copy(src, dst);
    }
}
