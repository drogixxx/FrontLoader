using System;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;

namespace FrontLoader
{
    /// <summary>
    /// Модовая игра не попадает ни на сервер разработчика, ни в общие комнаты: эти пути закрыты всегда.
    /// Открыт только прямой бой с друзьями, у которых такие же моды (см. <see cref="Friends"/>). Античит не тронут.
    /// Если хоть один запрет не встал (например, игра обновилась), запуск останавливается.
    /// </summary>
    internal static class Offline
    {
        internal static bool Refused;
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        sealed class Wall : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) =>
                Task.FromException<HttpResponseMessage>(new HttpRequestException(L.T("сеть отключена: игра запущена с модами", "the network is off: the game is running with mods")));
        }

        internal static void Install(Assembly game)
        {
            var h = new Harmony("frontloader.offline");
            void Block(string type, string method, string prefix)
            {
                var t = game.GetType(type) ?? throw new MissingMemberException(L.T("нет класса ", "no class ") + type);
                var found = t.GetMethods(Any).Where(m => m.Name == method).ToArray();
                if (found.Length == 0) throw new MissingMemberException(L.T("нет метода ", "no method ") + type + "." + method);
                foreach (var m in found) h.Patch(m, prefix: new HarmonyMethod(typeof(Offline), prefix));
            }

            Block("GroundIn.Net.ServerTls", "Client", nameof(NoHttp));          // вход, отчёты, новости
            Block("GroundIn.Net.LockLink", "Open", nameof(Throw));              // сервер боёв
            Block("GroundIn.Net.LockLink", "OpenPipe", nameof(OnlyFriends));    // бой в комнате
            Direct.Install(game, h);                                            // вместо комнат Epic прямое соединение
            Block("GroundIn.Net.SteamBridge", "Init", nameof(Skip));            // Steam
            Block("GroundIn.Net.DiscordPresence", "Open", nameof(Nothing));     // Discord
            Gate.Install(h);                                                    // всё остальное

            // Последний рубеж. Античит игра создаёт только в сетевой комнате: если это не комната друзей, закрываемся.
            var guard = game.GetType("GroundIn.Net.ClientGuard", true).GetConstructors(Any).Single(c => !c.IsStatic);
            h.Patch(guard, prefix: new HarmonyMethod(typeof(Offline), nameof(Quit)));
        }

        /// <summary>Проверяет на деле, что клиент входа на сервер действительно заглушён.</summary>
        internal static void Verify(Assembly game)
        {
            var http = AccessTools.Field(game.GetType("GroundIn.Net.AuthClient", true), "Http")?.GetValue(null)
                ?? throw new MissingMemberException(L.T("нет поля ", "no field ") + "AuthClient.Http");
            var handler = AccessTools.Field(typeof(HttpMessageInvoker), "_handler").GetValue(http);
            if (handler is not Wall) throw new InvalidOperationException(L.T("запрет сети не подействовал", "the network block did not work"));
            Gate.InstallGodot(game, new Harmony("frontloader.gate"));
            Gate.Verify();
        }

        static bool NoHttp(ref HttpClient __result) { __result = new HttpClient(new Wall()); return false; }
        static bool Skip() => false;
        static bool Nothing(ref System.IO.Stream __result) { __result = null; return false; }
        static void Throw() => throw new InvalidOperationException(L.T("сеть отключена: игра запущена с модами", "the network is off: the game is running with mods"));
        static void OnlyFriends() { if (!Friends.InRoom) Throw(); }
        static void Quit() { if (!Friends.InRoom) ModLog.Fatal(L.T("Игра попыталась войти в сетевую комнату с модами. Игра закрыта, чтобы тебя не забанили.", "The game tried to enter an online room with mods. It was closed so that you do not get banned.")); }
    }
}
