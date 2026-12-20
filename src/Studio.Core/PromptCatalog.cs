using System.Text.Json;

namespace Studio.Core;

public sealed record PromptOption(string Id, string Label, string Fragment, string[]? Palette = null)
{
    public override string ToString() => Label;
}

public sealed record PromptQuickPreset(string Id, string Label, Dictionary<string, string> Selections)
{
    public override string ToString() => Label;
}

public sealed record PromptBuildResult(string Prompt, IReadOnlyList<string> Warnings);

public sealed class PromptCatalog
{
    public const string Operation = "operation";
    public const string Scene = "scene";
    public const string Architecture = "architecture";
    public const string Mood = "mood";
    public const string Tone = "tone";
    public const string Lighting = "lighting";
    public const string Visualization = "visualization";
    public const string Environment = "environment";
    public const string Materials = "materials";
    public const string Freedom = "freedom";
    public const string Typology = "typology";
    public const string Weather = "weather";
    public const string Season = "season";
    public const string Landscape = "landscape";
    public const string Entourage = "entourage";
    public const string Occupancy = "occupancy";
    public const string Camera = "camera";
    public const string PostProcessing = "post_processing";
    public const string Detail = "detail";
    public static readonly string[] Categories = [Operation, Scene, Architecture, Mood, Tone, Lighting, Visualization,
        Environment, Materials, Freedom, Typology, Weather, Season, Landscape, Entourage, Occupancy, Camera, PostProcessing, Detail];

    public int Version { get; init; }
    public Dictionary<string, PromptOption[]> Options { get; init; } = [];
    public PromptQuickPreset[] QuickPresets { get; init; } = [];

