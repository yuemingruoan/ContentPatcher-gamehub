using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using StardewValley;

namespace GameHub.Stardew.ContentPatcher;

internal static class ModI18n
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly Dictionary<string, string> DefaultTable = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> ZhTable = new(StringComparer.Ordinal);
    private static bool _embeddedLoaded;

    public static bool IsZh => LocalizedContentManager.CurrentLanguageCode == LocalizedContentManager.LanguageCode.zh;

    public static void Initialize(string? modDirectory)
    {
        EnsureEmbeddedLoaded();

        if (!string.IsNullOrWhiteSpace(modDirectory))
        {
            string i18nDir = Path.Combine(modDirectory, "i18n");
            LoadJsonFile(Path.Combine(i18nDir, "default.json"), DefaultTable);
            LoadJsonFile(Path.Combine(i18nDir, "zh.json"), ZhTable);
        }
    }

    public static string Get(string key, string fallback)
    {
        EnsureEmbeddedLoaded();

        if (IsZh && ZhTable.TryGetValue(key, out string? zhVal) && !string.IsNullOrEmpty(zhVal))
            return zhVal;

        if (DefaultTable.TryGetValue(key, out string? defVal) && !string.IsNullOrEmpty(defVal))
            return defVal;

        return fallback;
    }

    private static void EnsureEmbeddedLoaded()
    {
        if (_embeddedLoaded)
            return;

        _embeddedLoaded = true;
        Assembly asm = typeof(ModI18n).Assembly;
        LoadEmbeddedResource(asm, "i18n/default.json", DefaultTable);
        LoadEmbeddedResource(asm, "i18n/zh.json", ZhTable);
    }

    private static void LoadEmbeddedResource(Assembly asm, string resourceName, Dictionary<string, string> target)
    {
        try
        {
            using Stream? stream = asm.GetManifestResourceStream(resourceName);
            if (stream == null)
                return;

            using var reader = new StreamReader(stream);
            MergeJson(reader.ReadToEnd(), target);
        }
        catch
        {
            // Fall back to inline defaults.
        }
    }

    private static void LoadJsonFile(string path, Dictionary<string, string> target)
    {
        try
        {
            if (!File.Exists(path))
                return;

            MergeJson(File.ReadAllText(path), target);
        }
        catch
        {
            // Keep embedded/inline fallback.
        }
    }

    private static void MergeJson(string json, Dictionary<string, string> target)
    {
        var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions);
        if (parsed == null)
            return;

        foreach (var kv in parsed)
        {
            if (!string.IsNullOrEmpty(kv.Key) && !string.IsNullOrEmpty(kv.Value))
                target[kv.Key] = kv.Value;
        }
    }
}
