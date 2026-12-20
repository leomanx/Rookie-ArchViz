namespace Studio.Core;

public sealed record AiModelOption(string Id, string Label, string Provider, string? Resolution, string PricingNote)
{
    public override string ToString() => Label;
}
public sealed record AiPromptTemplate(string Label, string Instructions)
{
    public override string ToString() => Label;
}
public sealed record AiPromptChoice(string Label, string Instructions)
{
    public override string ToString() => Label;
}
public static class AiOptions
{
    public static IReadOnlyList<AiModelOption> Models { get; } = [
        new("black-forest-labs/flux.2-klein-4b", "Economy · FLUX.2 Klein 4B", "black-forest-labs", null,
            "Provider-default size. The planning estimate assumes 4 MP for megapixel pricing."),
        new("bytedance-seed/seedream-5-0-flash", "Economy · Seedream 5.0 Flash", "seed", "2K",
            "2K material and lighting studies with a per-image estimate."),
        new(OpenRouterImageClient.Model, "Balanced · Seedream 4.5 · tested", "seed", "2K",
            "2K output. Render and refine tested with real Revit images."),
        new("google/gemini-3.1-flash-image", "Premium · Nano Banana 2", "google-ai-studio", "2K",
            "2K output. The planning estimate uses 8,192 tokens per token-priced line."),
        new("openai/gpt-image-2.6-flare", "Premium · GPT Image 2.6 Flare", "openai", null,
            "Provider-default size. The planning estimate uses 8,192 tokens per token-priced line."),
        new("google/gemini-3-pro-image-preview", "Premium · Gemini 3 Pro Image", "google-ai-studio/global", "2K",
            "2K output. The planning estimate uses 8,192 tokens per token-priced line.") ];
    public static AiModelOption Get(string id) => Models.Single(m => m.Id == id);
    private const string Preserve = "Preserve the exact input camera, framing, perspective, proportions, walls, columns, beams, doors and window openings. Do not zoom, crop, move the camera, add or remove architecture. Keep the original composition and aspect ratio. No people, text or watermark. These instructions express intent, not a geometry guarantee. ";
    public static IReadOnlyList<AiPromptTemplate> Templates { get; } = [
        new("Material study", Preserve + "Create a realistic architectural material study. Keep the room unfurnished unless the reference already contains furniture."),
        new("Lighting only", Preserve + "Change only illumination and exposure. Preserve all existing materials, colors and furnishings."),
        new("Preserve composition", Preserve + "Improve material realism and subtle lighting while staying as close as possible to the reference image. Avoid decorative additions."),
        new("Refine selected result", Preserve + "Refine only the requested detail: softer daylight and less blown-out glazing. Retain material palette and all other visual details."),
        new("Creative concept", "Develop an architectural concept from this reference. Explore material palette, lighting and atmosphere. Keep recognizable massing and openings; artistic variations are permitted. No text or watermark. Label this as a concept, not an accurate architectural render.") ];
    public static IReadOnlyList<AiPromptChoice> Moods { get; } = [
        new("As source", ""),
        new("Warm daylight", "Use warm natural daylight with soft, restrained shadows."),
        new("Cool daylight", "Use clear cool daylight with balanced contrast."),
        new("Calm evening", "Use a calm evening atmosphere with gentle interior illumination."),
        new("Dramatic", "Use directional light and deeper shadows without obscuring architectural details.") ];
    public static IReadOnlyList<AiPromptChoice> Styles { get; } = [
        new("As source", ""),
        new("Photorealistic", "Use realistic architectural photography, physically plausible materials and restrained post-processing."),
        new("Minimal", "Use a clean minimal visual language with quiet surfaces and limited decoration."),
        new("Editorial", "Use a refined architectural editorial look with natural texture and balanced exposure."),
        new("Concept sketch", "Use an architectural concept illustration style; this is not a photorealistic render.") ];
    public static IReadOnlyList<AiPromptChoice> Palettes { get; } = [
        new("As source", ""),
        new("Warm neutral", "Use warm off-white plaster, light stone and dark bronze details."),
        new("Cool neutral", "Use pale gray mineral surfaces, light concrete and dark charcoal details."),
        new("Natural timber", "Use light natural timber accents with muted stone and soft white surfaces."),
        new("Earth tones", "Use muted clay, sand and warm stone finishes with restrained dark accents.") ];

    public static string Compose(AiPromptTemplate template, AiPromptChoice mood, AiPromptChoice style, AiPromptChoice palette)
    {
        if (!Templates.Contains(template) || !Moods.Contains(mood) || !Styles.Contains(style) || !Palettes.Contains(palette))
            throw new ArgumentException("Unknown AI prompt option.");
        // A lighting-only operation must not silently change finishes or visual style.
        var sections = new List<string> { template.Instructions };
        if (mood.Instructions.Length > 0) sections.Add(mood.Instructions);
        if (template.Label != "Lighting only")
        {
            if (style.Instructions.Length > 0) sections.Add(style.Instructions);
            if (template.Label != "Refine selected result" && palette.Instructions.Length > 0) sections.Add(palette.Instructions);
        }
        return string.Join(" ", sections);
    }
}
