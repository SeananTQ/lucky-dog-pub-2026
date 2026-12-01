using System;
using Godot;

namespace LuckyDogRise;

// Shared UI-only catalog access. Safe to use in Demo without any room service types.
public static class RoomUiText
{
    public static string Translate(string key)
    {
        var locale = TranslationServer.GetLocale().Replace('-', '_');
        if (locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            locale = locale.Contains("TW") || locale.Contains("HK") || locale.Contains("Hant") ? "zh_TW" : "zh_CN";
        if (locale == "es_419") locale = "es";
        var path = $"res://Scenes/Rooms/InGameRoomText.{locale}.translation";
        if (!ResourceLoader.Exists(path))
            path = $"res://Scenes/Rooms/InGameRoomText.{locale.Split('_')[0]}.translation";
        if (!ResourceLoader.Exists(path)) path = "res://Scenes/Rooms/InGameRoomText.en.translation";
        var value = GD.Load<Translation>(path).GetMessage(key).ToString();
        if (value.Length == 0)
            value = GD.Load<Translation>("res://Scenes/Rooms/InGameRoomText.en.translation").GetMessage(key).ToString();
        return value.Length > 0 ? value : key;
    }
}
