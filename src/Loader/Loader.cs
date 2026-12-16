using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Godot;
using HarmonyLib;

namespace FrontLoader
{
    public static class Loader
    {
        public static IReadOnlyList<ModInfo> Mods => _mods;
        static List<ModInfo> _mods = new();
        static List<ModInfo> _load = new();                     // те же моды в порядке загрузки
        static readonly ModLog Log = new(L.T("загрузчик", "loader"));
        static readonly HashSet<string> Told = new();
        static Assembly _game;
        static AssemblyLoadContext _ctx;
        static bool _started;
        static Node _scene;

        internal static void Boot(Assembly game, AssemblyLoadContext ctx)
        {
            _game = game;
            _ctx = ctx;
            Log.Info("FrontLoader " + typeof(Loader).Assembly.GetName().Version.ToString(3));
            try
            {
                Offline.Install(game);
                // Первый же C#-узел игры появляется, когда движок готов, а меню ещё не загружено.
                var h = new Harmony("frontloader.start");
                var hooked = 0;
                foreach (var n in new[] { "GroundIn.Net.SteamNode", "GroundIn.Net.NetLink", "GroundIn.UI.UiFont", "GroundIn.Net.DiscordPresence" })
                    foreach (var c in game.GetType(n)?.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) ?? Array.Empty<ConstructorInfo>())
                    { h.Patch(c, prefix: new HarmonyMethod(typeof(Loader), nameof(Start))); hooked++; }
                if (hooked == 0) throw new MissingMemberException(L.T("не найдена точка запуска", "the start point was not found"));
            }
            catch (Exception e)
            {
                ModLog.Fatal(L.T("Загрузчик не подходит к этой версии игры. Нужна новая версия загрузчика.", "The loader does not fit this version of the game. A newer loader is needed."), e);
            }
        }

        static void Start()
        {
            if (_started) return;
            _started = true;
            try { Offline.Verify(_game); }
            catch (Exception e) { ModLog.Fatal(L.T("Не удалось отключить сеть. Игра закрыта, чтобы моды не попали в сетевую игру.", "Could not switch the network off. The game was closed so that mods do not get into online play."), e); }
            Log.Info(L.T("серверы игры и общие комнаты отключены", "game servers and public rooms are off"));

            try { _mods = ModInfo.Enabled(); }
            catch (Exception e) { Log.Error(L.T("не прочитан список модов mods.json", "could not read the mod list mods.json"), e); }
            Log.Info(L.T("включено модов: ", "mods enabled: ") + _mods.Count);
            _load = LoadOrder(_mods);
            foreach (var m in _load) LoadMod(m);
            Callable.From(FirstFrame).CallDeferred();
        }

        /// <summary>Побеждает тот, кто загружен позже, поэтому идём по списку снизу вверх. Мод, который нужен другому, всегда загружается раньше него.</summary>
        static List<ModInfo> LoadOrder(List<ModInfo> list)
        {
            var order = new List<ModInfo>();
            var seen = new HashSet<ModInfo>();
            void Add(ModInfo m)
            {
                if (!seen.Add(m)) return;
                foreach (var r in m.Requires)
                    if (list.FirstOrDefault(x => x.Id.Equals(r, StringComparison.OrdinalIgnoreCase)) is { } need) Add(need);
                order.Add(m);
            }
            for (var i = list.Count - 1; i >= 0; i--) Add(list[i]);
            return order;
        }

