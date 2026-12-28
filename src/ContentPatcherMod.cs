using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GameHub.ModRuntime;

namespace GameHub.Stardew.ContentPatcher;

public sealed class ContentPatcherMod : IGameHubMod
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private IGameHubHost _host = null!;
    private ContentPatcherConfig _config = new();
    private TokenEngine _tokens = null!;
    private PatchApplier _applier = null!;

    private readonly List<LoadedContentPack> _packs = new();
    private readonly HashSet<string> _loadedPackDirs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _touchedAssets = new(StringComparer.OrdinalIgnoreCase);
    private string _lastContextFingerprint = "";

    public void Initialize(IGameHubHost host)
    {
        _host = host;
        ModI18n.Initialize(host.ModDirectory);
        _config = host.Config.Read<ContentPatcherConfig>();
        _tokens = new TokenEngine(host);
        _applier = new PatchApplier(host, _tokens);

        var api = new ContentPatcherApiImpl(this);
        host.Registry.RegisterApi(api);

        DiscoverModContentPacks();

        host.Events.AssetRequested += OnAssetRequested;
        host.Events.GameLaunched += OnGameLaunched;
        host.Events.SaveLoaded += OnContextChanged;
        host.Events.DayStarted += OnContextChanged;
        host.Events.ReturnedToTitle += OnContextChanged;
        host.Events.Warped += OnWarped;

        host.Console.RegisterCommand("patch_summary", "Logs loaded Content Patcher packs and active patches.", (_, _) =>
        {
            host.Log.Info($"Content Patcher summary: {_packs.Count} pack(s), {GetActivePatchCount()} active patch(es), {_touchedAssets.Count} tracked asset(s).");
            foreach (var p in _packs)
                host.Log.Info($"  Pack '{p.ModId}': {p.Patches.Count} patch(es) from {p.RootDirectory}");
        });

        host.Log.Info($"Content Patcher (GameHub) v{host.ModVersion} initialized: {_packs.Count} pack(s), {CountTotalPatches()} patch(es).");
    }

    public void Shutdown()
    {
        _packs.Clear();
        _loadedPackDirs.Clear();
        _touchedAssets.Clear();
    }

    private void OnGameLaunched(object? sender, GhGameLaunchedEventArgs e)
    {
        // Re-scan in case any mod overlaid assets after Initialize
        int before = _packs.Count;
        DiscoverModContentPacks();
        if (_packs.Count > before)
        {
            _host.Log.Info($"Discovered {_packs.Count - before} additional content pack(s) on GameLaunched.");
            InvalidateAllPatchedAssets();
        }

        _lastContextFingerprint = _tokens.GetContextFingerprint();
        TryRegisterGmcm();
    }

    private void OnContextChanged(object? sender, EventArgs e)
    {
        RefreshContextAndInvalidate();
    }

    private void OnWarped(object? sender, GhWarpedEventArgs e)
    {
        if (!_config.AutoInvalidateOnWarp) return;
        RefreshContextAndInvalidate();
    }

    private void RefreshContextAndInvalidate()
    {
        string fp = _tokens.GetContextFingerprint();
        if (fp == _lastContextFingerprint) return;
        _lastContextFingerprint = fp;

        if (_touchedAssets.Count == 0) return;

        int invalidated = _host.Content.InvalidateCache(name =>
            _touchedAssets.Contains(GhAssetRequestedEventArgs.Normalize(name)));

        if (_config.VerboseLogging)
            _host.Log.Info($"Context updated ({fp}); invalidated {invalidated} cached asset(s).");
    }

    private void DiscoverModContentPacks()
    {
        string modsRoot = Path.GetFullPath(Path.Combine(_host.ModDirectory, ".."));
        if (!Directory.Exists(modsRoot))
            return;

        foreach (string modDir in Directory.GetDirectories(modsRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string pkgId = Path.GetFileName(modDir);
            if (string.Equals(pkgId, _host.ModId, StringComparison.OrdinalIgnoreCase))
                continue;

            string assetsContent = Path.Combine(modDir, "assets", "content.json");
            if (File.Exists(assetsContent))
                TryLoadContentPack(pkgId, Path.Combine(modDir, "assets"));

            string rootContent = Path.Combine(modDir, "content.json");
            if (File.Exists(rootContent))
                TryLoadContentPack(pkgId, modDir);
        }
    }

    internal bool TryLoadContentPack(string modId, string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath)) return false;
        string fullDir = Path.GetFullPath(directoryPath);
        if (!_loadedPackDirs.Add(fullDir))
            return true;

        string contentFile = Path.Combine(fullDir, "content.json");
        if (!File.Exists(contentFile))
            return false;

        try
        {
            var pack = new LoadedContentPack
            {
                ModId = modId,
                RootDirectory = fullDir
            };

            LoadContentJsonIntoPack(pack, contentFile, depth: 0);

            // Load optional user config.json overrides inside pack directory
            string packCfgPath = Path.Combine(fullDir, "config.json");
            if (File.Exists(packCfgPath))
            {
                var cfgJson = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(packCfgPath), JsonOptions);
                if (cfgJson != null)
                {
                    foreach (var kv in cfgJson)
                    {
                        pack.ConfigValues[kv.Key] = kv.Value.ValueKind == JsonValueKind.String
                            ? kv.Value.GetString() ?? ""
                            : kv.Value.GetRawText();
                    }
                }
            }

            _packs.Add(pack);
            _host.Log.Info($"Loaded content pack '{modId}' ({pack.Patches.Count} patch(es)) from {fullDir}");
            return true;
        }
        catch (Exception ex)
        {
            _host.Log.Error($"Failed to load content pack '{modId}' from '{contentFile}'", ex);
            return false;
        }
    }

    private void LoadContentJsonIntoPack(LoadedContentPack pack, string jsonFilePath, int depth)
    {
        if (depth > 8 || !File.Exists(jsonFilePath)) return;

        string json = File.ReadAllText(jsonFilePath);
        ContentJsonDocument? doc = JsonSerializer.Deserialize<ContentJsonDocument>(json, JsonOptions);
        if (doc == null) return;

        if (doc.ConfigSchema != null)
        {
            foreach (var kv in doc.ConfigSchema)
            {
                if (!pack.ConfigValues.ContainsKey(kv.Key))
                    pack.ConfigValues[kv.Key] = kv.Value.Default ?? "";
            }
        }

        if (doc.DynamicTokens != null)
            pack.DynamicTokens.AddRange(doc.DynamicTokens);

        if (doc.Changes != null)
        {
            foreach (var change in doc.Changes)
            {
                if (string.Equals(change.Action, "Include", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(change.FromFile))
                {
                    foreach (string rel in change.FromFile.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        string sub = Path.GetFullPath(Path.Combine(pack.RootDirectory, rel.Replace('/', Path.DirectorySeparatorChar)));
                        LoadContentJsonIntoPack(pack, sub, depth + 1);
                    }
                    continue;
                }

                pack.Patches.Add(change);
            }
        }
    }

    private void OnAssetRequested(object? sender, GhAssetRequestedEventArgs e)
    {
        if (!_config.Enabled || _packs.Count == 0)
            return;

        string requestedAsset = GhAssetRequestedEventArgs.Normalize(e.AssetName);

        foreach (var pack in _packs)
        {
            foreach (var patch in pack.Patches)
            {
                if (!patch.Enabled || string.IsNullOrWhiteSpace(patch.Target))
                    continue;

                if (!_tokens.EvaluateWhen(patch.When, pack))
                    continue;

                string resolvedTarget = _tokens.Resolve(patch.Target, pack);
                bool matches = false;
                foreach (string singleTarget in resolvedTarget.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (e.NameEquals(singleTarget))
                    {
                        matches = true;
                        break;
                    }
                }

                if (!matches) continue;

                _touchedAssets.Add(requestedAsset);
                string action = patch.Action.Trim();

                if (string.Equals(action, "Load", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(patch.FromFile))
                {
                    var capturedPack = pack;
                    var capturedPatch = patch;
                    var capturedType = e.DataType;
                    e.LoadFrom(() => _applier.LoadFromPackFile(capturedPack, capturedPatch.FromFile!, capturedType), ParseLoadPriority(patch.Priority));

                    if (_config.VerboseLogging)
                        _host.Log.Debug($"[{pack.ModId}] Queued Load for '{requestedAsset}' <- '{patch.FromFile}'");
                }
                else if (string.Equals(action, "EditData", StringComparison.OrdinalIgnoreCase))
                {
                    var capturedPack = pack;
                    var capturedPatch = patch;
                    e.Edit(asset => _applier.ApplyEditData(capturedPack, capturedPatch, asset), ParseEditPriority(patch.Priority));

                    if (_config.VerboseLogging)
                        _host.Log.Debug($"[{pack.ModId}] Queued EditData for '{requestedAsset}'");
                }
                else if (string.Equals(action, "EditImage", StringComparison.OrdinalIgnoreCase))
                {
                    var capturedPack = pack;
                    var capturedPatch = patch;
                    e.Edit(asset => _applier.ApplyEditImage(capturedPack, capturedPatch, asset), ParseEditPriority(patch.Priority));

                    if (_config.VerboseLogging)
                        _host.Log.Debug($"[{pack.ModId}] Queued EditImage for '{requestedAsset}' <- '{patch.FromFile}'");
                }
            }
        }
    }

    internal int GetLoadedPackCount() => _packs.Count;

    internal int GetActivePatchCount()
    {
        int count = 0;
        foreach (var pack in _packs)
        {
            foreach (var patch in pack.Patches)
            {
                if (patch.Enabled && _tokens.EvaluateWhen(patch.When, pack))
                    count++;
            }
        }
        return count;
    }

    internal void InvalidateAllPatchedAssets()
    {
        if (_touchedAssets.Count == 0) return;
        _host.Content.InvalidateCache(name =>
            _touchedAssets.Contains(GhAssetRequestedEventArgs.Normalize(name)));
    }

    internal TokenEngine Tokens => _tokens;

    private int CountTotalPatches() => _packs.Sum(p => p.Patches.Count);

    private static GhAssetLoadPriority ParseLoadPriority(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return GhAssetLoadPriority.Medium;
        return p.Trim().ToLowerInvariant() switch
        {
            "low" => GhAssetLoadPriority.Low,
            "high" => GhAssetLoadPriority.High,
            "exclusive" => GhAssetLoadPriority.Exclusive,
            _ => GhAssetLoadPriority.Medium
        };
    }

    private static GhAssetEditPriority ParseEditPriority(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return GhAssetEditPriority.Default;
        return p.Trim().ToLowerInvariant() switch
        {
            "early" => GhAssetEditPriority.Early,
            "late" => GhAssetEditPriority.Late,
            _ => GhAssetEditPriority.Default
        };
    }

    private void TryRegisterGmcm()
    {
        var gmcm = _host.Registry.GetApi<IGmcmBridge>("com.gamehub.stardew.gmcm");
        if (gmcm == null) return;

        gmcm.Register(
            modId: _host.ModId,
            modName: _host.ModName,
            reset: () => _config = new ContentPatcherConfig(),
            save: () =>
            {
                _host.Config.Write(_config);
                InvalidateAllPatchedAssets();
            });

        gmcm.AddSectionTitle(_host.ModId, () => ModI18n.Get("gmcm.section", "Content Patcher Settings"));
        gmcm.AddBoolOption(
            _host.ModId,
            getValue: () => _config.Enabled,
            setValue: v => _config.Enabled = v,
            name: () => ModI18n.Get("gmcm.enabled.name", "Enable Asset Patches"),
            tooltip: () => ModI18n.Get("gmcm.enabled.tooltip", "Master toggle for Content Patcher content packs."));
        gmcm.AddBoolOption(
            _host.ModId,
            getValue: () => _config.AutoInvalidateOnWarp,
            setValue: v => _config.AutoInvalidateOnWarp = v,
            name: () => ModI18n.Get("gmcm.invalidate_on_warp.name", "Invalidate On Location Warp"),
            tooltip: () => ModI18n.Get("gmcm.invalidate_on_warp.tooltip", "Refresh location-dependent patched assets when warping."));
        gmcm.AddBoolOption(
            _host.ModId,
            getValue: () => _config.VerboseLogging,
            setValue: v => _config.VerboseLogging = v,
            name: () => ModI18n.Get("gmcm.verbose_logging.name", "Verbose Patch Logging"),
            tooltip: () => ModI18n.Get("gmcm.verbose_logging.tooltip", "Log individual patch dispatches to gamehub_stardew_loader.log."));
    }

    private sealed class ContentPatcherApiImpl : IContentPatcherApi
    {
        private readonly ContentPatcherMod _owner;
        public ContentPatcherApiImpl(ContentPatcherMod owner) => _owner = owner;

        public void RegisterToken(string modId, string name, Func<IEnumerable<string>?> getValue)
            => _owner.Tokens.RegisterToken(modId, name, getValue);

        public void RegisterSimpleToken(string modId, string name, Func<string?> getValue)
            => _owner.Tokens.RegisterToken(modId, name, () =>
            {
                string? v = getValue();
                return v == null ? null : new[] { v };
            });

        public bool RegisterContentPack(string modId, string directoryPath)
            => _owner.TryLoadContentPack(modId, directoryPath);

        public int GetLoadedPackCount() => _owner.GetLoadedPackCount();
        public int GetActivePatchCount() => _owner.GetActivePatchCount();
        public void InvalidateAllPatchedAssets() => _owner.InvalidateAllPatchedAssets();
        public string ResolveTokens(string input) => _owner.Tokens.Resolve(input);
    }
}

public interface IGmcmBridge
{
    void Register(string modId, string modName, Action reset, Action save, bool titleScreenOnly = false);
    void AddSectionTitle(string modId, Func<string> text, Func<string>? tooltip = null);
    void AddBoolOption(string modId, Func<bool> getValue, Action<bool> setValue, Func<string> name, Func<string>? tooltip = null, string? fieldId = null);
}
