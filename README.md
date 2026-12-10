# Content Patcher for GameHub (`com.gamehub.stardew.content_patcher`)

Native GameHub data-driven asset patching framework for Stardew Valley 1.6.15+, built strictly on `GameHub.ModRuntime` with **zero SMAPI dependency**.

Inspired by [Pathoschild/StardewMods Content Patcher](https://github.com/Pathoschild/StardewMods).

## Features

- Auto-discovers `content.json` packs mounted under `GameHubMods/*/assets/content.json` and `GameHubMods/*/content.json`, or registered dynamically via `IContentPatcherApi`.
- Resolves built-in dynamic tokens (`{{Season}}`, `{{Day}}`, `{{Year}}`, `{{DayOfWeek}}`, `{{Weather}}`, `{{PlayerName}}`, `{{FarmName}}`, `{{LocationName}}`, `{{Language}}`), pack `ConfigSchema` & `DynamicTokens`, and custom mod tokens.
- Executes `Load`, `EditData` (string and Stardew 1.6 typed model dictionaries, slash-delimited `Fields`, and `TextOperations`), `EditImage` (`Texture2D` `Replace` and alpha-blended `Overlay`), and `Include` patches through `IGameHubEvents.AssetRequested`.
- Automatically invalidates affected asset caches on `SaveLoaded`, `DayStarted`, `Warped`, and `ReturnedToTitle`.
- Exposes `IContentPatcherApi` via `IGameHubModRegistry.RegisterApi(...)`.

## License

MIT License. See `LICENSE`.
