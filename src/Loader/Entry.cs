using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

// Godot ищет в главной сборке именно этот класс и этот метод.
// Мы стоим на месте главной сборки: готовим загрузчик и передаём управление настоящей игре.
namespace GodotPlugins.Game
{
    internal static class Main
    {
        [UnmanagedCallersOnly(EntryPoint = "godotsharp_game_main_init")]
        private static unsafe byte InitializeFromGameProject(IntPtr godotDll, IntPtr outManaged, IntPtr unmanaged, int size)
        {
            try
            {
                var me = typeof(Main).Assembly;
                var ctx = AssemblyLoadContext.GetLoadContext(me);
                var dir = Path.GetDirectoryName(me.Location);
                FrontLoader.Paths.Init(dir);
                FrontLoader.ModLog.Start();

                // Harmony и прочие библиотеки загрузчика лежат в core, а не в папке игры.
                ctx.Resolving += (c, name) =>
                {
                    var p = Path.Combine(FrontLoader.Paths.Core, name.Name + ".dll");
                    return File.Exists(p) ? c.LoadFromAssemblyPath(p) : null;
                };

                var game = ctx.LoadFromAssemblyPath(Path.Combine(dir, "GroundIn.dll"));
                var init = game.GetType("GodotPlugins.Game.Main", true)
                    .GetMethod("InitializeFromGameProject", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                var call = (delegate* unmanaged<IntPtr, IntPtr, IntPtr, int, byte>)init.MethodHandle.GetFunctionPointer();
                var ok = call(godotDll, outManaged, unmanaged, size);
                if (ok != 0) Boot(game, ctx);
                return ok;
            }
            catch (Exception e)
            {
                FrontLoader.ModLog.Fatal(FrontLoader.L.T("Загрузчик не смог запуститься", "The loader could not start"), e);
                return 0;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Boot(Assembly game, AssemblyLoadContext ctx) => FrontLoader.Loader.Boot(game, ctx);
    }
}
