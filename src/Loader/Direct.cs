using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;

namespace FrontLoader
{
    /// <summary>
    /// Связывает комнату друзей с игрой: соединение боя открывается напрямую, а пускают в него
    /// только тех, кто уже прошёл сверку модов в <see cref="Friends"/>.
    /// </summary>
    internal static class Direct
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        static readonly ModLog Log = new(L.T("локальная игра", "local game"));
        static readonly Dictionary<int, double> Waiting = new();        // подключились к бою, но ещё не представились
        static bool _opening;
        static Node _net;

        static Type _netType, _main;
        static MethodInfo _openEnet, _active;
        static PropertyInfo _isHost;
        static FieldInfo _peer, _users, _hostUser, _roomId, _wanted, _reopenIn, _present, _hostLeft, _lockSlot, _board, _slots, _who;
        static FieldInfo _page, _room, _body, _status, _head;
        static FieldInfo _peerUp;

        internal static void Install(Assembly game, Harmony h)
        {
            Type Need(string t) => game.GetType(t) ?? throw new MissingMemberException(L.T("нет класса ", "no class ") + t);
            FieldInfo F(Type t, string f) => t.GetField(f, Any) ?? throw new MissingMemberException(L.T("нет поля ", "no field ") + t.Name + "." + f);
            MethodInfo M(Type t, string m) => t.GetMethods(Any).Where(x => x.Name == m).ToArray() is { Length: 1 } a ? a[0] : throw new MissingMemberException(L.T("нет метода ", "no method ") + t.Name + "." + m);
            void Pre(MethodInfo m, string with) => h.Patch(m, prefix: new HarmonyMethod(typeof(Direct), with));
            void Post(MethodInfo m, string with) => h.Patch(m, postfix: new HarmonyMethod(typeof(Direct), with));

            var net = _netType = Need("GroundIn.Net.NetLink");
            _openEnet = M(net, "OpenEnet"); _active = M(net, "get_Active"); _isHost = net.GetProperty("IsHost", Any);
            _peer = F(net, "_peer"); _users = F(net, "_users"); _hostUser = F(net, "_hostUser"); _roomId = F(net, "_roomId"); _wanted = F(net, "_wanted"); _reopenIn = F(net, "_reopenIn");
            _peerUp = F(net.GetNestedType("SignalName", Any), "PeerUp");
            Pre(M(net, "Open"), nameof(OpenRoom));
            Pre(_openEnet, nameof(OnlyOurs));
            Pre(M(net, "TakeOver"), nameof(TakeOver));
            h.Patch(M(net, "TakeOver"), finalizer: new HarmonyMethod(typeof(Direct), nameof(TakenOver)));
            Pre(M(net, "Follow"), nameof(Never));
            Pre(net.GetMethods(Any).Single(m => m.Name.StartsWith("<OpenEnet>") && m.Name.EndsWith("_0")), nameof(PeerCame));
            Pre(M(Need("GroundIn.Net.LockHost"), "FromPeer"), nameof(OnlyKnown));

            _main = Need("GroundIn.Bootstrap.Main");
            _present = F(_main, "_present"); _hostLeft = F(_main, "_hostLeftRoom"); _lockSlot = F(_main, "_lockSlot");
            var session = Need("GroundIn.Session");
            _board = F(session, "Board"); _slots = F(session, "Slots"); _who = F(session.GetNestedType("Seat", Any), "Who");
            Pre(M(_main, "Migrate"), nameof(Migrate));

            var menu = Need("GroundIn.UI.Menu.MultiplayerMenu");
            _page = F(menu, "_page"); _room = F(menu, "_room"); _body = F(menu, "_body"); _status = F(menu, "_status"); _head = F(menu, "_secHead");
            _askPassword = M(menu, "AskPassword");
            _refit = M(Need("GroundIn.UI.Menu.MenuShell"), "Refit");
            Pre(M(menu, "SignIn"), nameof(SignIn));
            Post(M(menu, "_Ready"), nameof(MenuReady));
            Post(M(menu, "_Process"), nameof(MenuFrame));
            Post(M(menu, "BuildRoom"), nameof(RoomBuilt));

            var loc = Need("GroundIn.Loc");
            var speaks = F(loc, "Speaks");
            Say.Tongue = () => Convert.ToInt32(speaks.GetValue(null));
            Post(M(loc, "T"), nameof(Translate));
        }

        static void Translate(string source, ref string __result)
        {
            if (source == "Мультиплеер") __result = Say.T("Локальная игра", "Local game");
        }

