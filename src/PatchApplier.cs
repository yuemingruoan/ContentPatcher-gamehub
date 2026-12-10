using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameHub.ModRuntime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace GameHub.Stardew.ContentPatcher;

internal sealed class PatchApplier
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IGameHubHost _host;
    private readonly TokenEngine _tokens;

    public PatchApplier(IGameHubHost host, TokenEngine tokens)
    {
        _host = host;
        _tokens = tokens;
    }

    public object LoadFromPackFile(LoadedContentPack pack, string fromFile, Type targetType)
    {
        string resolved = _tokens.Resolve(fromFile, pack);
        string fullPath = Path.GetFullPath(Path.Combine(pack.RootDirectory, resolved.Replace('/', Path.DirectorySeparatorChar)));
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"ContentPack '{pack.ModId}' FromFile missing: '{fullPath}'", fullPath);

        string ext = Path.GetExtension(fullPath).ToLowerInvariant();
        if (targetType == typeof(Texture2D))
        {
            return LoadTexture(fullPath);
        }

        if (ext == ".json")
        {
            string json = _tokens.Resolve(File.ReadAllText(fullPath), pack);
            object? parsed = JsonSerializer.Deserialize(json, targetType, JsonOptions);
            if (parsed == null)
                throw new InvalidDataException($"Deserializing '{fullPath}' as {targetType.FullName} returned null.");
            return parsed;
        }

        if (ext == ".xnb")
        {
            string dir = Path.GetDirectoryName(fullPath) ?? pack.RootDirectory;
            string assetNoExt = Path.GetFileNameWithoutExtension(fullPath);
            using var temp = new LocalizedContentManager(Game1.content.ServiceProvider, dir, Game1.content.CurrentCulture);
            MethodInfo loadMethod = typeof(LocalizedContentManager)
                .GetMethod(nameof(LocalizedContentManager.Load), new[] { typeof(string) })!
                .MakeGenericMethod(targetType);
            return loadMethod.Invoke(temp, new object[] { assetNoExt })!;
        }

        throw new NotSupportedException($"Unsupported Load asset extension '{ext}' for type {targetType.FullName}");
    }

    public void ApplyEditData(LoadedContentPack pack, PatchEntry patch, object asset)
    {
        if (asset is IDictionary<string, string> strDict)
        {
            ApplyStringDictionaryPatch(pack, patch, strDict);
            return;
        }

        if (asset is IDictionary rawDict)
        {
            ApplyGenericDictionaryPatch(pack, patch, rawDict);
            return;
        }

        _host.Log.Warn($"EditData patch '{patch.LogName ?? patch.Target}' in '{pack.ModId}' skipped: asset type {asset.GetType().Name} is not a dictionary.");
    }

    private void ApplyStringDictionaryPatch(LoadedContentPack pack, PatchEntry patch, IDictionary<string, string> dict)
    {
        if (patch.Entries != null)
        {
            foreach (var kv in patch.Entries)
            {
                string key = _tokens.Resolve(kv.Key, pack);
                if (kv.Value.ValueKind == JsonValueKind.Null)
                {
                    dict.Remove(key);
                }
                else
                {
                    string val = kv.Value.ValueKind == JsonValueKind.String
                        ? kv.Value.GetString() ?? ""
                        : kv.Value.GetRawText();
                    dict[key] = _tokens.Resolve(val, pack);
                }
            }
        }

        if (patch.Fields != null)
        {
            foreach (var entryKv in patch.Fields)
            {
                string entryKey = _tokens.Resolve(entryKv.Key, pack);
                if (!dict.TryGetValue(entryKey, out string? current) || current == null)
                    continue;

                string[] parts = current.Split('/');
                int maxIdx = parts.Length - 1;
                foreach (var fieldKv in entryKv.Value)
                {
                    if (int.TryParse(fieldKv.Key, out int idx) && idx > maxIdx)
                        maxIdx = idx;
                }
                if (maxIdx >= parts.Length)
                    Array.Resize(ref parts, maxIdx + 1);

                foreach (var fieldKv in entryKv.Value)
                {
                    if (!int.TryParse(fieldKv.Key, out int idx) || idx < 0)
                        continue;
                    string rawVal = fieldKv.Value.ValueKind == JsonValueKind.String
                        ? fieldKv.Value.GetString() ?? ""
                        : fieldKv.Value.GetRawText();
                    parts[idx] = _tokens.Resolve(rawVal, pack);
                }

                dict[entryKey] = string.Join('/', parts);
            }
        }

        if (patch.TextOperations != null)
        {
            foreach (var op in patch.TextOperations)
            {
                if (op.Target == null || op.Target.Count < 2)
                    continue;
                if (!string.Equals(op.Target[0], "Entries", StringComparison.OrdinalIgnoreCase))
                    continue;

                string key = _tokens.Resolve(op.Target[1], pack);
                string value = _tokens.Resolve(op.Value, pack);
                string delim = _tokens.Resolve(op.Delimiter, pack);

                dict.TryGetValue(key, out string? existing);
                existing ??= "";

                if (string.Equals(op.Operation, "Prepend", StringComparison.OrdinalIgnoreCase))
                {
                    dict[key] = string.IsNullOrEmpty(existing) ? value : value + delim + existing;
                }
                else
                {
                    dict[key] = string.IsNullOrEmpty(existing) ? value : existing + delim + value;
                }
            }
        }
    }

    private void ApplyGenericDictionaryPatch(LoadedContentPack pack, PatchEntry patch, IDictionary dict)
    {
        Type dictType = dict.GetType();
        Type? valueType = null;
        foreach (Type iface in dictType.GetInterfaces())
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IDictionary<,>))
            {
                valueType = iface.GetGenericArguments()[1];
                break;
            }
        }

        if (valueType == null) return;

        if (patch.Entries != null)
        {
            foreach (var kv in patch.Entries)
            {
                string key = _tokens.Resolve(kv.Key, pack);
                if (kv.Value.ValueKind == JsonValueKind.Null)
                {
                    dict.Remove(key);
                }
                else
                {
                    string raw = _tokens.Resolve(kv.Value.GetRawText(), pack);
                    object? deserialized = JsonSerializer.Deserialize(raw, valueType, JsonOptions);
                    if (deserialized != null)
                        dict[key] = deserialized;
                }
            }
        }

        if (patch.Fields != null)
        {
            foreach (var entryKv in patch.Fields)
            {
                string key = _tokens.Resolve(entryKv.Key, pack);
                if (!dict.Contains(key)) continue;
                object? model = dict[key];
                if (model == null) continue;

                foreach (var fieldKv in entryKv.Value)
                {
                    SetMemberFromJson(model, fieldKv.Key, fieldKv.Value, pack);
                }
            }
        }
    }

    private void SetMemberFromJson(object target, string memberName, JsonElement element, LoadedContentPack pack)
    {
        Type t = target.GetType();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;

        string raw = _tokens.Resolve(element.GetRawText(), pack);

        PropertyInfo? prop = t.GetProperty(memberName, flags);
        if (prop != null && prop.CanWrite)
        {
            object? val = JsonSerializer.Deserialize(raw, prop.PropertyType, JsonOptions);
            prop.SetValue(target, val);
            return;
        }

        FieldInfo? field = t.GetField(memberName, flags);
        if (field != null)
        {
            object? val = JsonSerializer.Deserialize(raw, field.FieldType, JsonOptions);
            field.SetValue(target, val);
        }
    }

    public void ApplyEditImage(LoadedContentPack pack, PatchEntry patch, object asset)
    {
        if (asset is not Texture2D targetTex)
        {
            _host.Log.Warn($"EditImage patch '{patch.LogName ?? patch.Target}' skipped: asset is {asset.GetType().Name}, not Texture2D.");
            return;
        }
        if (string.IsNullOrWhiteSpace(patch.FromFile))
            return;

        string resolved = _tokens.Resolve(patch.FromFile, pack);
        string fullPath = Path.GetFullPath(Path.Combine(pack.RootDirectory, resolved.Replace('/', Path.DirectorySeparatorChar)));
        if (!File.Exists(fullPath))
        {
            _host.Log.Warn($"EditImage source PNG missing: '{fullPath}'");
            return;
        }

        using Texture2D srcTex = LoadTexture(fullPath);

        Rectangle srcRect = patch.FromArea != null
            ? new Rectangle(patch.FromArea.X, patch.FromArea.Y, patch.FromArea.Width, patch.FromArea.Height)
            : new Rectangle(0, 0, srcTex.Width, srcTex.Height);

        Rectangle dstRect = patch.ToArea != null
            ? new Rectangle(patch.ToArea.X, patch.ToArea.Y, patch.ToArea.Width, patch.ToArea.Height)
            : new Rectangle(0, 0, srcRect.Width, srcRect.Height);

        int copyW = Math.Min(srcRect.Width, Math.Min(dstRect.Width, Math.Min(srcTex.Width - srcRect.X, targetTex.Width - dstRect.X)));
        int copyH = Math.Min(srcRect.Height, Math.Min(dstRect.Height, Math.Min(srcTex.Height - srcRect.Y, targetTex.Height - dstRect.Y)));
        if (copyW <= 0 || copyH <= 0 || srcRect.X < 0 || srcRect.Y < 0 || dstRect.X < 0 || dstRect.Y < 0)
            return;

        var clippedSrc = new Rectangle(srcRect.X, srcRect.Y, copyW, copyH);
        var clippedDst = new Rectangle(dstRect.X, dstRect.Y, copyW, copyH);

        Color[] srcPixels = new Color[copyW * copyH];
        srcTex.GetData(0, clippedSrc, srcPixels, 0, srcPixels.Length);

        bool overlay = string.Equals(patch.PatchMode, "Overlay", StringComparison.OrdinalIgnoreCase);
        if (!overlay)
        {
            targetTex.SetData(0, clippedDst, srcPixels, 0, srcPixels.Length);
            return;
        }

        Color[] dstPixels = new Color[copyW * copyH];
        targetTex.GetData(0, clippedDst, dstPixels, 0, dstPixels.Length);

        // Premultiplied alpha-over compositing
        for (int i = 0; i < srcPixels.Length; i++)
        {
            Color s = srcPixels[i];
            if (s.A == 0) continue;
            if (s.A == 255)
            {
                dstPixels[i] = s;
                continue;
            }

            Color d = dstPixels[i];
            float invA = 1f - (s.A / 255f);
            dstPixels[i] = new Color(
                (byte)Math.Clamp((int)Math.Round(s.R + d.R * invA), 0, 255),
                (byte)Math.Clamp((int)Math.Round(s.G + d.G * invA), 0, 255),
                (byte)Math.Clamp((int)Math.Round(s.B + d.B * invA), 0, 255),
                (byte)Math.Clamp((int)Math.Round(s.A + d.A * invA), 0, 255));
        }

        targetTex.SetData(0, clippedDst, dstPixels, 0, dstPixels.Length);
    }

    private static Texture2D LoadTexture(string fullPath)
    {
        GraphicsDevice gd = Game1.graphics?.GraphicsDevice
            ?? throw new InvalidOperationException("GraphicsDevice not initialized.");
        using var fs = File.OpenRead(fullPath);
        Texture2D tex = Texture2D.FromStream(gd, fs);

        Color[] data = new Color[tex.Width * tex.Height];
        tex.GetData(data);
        for (int i = 0; i < data.Length; i++)
        {
            Color c = data[i];
            if (c.A == 0)
            {
                data[i] = Color.Transparent;
            }
            else if (c.A < 255)
            {
                float a = c.A / 255f;
                data[i] = new Color(
                    (byte)Math.Round(c.R * a),
                    (byte)Math.Round(c.G * a),
                    (byte)Math.Round(c.B * a),
                    c.A);
            }
        }
        tex.SetData(data);
        return tex;
    }
}
