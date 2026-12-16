using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace FrontLoader
{
    /// <summary>Что именно запущено у игрока. Карточки двух игроков должны совпасть полностью.</summary>
    public sealed class Card
    {
        public const int Protocol = 1;
        public int Proto { get; set; }
        public string Loader { get; set; } = "";
        public string Game { get; set; } = "";
        public string GameHash { get; set; } = "";
        public List<Entry> Mods { get; set; } = new();

        public sealed class Entry
        {
            public string Id { get; set; } = "";
            public string Name { get; set; } = "";
            public string Version { get; set; } = "";
            public string Hash { get; set; } = "";
            public bool Ok { get; set; }
        }

        static readonly string[] Junk = { ".log", ".pdb", ".md" };

        internal static Card Make(string game, string gameDll, IEnumerable<ModInfo> mods)
        {
            var card = new Card { Proto = Protocol, Loader = typeof(Card).Assembly.GetName().Version.ToString(3), Game = game };
            using (var f = File.OpenRead(gameDll)) card.GameHash = Convert.ToHexString(SHA256.HashData(f))[..16];
            foreach (var m in mods)
                card.Mods.Add(new Entry { Id = m.Id, Name = m.Name, Version = m.Version, Ok = m.Errors.Count == 0, Hash = HashFolder(m.Folder) });
            return card;
        }

        /// <summary>Отпечаток папки мода вместе с настройками: настройки тоже меняют бой.</summary>
        internal static string HashFolder(string folder)
        {
            using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                .Select(p => (path: p, rel: Path.GetRelativePath(folder, p).Replace('\\', '/').ToLowerInvariant()))
                .Where(x => !Junk.Contains(Path.GetExtension(x.rel)) && !x.rel.Split('/').Any(s => s.StartsWith('.') || s is "bin" or "obj" or "thumbs.db" or "desktop.ini"))
                .OrderBy(x => x.rel, StringComparer.Ordinal);
            foreach (var (path, rel) in files)
            {
                all.AppendData(Encoding.UTF8.GetBytes(rel + "\n"));
                using var f = File.OpenRead(path);
                all.AppendData(SHA256.HashData(f));
            }
            return Convert.ToHexString(all.GetHashAndReset())[..16];
        }

        /// <summary>Чем моя карточка отличается от карточки создателя комнаты. Пустой список: играть можно.</summary>
        internal static List<string> Diff(Card me, Card host)
        {
            var d = new List<string>();
            static string Show(Entry m) => m.Version == "" ? m.Name : m.Name + " " + m.Version;
            if (host == null || me.Proto != host.Proto || me.Loader != host.Loader)
                d.Add(Say.T($"разные версии лоадера: у тебя {me.Loader}, у создателя {host?.Loader}", $"different loader versions: yours {me.Loader}, the host's {host?.Loader}"));
            if (host == null) return d;
            if (me.Game != host.Game || me.GameHash != host.GameHash)
                d.Add(Say.T($"разные версии игры: у тебя {me.Game}, у создателя {host.Game}", $"different game versions: yours {me.Game}, the host's {host.Game}"));

            Entry Find(Card c, string id) => c.Mods.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            foreach (var h in host.Mods)
            {
                var m = Find(me, h.Id);
                if (m == null) d.Add(Say.T("у тебя нет мода: ", "you do not have the mod: ") + Show(h));
                else if (m.Version != h.Version) d.Add(Say.T($"разные версии мода {h.Name}: у тебя {m.Version}, у создателя {h.Version}", $"different versions of {h.Name}: yours {m.Version}, the host's {h.Version}"));
                else if (m.Hash != h.Hash) d.Add(Say.T("отличаются файлы или настройки мода: ", "files or settings differ in the mod: ") + Show(h));
                else if (!m.Ok) d.Add(Say.T("у тебя мод загрузился с ошибкой: ", "the mod failed to load on your side: ") + Show(h));
                else if (!h.Ok) d.Add(Say.T("у создателя мод загрузился с ошибкой: ", "the mod failed to load on the host's side: ") + Show(h));
            }
            foreach (var m in me.Mods.Where(m => Find(host, m.Id) == null))
                d.Add(Say.T("лишний мод, у создателя его нет: ", "extra mod, the host does not have it: ") + Show(m));
            if (d.Count == 0 && !me.Mods.Select(m => m.Id.ToLowerInvariant()).SequenceEqual(host.Mods.Select(m => m.Id.ToLowerInvariant())))
                d.Add(Say.T("разный порядок модов, нужен такой: ", "different mod order, it should be: ") + string.Join(", ", host.Mods.Select(m => m.Name)));
            return d;
        }
    }

    public sealed class Seat
    {
        public string Side { get; set; } = "ua";
        public string Kind { get; set; } = "o";      // o открыто, c закрыто
        public string Who { get; set; } = "e";       // e пусто, h человек, a компьютер
        public int Level { get; set; } = 1;
        public string User { get; set; } = "";
        public long Gone { get; set; }
        public string Nation { get; set; } = "ua";
    }

    public sealed class Member
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public long Since { get; set; }
        public int Slot { get; set; }
        public bool Ready { get; set; }
    }

    public sealed class Line
    {
        public long T { get; set; }
        public int N { get; set; }
        public string User { get; set; } = "";
        public string Who { get; set; } = "";
        public string Text { get; set; } = "";
    }

    public sealed class Room
    {
        public string Id { get; set; } = "";
        public string Owner { get; set; } = "";
        public string Name { get; set; } = "";
        public string Map { get; set; } = "0:0";
        public string Region { get; set; } = "";
        public string Mode { get; set; } = "free";
        public string TeamA { get; set; } = "ua";
        public string TeamB { get; set; } = "rf";
        public int Money { get; set; }
        public bool Shared { get; set; }
        public bool Locked { get; set; }
        public bool Started { get; set; }
        public List<Seat> Board { get; set; } = new();
        public List<Member> Members { get; set; } = new();
        public List<Line> Chat { get; set; } = new();
    }

    /// <summary>Одно сообщение между лоадерами.</summary>
    public sealed class Msg
    {
        public string T { get; set; } = "";
        public bool Join { get; set; }
        public Card Card { get; set; }
        public Room Room { get; set; }
        public string User { get; set; }
        public string Secret { get; set; }
        public string Name { get; set; }
        public string Pass { get; set; }
        public string Why { get; set; }
        public string[] A { get; set; }
        public int N { get; set; }
    }

    /// <summary>
    /// TCP-соединение между лоадерами. Живёт в фоне: когда игра надолго замирает на загрузке боя,
    /// связь не рвётся. События приходят в главный поток через <see cref="Pump"/>.
    /// </summary>
    internal sealed class Link
    {
        const int MaxSize = 512 * 1024, MaxPerSecond = 60;
        static readonly TimeSpan Silence = TimeSpan.FromSeconds(25);
        static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, MaxDepth = 16 };
        static readonly System.Collections.Concurrent.ConcurrentQueue<Action> Events = new();

        readonly Socket _sock;
        readonly Channel<byte[]> _out = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.Wait });
        readonly CancellationTokenSource _stop = new();
        int _closed;

        internal Action<Msg> Got;
        internal Action Closed;
        internal string User = "";          // кто это, после проверки
        internal IPAddress Address => (_sock.RemoteEndPoint as IPEndPoint)?.Address;

        Link(Socket s) { _sock = s; s.NoDelay = true; }

        internal static void Pump() { for (var i = 0; i < 500 && Events.TryDequeue(out var a); i++) a(); }
        internal static void Post(Action a) => Events.Enqueue(a);

        void Run()
        {
            _ = Task.Run(Read);
            _ = Task.Run(Write);
            _ = Task.Run(async () => { while (!_stop.IsCancellationRequested) { await Task.Delay(4000); Send(new Msg { T = "ping" }); } });
        }

        internal void Send(Msg m)
        {
            if (_closed != 0) return;
            var body = JsonSerializer.SerializeToUtf8Bytes(m, Json);
            var buf = new byte[body.Length + 4];
            BinaryPrimitives.WriteInt32LittleEndian(buf, body.Length);
            body.CopyTo(buf, 4);
            if (!_out.Writer.TryWrite(buf)) Close();        // не успевает читать: считаем, что связи нет
        }

        /// <summary>Последнее сообщение, затем закрыть.</summary>
        internal void Bye(Msg m) { Send(m); _out.Writer.TryComplete(); _ = Task.Delay(1500).ContinueWith(_ => Close()); }

        internal void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            _stop.Cancel();
            try { _sock.Dispose(); } catch { }
            Post(() => Closed?.Invoke());
        }

        async Task Write()
        {
            try
            {
                await foreach (var b in _out.Reader.ReadAllAsync(_stop.Token))
                    for (var at = 0; at < b.Length;) at += await _sock.SendAsync(b.AsMemory(at), SocketFlags.None, _stop.Token);
                _sock.Shutdown(SocketShutdown.Send);
            }
            catch { Close(); }
        }

        async Task Fill(byte[] b)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(Silence);
            for (var at = 0; at < b.Length;)
            {
                var n = await _sock.ReceiveAsync(b.AsMemory(at), SocketFlags.None, limit.Token);
                if (n == 0) throw new EndOfStreamException();
                at += n;
            }
        }

        async Task Read()
        {
            try
            {
                var head = new byte[4];
                long second = 0; var count = 0;
                while (true)
                {
                    await Fill(head);
                    var size = BinaryPrimitives.ReadInt32LittleEndian(head);
                    if (size is < 2 or > MaxSize) throw new InvalidDataException();
                    var body = new byte[size];
                    await Fill(body);
                    var now = Environment.TickCount64 / 1000;
                    if (now != second) { second = now; count = 0; }
                    if (++count > MaxPerSecond) throw new InvalidDataException();
                    var m = JsonSerializer.Deserialize<Msg>(body, Json);
                    // последние сообщения важны, даже если другая сторона уже закрыла соединение
                    if (m != null && m.T != "ping") Post(() => { if (_closed == 0 || m.T is "no" or "info" or "bye") Got?.Invoke(m); });
                }
            }
            catch { Close(); }
        }

        internal static async Task<Link> Dial(string host, int port, int ms)
        {
            using var limit = new CancellationTokenSource(ms);
            var ip = await Gate.Permit(host, port, limit.Token);
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try { await s.ConnectAsync(new IPEndPoint(ip, port), limit.Token); }
            catch { s.Dispose(); throw; }
            return new Link(s);
        }

        /// <summary>Запускает обмен. Отдельно от Dial, чтобы успеть подписаться на события.</summary>
        internal Link Begin(Action<Msg> got, Action closed) { Got = got; Closed = closed; Run(); return this; }

        /// <summary>Слушает порт и отдаёт новые соединения в главный поток.</summary>
        internal static TcpListener Listen(int port, Action<Link> taken)
        {
            var l = new TcpListener(IPAddress.Any, port);
            l.ExclusiveAddressUse = true;
            l.Start(8);
            _ = Task.Run(async () =>
            {
                try { while (true) { var s = await l.AcceptSocketAsync(); Post(() => taken(new Link(s))); } }
                catch { }       // порт закрыт
            });
            return l;
        }
    }

    internal static class Addresses
    {
        internal const int Port = 24777;

        internal static bool Parse(string text, out string host, out int port)
        {
            host = (text ?? "").Trim(); port = Port;
            var i = host.LastIndexOf(':');
            if (i >= 0)
            {
                if (!int.TryParse(host[(i + 1)..], out port) || port is < 1 or > 65535) return false;
                host = host[..i];
            }
            return host.Length is > 0 and < 254 && Uri.CheckHostName(host) is UriHostNameType.IPv4 or UriHostNameType.Dns;
        }

        /// <summary>Адреса этого компьютера, которые можно дать другу. Наружу никаких запросов не делается.</summary>
        internal static List<(string ip, string kind)> Mine()
        {
            var list = new List<(string ip, string kind, int rank)>();
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var p = n.GetIPProperties();
                    var title = (n.Name + " " + n.Description).ToLowerInvariant();
                    var vpn = new[] { "Radmin", "ZeroTier", "Hamachi", "Tailscale" }.FirstOrDefault(v => title.Contains(v.ToLowerInvariant()));
                    var gate = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    if (vpn == null && !gate) continue;         // виртуальные адаптеры без выхода другу не помогут
                    foreach (var a in p.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork))
                        if (!a.Address.ToString().StartsWith("169.254."))
                            list.Add((a.Address.ToString(), vpn ?? Say.T("домашняя сеть", "home network"), vpn != null ? 0 : 1));
                }
            }
            catch { }
            return list.OrderBy(x => x.rank).Select(x => (x.ip, x.kind)).ToList();
        }
    }
}