        // ---------------------------------------------------------------- соединение боя

        static bool OpenRoom(Node __instance, string roomId, string hostUserId, ref bool __result)
        {
            __result = false;
            if (!Friends.InRoom) { Offline.Refused = true; return false; }
            _net = __instance;
            var host = Friends.IsHost;
            if ((bool)_active.Invoke(__instance, null) && (string)_roomId.GetValue(__instance) == roomId && (bool)_isHost.GetValue(__instance) == host) { __result = true; return false; }

            Waiting.Clear();
            _opening = true;
            try { __result = (bool)_openEnet.Invoke(__instance, new object[] { host ? null : Gate.Ip(Friends.Address), Friends.Port }); }
            finally { _opening = false; }
            _roomId.SetValue(__instance, roomId);
            _wanted.SetValue(__instance, true);
            _reopenIn.SetValue(__instance, 0.0);
            if (!host)
            {
                _hostUser.SetValue(__instance, Friends.OwnerId);        // при обрыве игра сама позвонит снова
                if (__result) Friends.MyLine(((MultiplayerPeer)_peer.GetValue(__instance)).GetUniqueId());
            }
            if (!__result) Log.Warn(L.T("соединение боя не открылось, порт ", "the battle connection did not open, port ") + Friends.Port);
            return false;
        }

        /// <summary>Кроме комнаты друзей, соединения по локальной сети не открываются.</summary>
        static bool OnlyOurs(ref bool __result)
        {
            if (_opening && Friends.InRoom) return true;
            Offline.Refused = true;
            __result = false;
            return false;
        }

        static void TakeOver() => _opening = Friends.InBattle;
        static void TakenOver() => _opening = false;
        static bool Never(ref bool __result) { __result = false; return false; }

        static bool PeerCame(Node __instance, long id)
        {
            _net = __instance;
            if (!(bool)_isHost.GetValue(__instance)) { Accept((int)id, Friends.OwnerId); return false; }
            var user = Friends.UserOfLine((int)id);
            if (user != null) Accept((int)id, user);
            else Waiting[(int)id] = Time.GetTicksMsec() + 6000;
            return false;
        }

        /// <summary>Гость назвал номер своего соединения. Если оно уже ждёт у двери, впускаем.</summary>
        internal static void LineKnown(int id, string user) { if (Waiting.Remove(id)) Accept(id, user); }

        static void Accept(int id, string user)
        {
            ((IDictionary)_users.GetValue(_net))[id] = user;
            // Загрузка боя может надолго остановить игру: соединение должно её пережить.
            if (_peer.GetValue(_net) is ENetMultiplayerPeer p) p.GetPeer(id)?.SetTimeout(0, 30000, 60000);
            _net.EmitSignal((StringName)_peerUp.GetValue(null), id, user);
        }

        /// <summary>Пакеты боя от тех, кто не прошёл сверку, до игры не доходят.</summary>
        static bool OnlyKnown(int peer) => Friends.UserOfLine(peer) != null;

        internal static void Update()
        {
            if (Waiting.Count == 0) return;
            var now = Time.GetTicksMsec();
            foreach (var id in Waiting.Where(x => x.Value < now).Select(x => x.Key).ToArray())
            {
                Waiting.Remove(id);
                Log.Warn(L.T("к бою пытались подключиться без сверки модов, соединение закрыто", "someone tried to join the battle without the mod check, connection closed"));
                (_peer.GetValue(_net) as MultiplayerPeer)?.DisconnectPeer(id);
            }
        }

        // ---------------------------------------------------------------- создатель вышел

        static Node Battle => ((SceneTree)Engine.GetMainLoop()).CurrentScene is { } s && _main.IsInstanceOfType(s) ? s : null;

        internal static void HostLeft() { if (Battle is { } b) _hostLeft.SetValue(b, true); }

