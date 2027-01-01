using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Settings;
using UAlbion.Config;

namespace UAlbion.Game.Extensions;

/// <summary>An option of an extension. All values are texts, the button in the menu goes through the list.</summary>
public class ExtensionOption
{
    /// <summary>In the list of values: every language that the extension has texts for</summary>
    public const string Languages = "@languages";

    public string Id { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public string Default { get; set; } = "On";
    public List<string> Values { get; set; } = ["On", "Off"];
}

/// <summary>Something that happens in the game, once or again and again</summary>
public class ExtensionRule
{
    /// <summary>When it is looked at: "map" (a map was entered), "minute" or "hour" (of the clock of the game)</summary>
    public string On { get; set; } = "minute";
    /// <summary>See <see cref="State.StoryGuide"/> for the conditions, and "O:Name=Value" for an option of the extension</summary>
    public string If { get; set; } = "always";
    /// <summary>A switch of the saved game that remembers that it has happened (600 - 1023 are not used by the game). 0 = happens every time.</summary>
    public int Once { get; set; }
    /// <summary>"say Name", "say Drirr: Name" or any event of the game, e.g. "modify_gold AddAmount 10"</summary>
    public List<string> Do { get; set; } = [];
}

/// <summary>
/// A small mod that needs no programming: the file mods/NAME/extension.json with its options and rules, and mods/NAME/texts/LANGUAGE.txt
/// with its texts. It can be switched on and off in the menu "Mods" while the game runs. See docs/MODDING.md
/// </summary>
public class Extension
{
    public const string FileName = "extension.json";
    public const string OnOffId = "Active";
    const string FallbackLanguage = "ENGLISH";

    readonly Dictionary<string, List<ExtensionText>> _texts = new(StringComparer.OrdinalIgnoreCase);

    public string Title { get; set; }
    public string Description { get; set; }
    public string Author { get; set; }
    /// <summary>The texts belong to the steps of the story, they are shown as a diary</summary>
    public bool IsDiary { get; set; }
    public List<ExtensionOption> Options { get; set; } = [];
    public List<ExtensionRule> Rules { get; set; } = [];

    /// <summary>The name of the directory</summary>
    public string Name { get; private set; }
    public IReadOnlyList<string> Languages { get; private set; } = [];

    public static List<Extension> LoadAll(IPathResolver paths, IFileSystem disk, IJsonUtil json, Action<string> warn)
    {
        var result = new List<Extension>();
        var root = paths.ResolvePath("$(MODS)");
        if (!disk.DirectoryExists(root))
            return result;

        foreach (var directory in disk.EnumerateDirectories(root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var path = Path.Combine(directory, FileName);
            if (!disk.FileExists(path))
                continue;

            try
            {
                var extension = json.Deserialize<Extension>(disk.ReadAllBytes(path));
                extension.Name = Path.GetFileName(directory);
                extension.Title ??= extension.Name;
                extension.Options.RemoveAll(x => string.IsNullOrEmpty(x.Id));
                extension.LoadTexts(Path.Combine(directory, "texts"), disk);
                result.Add(extension);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                warn($"The mod {path} can't be read: {e.Message}");
            }
        }

        return result;
    }

    void LoadTexts(string directory, IFileSystem disk)
    {
        if (!disk.DirectoryExists(directory))
            return;

        foreach (var file in disk.EnumerateFiles(directory, "*.txt").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            _texts[Path.GetFileNameWithoutExtension(file)] = ExtensionText.Parse(disk.ReadAllLines(file));
        Languages = _texts.Keys.ToList();
    }

    public string GetKey(string optionId) => $"Mods.{Name}.{optionId}";
    public bool IsActive(IVarSet settings) => Read(settings, OnOffId, "Off") == "On";
    public string Get(IVarSet settings, string optionId) =>
        Options.FirstOrDefault(x => string.Equals(x.Id, optionId, StringComparison.OrdinalIgnoreCase)) is { } option
            ? Read(settings, option.Id, option.Default)
            : null;

    string Read(IVarSet settings, string id, string defaultValue)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.TryGetValue(GetKey(id), out var value) && value?.ToString() is { Length: > 0 } text ? text : defaultValue;
    }

    /// <summary>The texts in the wanted language, in English if there are none</summary>
    public IReadOnlyList<ExtensionText> GetTexts(string language) =>
        _texts.TryGetValue(language ?? "", out var texts) || _texts.TryGetValue(FallbackLanguage, out texts) ? texts
        : _texts.Values.FirstOrDefault() ?? [];

    /// <summary>The language of the option with the values "@languages", otherwise the one of the game</summary>
    public string GetLanguage(IVarSet settings)
    {
        var option = Options.FirstOrDefault(x => x.Values.Contains(ExtensionOption.Languages));
        var value = option == null ? null : Read(settings, option.Id, option.Default);
        return value != null && _texts.ContainsKey(value) ? value : V.User.Gameplay.Language.Read(settings);
    }

    public List<string> GetValues(ExtensionOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        return option.Values.SelectMany(x => x == ExtensionOption.Languages ? Languages : [x]).ToList();
    }

    public override string ToString() => $"Extension {Name}";
}
