using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

/// <summary>Язык лаунчера: английский, пока не выбран русский. Выбор лежит в core\lang.txt, его же читает лоадер для журнала.</summary>
static class L
{
    static string _file;
    public static bool Ru { get; private set; }
    public static void Load(string root)
    {
        _file = Path.Combine(root, @"core\lang.txt");
        Ru = File.Exists(_file) && File.ReadAllText(_file).Trim() == "ru";
    }
    public static void Switch()
    {
        File.WriteAllText(_file, Ru ? "en" : "ru");
        Ru = !Ru;
    }
    public static string T(string ru, string en) => Ru ? ru : en;
}

class Mod
{
    public string Id, Folder, Name, Version = "", Author = "", About = "", GameVersion = "", Problem;
    public string[] Requires = new string[0];
    public bool On = true;
    public bool HasCode => Directory.GetFiles(Folder, "*.dll").Length > 0;

    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    static Mod Read(string folder)
    {
        var m = new Mod { Folder = folder, Id = Path.GetFileName(folder) };
        m.Name = m.Id;
        var file = Path.Combine(folder, "mod.json");
        if (!File.Exists(file)) return m;
        try
        {
            var d = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
            string S(string k, string def) => d.TryGetValue(k, out var v) && v is string s ? s : def;
            m.Name = S("name", m.Id); m.Version = S("version", ""); m.Author = S("author", "");
            m.About = S("description", ""); m.GameVersion = S("gameVersion", "");
            if (L.Ru) { m.Name = S("nameRu", m.Name); m.About = S("descriptionRu", m.About); }
            if (d.TryGetValue("requires", out var r) && r is IEnumerable list && !(r is string)) m.Requires = list.Cast<object>().Select(x => "" + x).ToArray();
        }
        catch (Exception e) { m.Problem = L.T("mod.json не читается: ", "mod.json is broken: ") + e.Message; }
        return m;
    }

    public static List<Mod> Load(string root)
    {
        var dir = Path.Combine(root, "mods");
        Directory.CreateDirectory(dir);
        var order = new List<string>();
        var off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var file = Path.Combine(root, "mods.json");
        if (File.Exists(file))
            try
            {
                var d = Json.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(file));
                if (d.TryGetValue("order", out var o)) order.AddRange(o);
                if (d.TryGetValue("disabled", out var x)) off.UnionWith(x);
            }
            catch { }  // испорченный список не мешает работе: он перезапишется при первой же галочке
        int Rank(string id) { var i = order.FindIndex(x => x.Equals(id, StringComparison.OrdinalIgnoreCase)); return i < 0 ? int.MaxValue : i; }
        var mods = Directory.GetDirectories(dir).Select(Read)
            .OrderBy(m => Rank(m.Id)).ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var m in mods) m.On = !off.Contains(m.Id);
        return mods;
    }

    public static void Save(string root, List<Mod> mods) =>
        File.WriteAllText(Path.Combine(root, "mods.json"), Json.Serialize(new Dictionary<string, string[]>
        {
            ["order"] = mods.Select(m => m.Id).ToArray(),
            ["disabled"] = mods.Where(m => !m.On).Select(m => m.Id).ToArray(),
        }), new UTF8Encoding(false));

    /// <summary>Ставит мод из zip или папки. Возвращает имена папок.</summary>
    public static List<string> Install(string root, string path, Func<string, bool> replace)
    {
        var mods = Path.Combine(root, "mods");
        var temp = Path.Combine(root, @"core\install-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (Directory.Exists(path)) Copy(path, Path.Combine(temp, Path.GetFileName(path.TrimEnd('\\'))));
            else if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) Unzip(path, temp);
            else throw new InvalidDataException(L.T("Нужен .zip или папка с модом", "A .zip or a mod folder is needed"));

            // мод может лежать в корне архива, в одной папке или по соседству с другими модами
            var found = new List<string>();
            void Look(string d, int depth)
            {
                if (IsMod(d)) found.Add(d);
                else if (depth < 3) foreach (var s in Directory.GetDirectories(d)) Look(s, depth + 1);
            }
            Look(temp, 0);
            if (found.Count == 0) throw new InvalidDataException(L.T("Внутри нет мода: ни mod.json, ни dll, ни pck, ни папки files", "No mod inside: no mod.json, dll, pck or files folder"));

            var done = new List<string>();
            foreach (var f in found)
            {
                var id = f == temp ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(f);
                id = Regex.Replace(id, @"[^\w\-. ]", "_").Trim(' ', '.');
                if (id == "") id = "mod";
                var to = Path.Combine(mods, id);
                if (Directory.Exists(to)) { if (!replace(id)) continue; Directory.Delete(to, true); }
                Copy(f, to);
                done.Add(id);
            }
            return done;
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    static bool IsMod(string d) => File.Exists(Path.Combine(d, "mod.json")) || Directory.Exists(Path.Combine(d, "files"))
        || Directory.GetFiles(d, "*.dll").Length + Directory.GetFiles(d, "*.pck").Length > 0;

    static void Unzip(string zip, string to)
    {
        var top = Path.GetFullPath(to) + "\\";
        Directory.CreateDirectory(to);
        using (var z = ZipFile.OpenRead(zip))
            foreach (var e in z.Entries)
            {
                var p = Path.GetFullPath(Path.Combine(to, e.FullName));
                if (!p.StartsWith(top, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T("Опасный архив: пути ведут наружу", "Unsafe archive: paths lead outside"));
                if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) { Directory.CreateDirectory(p); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                e.ExtractToFile(p);
            }
    }

    static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) Copy(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
