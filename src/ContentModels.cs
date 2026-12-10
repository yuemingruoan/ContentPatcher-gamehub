using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameHub.Stardew.ContentPatcher;

public sealed class ContentPatcherConfig
{
    public bool Enabled { get; set; } = true;
    public bool VerboseLogging { get; set; } = false;
    public bool AutoInvalidateOnWarp { get; set; } = true;
}

internal sealed class ContentJsonDocument
{
    [JsonPropertyName("Format")]
    public string Format { get; set; } = "2.0.0";

    [JsonPropertyName("ConfigSchema")]
    public Dictionary<string, ConfigSchemaEntry>? ConfigSchema { get; set; }

    [JsonPropertyName("DynamicTokens")]
    public List<DynamicTokenEntry>? DynamicTokens { get; set; }

    [JsonPropertyName("Changes")]
    public List<PatchEntry>? Changes { get; set; }
}

internal sealed class ConfigSchemaEntry
{
    [JsonPropertyName("AllowValues")]
    public string? AllowValues { get; set; }

    [JsonPropertyName("Default")]
    public string? Default { get; set; }

    [JsonPropertyName("AllowBlank")]
    public bool AllowBlank { get; set; }
}

internal sealed class DynamicTokenEntry
{
    [JsonPropertyName("Name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("Value")]
    public string? Value { get; set; }

    [JsonPropertyName("When")]
    public Dictionary<string, string>? When { get; set; }
}

internal sealed class RectDto
{
    [JsonPropertyName("X")]
    public int X { get; set; }

    [JsonPropertyName("Y")]
    public int Y { get; set; }

    [JsonPropertyName("Width")]
    public int Width { get; set; }

    [JsonPropertyName("Height")]
    public int Height { get; set; }
}

internal sealed class TextOperationDto
{
    [JsonPropertyName("Operation")]
    public string Operation { get; set; } = "Append";

    [JsonPropertyName("Target")]
    public List<string>? Target { get; set; }

    [JsonPropertyName("Value")]
    public string Value { get; set; } = "";

    [JsonPropertyName("Delimiter")]
    public string Delimiter { get; set; } = "";
}

internal sealed class PatchEntry
{
    [JsonPropertyName("LogName")]
    public string? LogName { get; set; }

    [JsonPropertyName("Action")]
    public string Action { get; set; } = "";

    [JsonPropertyName("Target")]
    public string? Target { get; set; }

    [JsonPropertyName("FromFile")]
    public string? FromFile { get; set; }

    [JsonPropertyName("Entries")]
    public Dictionary<string, JsonElement>? Entries { get; set; }

    [JsonPropertyName("Fields")]
    public Dictionary<string, Dictionary<string, JsonElement>>? Fields { get; set; }

    [JsonPropertyName("TextOperations")]
    public List<TextOperationDto>? TextOperations { get; set; }

    [JsonPropertyName("FromArea")]
    public RectDto? FromArea { get; set; }

    [JsonPropertyName("ToArea")]
    public RectDto? ToArea { get; set; }

    [JsonPropertyName("PatchMode")]
    public string PatchMode { get; set; } = "Replace";

    [JsonPropertyName("Priority")]
    public string? Priority { get; set; }

    [JsonPropertyName("When")]
    public Dictionary<string, string>? When { get; set; }

    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; } = true;
}

internal sealed class LoadedContentPack
{
    public string ModId { get; init; } = "";
    public string RootDirectory { get; init; } = "";
    public Dictionary<string, string> ConfigValues { get; } = new(System.StringComparer.OrdinalIgnoreCase);
    public List<DynamicTokenEntry> DynamicTokens { get; } = new();
    public List<PatchEntry> Patches { get; } = new();
}
