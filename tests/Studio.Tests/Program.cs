using System.Reflection;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Studio.Core;
using Studio.Contracts;
using Studio.Providers.Mock;

// Test-only subprocess roles. Production worker/app have no crash-test switches.
if (args.Length == 3 && args[0] == "--crash-host")
{
    await new JobRunner().RunAsync(args[1], args[2], CancellationToken.None);
    return 0;
}
if (args.Length == 2 && args.All(Path.IsPathFullyQualified))
{
    Console.WriteLine(JsonSerializer.Serialize(new MockProvider().Capabilities));
    await using (var partial = new FileStream(args[1], FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        await partial.WriteAsync(new byte[] { 137, 80, 78, 71 });
    var projectRoot = Path.GetDirectoryName(Path.GetDirectoryName(args[0]))!;
    var marker = Path.Combine(projectRoot, "worker-ready.json");
    File.WriteAllText(marker + ".tmp", JsonSerializer.Serialize(new { pid = Environment.ProcessId }));
    File.Move(marker + ".tmp", marker);
    await Task.Delay(TimeSpan.FromSeconds(30));
    return 0;
}

var repo = Path.GetFullPath(args.Length == 0 ? "." : args[0]);
var worker = Path.Combine(repo,"src/Studio.Worker/bin/Debug/net8.0/Studio.Worker.dll");
var fixture = Path.Combine(repo,"tools/test_fixtures/view.png");
var baseDir = Path.GetFullPath(Path.Combine(repo,".artifacts/tests",Guid.NewGuid().ToString("N")));
Directory.CreateDirectory(baseDir);
int passed=0,failed=0;
async Task Test(string name, Func<Task> action)
{
    try { await action(); passed++; Console.WriteLine("PASS " + name); }
    catch(Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.GetType().Name + " " + e.Message); }
}
void Assert(bool value) { if (!value) throw new Exception("Assertion failed"); }
void Reject(Action action) { try { action(); } catch (Exception e) when (e is InvalidDataException or JsonException or IOException or InvalidOperationException) { return; } throw new Exception("Unsafe input accepted"); }
string Create()
{
    var path = Path.Combine(baseDir,Guid.NewGuid().ToString("N"));
    ProjectStore.Create(path,fixture,"Test capture",new("Fixture","1",null,"test-view","orthographic"));return path;
}
void Mutate(string path, Action<JsonNode> change)
{
    var file=Path.Combine(path,"manifest.json"); var json=JsonNode.Parse(File.ReadAllText(file))!; change(json); File.WriteAllText(file,json.ToJsonString());
}
await Test("AI mood and style choices compose consistent instructions", () => {
    var material = AiOptions.Compose(AiOptions.Templates[0], AiOptions.Moods[1], AiOptions.Styles[1], AiOptions.Palettes[1]);
    Assert(material.Contains("warm natural daylight") && material.Contains("architectural photography") && material.Contains("warm off-white plaster"));
    var lighting = AiOptions.Compose(AiOptions.Templates[1], AiOptions.Moods[2], AiOptions.Styles[4], AiOptions.Palettes[3]);
    Assert(lighting.Contains("cool daylight") && !lighting.Contains("concept illustration") && !lighting.Contains("timber accents"));
    Assert(material.Contains("geometry guarantee"));
    return Task.CompletedTask;
});
await Test("modular prompt catalog composes presets and protects strict design constraints", () => {
    var catalog = PromptCatalog.Load(Path.Combine(repo, "src", "Studio.Core", "Config", "prompts.json"));
    Assert(PromptCatalog.Categories.Length == 19 && catalog.QuickPresets.Length == 12);
    Assert(catalog.Choices(PromptCatalog.Architecture).Count == 16 && catalog.Choices(PromptCatalog.Mood).Count == 15 &&
        catalog.Choices(PromptCatalog.Visualization).Any(o => o.Id == "sketch") &&
        catalog.Choices(PromptCatalog.Lighting).Any(o => o.Id == "chiaroscuro") &&
        catalog.Choices(PromptCatalog.Environment).Any(o => o.Id == "desert"));
    Assert(catalog.Choices(PromptCatalog.Tone).All(o => o.Palette is { Length: 5 }) &&
        catalog.Choices(PromptCatalog.Materials).Where(o => o.Id != "preserve").All(o => o.Palette is { Length: 5 }));
    var invalidPalette = Path.Combine(baseDir, "invalid-palette.json");
    File.WriteAllText(invalidPalette, File.ReadAllText(Path.Combine(repo, "src", "Studio.Core", "Config", "prompts.json"))
        .Replace("#F5F2EC", "#GGGGGG", StringComparison.Ordinal));
    Reject(() => PromptCatalog.Load(invalidPalette));
    var selected = catalog.Defaults();
    foreach (var (category, id) in catalog.QuickPresets.Single(p => p.Id == "hospitality").Selections)
        selected[category] = id;
    selected[PromptCatalog.Architecture] = "brutalist";
    selected[PromptCatalog.Materials] = "concrete";
    var strict = catalog.Compose(selected, preserveMaterials: true);
    Assert(strict.Prompt.Contains("understated luxury") && strict.Prompt.Contains("golden-hour") &&
        !strict.Prompt.Contains("monolithic") && !strict.Prompt.Contains("Use exposed concrete"));
    Assert(strict.Warnings.Count >= 2);
    selected[PromptCatalog.Freedom] = "explore";
    var exploratory = catalog.Compose(selected, preserveMaterials: false, "Keep the main entrance visible.");
    Assert(exploratory.Prompt.Contains("monolithic") && exploratory.Prompt.Contains("Use exposed concrete") &&
        exploratory.Prompt.Contains("Keep the main entrance visible."));
    selected[PromptCatalog.Operation] = "lighting_only";
    var lighting = catalog.Compose(selected, preserveMaterials: false);
    Assert(!lighting.Prompt.Contains("monolithic") && !lighting.Prompt.Contains("Use exposed concrete"));
    selected[PromptCatalog.Operation] = "material_study";
    selected[PromptCatalog.Freedom] = "strict";
    selected[PromptCatalog.Weather] = "rainy";
    var strictWeather = catalog.Compose(selected, preserveMaterials: true);
    Assert(!strictWeather.Prompt.Contains("rainy weather") && strictWeather.Warnings.Any(w => w.Contains("Rainy")));
    selected[PromptCatalog.Freedom] = "explore";
    Assert(catalog.Compose(selected, preserveMaterials: false).Prompt.Contains("rainy weather"));
    return Task.CompletedTask;
});
await Test("project archive preserves rendered history, excludes unrelated files and refuses overwrite", async () => {
    var root = Create();
    await new JobRunner().RunAsync(root, worker, CancellationToken.None);
    File.WriteAllText(Path.Combine(root, "private-note.txt"), "not transferable");
    var archive = Path.Combine(baseDir, Guid.NewGuid() + ".avproject");
    ProjectArchive.Export(root, archive);
    using (var zip = ZipFile.OpenRead(archive)) Assert(zip.Entries.Count == 3);
    var restored = Path.Combine(baseDir, "Imported ไทย " + Guid.NewGuid());
    ProjectArchive.Import(archive, restored);
    var loaded = ProjectStore.Load(restored);
    Assert(loaded.Id == ProjectStore.Load(root).Id && loaded.Jobs.Count == 1 && loaded.Jobs[0].Status == "completed");
    var archiveHash = ProjectStore.Hash(archive);
    Reject(() => ProjectArchive.Export(root, archive));
    Reject(() => ProjectArchive.Import(archive, restored));
    Assert(ProjectStore.Hash(archive) == archiveHash);
    await new JobRunner().RunAsync(restored, worker, CancellationToken.None);
    Assert(ProjectStore.Load(restored).Jobs.Count == 2);
});
await Test("archive rejects traversal, duplicate names, unexpected files and tampered images without publishing", () => {
    var original = Create();
    foreach (var badName in new[] { "../escape.txt", "source/CON.png", "manifest.json", "source/extra.png", "tools/run.exe" }) {
        var archive = Path.Combine(baseDir, Guid.NewGuid() + ".avproject");
        ProjectArchive.Export(original, archive);
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update)) {
            using var output = new StreamWriter(zip.CreateEntry(badName).Open()); output.Write("unexpected");
        }
        var target = Path.Combine(baseDir, Guid.NewGuid().ToString());
        Reject(() => ProjectArchive.Import(archive, target));
        Assert(!Directory.Exists(target));
    }
    var tampered = Path.Combine(baseDir, Guid.NewGuid() + ".avproject");
    ProjectArchive.Export(original, tampered);
    using (var zip = ZipFile.Open(tampered, ZipArchiveMode.Update)) {
        zip.GetEntry("source/input.png")!.Delete();
        using var output = new StreamWriter(zip.CreateEntry("source/input.png").Open()); output.Write("bad image");
    }
    Reject(() => ProjectArchive.Import(tampered, Path.Combine(baseDir, Guid.NewGuid().ToString())));
    Assert(!Directory.EnumerateDirectories(baseDir, "archive-import-*").Any());
    return Task.CompletedTask;
});
await Test("archive export respects writer lock and rejects interrupted history", () => {
    var root = Create();
    var target = Path.Combine(baseDir, Guid.NewGuid() + ".avproject");
    using (ProjectStore.AcquireWriter(root)) Reject(() => ProjectArchive.Export(root, target));
    var p = ProjectStore.Load(root);
    ProjectStore.Save(root, p with { Jobs = new[] { new RenderJob(Guid.NewGuid().ToString(), "running", DateTimeOffset.UtcNow, InputHash: p.Source.Sha256) } });
    Reject(() => ProjectArchive.Export(root, target));
    Assert(!File.Exists(target));
    return Task.CompletedTask;
});
await Test("archive rejects oversized manifests and symbolic link entries", () => {
    foreach (var linked in new[] { false, true }) {
        var archive = Path.Combine(baseDir, Guid.NewGuid() + ".avproject");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create)) {
            var manifest = zip.CreateEntry("manifest.json");
            using (var output = new StreamWriter(manifest.Open())) output.Write(linked ? "{}" : new string('x', 2 * 1024 * 1024 + 1));
            var asset = zip.CreateEntry("source/input.png");
            if (linked) asset.ExternalAttributes = unchecked((int)0xA1FF0000);
            using var image = new StreamWriter(asset.Open()); image.Write("target");
        }
        var target = Path.Combine(baseDir, Guid.NewGuid().ToString());
        Reject(() => ProjectArchive.Import(archive, target));
        Assert(!Directory.Exists(target));
    }
    return Task.CompletedTask;
});
await Test("complete draft loop preserves brief approval and escaped standalone review through archive", async () => {
    var root = Create();
    Reject(() => ProjectWorkflow.ApproveLatest(root));
    ProjectWorkflow.SaveBrief(root, "ไทย <script>alert(1)</script>", "Warm modern");
    var job = await new JobRunner().RunAsync(root, worker, CancellationToken.None);
    ProjectWorkflow.ApproveLatest(root);
    var review = Path.Combine(baseDir, Guid.NewGuid() + ".html");
    ProjectReview.Export(root, review);
    var html = File.ReadAllText(review);
    Assert(html.Contains("Approved mock preview") && html.Contains("&lt;script&gt;") && !html.Contains("<script>") && html.Contains("data:image/png;base64,"));
    Reject(() => ProjectReview.Export(root, review));
    var archive = Path.Combine(baseDir, Guid.NewGuid() + ".avproject");
    ProjectArchive.Export(root, archive);
    var restored = Path.Combine(baseDir, "draft ไทย " + Guid.NewGuid());
    ProjectArchive.Import(archive, restored);
    Assert(ProjectWorkflow.Load(restored) == ProjectWorkflow.Load(root));
    Assert(ProjectWorkflow.Load(restored).ApprovedJobId == job.Id);
    await new JobRunner().RunAsync(restored, worker, CancellationToken.None);
    var nextReview = Path.Combine(baseDir, Guid.NewGuid() + ".html");
    ProjectReview.Export(restored, nextReview);
    Assert(File.ReadAllText(nextReview).Contains("latest preview not approved"));
    ProjectWorkflow.SaveBrief(restored, "Refine notes", "Concept");
    Assert(ProjectWorkflow.Load(restored).ApprovedJobId == null);
});
await Test("history approval and review target a selected completed job after later attempts", async () => {
    var root = Create();
    var first = await new JobRunner().RunAsync(root, worker, CancellationToken.None);
    var second = await new JobRunner().RunAsync(root, worker, CancellationToken.None);
    var failedJob = await new JobRunner().RunAsync(root, Path.Combine(baseDir, "missing.dll"), CancellationToken.None);
    ProjectWorkflow.Approve(root, first.Id);
    Assert(ProjectWorkflow.Load(root).ApprovedJobId == first.Id);
    var report = Path.Combine(baseDir, Guid.NewGuid() + ".html");
    ProjectReview.Export(root, report, first.Id);
    var html = File.ReadAllText(report);
    Assert(html.Contains("Approved mock preview") && html.Contains(first.Id) && !html.Contains(second.Id));
    Reject(() => ProjectWorkflow.Approve(root, failedJob.Id));
    Reject(() => ProjectWorkflow.Approve(root, Guid.NewGuid().ToString()));
    Reject(() => ProjectReview.Export(root, Path.Combine(baseDir, Guid.NewGuid() + ".html"), failedJob.Id));
    var archive = Path.Combine(baseDir, Guid.NewGuid() + ".avproject");
    ProjectArchive.Export(root, archive);
    var restored = Path.Combine(baseDir, "selected-" + Guid.NewGuid());
    ProjectArchive.Import(archive, restored);
    Assert(ProjectWorkflow.Load(restored).ApprovedJobId == first.Id);
    var latest = Path.Combine(baseDir, Guid.NewGuid() + ".html");
    ProjectReview.Export(restored, latest);
    Assert(File.ReadAllText(latest).Contains(second.Id) && File.ReadAllText(latest).Contains("latest preview not approved"));
});
await Test("workflow rejects oversized notes invalid versions and missing approved jobs", () => {
    var root = Create();
    Reject(() => ProjectWorkflow.SaveBrief(root, new string('x',8001), "Concept"));
    Reject(() => ProjectWorkflow.SaveBrief(root, "notes", ""));
    foreach(var draft in new[] { new WorkflowDraft(Version:2), new WorkflowDraft(ApprovedJobId:Guid.NewGuid().ToString(), ApprovedUtc:DateTimeOffset.UtcNow) }) {
        File.WriteAllText(ProjectStore.Resolve(root, ProjectWorkflow.FileName), JsonSerializer.Serialize(draft, ProjectStore.Json));
        Reject(() => ProjectWorkflow.Load(root));
        Reject(() => ProjectArchive.Export(root, Path.Combine(baseDir,Guid.NewGuid()+".avproject")));
    }
    return Task.CompletedTask;
});
await Test("local edits preserve protected pixels alpha and source; undo redo and archive reopen", () => {
    byte[] pixels = [10, 20, 30, 127, 40, 50, 60, 255, 70, 80, 90, 100, 100, 110, 120, 255];
    var edit = new ImageAdjustment(20, true, new(0, 0, 1, 1));
    var output = ImageEdits.Render(pixels, 2, 2, edit);
    Assert(output[0] == 42 && output[1] == 42 && output[2] == 42 && output[3] == 127);
    Assert(output.Skip(4).SequenceEqual(pixels.Skip(4)) && pixels[0] == 10);
    var inverse = ImageEdits.Render(pixels, 2, 2, edit with { Region = edit.Region! with { Inverted = true } });
    Assert(inverse.Take(4).SequenceEqual(pixels.Take(4)) && inverse[4] != pixels[4]);
    var root = Create(); var hash = ProjectStore.Load(root).Source.Sha256;
    var initial = ImageEdits.Load(root);
    var changed = ImageEdits.Apply(initial, edit);
    ImageEdits.Save(root, ImageEdits.Undo(changed));
    Assert(ImageEdits.Load(root).Cursor == 0);
    ImageEdits.Save(root, ImageEdits.Redo(ImageEdits.Load(root)));
    var archive = Path.Combine(baseDir, Guid.NewGuid() + ".avproject"); ProjectArchive.Export(root, archive);
    var restored = Path.Combine(baseDir, "edited-" + Guid.NewGuid()); ProjectArchive.Import(archive, restored);
    var recipe = ImageEdits.Load(restored);
    Assert(recipe.Cursor == 1 && recipe.States[1] == edit && ProjectStore.Load(root).Source.Sha256 == hash);
    var branch = ImageEdits.Apply(ImageEdits.Undo(recipe), new(10));
    Assert(branch.States.Length == 2 && ImageEdits.Redo(branch).Cursor == 1 && branch.States[1].Brightness == 10);
    return Task.CompletedTask;
});
await Test("local edit recipes reject mismatched source and invalid masks", () => {
    var root = Create(); var recipe = ImageEdits.Load(root);
    Reject(() => ImageEdits.Save(root, recipe with { SourceHash = new string('0', 64) }));
    Reject(() => ImageEdits.Save(root, recipe with { Cursor = 99 }));
    Reject(() => ImageEdits.Save(root, recipe with { States = [new(101)] }));
    Reject(() => ImageEdits.Save(root, recipe with { States = [new(Region: new(0, 0, int.MaxValue, 2))] }));
    Assert(!File.Exists(ProjectStore.Resolve(root, ImageEdits.FileName)));
    return Task.CompletedTask;
});
await Test("local preset revisions bundle transfer and project archive preserve reusable settings", () => {
    var root = Create();
    var first = LocalPresets.Save(root, "Competition mono", new(20, true, new(0, 0, 2, 2)));
    var second = LocalPresets.Save(root, "Competition mono", new(30, true), first.Id);
    Assert(second.Revision == 2 && second.Id == first.Id && LocalPresets.Load(root).Presets[0].Brightness == 20);
    var path = Path.Combine(baseDir, Guid.NewGuid() + ".arpreset"); LocalPresets.Export(first, path);
    var other = Create(); var imported = LocalPresets.Import(other, path);
    Assert(imported.Id != first.Id && imported.Brightness == 20 && imported.Revision == 1);
    var current = new ImageAdjustment(0, false, new(1, 1, 1, 1, true));
    Assert(LocalPresets.Apply(imported, current).Region == current.Region && LocalPresets.Apply(imported, current).Grayscale);
    var archive = Path.Combine(baseDir, Guid.NewGuid() + ".avproject"); ProjectArchive.Export(root, archive);
    var restored = Path.Combine(baseDir, "presets-" + Guid.NewGuid()); ProjectArchive.Import(archive, restored);
    Assert(LocalPresets.Load(restored).Presets.SequenceEqual(LocalPresets.Load(root).Presets));
    using (var zip = ZipFile.Open(path, ZipArchiveMode.Update)) { using var entry = new StreamWriter(zip.CreateEntry("run.py").Open()); entry.Write("not executable"); }
    Reject(() => LocalPresets.Import(other, path));
    Reject(() => LocalPresets.Save(root, "bad", new(101)));
    return Task.CompletedTask;
});
await Test("presentation layers assets undo redo and attribution survive relocated archive", () => {
    var root = Create(); var initial = Presentation.Load(root);
    var asset = Presentation.ImportImage(root, fixture);
    var text = new PresentationLayer(Guid.NewGuid().ToString(), "Title", "text", 10, 10, 200, 30, Text: "Concept ไทย", Color: "#102030");
    var image = new PresentationLayer(Guid.NewGuid().ToString(), "Overlay", "image", 20, 50, 100, 80, Opacity: .5, Rotation: 15, Asset: asset, Attribution: "Original test illustration");
    var edited = Presentation.Apply(initial, [text, image]); Presentation.Save(root, edited);
    Presentation.Save(root, Presentation.Undo(edited)); Assert(Presentation.Load(root).Cursor == 0);
    Presentation.Save(root, Presentation.Redo(Presentation.Load(root)));
    var archive = Path.Combine(baseDir, Guid.NewGuid() + ".avproject"); ProjectArchive.Export(root, archive);
    var restored = Path.Combine(baseDir, "board-" + Guid.NewGuid()); ProjectArchive.Import(archive, restored);
    var loaded = Presentation.Load(restored);
    Assert(loaded.States[loaded.Cursor].Layers.SequenceEqual(new[] { text, image }));
    Assert(ProjectStore.Hash(ProjectStore.Resolve(restored, asset.Path)) == asset.Sha256);
    var invalid = Presentation.Apply(loaded, [text with { X = double.NaN }]); Reject(() => Presentation.Save(restored, invalid));
    Reject(() => Presentation.Save(restored, loaded with { SourceHash = "bad" }));
    File.AppendAllText(ProjectStore.Resolve(restored, asset.Path), "tampered"); Reject(() => Presentation.Load(restored));
    Assert(ProjectStore.Load(root).Source.Sha256 == initial.SourceHash);
    return Task.CompletedTask;
});
await Test("advanced local tone and region effects preserve protected pixels and survive portable presets", () => {
    var root=Create(); var legacy=ImageEdits.Load(root) with { Version=1 };
    File.WriteAllText(ProjectStore.Resolve(root,ImageEdits.FileName),JsonSerializer.Serialize(legacy,ProjectStore.Json));
    Assert(ImageEdits.Load(root).Version==2);
    byte[] pixels=[10,30,90,255,20,40,100,128,200,180,160,255,220,200,180,255];
    var mask=new ImageRegion(0,0,1,2);
    var tone=new ImageAdjustment(Contrast:30,Saturation:-100,Region:mask);
    var result=ImageEdits.Render(pixels,2,2,tone);
    Assert(result[0]==result[1] && result[1]==result[2] && result[3]==255);
    Assert(result[4..8].SequenceEqual(pixels[4..8]) && result[12..16].SequenceEqual(pixels[12..16]));
    var mosaic=ImageEdits.Render(pixels,2,2,tone with { Brightness=0,Contrast=0,Saturation=0,RegionEffect="pixelate",PixelSize=2 });
    Assert(mosaic[0]==105 && mosaic[8]==105 && mosaic[1]==105 && mosaic[4..8].SequenceEqual(pixels[4..8]));
    var cover=ImageEdits.Render(pixels,2,2,new(Region:mask with { Inverted=true },RegionEffect:"cover"));
    Assert(cover[..4].SequenceEqual(pixels[..4]) && cover[4]==0 && cover[5]==0 && cover[6]==0 && cover[7]==255);
    Reject(()=>ImageEdits.Render(pixels,2,2,new(RegionEffect:"cover")));
    Reject(()=>ImageEdits.Render(pixels,2,2,new(Contrast:101)));
    var saved=ImageEdits.Apply(ImageEdits.Load(root),tone); ImageEdits.Save(root,saved);
    var preset=LocalPresets.Save(root,"Soft mono",tone); var bundle=Path.Combine(baseDir,Guid.NewGuid()+".arpreset"); LocalPresets.Export(preset,bundle);
    var other=Create(); var imported=LocalPresets.Import(other,bundle); var applied=LocalPresets.Apply(imported,new(Region:mask,RegionEffect:"cover"));
    Assert(applied.Contrast==30 && applied.Saturation==-100 && applied.Region==mask && applied.RegionEffect=="cover");
    var archive=Path.Combine(baseDir,Guid.NewGuid()+".avproject"); ProjectArchive.Export(root,archive);
    var restored=Path.Combine(baseDir,"tone-"+Guid.NewGuid()); ProjectArchive.Import(archive,restored);
    Assert(ImageEdits.Load(restored).States.Last()==tone && ProjectStore.Load(restored).Source.Sha256==legacy.SourceHash);
    return Task.CompletedTask;
});
await Test("markup selection rotation locking grid alignment and image proportions survive archive", () => {
    var root=Create(); var asset=Presentation.ImportImage(root,fixture);
    var box=new PresentationLayer(Guid.NewGuid().ToString(),"Markup","rectangle",20,20,80,30,Rotation:90,Locked:true,Color:"#28BFB2");
    var hidden=box with { Id=Guid.NewGuid().ToString(),Visible=false };
    Assert(PresentationTools.HitTest([box,hidden],60,35)==box);
    Assert(PresentationTools.HitTest([box],25,25)==null);
    Assert(PresentationTools.Move(box,50,50)==box && PresentationTools.Align(box,"Left",320,240)==box);
    var moved=PresentationTools.Move(box with { Locked=false },13,16,10); Assert(moved.X==30 && moved.Y==40);
    var left=PresentationTools.Align(box with { Locked=false },"Left",320,240); Assert(Math.Abs(left.X+left.Width/2-15)<.0001);
    var image=new PresentationLayer(Guid.NewGuid().ToString(),"Inset","image",0,0,200,200,Asset:asset);
    var fitted=PresentationTools.FitImage(image); Assert(Math.Abs(fitted.Width/fitted.Height-(double)asset.Width/asset.Height)<.0001 && fitted.Width<=200 && fitted.Height<=200);
    var shapeKinds=new[] { "rectangle","ellipse","arrow","number" };
    var shapes=shapeKinds.Select((kind,i)=>box with { Id=Guid.NewGuid().ToString(),Kind=kind,X=20+i*15,Text=(i+1).ToString(),Filled=i%2==0 }).Append(fitted).ToArray();
    var initial=Presentation.Load(root); Presentation.Save(root,Presentation.Apply(initial,shapes));
    var archive=Path.Combine(baseDir,Guid.NewGuid()+".avproject"); ProjectArchive.Export(root,archive);
    var restored=Path.Combine(baseDir,"markup-"+Guid.NewGuid()); ProjectArchive.Import(archive,restored);
    var loaded=Presentation.Load(restored); Assert(loaded.Version==2 && loaded.States.Last().Layers.SequenceEqual(shapes));
    Presentation.Save(restored,Presentation.Undo(loaded)); Assert(Presentation.Load(restored).States[0].Layers.Length==0);
    Reject(()=>Presentation.Save(root,Presentation.Apply(initial,[box with { StrokeWidth=double.NaN }])));
    return Task.CompletedTask;
});
await Test("HSV and approximate CMYK colors round-trip and output pixel settings travel in archives", () => {
    Assert(StudioColor.FromHsv(0,1,1).Hex=="#FF0000" && StudioColor.FromHsv(120,1,1).Hex=="#00FF00" && StudioColor.FromHsv(240,1,1).Hex=="#0000FF");
    Assert(StudioColor.Parse("#000000").Cmyk()==(0d,0d,0d,1d));
    foreach(var hex in new[] { "#28BFB2","#101722","#FFFFFF","#000000","#F4C361" })
    {
        var color=StudioColor.Parse(hex);var (h,s,v)=color.Hsv();var hsv=StudioColor.FromHsv(h,s,v);var (c,m,y,k)=color.Cmyk();var cmyk=StudioColor.FromCmyk(c,m,y,k);
        Assert(color==hsv && color==cmyk);
    }
    var root=Create();var source=ProjectStore.Load(root).Source;Assert(OutputSizes.Load(root).Width==source.Width);
    var settings=new OutputSize(1,1900,600,"cover","dark","jpeg",86);OutputSizes.Save(root,settings);
    var archive=Path.Combine(baseDir,Guid.NewGuid()+".avproject");ProjectArchive.Export(root,archive);
    var restored=Path.Combine(baseDir,"output-"+Guid.NewGuid());ProjectArchive.Import(archive,restored);Assert(OutputSizes.Load(restored)==settings);
    Reject(()=>OutputSizes.Save(root,settings with { Width=32768,Height=32768 }));Reject(()=>OutputSizes.Save(root,settings with { Format="exe" }));Reject(()=>OutputSizes.Save(root,settings with { JpegQuality=0 }));
    return Task.CompletedTask;
});
await Test("AI adapter response -> saved result -> refine lineage -> editable project -> portable archive", async () => {
    var root = Create(); var sent = new List<string>();
    var resultBytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j4ZkAAAAASUVORK5CYII=");
    const string rates = """{"endpoints":[{"provider_tag":"seed","supported_parameters":{"input_references":{"max":14},"resolution":{"values":["2K"]},"aspect_ratio":{"values":["16:9"]}},"pricing":[{"billable":"output_image","unit":"image","cost_usd":0.04},{"billable":"input_image","unit":"image","cost_usd":0}]}]}""";
    using var http = new HttpClient(new Studio.Tests.StubHttpHandler(async (request, ct) => {
        string body = "{}";
        if (request.RequestUri!.AbsolutePath.EndsWith("/endpoints")) body = rates;
        if (request.Method == HttpMethod.Post) {
            Assert(request.Headers.Authorization?.Parameter == "TEST_SECRET_NEVER_EXPORT");
            sent.Add(await request.Content!.ReadAsStringAsync(ct));
            body = JsonSerializer.Serialize(new { data = new[] { new { b64_json = Convert.ToBase64String(resultBytes) } }, usage = new { cost = .04m } });
        }
        return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) };
    }));
    var adapter = new OpenRouterImageClient(http);
    var first = await adapter.Run(root, "TEST_SECRET_NEVER_EXPORT", "Material study", null, .20m, CancellationToken.None);
    Assert(first.Status == "completed" && first.Output!.Width == 1 && first.ActualUsd == .04m);
    var second = await adapter.Run(root, "TEST_SECRET_NEVER_EXPORT", "Improve daylight", first.Id, .20m, CancellationToken.None);
    Assert(second.ParentId == first.Id && second.InputHash == first.Output!.Sha256 && sent.Count == 2);
    Assert(JsonNode.Parse(sent[1])!["input_references"]![0]!["image_url"]!["url"]!.GetValue<string>().EndsWith(Convert.ToBase64String(resultBytes)));
    var working = Path.Combine(baseDir, "ai-working-" + Guid.NewGuid()); AiHistory.CreateWorkingProject(root, second.Id, working);
    Assert(ProjectStore.Load(working).Source.Sha256 == second.Output!.Sha256 && AiHistory.Load(working).OriginRunId == second.Id);
    var edits = ImageEdits.Load(working); ImageEdits.Save(working, ImageEdits.Apply(edits, new(10)));
    var text = new PresentationLayer(Guid.NewGuid().ToString(), "AI caption", "text", 0, 0, 10, 10, Text:"Concept");
    Presentation.Save(working, Presentation.Apply(Presentation.Load(working), [text]));
    var archive = Path.Combine(baseDir, Guid.NewGuid() + ".avproject"); ProjectArchive.Export(root, archive);
    var restored = Path.Combine(baseDir, "ai-restored-" + Guid.NewGuid()); ProjectArchive.Import(archive, restored);
    Assert(AiHistory.Load(restored).Runs.Length == 2 && AiHistory.Load(restored).Runs[1].ParentId == first.Id);
    var review = Path.Combine(baseDir, Guid.NewGuid() + ".html"); AiReview.Export(restored, review);
    Assert(File.ReadAllText(review).Contains("AI refinement") && File.ReadAllText(review).Contains(first.Id));
    Assert(!File.ReadAllText(ProjectStore.Resolve(restored, AiHistory.FileName)).Contains("TEST_SECRET_NEVER_EXPORT"));
    File.AppendAllText(ProjectStore.Resolve(restored, first.Output!.Path), "tamper"); Reject(() => AiHistory.Load(restored));
});
await Test("AI authentication and price guards never send paid POST; errors persist without retry", async () => {
    var root = Create(); int posts = 0;
    using var unauthorized = new HttpClient(new Studio.Tests.StubHttpHandler((request, ct) => {
        if (request.Method == HttpMethod.Post) posts++;
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized));
    }));
    try { await new OpenRouterImageClient(unauthorized).Run(root,"invalid", "test", null,.20m,CancellationToken.None); throw new Exception("Unauthorized accepted"); }
    catch(HttpRequestException) { }
    Assert(posts == 0 && AiHistory.Load(root).Runs.Length == 0);
    const string rates = """{"endpoints":[{"provider_tag":"seed","supported_parameters":{"input_references":{"max":14},"resolution":{"values":["2K"]},"aspect_ratio":{"values":["16:9"]}},"pricing":[{"billable":"output_image","unit":"image","cost_usd":0.04}]}]}""";
    using var failed = new HttpClient(new Studio.Tests.StubHttpHandler((request, ct) => {
        if (request.Method == HttpMethod.Post) { posts++; return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests)); }
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(request.RequestUri!.AbsolutePath.EndsWith("endpoints") ? rates : "{}") });
    }));
    try { await new OpenRouterImageClient(failed).Run(root,"test", "test", null,.01m,CancellationToken.None); throw new Exception("Price guard ignored"); } catch(InvalidOperationException) { }
    Assert(posts == 0);
    var result = await new OpenRouterImageClient(failed).Run(root,"test", "test", null,.20m,CancellationToken.None);
    Assert(posts == 1 && result.Status == "failed" && result.ErrorCode == "HTTP_429" && AiHistory.Load(root).Runs.Length == 1);
});
await Test("Revit return queues immutable image with source view/document mapping and validates receipts", () => {
    var root = Create(); var project = ProjectStore.Load(root);
    ProjectStore.Save(root,project with { SourceView=project.SourceView with { DocumentFingerprint=new string('a',64) } });
    var queue = Path.Combine(baseDir,"revit-inbox");
    var folder=RevitReturn.Enqueue(root,project.Source.Path,"Room study",queue);
    var request=RevitReturn.Load(folder);
    Assert(request.Status=="pending" && request.DocumentFingerprint==new string('a',64) && request.SourceViewId=="test-view" && request.Image.Sha256==project.Source.Sha256);
    RevitReturn.Write(folder,request with { Status="imported", RevitViewId="test-image-view" });
    Assert(RevitReturn.Load(folder).RevitViewId=="test-image-view");
    File.AppendAllText(ProjectStore.Resolve(folder,request.Image.Path),"tampered"); Reject(()=>RevitReturn.Load(folder));
    Assert(ProjectStore.Load(root).Source.Sha256==project.Source.Sha256);
    return Task.CompletedTask;
});
await Test("Revit imported file labels match Rendering names and distinguish multiple results", () => {
    var root=Create(); var source=ProjectStore.Load(root).Source.Path;
    var queue=Path.Combine(baseDir,"named-inbox");
    var firstFolder=RevitReturn.Enqueue(root,source,"AI concept 06e5d25c",queue);
    var secondFolder=RevitReturn.Enqueue(root,source,"AI concept 06e5d25c",queue);
    var first=RevitReturn.Load(firstFolder); var second=RevitReturn.Load(secondFolder);
    var path=RevitReturn.PrepareImportImage(firstFolder,first);
    Assert(Path.GetFileNameWithoutExtension(path)==RevitReturn.ViewName(first));
    Assert(Path.GetFileName(path)!="image.png" && RevitReturn.ViewName(first)!=RevitReturn.ViewName(second));
    Assert(ProjectStore.Hash(path)==first.Image.Sha256 && RevitReturn.PrepareImportImage(firstFolder,first)==path);
    foreach(var label in new[]{"ห้องนั่งเล่น / View: A [draft]", "CON", " . ", "name\nwith\tcontrols"}) {
        var folder=RevitReturn.Enqueue(root,source,label,queue); var request=RevitReturn.Load(folder);
        var named=RevitReturn.PrepareImportImage(folder,request);
        Assert(Path.GetFileNameWithoutExtension(named)==RevitReturn.ViewName(request) && ProjectStore.Hash(named)==request.Image.Sha256);
    }
    var numberedOne = RevitReturn.Load(RevitReturn.Enqueue(root, source, "Lobby/Interior", queue,
        new RevitImageNaming("Render", false)));
    var numberedTwoFolder = RevitReturn.Enqueue(root, source, "Lobby/Interior", queue,
        new RevitImageNaming("Refine", true, RunId: Guid.NewGuid().ToString("D")));
    var numberedTwo = RevitReturn.Load(numberedTwoFolder);
    Assert(RevitReturn.ViewName(numberedOne) == "AVZ - LobbyInterior - Render - 001");
    Assert(RevitReturn.ViewName(numberedTwo).EndsWith(" - 002") && numberedTwo.Naming!.RunId != null);
    Assert(Path.GetFileNameWithoutExtension(RevitReturn.PrepareImportImage(numberedTwoFolder, numberedTwo, 2))
        == RevitReturn.ViewName(numberedTwo) + " (2)");
    File.AppendAllText(path,"tampered"); Reject(()=>RevitReturn.PrepareImportImage(firstFolder,first));
    return Task.CompletedTask;
});
await Test("2D captures retain the named view kind, no camera vectors, and Revit routing through an archive", () =>
{
    string root = Path.Combine(baseDir, "two-d-" + Guid.NewGuid().ToString("N"));
    const string viewId = "plan-source-view";
    var fingerprint = new string('a', 64);
    var source = new SourceView("Autodesk Revit", "26.4.0.32", fingerprint, viewId, "orthographic",
        CameraUnits: "unknown", ViewKind: "FloorPlan");
    ProjectStore.Create(root, fixture, "L1 - Floor Plan", source);
    var archive = Path.Combine(baseDir, "plan-" + Guid.NewGuid().ToString("N") + ".avproject");
    var restored = root + "-restored";
    ProjectArchive.Export(root, archive);
    ProjectArchive.Import(archive, restored);
    var project = ProjectStore.Load(restored);
    Assert(project.Name == "L1 - Floor Plan" && project.SourceView == source);
    Assert(project.SourceView.Eye == null && project.SourceView.Forward == null && project.SourceView.Up == null);
    var folder = RevitReturn.Enqueue(restored, project.Source.Path, project.Name,
        Path.Combine(restored, "inbox"), new RevitImageNaming("Board", false));
    var receipt = RevitReturn.Load(folder);
    Assert(receipt.SourceViewId == viewId && receipt.DocumentFingerprint == fingerprint);
    return Task.CompletedTask;
});
await Test("board updates preserve the existing Revit name and select only corresponding imported boards", () =>
{
    var root = Create();
    var project = ProjectStore.Load(root);
    var source = project.Source.Path;
    var queue = Path.Combine(root, "board-inbox");
    var board = new RevitImageNaming("Board", false);
    var firstFolder = RevitReturn.Enqueue(root, source, "Lobby review", queue, board);
    var first = RevitReturn.Load(firstFolder) with { Status = "imported", RevitViewId = "existing-view" };
    RevitReturn.Write(firstFolder, first);
    var secondFolder = RevitReturn.Enqueue(root, source, "New attempt", queue, board);
    var second = RevitReturn.Load(secondFolder);
    Assert(RevitReturn.PreviousBoards(queue, second).Single() == first);
    Assert(!RevitReturn.CanUpdateBoard(second with { ProjectId = Guid.NewGuid().ToString() }, first));
    Assert(!RevitReturn.CanUpdateBoard(second with { Naming = board with { Stage = "Render" } }, first));
    var targeted = RevitReturn.PrepareImportImage(secondFolder, second, previous: first);
    var originalName = RevitReturn.ViewName(first);
    Assert(Path.GetFileNameWithoutExtension(targeted) == originalName);
    var updated = second with { Status = "imported", RevitViewId = first.RevitViewId, UpdatedViewName = originalName };
    RevitReturn.Write(secondFolder, updated);
    var imagePath = ProjectStore.Resolve(secondFolder, updated.Image.Path);
    using (new FileStream(imagePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        // Large or locked image payloads must not be opened by idle metadata scans.
        Assert(RevitReturn.ReadInbox(queue).Any(entry => entry.Request == updated));
    }
    var third = RevitReturn.Load(RevitReturn.Enqueue(root, source, "Later", queue, board));
    Assert(RevitReturn.PreviousBoards(queue, third).Single() == updated);
    Assert(RevitReturn.ViewName(RevitReturn.Load(secondFolder)) == originalName);

    var fingerprint = new string('a', 64);
    var bound = third with { DocumentFingerprint = fingerprint, SourceViewId = "source-view" };
    var priorBound = updated with { DocumentFingerprint = fingerprint, SourceViewId = "source-view" };
    Assert(RevitReturn.CanUpdateBoard(bound, priorBound));
    Assert(!RevitReturn.CanUpdateBoard(bound with { SourceViewId = "another-view" }, priorBound));
    return Task.CompletedTask;
});
await Test("model options price guards handle MP/token and route pinned model without unsupported resolution", async () => {
    foreach(var model in AiOptions.Models) {
        int posts=0;
        var unit=model.Id.StartsWith("black")?"megapixel":model.Id.StartsWith("google") || model.Id.StartsWith("openai")?"token":"image";
        using var http=new HttpClient(new Studio.Tests.StubHttpHandler(async(request,ct)=> {
            object body=new { };
            if(request.RequestUri!.AbsolutePath.EndsWith("/endpoints")) body=new { endpoints=new[] { new { provider_tag=model.Provider,
                supported_parameters=new { input_references=new { max=14 }, resolution=new { values=new[]{"2K"} }, aspect_ratio=new {values=new[]{"16:9"}} },
                pricing=new[]{new { billable="output_image",unit,cost_usd=0.00001m }} } } };
            if(request.Method==HttpMethod.Post) {
                posts++; var payload=JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
                Assert(payload["model"]!.GetValue<string>()==model.Id && payload["provider"]!["only"]![0]!.GetValue<string>()==model.Provider);
                Assert(model.Resolution==null ? payload["resolution"]==null : payload["resolution"]!.GetValue<string>()==model.Resolution);
                body=new { data=new[]{ new { b64_json=Convert.ToBase64String(File.ReadAllBytes(fixture)) } },usage=new {cost=.01m} };
            }
            return new(System.Net.HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(body))};
        }));
        var adapter=new OpenRouterImageClient(http,model.Id); var root=Create();
        var run=await adapter.Run(root,"TEST",AiOptions.Templates[1].Instructions,null,.20m,CancellationToken.None);
        Assert(posts==1 && run.Status=="completed" && run.Model==model.Id && AiHistory.Load(root).Runs.Single().Provider==model.Provider);
    }
});
await Test("safe relative paths reject traversal, absolute paths and ADS", () => {
    foreach(var p in new[]{"../escape.png","source/../../escape.png","C:/escape.png","/escape.png","source\\input.png","source/input.png:secret","source/./input.png","source//input.png","source /input.png"}) Reject(()=>ProjectStore.Resolve(baseDir,p));
    Assert(ProjectStore.Resolve(baseDir,"source/input.png").StartsWith(baseDir)); return Task.CompletedTask;
});
await Test("Windows device paths rejected before filesystem access", () => {
    foreach (var name in new[] { "CON.png", "nul.jpg", "AuX.jpeg", "PRN", "COM1.png", "lpt9.jpg", "CONIN$", "CONOUT$", "NUL.extra.png", "CON .png" })
        Reject(() => ProjectStore.Resolve(baseDir, "source/" + name));
    Reject(() => ProjectStore.Resolve(baseDir, "source/COM2/input.png"));
    Assert(ProjectStore.Resolve(baseDir + Path.DirectorySeparatorChar, "source/input.png") == ProjectStore.Resolve(baseDir, "source/input.png"));
    Assert(ProjectStore.Resolve(baseDir, "source/CONCEPT.png").EndsWith("CONCEPT.png"));
    return Task.CompletedTask;
});
await Test("capture defaults use local app storage and allocate unique immutable project paths", () => {
    var settings = new CapturePreferences(Path.Combine(baseDir, "preferences-default"));
    Assert(settings.LoadRoot() == settings.DefaultRoot && !File.Exists(settings.SettingsFile));
    var a = settings.NewProjectPath(); var b = settings.NewProjectPath();
    Assert(a != b && Directory.Exists(settings.DefaultRoot) && !Directory.Exists(a));
    ProjectStore.Create(a, fixture, "Local capture"); Assert(ProjectStore.Load(a).Source.Sha256 == ProjectStore.Hash(fixture));
    Assert(CapturePreferences.ForCurrentUser().DefaultRoot.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), StringComparison.OrdinalIgnoreCase));
    return Task.CompletedTask;
});
await Test("capture folder preference round-trips unicode without moving existing projects", () => {
    var settings = new CapturePreferences(Path.Combine(baseDir, "preferences-custom"));
    var chosen = Path.Combine(baseDir, "Capture Folder ไทย"); Directory.CreateDirectory(chosen);
    var existing = Create(); var before = File.ReadAllText(Path.Combine(existing, "manifest.json"));
    settings.SaveRoot(chosen);
    Assert(new CapturePreferences(Path.GetDirectoryName(settings.SettingsFile)!).LoadRoot() == chosen);
    Assert(Path.GetDirectoryName(settings.NewProjectPath()) == chosen);
    Assert(File.ReadAllText(Path.Combine(existing, "manifest.json")) == before);
    Assert(!File.ReadAllText(settings.SettingsFile).Contains("apiKey"));
    return Task.CompletedTask;
});
await Test("storage routes captures by document and date and keeps previous Revit handoff roots", () =>
{
    var settings = new CapturePreferences(Path.Combine(baseDir, "preferences-routes"));
    var fingerprint = new string('b', 64);
    var chosen = Directory.CreateDirectory(Path.Combine(baseDir, "โครงการ")).FullName;
    var firstInbox = Directory.CreateDirectory(Path.Combine(baseDir, "handoff-one")).FullName;
    var secondInbox = Directory.CreateDirectory(Path.Combine(baseDir, "handoff-two")).FullName;
    settings.SaveRoot(baseDir);
    settings.SaveRoot(chosen, splitByDate: true, fingerprint);
    Assert(settings.GetDestination(fingerprint) == new CaptureDestination(chosen, true, true));
    Assert(settings.GetDestination(new string('c', 64)).Folder == baseDir);
    var dated = settings.NewProjectPath(settings.GetDestination(fingerprint), new DateOnly(2026, 12, 2));
    Assert(Path.GetDirectoryName(dated) == Path.Combine(chosen, "2026-12-02"));
    Assert(settings.GetInboxDestination() == new InboxDestination(settings.DefaultInboxRoot, false));
    settings.SaveInboxRoot(firstInbox);
    settings.SaveInboxRoot(secondInbox);
    Assert(settings.GetInboxDestination() == new InboxDestination(secondInbox, true));
    Assert(settings.GetInboxRoot() == secondInbox && settings.GetInboxReadRoots().Contains(firstInbox));
    Assert(settings.GetInboxReadRoots().Contains(settings.DefaultInboxRoot));
    Assert(settings.GetDestination(fingerprint).Folder == chosen);
    var driveInfo = CapturePreferences.DescribeLocation(chosen);
    Assert(!string.IsNullOrWhiteSpace(driveInfo.DriveName) && driveInfo.Summary.Contains("GB free"));
    return Task.CompletedTask;
});
await Test("invalid capture settings fail explicitly and can be reset", () => {
    var directory = Path.Combine(baseDir, "preferences-invalid"); Directory.CreateDirectory(directory);
    var settings = new CapturePreferences(directory);
    foreach (var json in new[] { "{", "null", "{}", "{\"schemaVersion\":99,\"captureRoot\":\"C:/\"}", "{\"schemaVersion\":1,\"captureRoot\":null}", "{\"schemaVersion\":1,\"captureRoot\":\"C:/\",\"apiKey\":\"NO_KEYS\"}", new string(' ', 16385) })
    { File.WriteAllText(settings.SettingsFile, json); Reject(() => settings.LoadRoot()); }
    settings.SaveRoot(baseDir); Assert(settings.LoadRoot() == baseDir);
    return Task.CompletedTask;
});
await Test("capture destinations reject relative network and linked paths", () => {
    var settings = new CapturePreferences(Path.Combine(baseDir, "preferences-paths"));
    foreach (var path in new[] { "relative", "../elsewhere", @"\\server\share", @"\\?\C:\capture" }) Reject(() => settings.SaveRoot(path));
    Reject(() => settings.SaveRoot(Path.Combine(baseDir, "not-created")));
    // The existing junction fixture is tested through both portable project and preferences validation.
    var linkedParent = Path.Combine(baseDir, "prefs-junction"); Directory.CreateDirectory(linkedParent);
    var info = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
    info.ArgumentList.Add("/c"); info.ArgumentList.Add("mklink"); info.ArgumentList.Add("/J"); info.ArgumentList.Add(Path.Combine(linkedParent, "linked")); info.ArgumentList.Add(baseDir);
    using var proc = System.Diagnostics.Process.Start(info)!; proc.WaitForExit(); Assert(proc.ExitCode == 0);
    Reject(() => settings.SaveRoot(Path.Combine(linkedParent, "linked")));
    return Task.CompletedTask;
});
await Test("junction escape rejected", () => {
    var path=Create(); var outside=Path.Combine(baseDir,"outside");Directory.CreateDirectory(outside);
    var info=new System.Diagnostics.ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
    info.ArgumentList.Add("/c");info.ArgumentList.Add("mklink");info.ArgumentList.Add("/J");info.ArgumentList.Add(Path.Combine(path,"linked"));info.ArgumentList.Add(outside);
    using var proc=System.Diagnostics.Process.Start(info)!;proc.WaitForExit();Assert(proc.ExitCode==0);
    Reject(()=>ProjectStore.Resolve(path,"linked/input.png"));return Task.CompletedTask;
});
await Test("invalid, future, missing and unknown manifest fields rejected", () => {
    foreach(var variant in new[]{"future","missing","unknown","hash","dimensions","status"}) {
        var path=Create(); Mutate(path,n=> { switch(variant) { case "future":n["schemaVersion"]=99;break;case "missing":n["source"]=null;break;case "unknown":n["apiKey"]="DO_NOT_LOG_THIS_SECRET";break;case "hash":n["source"]!["sha256"]="bad";break;case "dimensions":n["source"]!["width"]=0;break;case "status":n["id"]="bad";break;} });Reject(()=>ProjectStore.Load(path));
    } return Task.CompletedTask;
});
await Test("v0 migrates in memory and saves as v1", () => {
    var path=Create();Mutate(path,n=>{n["schemaVersion"]=0;n["source"]!.AsObject().Remove("colorSpace");});
    var p=ProjectStore.Load(path);Assert(p.SchemaVersion==1 && p.Source.ColorSpace=="sRGB");Assert(JsonNode.Parse(File.ReadAllText(Path.Combine(path,"manifest.json")))!["schemaVersion"]!.GetValue<int>()==0);
    ProjectStore.Save(path,p);Assert(ProjectStore.Load(path).SchemaVersion==1);return Task.CompletedTask;
});
await Test("source tamper and overwrite rejected", () => {
    var path=Create();Reject(()=>ProjectStore.Create(path,fixture,"overwrite"));
    var src=Path.Combine(path,"source/input.png");var bytes=File.ReadAllBytes(src);bytes[^1]^=1;File.WriteAllBytes(src,bytes);Reject(()=>ProjectStore.Load(path));return Task.CompletedTask;
});
await Test("image type and dimension bounds", () => {
    var path=Path.Combine(baseDir,"bad.png");File.WriteAllText(path,new string('x',100));Reject(()=>ImageInfo.Read(path));
    var bytes=File.ReadAllBytes(fixture);bytes[16]=0x7f;File.WriteAllBytes(path,bytes);Reject(()=>ImageInfo.Read(path));return Task.CompletedTask;
});
await Test("provider capabilities and cooperative cancellation", async () => {
    var provider=new MockProvider();Assert(provider.Capabilities.Deterministic && !provider.Capabilities.SupportsMask && !provider.Capabilities.SupportsSeed);
    using var stop=new CancellationTokenSource();stop.Cancel();
    try { await provider.ExecuteAsync(fixture,Path.Combine(baseDir,"cancelled.png"),null,stop.Token);throw new Exception("Cancellation ignored"); }catch(OperationCanceledException){}
});
await Test("real mock subprocess completes, source immutable, project relocates", async () => {
    var path=Create();var initial=ProjectStore.Load(path);var result=await new JobRunner().RunAsync(path,worker,CancellationToken.None);
    Assert(result.Status=="completed" && result.Output!.Sha256==initial.Source.Sha256);
    Assert(result.Capabilities is { SupportsImageInput: true, SupportsMask: false, SupportsSeed: false, Deterministic: true });
    Assert(ProjectStore.Hash(Path.Combine(path,"source/input.png"))==initial.Source.Sha256);
    var moved=Path.Combine(baseDir,Guid.NewGuid().ToString("N"));Directory.Move(path,moved);
    var reopened=ProjectStore.Load(moved);Assert(reopened.Jobs.Single().Output!.Sha256==initial.Source.Sha256);
    Assert(File.ReadAllLines(Path.Combine(moved,"audit.jsonl")).Length==3);
});
await Test("running worker cancellation is persisted and retry succeeds", async () => {
    var path=Create(); using var stop=new CancellationTokenSource();var runner=new JobRunner();
    var run=runner.RunAsync(path,worker,stop.Token);stop.CancelAfter(120);var result=await run;
    Assert(result.Status=="cancelled");Assert(!Directory.GetFiles(Path.Combine(path,"outputs"),"*.partial").Any());
    var retry=await runner.RunAsync(path,worker,CancellationToken.None,result.Id);Assert(retry.Status=="completed" && retry.RetryOf==result.Id);Assert(ProjectStore.Load(path).Jobs.Count==2);
});
await Test("worker failure preserves input and retry history", async () => {
    var path=Create();var runner=new JobRunner();var bad=await runner.RunAsync(path,Path.Combine(baseDir,"missing.dll"),CancellationToken.None);
    Assert(bad.Status=="failed" && bad.ErrorCode=="WORKER_FAILED");var good=await runner.RunAsync(path,worker,CancellationToken.None,bad.Id);Assert(good.Status=="completed");
    var log=File.ReadAllText(Path.Combine(path,"audit.jsonl"));Assert(!log.Contains(baseDir) && !log.Contains("DO_NOT_LOG_THIS_SECRET"));
});
await Test("interrupted jobs recovered without automatic retry", async () => {
    var path=Create();var p=ProjectStore.Load(path);var old=new RenderJob(Guid.NewGuid().ToString("D"),"running",DateTimeOffset.UtcNow,InputHash:p.Source.Sha256);
    ProjectStore.Save(path,p with { Jobs=new[]{old} });await new JobRunner().RunAsync(path,worker,CancellationToken.None);var jobs=ProjectStore.Load(path).Jobs;Assert(jobs[0].ErrorCode=="INTERRUPTED" && jobs[1].Status=="completed");
});
await Test("serial queue completes concurrent requests with distinct outputs", async () => {
    var path=Create();var runner=new JobRunner();var jobs=await Task.WhenAll(runner.RunAsync(path,worker,CancellationToken.None),runner.RunAsync(path,worker,CancellationToken.None));
    Assert(jobs.All(j=>j.Status=="completed") && jobs[0].Id!=jobs[1].Id && ProjectStore.Load(path).Jobs.Count==2);
});
await Test("project writer lock prevents lost updates", () => {
    var path=Create();using var writer=ProjectStore.AcquireWriter(path);Reject(()=>ProjectStore.AcquireWriter(path));return Task.CompletedTask;
});
await Test("tampered output rejected without modifying source", async () => {
    var path=Create();var result=await new JobRunner().RunAsync(path,worker,CancellationToken.None);
    var output=ProjectStore.Resolve(path,result.Output!.Path);var bytes=File.ReadAllBytes(output);bytes[^1]^=1;File.WriteAllBytes(output,bytes);
    Reject(()=>ProjectStore.Load(path));Assert(ProjectStore.Hash(Path.Combine(path,"source/input.png"))==result.InputHash);
});
await Test("oversized manifest and malformed camera rejected", () => {
    var path=Create();Mutate(path,n=>n["sourceView"]!["eye"]=new JsonArray(1,2));Reject(()=>ProjectStore.Load(path));
    File.WriteAllText(Path.Combine(path,"manifest.json"),new string(' ',2*1024*1024+1));Reject(()=>ProjectStore.Load(path));return Task.CompletedTask;
});
await Test("cancel waiting request preserves first job and retry rejects unknown parent", async () => {
    var path=Create();var runner=new JobRunner();var first=runner.RunAsync(path,worker,CancellationToken.None);
    using var cancelled=new CancellationTokenSource();cancelled.Cancel();
    try { await runner.RunAsync(path,worker,cancelled.Token);throw new Exception("Waiting cancellation ignored"); }catch(OperationCanceledException){}
    Assert((await first).Status=="completed" && ProjectStore.Load(path).Jobs.Count==1);
    try { await runner.RunAsync(path,worker,CancellationToken.None,Guid.NewGuid().ToString("D"));throw new Exception("Invalid retry accepted"); }catch(InvalidOperationException){}
});
await Test("abrupt host death releases writer and orphan worker cannot corrupt recovery", async () => {
    var path = Create();
    var self = Assembly.GetExecutingAssembly().Location;
    var start = new System.Diagnostics.ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
    start.ArgumentList.Add(self); start.ArgumentList.Add("--crash-host"); start.ArgumentList.Add(path); start.ArgumentList.Add(self);
    using var host = System.Diagnostics.Process.Start(start)!;
    var hostOutput = host.StandardOutput.ReadToEndAsync();
    var hostErrors = host.StandardError.ReadToEndAsync();
    System.Diagnostics.Process? orphan = null;
    try
    {
        var ready = Path.Combine(path, "worker-ready.json");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!File.Exists(ready) || new FileInfo(ready).Length == 0) { await Task.Delay(20, deadline.Token); Assert(!host.HasExited); }
        var workerId = JsonNode.Parse(File.ReadAllText(ready))!["pid"]!.GetValue<int>();
        orphan = System.Diagnostics.Process.GetProcessById(workerId);
        var original = ProjectStore.Load(path);
        Assert(original.Jobs.Single().Status == "running" && !orphan.HasExited);
        host.Kill(entireProcessTree: false); await host.WaitForExitAsync(deadline.Token);
        Assert(!orphan.HasExited);
        // Process exit can be signalled just before Windows finishes releasing file handles.
        IDisposable? recoveredLock = null;
        while (recoveredLock == null)
        {
            try { recoveredLock = ProjectStore.AcquireWriter(path); }
            catch (IOException) { await Task.Delay(20, deadline.Token); }
        }
        recoveredLock.Dispose();
        Assert(ProjectStore.Load(path).Jobs.Single().Status == "running");
        Assert(Directory.GetFiles(Path.Combine(path, "outputs"), "*.partial").Length == 1);
        var recovered = await new JobRunner().RunAsync(path, worker, CancellationToken.None);
        var reopened = ProjectStore.Load(path);
        Assert(recovered.Status == "completed" && reopened.Jobs[0].ErrorCode == "INTERRUPTED");
        Assert(reopened.Jobs[0].Output == null && reopened.Jobs[1].Id != reopened.Jobs[0].Id);
        Assert(ProjectStore.Hash(ProjectStore.Resolve(path, reopened.Source.Path)) == original.Source.Sha256);
        Assert(Directory.GetFiles(Path.Combine(path, "outputs"), "*.png").Length == 1);
    }
    finally
    {
        if (!host.HasExited) { host.Kill(true); await host.WaitForExitAsync(); }
        if (orphan != null) { if (!orphan.HasExited) { orphan.Kill(true); await orphan.WaitForExitAsync(); } orphan.Dispose(); }
        await Task.WhenAll(hostOutput, hostErrors);
    }
});
await Test("Autodesk dependencies isolated from standalone assemblies", () => {
    foreach(var area in new[]{"Studio.Contracts","Studio.Core","Studio.Desktop","Studio.Worker","Studio.Providers.Mock"}) {
        var tfm=area=="Studio.Desktop"?"net8.0-windows":"net8.0";var dir=Path.Combine(repo,"src",area,"bin/Debug",tfm);
        Assert(!Directory.GetFiles(dir,"*.dll").Any(p=>Path.GetFileName(p).StartsWith("Revit",StringComparison.OrdinalIgnoreCase)));
        var deps=File.ReadAllText(Path.Combine(dir,area+".deps.json"));Assert(!deps.Contains("Revit",StringComparison.OrdinalIgnoreCase));
    }return Task.CompletedTask;
});
Console.WriteLine($"{passed} passed, {failed} failed. Artifacts: {baseDir}");return failed==0?0:1;

