using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GameHub.ModRuntime;
using StardewValley;

namespace GameHub.Stardew.ContentPatcher;

internal sealed class TokenEngine
{
    private static readonly Regex TokenRegex = new(@"\{\{\s*([^{}]+?)\s*\}\}", RegexOptions.Compiled);
    private static readonly string[] DaysOfWeek = { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };

    private readonly IGameHubHost _host;
    private readonly ConcurrentDictionary<string, Func<IEnumerable<string>?>> _customTokens =
        new(StringComparer.OrdinalIgnoreCase);

    public TokenEngine(IGameHubHost host)
    {
        _host = host;
    }

    public void RegisterToken(string modId, string name, Func<IEnumerable<string>?> getValue)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        string qualified = string.IsNullOrWhiteSpace(modId) ? name.Trim() : $"{modId.Trim()}/{name.Trim()}";
        _customTokens[qualified] = getValue;
        _customTokens[name.Trim()] = getValue;
    }

    public string GetContextFingerprint()
    {
        string season = SafeSeason();
        int day = SafeDay();
        int year = SafeYear();
        string weather = SafeWeather();
        string player = SafePlayerName();
        string farm = SafeFarmName();
        string loc = SafeLocationName();
        string lang = SafeLanguage();
        return $"{season}|{day}|{year}|{weather}|{player}|{farm}|{loc}|{lang}";
    }

    public string Resolve(string input, LoadedContentPack? pack = null)
    {
        if (string.IsNullOrEmpty(input) || !input.Contains("{{", StringComparison.Ordinal))
            return input;

        string current = input;
        for (int pass = 0; pass < 4 && current.Contains("{{", StringComparison.Ordinal); pass++)
        {
            string next = TokenRegex.Replace(current, m =>
            {
                string expr = m.Groups[1].Value.Trim();
                string? val = EvaluateSingleToken(expr, pack);
                return val ?? m.Value;
            });
            if (next == current) break;
            current = next;
        }
        return current;
    }

    public bool EvaluateWhen(Dictionary<string, string>? when, LoadedContentPack? pack)
    {
        if (when == null || when.Count == 0)
            return true;

        foreach (var kv in when)
        {
            string rawKey = kv.Key.Trim();
            string expectedRaw = Resolve(kv.Value ?? "", pack);

            string actual;
            if (rawKey.Contains("{{", StringComparison.Ordinal))
            {
                actual = Resolve(rawKey, pack);
            }
            else
            {
                actual = EvaluateSingleToken(rawKey, pack) ?? "";
            }

            // Support comma-separated allowed values in When conditions
            var allowed = expectedRaw
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (allowed.Length == 0)
            {
                if (!string.IsNullOrEmpty(actual))
                    return false;
                continue;
            }

            bool matched = allowed.Any(a => string.Equals(a, actual, StringComparison.OrdinalIgnoreCase));
            if (!matched)
                return false;
        }

        return true;
    }

    private string? EvaluateSingleToken(string expr, LoadedContentPack? pack)
    {
        // Support HasMod:<package_id>
        if (expr.StartsWith("HasMod:", StringComparison.OrdinalIgnoreCase))
        {
            string targetId = expr.Substring("HasMod:".Length).Trim();
            return _host.Registry.IsLoaded(targetId) ? "true" : "false";
        }

        // 1. Pack-local config values
        if (pack != null && pack.ConfigValues.TryGetValue(expr, out string? cfgVal))
            return cfgVal;

        // 2. Pack-local DynamicTokens (last matching condition wins)
        if (pack != null && pack.DynamicTokens.Count > 0)
        {
            string? resolvedDynamic = null;
            bool foundName = false;
            foreach (var dt in pack.DynamicTokens)
            {
                if (!string.Equals(dt.Name, expr, StringComparison.OrdinalIgnoreCase))
                    continue;
                foundName = true;
                if (EvaluateWhen(dt.When, pack))
                    resolvedDynamic = Resolve(dt.Value ?? "", pack);
            }
            if (foundName)
                return resolvedDynamic ?? "";
        }

        // 3. Built-in Stardew Valley context tokens
        switch (expr.ToLowerInvariant())
        {
            case "season":
                return SafeSeason();
            case "day":
                return SafeDay().ToString();
            case "dayofweek":
                return DaysOfWeek[SafeDay() % 7];
            case "year":
                return SafeYear().ToString();
            case "weather":
                return SafeWeather();
            case "playername":
                return SafePlayerName();
            case "farmname":
                return SafeFarmName();
            case "locationname":
                return SafeLocationName();
            case "language":
                return SafeLanguage();
            case "hasvalue":
                return "true";
        }

        // 4. Custom tokens registered via IContentPatcherApi
        if (_customTokens.TryGetValue(expr, out var getter))
        {
            try
            {
                var values = getter();
                if (values == null) return "";
                return string.Join(", ", values);
            }
            catch (Exception ex)
            {
                _host.Log.Warn($"Custom token '{expr}' threw exception: {ex.Message}");
                return "";
            }
        }

        return null;
    }

    private static string SafeSeason()
    {
        try { return string.IsNullOrWhiteSpace(Game1.currentSeason) ? "spring" : Game1.currentSeason; }
        catch { return "spring"; }
    }

    private static int SafeDay()
    {
        try { return Game1.dayOfMonth > 0 ? Game1.dayOfMonth : 1; }
        catch { return 1; }
    }

    private static int SafeYear()
    {
        try { return Game1.year > 0 ? Game1.year : 1; }
        catch { return 1; }
    }

    private static string SafeWeather()
    {
        try
        {
            GameLocation? loc = Game1.currentLocation;
            if (loc != null && Game1.IsGreenRainingHere(loc)) return "GreenRain";
            if (loc != null && Game1.IsLightningHere(loc)) return "Storm";
            if (loc != null && Game1.IsSnowingHere(loc)) return "Snow";
            if (loc != null && Game1.IsRainingHere(loc)) return "Rain";
            if (loc != null && Game1.IsDebrisWeatherHere(loc)) return "Wind";
            if (Game1.isLightning) return "Storm";
            if (Game1.isSnowing) return "Snow";
            if (Game1.isRaining) return "Rain";
            if (Game1.isDebrisWeather) return "Wind";
            return "Sun";
        }
        catch
        {
            return "Sun";
        }
    }

    private static string SafePlayerName()
    {
        try { return Game1.player?.Name ?? ""; }
        catch { return ""; }
    }

    private static string SafeFarmName()
    {
        try { return Game1.player?.farmName?.Value ?? ""; }
        catch { return ""; }
    }

    private static string SafeLocationName()
    {
        try { return Game1.currentLocation?.Name ?? ""; }
        catch { return ""; }
    }

    private static string SafeLanguage()
    {
        try { return LocalizedContentManager.CurrentLanguageCode.ToString(); }
        catch { return "en"; }
    }
}
