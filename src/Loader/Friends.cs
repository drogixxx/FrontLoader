using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Godot;

namespace FrontLoader
{
    /// <summary>Подпись на языке, который выбран в самой игре.</summary>
    internal static class Say
    {
        internal static Func<int> Tongue = () => 0;
        internal static string T(string ru, string en) => Tongue() is 0 or 2 ? ru : en;     // русский и украинский
    }

    /// <summary>
    /// Комната для игры с друзьями напрямую, без серверов игры и Epic. Создатель держит состояние у себя,
    /// остальные присылают просьбы. Войти можно, только если у обоих одинаковые игра, лоадер и моды.
    /// </summary>
    internal static class Friends
    {
        const int MaxSeats = 8, MaxLinks = 24, MaxAddresses = 8;

        static readonly ModLog Log = new(L.T("локальная игра", "local game"));
        static Task<Card> _card;
        static GodotObject _bridge;
        static string _dir;

        // Кто я
        static string _me, _secret;
        static FileStream _mine;             // держит файл занятым, чтобы вторая копия игры взяла другое имя
        internal static string Name = "";
        static List<string> _addresses = new();

        // Комната
        static Room _room;
        static bool _host, _told, _dirty;
        static string _pass = "";
        static double _clock, _sendAt;

        // Создатель
        static TcpListener _listener;
        static readonly Dictionary<Link, double> _links = new();                 // соединение и срок, до которого надо представиться
        static readonly Dictionary<string, string> _secrets = new();
        static readonly Dictionary<int, string> _lines = new();                  // номер соединения боя -> проверенный игрок

        // Гость
        static Link _server;
        static string _address = "";
        static int _port;
        static bool _dialing, _hostGone;
        static double _redialAt;
        static int _myLine;
        static int _try;                     // номер попытки входа: поздний ответ на отменённую попытку не нужен

        internal static bool InRoom => _room != null;
        internal static bool IsHost => _room != null && _host;
        internal static bool InBattle => _room != null && _room.Started && _told;
        internal static string OwnerId => _room?.Owner ?? "";
        internal static string Address => _address;
        internal static int Port => _port;
        internal static int BattlePeers => _lines.Count;

        static long Unix => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // ---------------------------------------------------------------- запуск

        internal static void Start(SceneTree tree, string game, string gameDll)
        {
            _dir = OS.GetUserDataDir();
            var mods = Loader.Mods.ToArray();
            _card = Task.Run(() => Card.Make(game, gameDll, mods));
            _card.ContinueWith(t => Log.Error(L.T("не посчитан отпечаток модов", "could not compute the mod fingerprint"), t.Exception?.InnerException), TaskContinuationOptions.OnlyOnFaulted);
            WhoAmI();
            try { if (File.Exists(AddressFile)) _addresses = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(AddressFile)) ?? new(); } catch { }

            // Меню комнаты общается с сетью через узел EosBridge. Ставим на его место свой.
            if (tree.Root.GetNodeOrNull("EosBridge") is { } old) old.Name = "EosBridgeOff";
            var script = new GDScript { SourceCode = Shim };
            if (script.Reload() != Error.Ok) throw new InvalidOperationException(L.T("узел связи не собрался", "the network node did not compile"));
            var node = (Node)script.New().AsGodotObject();
            node.Name = "EosBridge";
            node.Set("sink", Callable.From<string, Godot.Collections.Array, Variant>(Call));
            tree.Root.AddChild(node);
            _bridge = node;
        }

        static string AddressFile => Path.Combine(_dir, "gif_friends.json");

        /// <summary>Номер игрока хранится в файле: если игра вылетит, можно вернуться на своё место в бою.</summary>
        static void WhoAmI()
        {
            string Fresh() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            (_me, _secret) = (Fresh(), Fresh());
            try
            {
                _mine = new FileStream(Path.Combine(_dir, "gif_player.txt"), FileMode.OpenOrCreate, System.IO.FileAccess.ReadWrite, FileShare.None);
                var buf = new byte[65];
                var n = _mine.Read(buf, 0, 65);
                var p = Encoding.ASCII.GetString(buf, 0, n).Split(' ');
                if (p.Length == 2 && GoodId(p[0]) && GoodId(p[1])) { (_me, _secret) = (p[0], p[1]); return; }
                _mine.SetLength(0);
                _mine.Write(Encoding.ASCII.GetBytes(_me + " " + _secret));
                _mine.Flush();
            }
            catch (IOException) { Log.Info(L.T("уже запущена вторая копия игры: для этой взят временный номер игрока", "another copy of the game is running: this one uses a temporary player id")); }
        }

