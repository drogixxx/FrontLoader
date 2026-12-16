using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

/// <summary>Поиск игры и подготовка её «модовой» копии из жёстких ссылок.</summary>
static class Game
{
    public const string AppId = "5211290";
    const string Exe = "GroundInFlames.exe", Data = "data_GroundIn_windows_x86_64", MainDll = "GroundIn.dll";
    static readonly string[] Online = { "EOSSDK-Win64-Shipping.dll", "libeosg.windows.template_release.x86_64.dll", "libgodotsteam.windows.template_release.x86_64.dll", "steam_api64.dll" };
    const string OurData = "data_FrontLoader_windows_x86_64";
    const string Marker = "gifmodloader.marker";     // имя прежнее: по нему узнаём папку, которую создали старые версии

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string link, string target, IntPtr sec);

    public static bool IsGame(string dir) =>
        !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, Exe)) && File.Exists(Path.Combine(dir, Data, MainDll));

    public static string Find(string loaderRoot)
    {
        // лоадер могли распаковать прямо в папку игры
        for (var d = new DirectoryInfo(loaderRoot); d != null; d = d.Parent) if (IsGame(d.FullName)) return d.FullName;

        var steam = new List<string>();
        foreach (var (hive, key, val) in new[] {
            (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            (Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath") })
            using (var k = hive.OpenSubKey(key))
                if (k?.GetValue(val) is string s) steam.Add(s.Replace('/', '\\'));

        var libs = new List<string>(steam);
        foreach (var s in steam)
        {
            var vdf = Path.Combine(s, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var acf = Path.Combine(lib, @"steamapps\appmanifest_" + AppId + ".acf");
            if (!File.Exists(acf)) continue;
            var dir = Regex.Match(File.ReadAllText(acf), "\"installdir\"\\s+\"([^\"]+)\"").Groups[1].Value;
            var full = Path.Combine(lib, @"steamapps\common", dir);
            if (IsGame(full)) return full;
        }
        return null;
    }

    public static string Version(string game)
    {
        var v = FileVersionInfo.GetVersionInfo(Path.Combine(game, Exe));
        return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart;
    }

    /// <summary>Рядом с игрой, чтобы оказаться на том же диске: жёсткие ссылки иначе не работают.</summary>
    public static string Instance(string game) => game.TrimEnd('\\') + "_Modded";

    public static bool Running(string game) =>
        Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)).Any(p =>
        {
            try { return p.MainModule.FileName.StartsWith(Instance(game) + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; }
        });

    /// <summary>Файлы игры никогда не меняются: в копии ссылка всегда удаляется и создаётся заново.</summary>
    public static void Prepare(string game, string root, Func<long, bool> mayCopy, Action<string> say)
    {
        var inst = Instance(game);
        var data = Path.Combine(inst, OurData);
        if (Directory.Exists(inst) && !File.Exists(Path.Combine(inst, Marker)) && Directory.EnumerateFileSystemEntries(inst).Any())
            throw new IOException(L.T("Папка занята чем-то другим: ", "Folder is used by something else: ") + inst);
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(inst, Marker), "FrontLoader");

        var want = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(game)) want[Path.Combine(inst, Path.GetFileName(f))] = f;
        var src = Path.Combine(game, Data);
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories)) want[Path.Combine(data, f.Substring(src.Length + 1))] = f;
        want.Remove(Path.Combine(inst, "override.cfg"));
        // Библиотеки Epic и Steam в модовую копию не попадают: без них игре нечем связаться с их сетью.
        foreach (var f in Online) want.Remove(Path.Combine(inst, f));

        var ours = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            [Path.Combine(inst, Marker)] = Encoding.ASCII.GetBytes("FrontLoader"),
            [Path.Combine(inst, "override.cfg")] = Encoding.UTF8.GetBytes(
                "[application]\nconfig/name=\"GroundInFlames_Modded\"\n[dotnet]\nproject/assembly_name=\"FrontLoader\"\n"),
            [Path.Combine(data, "FrontLoader.dll")] = File.ReadAllBytes(Path.Combine(root, @"core\FrontLoader.dll")),
            [Path.Combine(data, "FrontLoader.root.txt")] = new UTF8Encoding(false).GetBytes(root),
        };
        foreach (var ext in new[] { ".runtimeconfig.json", ".deps.json" })
            ours[Path.Combine(data, "FrontLoader" + ext)] = File.ReadAllBytes(Path.Combine(src, "GroundIn" + ext));

        // лишнее от прошлой версии игры
        foreach (var f in Directory.GetFiles(inst, "*", SearchOption.AllDirectories))
            if (!want.ContainsKey(f) && !ours.ContainsKey(f)) File.Delete(f);
        foreach (var d in Directory.GetDirectories(inst, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            if (d != data && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);

        bool? copy = null;
        foreach (var p in want)
        {
            var a = new FileInfo(p.Value);
            var b = new FileInfo(p.Key);
            if (b.Exists && a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc) continue;
            say(a.Name);
            Directory.CreateDirectory(b.DirectoryName);
            if (b.Exists) b.Delete();
            if (copy != true && CreateHardLink(p.Key, p.Value, IntPtr.Zero)) continue;
            if (copy == null)
            {
                if (!mayCopy(want.Values.Sum(x => new FileInfo(x).Length))) throw new OperationCanceledException();
                copy = true;
            }
            File.Copy(p.Value, p.Key);
        }
        foreach (var p in ours) File.WriteAllBytes(p.Key, p.Value);

        SeedSettings();
        File.WriteAllText(Path.Combine(root, @"core\GamePath.props"),
            "<Project><PropertyGroup><GameData>" + System.Security.SecurityElement.Escape(src) + "</GameData></PropertyGroup></Project>\n");
    }

    /// <summary>У модовой версии свои сохранения. Настройки графики и звука один раз берём из обычной.</summary>
    static void SeedSettings()
    {
        var users = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Godot\app_userdata");
        var from = Path.Combine(users, "GroundInFlames");
        var to = Path.Combine(users, "GroundInFlames_Modded");
        Directory.CreateDirectory(to);
        foreach (var n in new[] { "settings.cfg", "hints.cfg" })
            if (File.Exists(Path.Combine(from, n)) && !File.Exists(Path.Combine(to, n))) File.Copy(Path.Combine(from, n), Path.Combine(to, n));
    }

    public static Process Start(string game)
    {
        var inst = Instance(game);
        // nosteam: штатный ключ самой игры, с ним она не входит в Steam и не получает билет на сервер
        return Process.Start(new ProcessStartInfo(Path.Combine(inst, Exe), "-- nosteam") { WorkingDirectory = inst, UseShellExecute = false });
    }

    /// <summary>Пути всех файлов в игре, чтобы моддер знал, что можно заменить.</summary>
    public static IEnumerable<string> List(string game)
    {
        using (var r = new BinaryReader(File.OpenRead(Path.Combine(game, "GroundInFlames.pck"))))
        {
            if (r.ReadUInt32() != 0x43504447) throw new InvalidDataException("pck");
            var format = r.ReadUInt32();
            r.BaseStream.Position += 12 + 4 + 8;                 // версия движка, флаги, начало данных
            if (format >= 3) r.BaseStream.Position = r.ReadInt64(); else r.BaseStream.Position += 64;
            var n = r.ReadUInt32();
            var all = new List<string>();
            for (uint i = 0; i < n; i++)
            {
                var p = Encoding.UTF8.GetString(r.ReadBytes((int)r.ReadUInt32())).TrimEnd('\0').Replace("res://", "");
                r.BaseStream.Position += 8 + 8 + 16 + 4;
                if (p.StartsWith(".godot/") || p.StartsWith("build/") || p.StartsWith("Docs/")) continue;
                foreach (var end in new[] { ".import", ".remap" }) if (p.EndsWith(end)) p = p.Substring(0, p.Length - end.Length);
                all.Add(p);
            }
            return all.Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