        static void LoadMod(ModInfo m)
        {
            var log = new ModLog(m.Name);
            try
            {
                var missing = m.Requires.Where(r => !_mods.Any(x => x.Id.Equals(r, StringComparison.OrdinalIgnoreCase))).ToArray();
                if (missing.Length > 0) m.Errors.Add(L.T("нужны моды: ", "needs mods: ") + string.Join(", ", missing));
                else
                {
                    var files = Files.Apply(m, log);
                    var code = LoadCode(m, log);
                    if (files == 0 && code == 0 && m.Errors.Count == 0) m.Errors.Add(L.T("в папке нет ни dll, ни pck, ни папки files", "the folder has no dll, no pck and no files folder"));
                    if (m.Errors.Count == 0) log.Info(L.T($"загружен {m.Version} (файлов: {files}, dll: {code})", $"loaded {m.Version} (files: {files}, dll: {code})"));
                }
            }
            catch (Exception e)
            {
                foreach (var x in m.Errors) log.Error(x);
                Fail(m, L.T("загрузка", "loading"), e);
                return;
            }
            foreach (var x in m.Errors) log.Error(x);
        }

        static int LoadCode(ModInfo m, ModLog log)
        {
            var dlls = Directory.GetFiles(m.Folder, "*.dll");
            var loaded = 0;
            foreach (var dll in dlls)
            {
                var name = AssemblyName.GetAssemblyName(dll).Name;
                // Моды иногда прикладывают чужие копии библиотек загрузчика и игры: вторая копия всё сломает.
                if (_ctx.Assemblies.Any(a => a.GetName().Name == name) || File.Exists(Path.Combine(Paths.Core, name + ".dll"))) continue;
                var asm = _ctx.LoadFromAssemblyPath(dll);
                loaded++;
                var harmony = new Harmony("mod." + m.Id + "." + name);
                foreach (var t in asm.GetTypes().Where(t => typeof(GifMod).IsAssignableFrom(t) && !t.IsAbstract))
                {
                    if (m.Instance != null) { log.Warn(L.T("в моде несколько классов GifMod, взят первый", "the mod has several GifMod classes, the first one is used")); break; }
                    m.Instance = (GifMod)Activator.CreateInstance(t);
                    m.Instance.Info = m;
                    m.Instance.Log = log;
                    m.Instance.Harmony = harmony;
                }
                harmony.PatchAll(asm);
            }
            m.Instance?.OnLoad();
            return loaded;
        }

        static void Fail(ModInfo m, string where, Exception e)
        {
            if (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
            var line = $"{where}: {e.GetType().Name}: {e.Message}";
            if (!Told.Add(m.Id + line)) return;         // ошибка в каждом кадре не должна забить журнал
            m.Errors.Add(line);
            new ModLog(m.Name).Error(where, e);
            Overlay.Refresh();
        }

        static void Each(string where, Action<GifMod> act)
        {
            foreach (var m in _load)
                if (m.Instance != null)
                    try { act(m.Instance); } catch (Exception e) { Fail(m, where, e); }
        }

        static void FirstFrame()
        {
            var tree = (SceneTree)Engine.GetMainLoop();
            try { Friends.Start(tree, ProjectSettings.GetSetting("application/config/version").AsString(), _game.Location); }
            catch (Exception e) { ModLog.Fatal(L.T("Не удалось подготовить локальную игру. Нужна новая версия загрузчика.", "Could not prepare the local game. A newer loader is needed."), e); }
            Each("OnReady", x => x.OnReady(tree));
            // Мусор убираем, пока движок жив: иначе .NET иногда трогает его уже после закрытия, и игра падает на выходе.
            tree.Root.TreeExiting += () => { GC.Collect(); GC.WaitForPendingFinalizers(); };
            tree.ProcessFrame += () =>
            {
                var s = tree.CurrentScene;
                if (s != _scene)
                {
                    _scene = s;
                    if (s != null)
                    {
                        if (s.SceneFilePath.EndsWith("/main_menu.tscn")) Friends.Leave();
                        Overlay.Scene(tree, s);
                        Each("OnSceneLoaded", x => x.OnSceneLoaded(s));
                    }
                }
                var dt = tree.Root.GetProcessDeltaTime();
                try { Friends.Update(dt); Direct.Update(); } catch (Exception e) { Log.Error(L.T("локальная игра", "local game"), e); }
                Each("OnUpdate", x => x.OnUpdate(dt));
            };
        }
    }