        static bool GoodId(string s) => s != null && Regex.IsMatch(s, "^[0-9a-f]{32}$");

        static string Clean(string s, int max)
        {
            s = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
            return s.Length > max ? s[..max] : s;
        }

        const string Shim = @"extends Node
signal status(text: String)
signal logged_in(user_id: String)
signal rooms_found(rooms: Array)
signal room_changed(room: Dictionary)
signal game_started(room: Dictionary)
signal relogin_wanted
var account := """"
var ready_to_use := true
var sink: Callable
func is_logged_in() -> bool: return sink.call(""is_logged_in"", [])
func start() -> void: pass
func login_token(_n, _t) -> void: pass
func _mark_stale() -> void: pass
func promote(_u) -> void: pass
func keep_clock(_u) -> void: pass
func search() -> void: sink.call(""search"", [])
func create(n, map, slots, pw, shared = false, money = 0, region = """", mode = ""free"", _net = ""lock"") -> void:
	sink.call(""create"", [n, map, slots, pw, shared, money, region, mode])
func join(id, pw) -> void: sink.call(""join"", [id, pw])
func watch(_id) -> void: sink.call(""watch"", [])
func leave() -> void: sink.call(""leave"", [])
func start_game() -> void: sink.call(""start_game"", [])
func set_member(slot, rdy) -> void: sink.call(""set_member"", [slot, rdy])
func want_seat(i) -> void: sink.call(""want_seat"", [i])
func want_nation(n) -> void: sink.call(""want_nation"", [n])
func send_chat(t) -> void: sink.call(""send_chat"", [t])
func set_seat(i, side, kind, who, level, user, nation = """") -> void: sink.call(""set_seat"", [i, side, kind, who, level, user, nation])
func set_rule(mode, a, b) -> void: sink.call(""set_rule"", [mode, a, b])
func set_room(map, seats, money, region) -> void: sink.call(""set_room"", [map, seats, money, region])
func kick_to_queue(i) -> void: sink.call(""kick_to_queue"", [i])
";

        static void Emit(string signal, Variant arg) => _bridge.EmitSignal(signal, arg);
        /// <summary>Короткие коды меню переводит само, свои сообщения показываем отдельной строкой.</summary>
        static void Status(string text)
        {
            var code = Regex.IsMatch(text, "^[a-z_:0-9]*$");
            Direct.Note(code ? "" : text);
            if (text != "") Emit("status", code ? text : "");
        }

        // ---------------------------------------------------------------- просьбы меню

        static Variant Call(string what, Godot.Collections.Array a)
        {
            try
            {
                switch (what)
                {
                    case "is_logged_in": return Name != "";
                    case "search": Search(); break;
                    case "create": Create(a); break;
                    case "join": Join(a[0].AsString(), a[1].AsString()); break;
                    case "watch": Status(Say.T("Бой уже идёт: войти можно, только если у тебя в нём есть место", "The battle is on: you can enter only if you have a seat in it")); break;
                    case "leave": Leave(); break;
                    case "start_game": if (_host) StartGame(); break;
                    // Решает только создатель
                    case "set_seat": if (_host) SetSeat(a[0].AsInt32(), a[1].AsString(), a[2].AsString(), a[3].AsString(), a[4].AsInt32(), a[5].AsString(), a[6].AsString()); break;
                    case "set_rule": if (_host) SetRule(a[0].AsString(), a[1].AsString(), a[2].AsString()); break;
                    case "set_room": if (_host) SetRoom(a[0].AsString(), a[1].AsInt32(), a[2].AsInt32(), a[3].AsString()); break;
                    case "kick_to_queue": if (_host) KickToQueue(a[0].AsInt32()); break;
                    // Может попросить каждый
                    case "set_member": Ask("ready", a[1].AsBool() ? "1" : "0"); break;
                    case "want_seat": Ask("seat", a[0].AsInt32().ToString()); break;
                    case "want_nation": Ask("nation", a[0].AsString()); break;
                    case "send_chat": Ask("chat", a[0].AsString()); break;
                }
            }
            catch (Exception e) { Log.Error(L.T("меню: ", "menu: ") + what, e); }
            return default;
        }

        static void Ask(string what, string value)
        {
            if (_room == null) return;
            if (_host) Do(_me, what, value);
            else _server?.Send(new Msg { T = "ask", A = new[] { what, value } });
        }

        internal static void Login(string name)
        {
            Name = Clean(name, 24);
            Callable.From(() => { Emit("status", "logged_in"); Emit("logged_in", _me); }).CallDeferred();
        }

        // ---------------------------------------------------------------- создатель

        static void Create(Godot.Collections.Array a)
        {
            if (_room != null || Name == "") return;
            if (!CardReady()) return;
            try { _listener = Link.Listen(Addresses.Port, Arrived); }
            catch (SocketException e)
            {
                Log.Warn(L.T("порт ", "port ") + Addresses.Port + L.T(" не открылся: ", " did not open: ") + e.Message);
                Status(Say.T($"Не удалось открыть порт {Addresses.Port}: он занят. Наверное, комната уже создана в другой копии игры",
                    $"Could not open port {Addresses.Port}: it is in use. Another copy of the game may already host a room"));
                return;
            }
            var seats = Math.Clamp(a[2].AsInt32(), 2, MaxSeats);
            _pass = a[3].AsString();
            _host = true; _told = false; _hostGone = false; _port = Addresses.Port;
            _secrets.Clear(); _lines.Clear();
            _room = new Room
            {
                Id = Guid.NewGuid().ToString("N"), Owner = _me, Name = Clean(a[0].AsString(), 40), Map = a[1].AsString(), Shared = a[4].AsBool(),
                Money = a[5].AsInt32(), Region = a[6].AsString(), Locked = _pass != "", Board = FreshBoard(seats),
                Members = { new Member { Id = _me, Name = Name, Since = Unix, Slot = 1 } },
            };
            if (_room.Name == "") _room.Name = Name;
            SetRule(a[7].AsString(), "", "");
            Log.Info(L.T($"комната создана, порт {_port}, мест {seats}", $"room created, port {_port}, seats {seats}"));
            Changed();
        }

        static List<Seat> FreshBoard(int seats) => Enumerable.Range(0, seats)
            .Select(i => i < seats / 2 ? "ua" : "rf").Select(s => new Seat { Side = s, Nation = s }).ToList();

        static void Arrived(Link l)
        {
            if (!_host || _room == null || _links.Count >= MaxLinks) { l.Close(); return; }
            _links[l] = _clock + 8;
            l.Begin(m => FromGuest(l, m), () => GuestGone(l));
        }

        static void FromGuest(Link l, Msg m)
        {
            if (!_host || _room == null || !_links.ContainsKey(l)) return;
            if (l.User == "") { if (m.T == "hi") Hello(l, m); else l.Close(); return; }
            switch (m.T)
            {
                case "ask": if (m.A?.Length == 2) Do(l.User, m.A[0], m.A[1]); break;
                case "line":
                    foreach (var old in _lines.Where(x => x.Value == l.User).Select(x => x.Key).ToArray()) _lines.Remove(old);
                    _lines[m.N] = l.User;
                    Direct.LineKnown(m.N, l.User);
                    break;
                case "bye": Out(l.User, true); l.User = ""; l.Close(); break;
            }
        }

        static void Hello(Link l, Msg m)
        {
            void No(string why, bool card = false) { _links.Remove(l); l.Bye(new Msg { T = "no", Why = why, Card = card ? _card.Result : null }); }

            if (!m.Join)
            {
                // Только посмотреть: что за комната и какие в ней моды. Кто внутри, не говорим.
                _links.Remove(l);
                var r = _room;
                l.Bye(new Msg { T = "info", Card = _card.Result, Room = new Room { Name = r.Name, Map = r.Map, Region = r.Region, Mode = r.Mode, TeamA = r.TeamA, TeamB = r.TeamB,
                    Locked = r.Locked, Started = r.Started, Shared = r.Shared, Money = r.Money,
                    Board = r.Board.Select(s => new Seat { Side = s.Side, Kind = s.Kind, Who = s.Who, Nation = s.Nation, Level = s.Level, User = s.User == m.User ? s.User : "" }).ToList() } });
                return;
            }
            if (Card.Diff(m.Card ?? new Card(), _card.Result).Count > 0) { Log.Info(L.T($"отказ {l.Address}: моды не совпадают", $"refused {l.Address}: the mods do not match")); No("mods", true); return; }
            if (!GoodId(m.User) || !GoodId(m.Secret) || m.User == _me) { No("id"); return; }
            if (_secrets.TryGetValue(m.User, out var s) && !Same(s, m.Secret)) { No("id"); return; }
            var back = _room.Board.Any(x => x.Who == "h" && x.User == m.User);
            if (_room.Locked && !Same(_pass, m.Pass) && !(back && s != null)) { No("password"); return; }
            if (_room.Started && !back) { No("started"); return; }
            if (_room.Members.Count >= MaxSeats + 8) { No("full"); return; }

            foreach (var old in _links.Keys.Where(x => x != l && x.User == m.User).ToArray()) { old.User = ""; _links.Remove(old); old.Close(); }
            _secrets[m.User] = m.Secret;
            l.User = m.User;
            _links[l] = double.MaxValue;
            var name = Clean(m.Name, 24);
            var who = _room.Members.FirstOrDefault(x => x.Id == m.User);
            if (who == null) _room.Members.Add(who = new Member { Id = m.User, Since = Unix, Slot = Enumerable.Range(1, 32).First(i => _room.Members.All(x => x.Slot != i)) });
            who.Name = name == "" ? "Player" : name;
            foreach (var x in _room.Board.Where(x => x.User == m.User)) x.Gone = 0;
            Log.Info(L.T($"вошёл {who.Name} ({l.Address}), моды совпадают", $"{who.Name} joined ({l.Address}), the mods match"));
            l.Send(new Msg { T = "room", Room = _room });
            Changed();
        }

        static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a ?? ""), Encoding.UTF8.GetBytes(b ?? ""));

        static void GuestGone(Link l)
        {
            _links.Remove(l);
            if (_host && _room != null && l.User != "") Out(l.User, false);
        }

        static void Out(string user, bool byChoice)
        {
            var m = _room.Members.FirstOrDefault(x => x.Id == user);
            if (m == null) return;
            _room.Members.Remove(m);
            Log.Info($"{m.Name}: {(byChoice ? L.T("вышел", "left") : L.T("связь пропала", "connection lost"))}");
            foreach (var s in _room.Board.Where(x => x.Who == "h" && x.User == user))
                if (_room.Started) s.Gone = Unix;       // место в бою остаётся за ним
                else { s.Who = "e"; s.User = ""; }
            Changed();
        }

        static void Do(string user, string what, string value)
        {
            var m = _room.Members.FirstOrDefault(x => x.Id == user);
            if (m == null || value == null) return;
            var mine = _room.Board.FirstOrDefault(x => x.Who == "h" && x.User == user);
            switch (what)
            {
                case "chat":
                    value = Clean(value, 140);
                    if (value == "") return;
                    _room.Chat.Add(new Line { T = Unix, N = _room.Chat.Count == 0 ? 1 : _room.Chat[^1].N + 1, User = user, Who = m.Name, Text = value });
                    if (_room.Chat.Count > 60) _room.Chat.RemoveAt(0);
                    break;
                case "ready": m.Ready = value == "1"; break;
                case "seat":
                    if (_room.Started || !int.TryParse(value, out var i) || i < 0 || i >= _room.Board.Count) return;
                    var to = _room.Board[i];
                    if (to.Who != "e" || to.Kind != "o") return;
                    if (mine != null) { mine.Who = "e"; mine.User = ""; }
                    to.Who = "h"; to.User = user;
                    break;
                case "nation":
                    if (_room.Started || mine == null) return;
                    mine.Nation = Fit(mine.Side, value);
                    break;
                default: return;
            }
            Changed();
        }

        // Ополчение и Балтия открываются через вход на сервер игры. Без него они закрыты и здесь.
        static string Fit(string side, string nation)
        {
            if (nation is not ("ua" or "rf")) nation = side;
            return _room.Mode switch { "nations" => side == "ua" ? _room.TeamA : _room.TeamB, "allies" => side, _ => nation };
        }

        static void SetRule(string mode, string a, string b)
        {
            if (_room.Started) return;
            _room.Mode = mode is "nations" or "allies" ? mode : "free";
            static string One(string v, string d) => v is "ua" or "rf" ? v : d;
            _room.TeamA = _room.Mode == "allies" ? "west" : One(a, "ua");
            _room.TeamB = _room.Mode == "allies" ? "east" : One(b, "rf");
            foreach (var s in _room.Board) s.Nation = Fit(s.Side, s.Nation);
            Changed();
        }

        static void SetSeat(int i, string side, string kind, string who, int level, string user, string nation)
        {
            if (_room.Started || i < 0 || i >= _room.Board.Count) return;
            if (who == "h")
            {
                if (_room.Members.All(x => x.Id != user)) return;
                foreach (var x in _room.Board.Where(x => x.Who == "h" && x.User == user)) { x.Who = "e"; x.User = ""; }
            }
            else user = "";
            var s = _room.Board[i];
            s.Side = side == "rf" ? "rf" : "ua"; s.Kind = kind == "c" ? "c" : "o"; s.Who = who is "h" or "a" ? who : "e";
            s.Level = Math.Clamp(level, 0, 3); s.User = user; s.Gone = 0;
            s.Nation = Fit(s.Side, nation == "" ? s.Nation : nation);
            Changed();
        }

        static void SetRoom(string map, int seats, int money, string region)
        {
            if (_room.Started) return;
            (_room.Map, _room.Money, _room.Region) = (map, money, region);
            foreach (var m in _room.Members) m.Ready = false;       // условия новые, согласие старое не годится
            seats = Math.Clamp(seats, 2, MaxSeats);
            if (seats != _room.Board.Count)
            {
                var fresh = FreshBoard(seats);
                foreach (var side in new[] { "ua", "rf" })
                    foreach (var (n, o) in fresh.Where(x => x.Side == side).Zip(_room.Board.Where(x => x.Side == side)).ToArray())
                        fresh[fresh.IndexOf(n)] = o;
                _room.Board = fresh;
            }
            Changed();
        }

        static void KickToQueue(int i)
        {
            if (_room.Started || i < 0 || i >= _room.Board.Count) return;
            var s = _room.Board[i];
            if (s.Who != "h" || s.User == _me) return;
            s.Who = "e"; s.User = "";
            Changed();
        }

        static void StartGame()
        {
            if (_room.Started) return;
            _room.Started = true;
            Log.Info(L.T("бой начат, людей: ", "battle started, players: ") + _room.Board.Count(x => x.Who == "h"));
            Broadcast();
            Publish();
        }

        static void Changed() { _dirty = true; }

        static void Broadcast()
        {
            _dirty = false; _sendAt = _clock + 0.1;
            foreach (var l in _links.Keys.Where(x => x.User != "").ToArray()) l.Send(new Msg { T = "room", Room = _room });
        }

        // ---------------------------------------------------------------- гость

        static bool CardReady()
        {
            if (_card.IsCompletedSuccessfully) return true;
            Status(_card.IsFaulted ? Say.T("Не удалось проверить свои моды, подробности в log.txt", "Could not check your mods, see log.txt")
                : Say.T("Проверяю моды, попробуй через пару секунд", "Checking the mods, try again in a couple of seconds"));
            return false;
        }

        /// <summary>Спрашивает компьютер друга, есть ли там комната.</summary>
        static async Task<Msg> Look(string address)
        {
            if (!Addresses.Parse(address, out var host, out var port)) return null;
            var answer = new TaskCompletionSource<Msg>();
            var l = await Link.Dial(host, port, 4000);
            l.Begin(m => answer.TrySetResult(m), () => answer.TrySetResult(null));
            l.Send(new Msg { T = "hi", User = _me });
            var m = await Task.WhenAny(answer.Task, Task.Delay(5000)) == answer.Task ? answer.Task.Result : null;
            l.Close();
            return m?.T == "info" && m.Room != null ? m : null;
        }

        static bool _searching;

        static void Search()
        {
            if (_room != null || _searching || !_card.IsCompletedSuccessfully) return;
            _searching = true;
            var asked = _addresses.ToArray();
            Task.WhenAll(asked.Select(a => Task.Run(async () => { try { return (a, m: await Look(a)); } catch { return (a, m: null); } })))
                .ContinueWith(t => Link.Post(() =>
                {
                    _searching = false;
                    if (_room != null) return;
                    var list = new Godot.Collections.Array();
                    foreach (var (a, m) in t.Result) if (m != null) list.Add(Summary(m.Room, a, Card.Diff(_card.Result, m.Card).Count > 0));
                    Emit("status", "found:" + list.Count);
                    Emit("rooms_found", list);
                }));
        }

        static Godot.Collections.Dictionary Summary(Room r, string id, bool other)
        {
            Godot.Collections.Array Nations(string side) => new(r.Board.Where(s => s.Side == side && s.Who != "e").Select(s => s.Nation).Distinct().Select(x => (Variant)x));
            var people = r.Board.Count(s => s.Who == "h");
            return new()
            {
                ["id"] = id, ["name"] = r.Name, ["map"] = r.Map, ["region"] = r.Region, ["locked"] = r.Locked, ["shared"] = r.Shared, ["started"] = r.Started,
                ["players"] = people, ["slots"] = people + r.Board.Count(s => s.Who == "e" && s.Kind != "c"),
                ["nations_a"] = Nations("ua"), ["nations_b"] = Nations("rf"),
                ["mine"] = r.Board.Any(s => s.Who == "h" && s.User == _me),
                ["ver"] = other ? Say.T("другие моды", "other mods") : _card.Result.Game, ["other_version"] = other,
            };
        }

        /// <summary>Кнопка «Подключиться» в меню: сначала смотрим, что за комната, потом входим.</summary>
        internal static void Connect(string address, Action<string> askPassword)
        {
            if (_room != null || !CardReady()) return;
            address = (address ?? "").Trim();
            if (!Addresses.Parse(address, out var host, out _) || Gate.IsServer(host))
            {
                Status(Say.T("Нужен адрес друга, например 26.10.20.30", "Enter your friend's address, for example 26.10.20.30"));
                return;
            }
            var mine = ++_try;
            Status(Say.T("Подключаюсь к ", "Connecting to ") + address + "…");
            Task.Run(async () => { try { return await Look(address); } catch (Exception e) { Log.Info(L.T("соединение с ", "connection to ") + address + L.T(" не вышло: ", " failed: ") + e.GetType().Name + ": " + e.Message); return null; } }).ContinueWith(t => Link.Post(() =>
            {
                if (mine != _try || _room != null) return;
                var m = t.Result;
                if (m == null) { Status(NoAnswer(address)); return; }
                Remember(address);
                var diff = Card.Diff(_card.Result, m.Card);
                if (diff.Count > 0) Status(Mismatch(diff));
                else if (m.Room.Locked && !m.Room.Started) { Status(""); askPassword(address); }
                else Join(address, "");
            }));
        }

        static string NoAnswer(string a) => Say.T(
            $"{a} не отвечает. Проверь: друг создал комнату и показал тебе этот адрес, вы в одной сети (домашней или Radmin VPN), брандмауэр у друга пропускает игру",
            $"{a} does not answer. Check that your friend has created a room and gave you this address, that you are on the same network (home or Radmin VPN), and that your friend's firewall lets the game through");

        static string Mismatch(List<string> diff)
        {
            Log.Info(L.T("войти нельзя: ", "cannot join: ") + string.Join("; ", diff));
            return Say.T("Войти нельзя, моды должны быть одинаковыми:", "Cannot join, the mods must be the same:") + "\n" + string.Join("\n", diff.Take(12).Select(x => "• " + x))
                + (diff.Count > 12 ? Say.T($"\nи ещё {diff.Count - 12}", $"\nand {diff.Count - 12} more") : "");
        }

        static void Remember(string address)
        {
            _addresses.RemoveAll(x => x.Equals(address, StringComparison.OrdinalIgnoreCase));
            _addresses.Insert(0, address);
            if (_addresses.Count > MaxAddresses) _addresses.RemoveRange(MaxAddresses, _addresses.Count - MaxAddresses);
            try { File.WriteAllText(AddressFile, JsonSerializer.Serialize(_addresses)); } catch { }
        }

        internal static string LastAddress => _addresses.FirstOrDefault() ?? "";

        static void Join(string address, string pass)
        {
            if (_room != null || _dialing || !CardReady() || !Addresses.Parse(address, out _address, out _port)) return;
            _pass = pass ?? "";
            Status("joining");
            Dial(++_try);
        }

        static void Dial(int mine)
        {
            _dialing = true;
            var (host, port) = (_address, _port);
            Task.Run(async () => { try { return await Link.Dial(host, port, 5000); } catch (Exception e) { Log.Info(L.T("соединение с ", "connection to ") + host + L.T(" не вышло: ", " failed: ") + e.GetType().Name + ": " + e.Message); return null; } }).ContinueWith(t => Link.Post(() =>
            {
                _dialing = false;
                var l = t.Result;
                if (mine != _try) { l?.Close(); return; }
                if (l == null)
                {
                    if (_room == null) Status(NoAnswer(_address)); else _redialAt = _clock + 2;
                    return;
                }
                _server = l;
                l.Begin(m => FromHost(l, m), () => HostLost(l));
                l.Send(new Msg { T = "hi", Join = true, Card = _card.Result, User = _me, Secret = _secret, Name = Name, Pass = _pass });
                if (_room != null && _myLine != 0) l.Send(new Msg { T = "line", N = _myLine });      // вернулись в идущий бой
            }));
        }

        static void FromHost(Link l, Msg m)
        {
            if (l != _server) return;
            if (m.T == "room" && Sound(m.Room))
            {
                if (_room == null) { _host = false; _told = false; _hostGone = false; _myLine = 0; Log.Info(L.T($"вошёл в комнату {_address}:{_port}, моды совпадают", $"joined the room {_address}:{_port}, the mods match")); }
                _room = m.Room;
                Publish();
            }
            else if (m.T == "no") Refused(m);
        }

        static bool Sound(Room r) => r != null && GoodId(r.Owner) && r.Board is { Count: >= 2 and <= MaxSeats } && r.Members != null && r.Chat != null && r.Map != null
            && r.Board.All(s => s != null && s.User != null && s.Side != null) && r.Members.All(x => x?.Id != null && x.Name != null) && (_room == null || _room.Owner == r.Owner);

        static void Refused(Msg m)
        {
            Log.Info(L.T("создатель комнаты: ", "room host: ") + m.Why);
            if (InBattle && m.Why == "closed") { _hostGone = true; DropServer(); Direct.HostLeft(); return; }
            var text = m.Why switch
            {
                "mods" => m.Card == null ? "wrong_version" : Mismatch(Card.Diff(_card.Result, m.Card)),
                "password" => "wrong_password",
                "started" => Say.T("Бой уже идёт, и твоего места в нём нет", "The battle is on and you have no seat in it"),
                "full" => Say.T("В комнате нет мест", "The room is full"),
                "closed" => Say.T("Создатель закрыл комнату", "The host has closed the room"),
                _ => "join_failed",
            };
            Forget();
            Status(text);
        }

        static void HostLost(Link l)
        {
            if (l != _server) return;
            _server = null;
            if (_room == null) { Status("join_failed"); return; }
            if (InBattle) { if (!_hostGone) _redialAt = _clock + 1; return; }       // сам бой идёт по другому соединению
            Forget();
            Status(Say.T("Связь с создателем комнаты пропала", "The connection to the host is lost"));
        }

        static void DropServer() { var l = _server; _server = null; l?.Close(); }

        /// <summary>Забыть комнату и сказать об этом меню.</summary>
        static void Forget()
        {
            _try++; _dialing = false;
            DropServer();
            var had = _room != null;
            _room = null; _told = false; _myLine = 0; _redialAt = 0;
            if (had) Emit("room_changed", new Godot.Collections.Dictionary());
        }

        internal static void Leave()
        {
            if (_room == null) { _try++; DropServer(); return; }
            Log.Info(L.T("выход из комнаты", "left the room"));
            if (_host)
            {
                _room = null; _host = false; _told = false;
                try { _listener?.Stop(); } catch { }
                _listener = null;
                foreach (var l in _links.Keys.ToArray()) { l.User = ""; l.Bye(new Msg { T = "no", Why = "closed" }); }
                _links.Clear(); _lines.Clear(); _secrets.Clear();
                Emit("room_changed", new Godot.Collections.Dictionary());
                return;
            }
            var s = _server; _server = null;
            s?.Bye(new Msg { T = "bye" });
            Forget();
        }

        // ---------------------------------------------------------------- бой

        /// <summary>Гость открыл соединение боя: говорим создателю, какой у него номер.</summary>
        internal static void MyLine(int id) { _myLine = id; _server?.Send(new Msg { T = "line", N = id }); }

        internal static string UserOfLine(int id) => _lines.GetValueOrDefault(id);

        // ---------------------------------------------------------------- каждый кадр

        internal static void Update(double delta)
        {
            _clock += delta;
            Link.Pump();
            if (_room == null) return;
            if (_host)
            {
                foreach (var l in _links.Where(x => x.Value < _clock).Select(x => x.Key).ToArray()) { _links.Remove(l); l.Close(); }
                if (_dirty && _clock >= _sendAt) { Broadcast(); Publish(); }
            }
            else if (InBattle && !_hostGone && _server == null && !_dialing && _clock >= _redialAt) Dial(_try);
        }

        static void Publish()
        {
            var r = _room;
            var seated = r.Board.Where(s => s.Who == "h").Select(s => s.User).ToHashSet();
            Godot.Collections.Dictionary Of(Member m) => new()
            {
                ["id"] = m.Id, ["since"] = m.Since, ["want"] = -1, ["name"] = m.Name, ["acc"] = "", ["slot"] = m.Slot, ["ready"] = m.Ready,
                ["owner"] = m.Id == r.Owner, ["me"] = m.Id == _me, ["watch"] = false,
            };
            var d = Summary(r, r.Id, false);
            d["members"] = new Godot.Collections.Array(r.Members.Select(m => (Variant)Of(m)));
            d["queue"] = new Godot.Collections.Array(r.Members.Where(m => !seated.Contains(m.Id)).OrderBy(m => m.Since).Select(m => (Variant)Of(m)));
            d["board"] = new Godot.Collections.Array(r.Board.Select(s => (Variant)new Godot.Collections.Dictionary
            {
                ["side"] = s.Side, ["kind"] = s.Kind, ["who"] = s.Who, ["level"] = s.Level, ["user"] = s.User, ["gone"] = s.Gone, ["nation"] = s.Nation,
            }));
            d["chat"] = new Godot.Collections.Array(r.Chat.Select(c => (Variant)new Godot.Collections.Dictionary
            {
                ["t"] = c.T, ["n"] = c.N, ["who"] = c.Who, ["me"] = c.User == _me, ["text"] = c.Text,
            }));
            d["seats"] = r.Board.Count; d["money"] = r.Money; d["mode"] = r.Mode; d["netmode"] = "lock"; d["team_a"] = r.TeamA; d["team_b"] = r.TeamB;
            d["i_own"] = _host; d["owner_id"] = r.Owner; d["clock"] = r.Started ? r.Owner : ""; d["my_id"] = _me; d["watch"] = false;

            if (r.Started && !_told && !_host && !seated.Contains(_me)) { Leave(); Status("queue_dropped"); return; }
            Emit("room_changed", d);
            if (r.Started && !_told) { _told = true; Emit("game_started", d); }
        }
    }
}
