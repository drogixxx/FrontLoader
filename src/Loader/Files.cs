using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;

namespace FrontLoader
{
    /// <summary>Замена ресурсов игры: готовые .pck и обычные файлы из папки files.</summary>
    internal static class Files
    {
        static readonly Dictionary<string, Resource> Keep = new(StringComparer.Ordinal);       // пока держим ссылку, игра берёт нашу копию из кэша
        static readonly Dictionary<string, string> Owner = new(StringComparer.Ordinal);
        static readonly HashSet<string> Junk = new(StringComparer.OrdinalIgnoreCase) { "thumbs.db", "desktop.ini", ".ds_store" };

        internal static int Apply(ModInfo mod, ModLog log)
        {
            var n = 0;
            foreach (var pck in Directory.GetFiles(mod.Folder, "*.pck").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                if (ProjectSettings.LoadResourcePack(pck, true)) { n++; log.Info(L.T("подключён ", "mounted ") + Path.GetFileName(pck)); Covered(pck, mod, log); }
                else mod.Errors.Add(L.T("не открылся ", "could not open ") + Path.GetFileName(pck));
            }

            var root = Path.Combine(mod.Folder, "files");
            if (!Directory.Exists(root)) return n;
            var plain = new List<(string res, string disk)>();
            foreach (var disk in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                if (Junk.Contains(Path.GetFileName(disk))) continue;
                var res = "res://" + Path.GetRelativePath(root, disk).Replace('\\', '/');
                try
                {
                    if (!ResourceLoader.Exists(res) && !Godot.FileAccess.FileExists(res))
                        log.Warn(L.T($"{res}: в игре такого файла нет, он добавлен как новый. Если это замена, проверь путь и большие/маленькие буквы", $"{res}: the game has no such file, it was added as a new one. If it is a replacement, check the path and upper/lower case"));
                    var made = Make(res, disk, log);
                    if (made != null) { made.TakeOverPath(res); Keep[res] = made; }
                    else plain.Add((res, disk));
                    Claim(res, mod, log);
                    n++;
                }
                catch (Exception e) { mod.Errors.Add($"{res}: {e.Message}"); }
            }
            if (plain.Count > 0) Overlay(mod, plain);
            return n;
        }

        static void Claim(string res, ModInfo mod, ModLog log)
        {
            if (Owner.TryGetValue(res, out var other) && other != mod.Name) log.Warn(L.T($"{res} меняет и мод «{other}». Победил этот, он главнее", $"{res} is also changed by \"{other}\". This mod wins, it has priority"));
            Owner[res] = mod.Name;
        }

        /// <summary>Файлы из pck. Если их уже заменил мод ниже по списку, убираем его копию из кэша, иначе игра возьмёт её, а не pck.</summary>
        static void Covered(string pck, ModInfo mod, ModLog log)
        {
            foreach (var res in Names(pck))
            {
                Claim(res, mod, log);
                if (Keep.Remove(res, out var old)) old.ResourcePath = "";
            }
        }

        static List<string> Names(string pck)
        {
            using var r = new BinaryReader(File.OpenRead(pck));
            var all = new List<string>();
            if (r.ReadUInt32() != 0x43504447) return all;         // незнакомый вид pck, просто не разбираем
            var format = r.ReadUInt32();
            r.BaseStream.Position += 12 + 4 + 8;                 // версия движка, флаги, начало данных
            if (format >= 3) r.BaseStream.Position = r.ReadInt64(); else r.BaseStream.Position += 64;
            for (var n = r.ReadUInt32(); n > 0; n--)
            {
                var p = System.Text.Encoding.UTF8.GetString(r.ReadBytes((int)r.ReadUInt32())).TrimEnd((char)0);
                r.BaseStream.Position += 8 + 8 + 16 + 4;
                if (p.StartsWith("res://")) p = p[6..];
                if (p.StartsWith(".godot/") || p == "project.binary") continue;
                foreach (var end in new[] { ".import", ".remap" }) if (p.EndsWith(end)) p = p[..^end.Length];
                all.Add("res://" + p);
            }
            return all;
        }

        /// <summary>Картинки, звуки и шрифты игра хранит в готовом виде, поэтому их надо собрать заново. Для остального null.</summary>
        static Resource Make(string res, string disk, ModLog log)
        {
            switch (Path.GetExtension(disk).ToLowerInvariant())
            {
                case ".png": case ".jpg": case ".jpeg": case ".webp": case ".svg":
                    var img = Image.LoadFromFile(disk);
                    if (img == null || img.IsEmpty()) throw new InvalidDataException(L.T("картинка не читается", "the image cannot be read"));
                    Match(res, img, log);
                    return ImageTexture.CreateFromImage(img);
                case ".wav": return Good(AudioStreamWav.LoadFromFile(disk));
                case ".mp3": return Good(AudioStreamMP3.LoadFromFile(disk));
                case ".ogg": return Good(AudioStreamOggVorbis.LoadFromFile(disk));
                case ".ttf": case ".otf": return new FontFile { Data = File.ReadAllBytes(disk) };
                case ".glb": case ".gltf": throw new NotSupportedException(L.T("3D-модели так не заменить, нужен .pck из Godot", "3D models cannot be replaced this way, a .pck from Godot is needed"));
                default: return null;
            }
        }

        static Resource Good(Resource r) => r ?? throw new InvalidDataException(L.T("звук не читается", "the sound cannot be read"));

        static void Match(string res, Image img, ModLog log)
        {
            if (!ResourceLoader.Exists(res)) return;
            using var old = ResourceLoader.Load(res, "", ResourceLoader.CacheMode.Ignore) as Texture2D;
            using var was = old?.GetImage();
            if (was == null) return;
            if (was.HasMipmaps()) img.GenerateMipmaps();
            var size = (Vector2I)old.GetSize();          // у сжатой картинки размер Image округлён, верный у текстуры
            if (size != img.GetSize()) log.Warn(L.T($"{res}: размер {img.GetWidth()}x{img.GetHeight()}, а в игре {size.X}x{size.Y}. Картинка может встать криво", $"{res}: the size is {img.GetWidth()}x{img.GetHeight()}, the game has {size.X}x{size.Y}. The image may look wrong"));
        }

        /// <summary>Тексты, json, шейдеры: собираем маленький pck и кладём поверх игры.</summary>
        static void Overlay(ModInfo mod, List<(string res, string disk)> files)
        {
            var dir = Path.Combine(Paths.Core, "cache");
            Directory.CreateDirectory(dir);
            var pck = Path.Combine(dir, mod.Id + ".pck");
            using var p = new PckPacker();
            var err = p.PckStart(pck);
            foreach (var (res, disk) in files) if (err == Error.Ok) err = p.AddFile(res, disk);
            if (err == Error.Ok) err = p.Flush();
            if (err != Error.Ok || !ProjectSettings.LoadResourcePack(pck, true)) mod.Errors.Add(L.T("не удалось подменить файлы: ", "could not replace files: ") + err);
        }
    }
}
