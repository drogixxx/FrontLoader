using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace FrontLoader
{
    public static class Paths
    {
        public static string Root { get; private set; }
        public static string Core => Path.Combine(Root, "core");
        public static string Mods => Path.Combine(Root, "mods");

        internal static void Init(string dataDir) =>
            Root = File.ReadAllText(Path.Combine(dataDir, "FrontLoader.root.txt")).Trim();
    }

    /// <summary>Язык, выбранный в лаунчере: журнал и ошибки пишутся на нём. Надписи в меню игры идут за языком игры, см. Say.</summary>
    internal static class L
    {
        static bool? _ru;
        internal static bool Ru => Paths.Root != null && (_ru ??= Read());
        static bool Read() { try { return File.ReadAllText(Path.Combine(Paths.Core, "lang.txt")).Trim() == "ru"; } catch { return false; } }
        internal static string T(string ru, string en) => Ru ? ru : en;
    }

    /// <summary>Журнал загрузчика: файл log.txt рядом с лаунчером.</summary>
    public sealed class ModLog
    {
        static readonly object Gate = new();
        readonly string _who;
        internal ModLog(string who) => _who = who;

        public void Info(string text) => Write("     ", _who, text);
        public void Warn(string text) => Write(L.T("ВНИМ ", "WARN "), _who, text);
        public void Error(string text, Exception e = null) => Write(L.T("ОШИБ ", "ERR  "), _who, e == null ? text : text + "\n" + e);

        static string File_ => Path.Combine(Paths.Root, "log.txt");
        internal static void Start() => File.WriteAllText(File_, "", new UTF8Encoding(true));

        static void Write(string level, string who, string text)
        {
            lock (Gate)
                try { File.AppendAllText(File_, $"{DateTime.Now:HH:mm:ss} {level}[{who}] {text}\n"); } catch { }
        }

        /// <summary>Останавливает игру: лучше не запуститься, чем запуститься без защиты.</summary>
        internal static void Fatal(string text, Exception e = null)
        {
            if (Paths.Root != null)
            {
                Write(L.T("СТОП ", "STOP "), L.T("загрузчик", "loader"), e == null ? text : text + "\n" + e);
                try { File.WriteAllText(Path.Combine(Paths.Core, "fatal.txt"), text, Encoding.UTF8); } catch { }
            }
            System.Diagnostics.Process.GetCurrentProcess().Kill();     // сразу, без завершающих шагов игры
        }
    }

    public sealed class ModInfo
    {
        /// <summary>Имя папки мода. Оно же служит идентификатором.</summary>
        public string Id { get; internal set; }
        public string Folder { get; internal set; }
        public string Name { get; internal set; }
        public string Version { get; internal set; } = "";
        public string Author { get; internal set; } = "";
        public string[] Requires { get; internal set; } = Array.Empty<string>();
        public List<string> Errors { get; } = new();
        internal GifMod Instance;

        static readonly JsonDocumentOptions Loose = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        internal static ModInfo Read(string folder)
        {
            var m = new ModInfo { Folder = folder, Id = Path.GetFileName(folder) };
            m.Name = m.Id;
            var file = Path.Combine(folder, "mod.json");
            if (!File.Exists(file)) return m;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file), Loose);
                string S(string k, string d) => doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : d;
                m.Name = S("name", m.Id);
                if (L.Ru) m.Name = S("nameRu", m.Name);
                m.Version = S("version", "");
                m.Author = S("author", "");
                if (doc.RootElement.TryGetProperty("requires", out var r) && r.ValueKind == JsonValueKind.Array)
                    m.Requires = r.EnumerateArray().Select(x => x.GetString()).ToArray();
            }
            catch (Exception e) { m.Errors.Add(L.T("mod.json не читается: ", "mod.json is broken: ") + e.Message); }
            return m;
        }

        /// <summary>Включённые моды в том порядке, который выставлен в лаунчере: верхний главнее.</summary>
        internal static List<ModInfo> Enabled()
        {
            var order = new List<string>();
            var off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = Path.Combine(Paths.Root, "mods.json");
            if (File.Exists(list))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(list), Loose);
                if (doc.RootElement.TryGetProperty("order", out var o)) order.AddRange(o.EnumerateArray().Select(x => x.GetString()));
                if (doc.RootElement.TryGetProperty("disabled", out var d)) off.UnionWith(d.EnumerateArray().Select(x => x.GetString()));
            }
            int Rank(string id) { var i = order.FindIndex(x => x.Equals(id, StringComparison.OrdinalIgnoreCase)); return i < 0 ? int.MaxValue : i; }
            if (!Directory.Exists(Paths.Mods)) return new();
            return Directory.GetDirectories(Paths.Mods)
                .Where(f => !off.Contains(Path.GetFileName(f)))
                .OrderBy(f => Rank(Path.GetFileName(f))).ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Select(Read).ToList();
        }
    }

    /// <summary>Основа C#-мода. Достаточно одного наследника в dll мода.</summary>
    public abstract class GifMod
    {
        public ModInfo Info { get; internal set; }
        public ModLog Log { get; internal set; }
        /// <summary>Harmony этого мода. Классы с [HarmonyPatch] загрузчик применяет сам.</summary>
        public HarmonyLib.Harmony Harmony { get; internal set; }

        /// <summary>Мод загружен, меню ещё нет. Место для настроек и ручных патчей.</summary>
        public virtual void OnLoad() { }
        /// <summary>Первый кадр: дерево сцен готово.</summary>
        public virtual void OnReady(Godot.SceneTree tree) { }
        /// <summary>Открылась новая сцена: меню, бой, редактор карт и так далее.</summary>
        public virtual void OnSceneLoaded(Godot.Node scene) { }
        /// <summary>Каждый кадр. delta в секундах.</summary>
        public virtual void OnUpdate(double delta) { }

        static readonly JsonSerializerOptions Pretty = new()
        {
            WriteIndented = true, IncludeFields = true, AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip, Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        };

        /// <summary>Читает config.json из папки мода. Если файла нет, создаёт его со значениями по умолчанию.</summary>
        protected T LoadConfig<T>() where T : new()
        {
            var file = Path.Combine(Info.Folder, "config.json");
            if (File.Exists(file))
                try { return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Pretty) ?? new T(); }
                catch (Exception e) { Log.Error(L.T("config.json не читается, беру значения по умолчанию", "config.json is broken, using the defaults"), e); return new T(); }
            var cfg = new T();
            File.WriteAllText(file, JsonSerializer.Serialize(cfg, Pretty));
            return cfg;
        }
    }
}