    /// <summary>Строка в углу главного меню: сколько модов загружено и всё ли в порядке.</summary>
    internal static class Overlay
    {
        static CanvasLayer _layer;
        static Button _line;
        static PanelContainer _panel;
        static Label _list;
        internal static string Notice = "";
        static string T(string ru, string en) => Say.T(ru, en);

        internal static void Scene(SceneTree tree, Node scene)
        {
            if (_layer == null) Build(tree);
            _layer.Visible = scene.SceneFilePath.EndsWith("/main_menu.tscn");
            _panel.Visible = Offline.Refused || Notice != "";
            Refresh();
            Offline.Refused = false;
            if (_layer.Visible) Notice = "";
        }

        static void Build(SceneTree tree)
        {
            _layer = new CanvasLayer { Name = "FrontLoader", Layer = 100 };
            var box = new VBoxContainer { Position = new Vector2(16, 12) };
            _line = new Button { Flat = true, FocusMode = Control.FocusModeEnum.None, Alignment = HorizontalAlignment.Left };
            _line.AddThemeFontSizeOverride("font_size", 18);
            _line.Pressed += () => _panel.Visible = !_panel.Visible;
            _panel = new PanelContainer { Visible = false };
            _panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = new Color(0.07f, 0.08f, 0.09f, 0.95f), ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 10, ContentMarginBottom = 10,
                CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
            });
            _list = new Label { CustomMinimumSize = new Vector2(460, 0), AutowrapMode = TextServer.AutowrapMode.WordSmart };
            _list.AddThemeFontSizeOverride("font_size", 16);
            _panel.AddChild(_list);
            var top = new HBoxContainer();
            top.AddThemeConstantOverride("separation", 8);
            if (Loader.Mods.All(m => m.Id != "example-picture"))      // пример сам ставит это лого в меню, два рядом не нужны
                top.AddChild(new TextureRect { Texture = Logo(), CustomMinimumSize = new Vector2(82, 38), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps });
            top.AddChild(_line);
            box.AddChild(top);
            box.AddChild(_panel);
            _layer.AddChild(box);
            tree.Root.AddChild(_layer);
        }

        static Texture2D Logo()
        {
            using var s = typeof(Overlay).Assembly.GetManifestResourceStream("logo.png");
            var bytes = new byte[s.Length];
            s.ReadExactly(bytes);
            var img = new Image();
            img.LoadPngFromBuffer(bytes);
            img.GenerateMipmaps();
            return ImageTexture.CreateFromImage(img);
        }

        internal static void Refresh()
        {
            if (_layer == null) return;
            var bad = Loader.Mods.Count(m => m.Errors.Count > 0);
            _line.Text = T("Моды: ", "Mods: ") + Loader.Mods.Count + (bad > 0 ? T($" (с ошибками: {bad})", $" (with errors: {bad})") : "")
                + T("  |  локальная игра", "  |  local game");
            _line.AddThemeColorOverride("font_color", bad > 0 ? new Color(1f, 0.45f, 0.35f) : new Color(0.75f, 0.9f, 0.6f));
            var head = Notice != "" ? Notice + "\n\n" : Offline.Refused
                ? T("Общие комнаты с модами закрыты. Есть «Локальная игра»: в неё пускает тех, у кого такие же моды.\n\n",
                    "Public rooms are closed with mods. Use \"Local game\" with people who have the same mods.\n\n") : "";
            _list.Text = head + (Loader.Mods.Count == 0 ? T("Ни один мод не включён.", "No mods are enabled.")
                : string.Join("\n", Loader.Mods.Select(m => (m.Errors.Count == 0 ? "+ " : "! ") + m.Name + " " + m.Version + string.Concat(m.Errors.Select(e => "\n     " + e)))));
        }
    }
}