    public static PromptCatalog Load(string? file = null)
    {
        string json;
        if (file != null) json = File.ReadAllText(file);
        else
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Config", "prompts.json");
            if (File.Exists(path)) json = File.ReadAllText(path);
            else
            {
                using var stream = typeof(PromptCatalog).Assembly.GetManifestResourceStream("Studio.Core.Config.prompts.json")
                    ?? throw new InvalidDataException("Bundled prompt catalog missing.");
                using var reader = new StreamReader(stream);
                json = reader.ReadToEnd();
            }
        }
        var result = JsonSerializer.Deserialize<PromptCatalog>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow })
            ?? throw new InvalidDataException("Empty prompt catalog.");
        result.Validate();
        return result;
    }

    public IReadOnlyList<PromptOption> Choices(string category) => Options[category];
    public PromptOption Choice(string category, string id) => Options[category].Single(o => o.Id == id);
    public Dictionary<string, string> Defaults() => Categories.ToDictionary(c => c, c => Options[c][0].Id);

    public PromptBuildResult Compose(IReadOnlyDictionary<string, string> selected, bool preserveMaterials, string? additional = null)
    {
        foreach (var category in Categories)
            if (!selected.TryGetValue(category, out var id) || !Options[category].Any(o => o.Id == id))
                throw new ArgumentException($"Unknown {category} selection.");
        var warnings = new List<string>();
        var operation = selected[Operation];
        var strict = selected[Freedom] == "strict";
        var keepCamera = strict || selected[Freedom] == "enhance";
        var lightingOnly = operation == "lighting_only";
        var interior = selected[Scene] == "interior";
        var sections = new List<string> {
            Choice(Operation, operation).Fragment,
            "Use the supplied image as the reference. No text, logos, watermark or invented architectural elements.",
            Choice(Freedom, selected[Freedom]).Fragment
        };
        void Add(string category)
        {
            var fragment = Choice(category, selected[category]).Fragment;
            if (!string.IsNullOrWhiteSpace(fragment)) sections.Add(fragment);
        }
        Add(Scene);
        Add(Typology);
        if (strict && selected[Architecture] != "preserve") warnings.Add("Strict Preservation ignores architectural style changes.");
        else if (lightingOnly && selected[Architecture] != "preserve") warnings.Add("Lighting only ignores architectural style changes.");
        else Add(Architecture);
        if (lightingOnly && selected[Mood] != "neutral") warnings.Add("Lighting only ignores mood changes.");
        else Add(Mood);
        if (lightingOnly && selected[Tone] != "natural") warnings.Add("Lighting only ignores color grading changes.");
        else Add(Tone);
        Add(Lighting);
        if (lightingOnly && selected[Visualization] != "as_source") warnings.Add("Lighting only ignores visualization style changes.");
        else Add(Visualization);
        if (strict && selected[Environment] != "preserve") warnings.Add("Strict Preservation ignores environment changes.");
        else if (lightingOnly && selected[Environment] != "preserve") warnings.Add("Lighting only ignores environment changes.");
        else Add(Environment);
        foreach (var category in new[] { Weather, Season, Landscape, Entourage, Occupancy, Camera })
        {
            if ((strict || lightingOnly) && selected[category] != Options[category][0].Id)
                warnings.Add($"{Choice(category, selected[category]).Label} is ignored by the selected preservation task.");
            else if (keepCamera && category == Camera && selected[category] != "preserve")
                warnings.Add("Camera changes are ignored because the selected design freedom preserves the original view.");
            else if (interior && (category == Weather || category == Season || category == Landscape) && selected[category] != Options[category][0].Id)
                warnings.Add($"{Choice(category, selected[category]).Label} is ignored for an interior scene.");
            else if (category == Occupancy && selected[Entourage] == "none" && selected[Occupancy] != "preserve")
                warnings.Add("Occupancy activity is ignored while Entourage is set to None.");
            else Add(category);
        }
        if (preserveMaterials) sections.Add("Preserve existing material assignments and material colors.");
        if (selected[Materials] != "preserve")
        {
            if (preserveMaterials || strict || lightingOnly) warnings.Add("Material changes are ignored because preservation is enabled.");
            else Add(Materials);
        }
        Add(PostProcessing);
        Add(Detail);
        if (!string.IsNullOrWhiteSpace(additional)) sections.Add("Additional instructions: " + additional.Trim());
        sections.Add("These prompt constraints express intent; geometry and camera fidelity are not guaranteed.");
        var prompt = string.Join(" ", sections);
        if (prompt.Length > 8000) throw new ArgumentException("Generated prompt exceeds 8000 characters.");
        return new(prompt, warnings);
    }

    private void Validate()
    {
        if (Version != 1 || Options.Count != Categories.Length || Categories.Any(c => !Options.ContainsKey(c)))
            throw new InvalidDataException("Invalid prompt catalog categories or version.");
        foreach (var category in Categories)
        {
            var choices = Options[category];
            if (choices.Length == 0 || choices.Length > 40 || choices.Any(o => string.IsNullOrWhiteSpace(o.Id) ||
                string.IsNullOrWhiteSpace(o.Label) || o.Id.Length > 64 || o.Label.Length > 80 || o.Fragment.Length > 600 ||
                o.Palette is { Length: > 8 } || (o.Palette != null && o.Palette.Any(color => color == null ||
                    color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit)))) ||
                choices.Select(o => o.Id).Distinct(StringComparer.Ordinal).Count() != choices.Length)
                throw new InvalidDataException($"Invalid {category} prompt options.");
            if (category == Tone && choices.Any(o => o.Palette is not { Length: >= 3 and <= 8 }))
                throw new InvalidDataException("Color tone option missing a sample palette.");
        }
        if (QuickPresets.Length > 40 || QuickPresets.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != QuickPresets.Length)
            throw new InvalidDataException("Invalid quick presets.");
        foreach (var preset in QuickPresets)
        {
            if (string.IsNullOrWhiteSpace(preset.Id) || string.IsNullOrWhiteSpace(preset.Label) || preset.Selections == null ||
                preset.Selections.Any(kv => !Options.TryGetValue(kv.Key, out var choices) || !choices.Any(o => o.Id == kv.Value)))
                throw new InvalidDataException("Invalid quick preset selection.");
        }
    }
}
