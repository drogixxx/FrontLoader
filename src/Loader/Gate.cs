using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;

namespace FrontLoader
{
    /// <summary>
    /// Общий запрет на исходящие соединения: и для игры, и для модов. По умолчанию нельзя никуда,
    /// даже на свой же компьютер (там может стоять прокси). Можно только на адрес друга, который вписал сам игрок.
    /// </summary>
    internal static class Gate
    {
        const BindingFlags Public = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        static readonly string[] Online = { "EOSSDK", "libeosg", "libgodotsteam", "steam_api" };     // Epic и Steam
        static readonly ModLog Log = new(L.T("сеть", "network"));
        static readonly ConcurrentDictionary<string, IPAddress> Friend = new(StringComparer.OrdinalIgnoreCase);
        static readonly ConcurrentDictionary<(IPAddress, int), bool> Open = new();                    // адрес вместе с портом
        static readonly ConcurrentDictionary<string, bool> Told = new();
        static string _server = "";

        /// <summary>До запуска движка: запреты в .NET.</summary>
        internal static void Install(Harmony h)
        {
            // .NET: всё, чему можно назвать адрес, в том числе HttpClient
            var n = 0;
            foreach (var m in typeof(Socket).GetMethods(Public).Where(m => m.Name is "Connect" or "ConnectAsync" or "BeginConnect" or "SendTo" or "SendToAsync" or "BeginSendTo"))
            {
                var at = Array.FindIndex(m.GetParameters(), p => p.ParameterType == typeof(EndPoint) || p.ParameterType == typeof(SocketAsyncEventArgs) || p.ParameterType == typeof(SocketAddress)
                    || p.ParameterType == typeof(IPAddress) || p.ParameterType == typeof(IPAddress[]) || p.ParameterType == typeof(string));
                if (at < 0) throw new MissingMemberException(L.T("незнакомый способ соединения ", "unknown connection method ") + m);
                h.Patch(m, prefix: new HarmonyMethod(typeof(Gate), "At" + at));
                n++;
            }
            if (n < 12) throw new MissingMemberException(L.T("найдены не все способы соединения", "not all connection methods were found"));
        }

        /// <summary>Движок готов, моды ещё не загружены: запреты в Godot. Раньше трогать его классы нельзя, игра падает.</summary>
        internal static void InstallGodot(Assembly game, Harmony h)
        {
            var url = (string)AccessTools.PropertyGetter(game.GetType("GroundIn.Net.AuthClient", true), "Server")?.Invoke(null, null);
            _server = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : throw new MissingMemberException(L.T("не найден адрес сервера игры", "the game server address was not found"));

            foreach (var (type, method) in new[] { (typeof(HttpRequest), "Request"), (typeof(HttpRequest), "RequestRaw"), (typeof(Godot.HttpClient), "ConnectToHost"),
                (typeof(StreamPeerTcp), "ConnectToHost"), (typeof(PacketPeerUdp), "ConnectToHost"), (typeof(PacketPeerUdp), "SetDestAddress"), (typeof(WebSocketPeer), "ConnectToUrl") })
            {
                var all = type.GetMethods(Public).Where(m => m.Name == method && m.ReturnType == typeof(Error)).ToArray();
                if (all.Length == 0) throw new MissingMemberException(L.T("нет метода ", "no method ") + type.Name + "." + method);
                foreach (var m in all) h.Patch(m, prefix: new HarmonyMethod(typeof(Gate), nameof(NoGodot)));
            }
            foreach (var m in typeof(ENetMultiplayerPeer).GetMethods(Public).Where(m => m.Name == "CreateClient")) h.Patch(m, prefix: new HarmonyMethod(typeof(Gate), nameof(EnetError)));
            foreach (var m in typeof(ENetConnection).GetMethods(Public).Where(m => m.Name == "ConnectToHost")) h.Patch(m, prefix: new HarmonyMethod(typeof(Gate), nameof(EnetPeer)));
        }

        /// <summary>Библиотек Epic и Steam в процессе быть не должно, иначе они свяжутся с сетью сами.</summary>
        internal static void Verify()
        {
            using var me = Process.GetCurrentProcess();
            var found = me.Modules.Cast<ProcessModule>().Select(m => m.ModuleName).Where(m => Online.Any(o => m.StartsWith(o, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (found.Length > 0) throw new InvalidOperationException(L.T("загружены сетевые библиотеки: ", "network libraries are loaded: ") + string.Join(", ", found) + L.T(". Запускай игру через FrontLoader.exe", ". Start the game through FrontLoader.exe"));

            // Проба: соединение без разрешения обязано получить отказ
            Told["127.0.0.1:9"] = true;       // это мы сами, в журнал не пишем
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { Blocking = false };
            try { s.Connect(new IPEndPoint(IPAddress.Loopback, 9)); }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.AccessDenied) { return; }
            catch (SocketException) { }
            throw new InvalidOperationException(L.T("запрет соединений не подействовал", "the connection block did not work"));
        }

        /// <summary>Игрок сам вписал адрес друга. Сервер игры другом быть не может.</summary>
        internal static async Task<IPAddress> Permit(string host, int port, CancellationToken stop)
        {
            if (!IPAddress.TryParse(host, out var ip)) ip = (await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, stop)).First();
            if (IsServer(host) || IsServer(ip.ToString())) throw new InvalidOperationException(L.T("это адрес сервера игры", "this is the game server address"));
            Friend[host] = ip;
            Open[(ip, port)] = true;
            return ip;
        }

        internal static bool IsServer(string host) => host.Equals(_server, StringComparison.OrdinalIgnoreCase);
        internal static string Ip(string host) => Friend.TryGetValue(host, out var ip) ? ip.ToString() : throw new InvalidOperationException(L.T("адрес не разрешён: ", "address not allowed: ") + host);

        static bool Good(object to) => to switch
        {
            IPEndPoint p => Open.ContainsKey((p.Address.IsIPv4MappedToIPv6 ? p.Address.MapToIPv4() : p.Address, p.Port)),
            SocketAsyncEventArgs a => Good(a.RemoteEndPoint),
            _ => false,         // имя или адрес без порта: сам лоадер так не соединяется
        };

        static void Check(object to)
        {
            if (Good(to)) return;
            Tell(to is SocketAsyncEventArgs a ? a.RemoteEndPoint?.ToString() : to?.ToString());
            throw new SocketException((int)SocketError.AccessDenied);
        }

        static void Tell(string to) { if (Told.Count < 50 && Told.TryAdd(to ?? "?", true)) Log.Info(L.T("соединение не пущено: ", "connection blocked: ") + to); }

        static void At0(object __0) => Check(__0);
        static void At1(object __1) => Check(__1);
        static void At2(object __2) => Check(__2);
        static void At3(object __3) => Check(__3);
        static void At4(object __4) => Check(__4);

        static bool NoGodot(MethodBase __originalMethod, ref Error __result) { Tell("Godot " + __originalMethod.DeclaringType.Name); __result = Error.Unavailable; return false; }
        static bool EnetOk(string to, int port) { if (IPAddress.TryParse(to, out var ip) && Good(new IPEndPoint(ip, port))) return true; Tell(to + ":" + port); return false; }
        static bool EnetError(string __0, int __1, ref Error __result) { if (EnetOk(__0, __1)) return true; __result = Error.Unavailable; return false; }
        static bool EnetPeer(string __0, int __1, ref ENetPacketPeer __result) { if (EnetOk(__0, __1)) return true; __result = null; return false; }
    }
}