        /// <summary>
        /// Создатель ушёл. Последний оставшийся доигрывает сам, как и в обычной игре. Если осталось несколько,
        /// связать их друг с другом напрямую нельзя, и бой закончен.
        /// </summary>
        static bool Migrate(Node __instance, object link)
        {
            if (!Friends.InRoom) return true;
            var gone = Convert.ToInt32(link.GetType().GetProperty("HostSlot").GetValue(link));
            var me = Convert.ToInt32(_lockSlot.GetValue(__instance));
            var here = (bool[])_present.GetValue(__instance);
            var board = (Array)_board.GetValue(null);
            var others = Enumerable.Range(1, Math.Min((int)_slots.GetValue(null), Math.Min(here.Length, board.Length) - 1))
                .Count(i => i != gone && i != me && here[i] && Convert.ToInt32(_who.GetValue(board.GetValue(i))) == 1);
            if (others == 0) return true;
            Log.Info(L.T("создатель вышел, осталось игроков: ", "the host left, players remaining: ") + (others + 1) + L.T(". Бой закончен", ". Battle over"));
            Overlay.Notice = Say.T("Создатель вышел, бой закончен.", "The host has left, the battle is over.");
            ((GodotObject)_net)?.Call("Close");
            Friends.Leave();
            _main.Assembly.GetType("GroundIn.Session").GetMethod("LeaveRoom", Any).Invoke(null, null);
            __instance.GetTree().Paused = false;
            __instance.GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://Scenes/Menu/main_menu.tscn");
            return false;
        }

        // ---------------------------------------------------------------- меню

        static MethodInfo _askPassword, _refit;
        static VBoxContainer _top;
        static Control _row;
        static Label _note;
        static string _noteText = "";

        static bool SignIn(string name) { Friends.Login(name); return false; }

        /// <summary>Сообщение под заголовком: почему не вышло подключиться и чем отличаются моды.</summary>
        internal static void Note(string text)
        {
            _noteText = text;
            if (_note == null || !GodotObject.IsInstanceValid(_note)) return;
            _note.Text = text;
            _note.Visible = text != "";
            _refit.Invoke(null, null);
        }

        static void MenuReady(Node __instance)
        {
            var body = (Control)_body.GetValue(__instance);
            if (body?.GetParent() is not { } page) return;
            _noteText = "";
            _top = new VBoxContainer { Visible = false };
            _top.AddThemeConstantOverride("separation", 10);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            var field = new LineEdit { Text = Friends.LastAddress, MaxLength = 80, PlaceholderText = Say.T("Адрес друга, например 26.10.20.30", "Friend's address, for example 26.10.20.30"), CustomMinimumSize = new Vector2(380, 0) };
            var go = new Button { Text = Say.T("Подключиться", "Connect"), CustomMinimumSize = new Vector2(170, 0) };
            void Connect() => Friends.Connect(field.Text, id => { if (GodotObject.IsInstanceValid(__instance)) _askPassword.Invoke(__instance, new object[] { id, true }); });
            go.Pressed += Connect;
            field.TextSubmitted += _ => Connect();
            row.AddChild(field);
            row.AddChild(go);
            _row = row;
            _note = new Label { Text = _noteText, Visible = _noteText != "", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(800, 0) };
            _note.AddThemeFontSizeOverride("font_size", 18);
            _note.AddThemeColorOverride("font_color", new Color(1f, 0.78f, 0.45f));
            _top.AddChild(_note);
            _top.AddChild(row);
            page.AddChild(_top);
            page.MoveChild(_top, body.GetIndex());
        }

        static void MenuFrame(Node __instance)
        {
            if (_top == null || !GodotObject.IsInstanceValid(_top)) return;
            var page = Convert.ToInt32(_page.GetValue(__instance));
            var show = page is 2 or 3 or 4 && _room.GetValue(__instance) == null;
            if (_top.Visible == show && _row.Visible == (page == 2)) return;
            _top.Visible = show;
            _row.Visible = page == 2;
            _refit.Invoke(null, null);
        }

        /// <summary>В комнате создателя показываем адрес, который надо отправить другу.</summary>
        static void RoomBuilt(Node __instance)
        {
            if (!Friends.IsHost || _head.GetValue(__instance) is not Control head || head.GetParent() is not { } column) return;
            var mine = Addresses.Mine();
            var row = new HFlowContainer();
            row.AddThemeConstantOverride("h_separation", 12);
            var label = new Label { Text = mine.Count == 0 ? Say.T("Сеть не найдена: другу не подключиться", "No network found: friends cannot connect") : Say.T("Адрес для друзей (нажми, чтобы скопировать):", "Address for friends (click to copy):") };
            label.AddThemeFontSizeOverride("font_size", 16);
            row.AddChild(label);
            foreach (var (ip, kind) in mine)
            {
                var b = new Button { Text = ip + "  " + kind, FocusMode = Control.FocusModeEnum.None };
                b.AddThemeFontSizeOverride("font_size", 16);
                b.Pressed += () => { DisplayServer.ClipboardSet(ip); b.Text = ip + "  " + Say.T("скопирован", "copied"); };
                row.AddChild(b);
            }
            column.AddChild(row);
            column.MoveChild(row, head.GetIndex() + 1);
        }
    }
}
