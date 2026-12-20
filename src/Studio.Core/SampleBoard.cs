namespace Studio.Core;

// Package demonstration content built from the project's own image, without external assets.
public static class SampleBoard
{
    public static void Create(string root)
    {
        if (new[] { ImageEdits.FileName, LocalPresets.FileName, Presentation.FileName }.Any(f => File.Exists(ProjectStore.Resolve(root, f))))
            throw new InvalidOperationException("Sample board requires a project without editor recipes.");
        var project = ProjectStore.Load(root); double w = project.Source.Width, h = project.Source.Height;
        LocalPresets.Save(root, "Original tone", new());
        var tone = LocalPresets.Save(root, "Soft monochrome", new(8, true));
        var edits = ImageEdits.Load(root);
        ImageEdits.Save(root, ImageEdits.Apply(edits, LocalPresets.Apply(tone, edits.States[0])));
        var inset = Presentation.ImportImage(root, ProjectStore.Resolve(root, project.Source.Path));
        var title = new PresentationLayer(Guid.NewGuid().ToString(), "Board title", "text", w * .04, h * .035, w * .9, Math.Max(1, h * .2),
            Text: "CONCEPT / 01", FontSize: Math.Clamp(w * .06, 1, 512), Color: "#18232D",FontFamily:"Sarabun",FontWeight:"Bold");
        var image = new PresentationLayer(Guid.NewGuid().ToString(), "Original color reference", "image", w * .73, h * .66, Math.Max(1, w * .23), Math.Max(1, h * .23),
            Asset: inset, Attribution: "Project source; bundled demo uses an original generated geometric illustration");
        var footer = new PresentationLayer(Guid.NewGuid().ToString(), "Board caption", "text", w * .04, h * .9, w * .9, Math.Max(1, h * .08),
            Text: "LOCAL STUDY / ORIGINAL RETAINED", FontSize: Math.Clamp(w * .025, 1, 512), Color: "#18232D",FontFamily:"Lato");
        var step=new PresentationLayer(Guid.NewGuid().ToString(),"Review step 1","number",w*.64,h*.69,Math.Max(1,w*.045),Math.Max(1,w*.045),Text:"1",FontSize:Math.Clamp(w*.025,1,512),Color:"#0C8F88",FontFamily:"Sarabun",FontWeight:"Bold");
        var arrow=new PresentationLayer(Guid.NewGuid().ToString(),"Reference arrow","arrow",w*.69,h*.705,Math.Max(1,w*.035),Math.Max(1,h*.025),Color:"#0C8F88",StrokeWidth:Math.Clamp(w*.002,.5,100));
        Presentation.Save(root, Presentation.Apply(Presentation.Load(root), [title, image, footer,step,arrow]));
    }
}
