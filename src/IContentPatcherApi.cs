using System;
using System.Collections.Generic;

namespace GameHub.Stardew.ContentPatcher;

/// <summary>
/// Public GameHub inter-mod API exposed by com.gamehub.stardew.content_patcher
/// via IGameHubModRegistry.RegisterApi.
/// </summary>
public interface IContentPatcherApi
{
    void RegisterToken(string modId, string name, Func<IEnumerable<string>?> getValue);
    void RegisterSimpleToken(string modId, string name, Func<string?> getValue);
    bool RegisterContentPack(string modId, string directoryPath);
    int GetLoadedPackCount();
    int GetActivePatchCount();
    void InvalidateAllPatchedAssets();
    string ResolveTokens(string input);
}
