using FrontLoader;
using Godot;
using GroundIn.UI.Menu;
using HarmonyLib;

// EN: One class that inherits from GifMod per mod. The loader finds it by itself.
// RU: Один класс-наследник GifMod на мод. Загрузчик найдёт его сам.
public class ExampleMod : GifMod
{
    // EN: These fields become config.json in the mod's folder. You can edit it in Notepad.
    // RU: Поля превращаются в config.json в папке мода. Его можно править обычным блокнотом.
    public class Settings
    {
        public string Label = "modded";
    }

    public static Settings Cfg;

    public override void OnLoad()
    {
        Cfg = LoadConfig<Settings>();
        Log.Info("Hello from the example!");     // EN: goes to log.txt   RU: строка появится в log.txt
    }

    public override void OnSceneLoaded(Node scene)
    {
        Log.Info("scene opened: " + scene.SceneFilePath);
    }
}

// EN: A Harmony patch: our code runs right after the main menu's Refresh method.
//     Three underscores give access to a private field. The field's full name follows them,
//     and here it starts with its own underscore (_versionCaption), so there are four in total.
// RU: Патч Harmony: наш код выполнится сразу после метода Refresh главного меню.
//     Три подчёркивания дают доступ к закрытому полю. После них идёт полное имя поля,
//     а оно само начинается с подчёркивания (_versionCaption), поэтому всего их четыре.
[HarmonyPatch(typeof(MainMenu), "Refresh")]
static class VersionPatch
{
    static void Postfix(Label ____versionCaption)
    {
        if (____versionCaption != null) ____versionCaption.Text += "  ·  " + ExampleMod.Cfg.Label;
    }
}
