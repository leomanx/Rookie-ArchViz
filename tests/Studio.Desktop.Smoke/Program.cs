using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Studio.Core;
using Studio.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            var application = new App(); application.InitializeComponent(); application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if(args.Length==2 && args[0]=="--check-stored-key")
            {
                var keyWindow=new AiWindow(Path.GetFullPath(args[1]),_=>{});
                keyWindow.CheckConfiguredKey(CancellationToken.None).GetAwaiter().GetResult(); keyWindow.Close();
                Console.WriteLine("PASS native Windows DPAPI key loaded by AI window and authenticated (no image request)"); return 0;
            }
            if (args.Length == 2 && args[0] == "--verify-live-ai") return VerifyLiveAi(Path.GetFullPath(args[1]));
            var repo = Path.GetFullPath(args.Length == 0 ? "." : args[0]);
            var output = Path.Combine(repo, ".artifacts", "desktop-smoke-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(output);
            VerifyCredentialSettings(output);
            VerifyStorageDialogs(output);
            var fixture = Path.Combine(repo, "tools", "test_fixtures", "view.png");
            VerifyImageReview(output, fixture);
            var worker = Path.Combine(repo, "src", "Studio.Worker/bin/Debug/net8.0/Studio.Worker.dll");
            var png = new BitmapImage(new Uri(fixture));
            var jpeg = new JpegBitmapEncoder(); jpeg.Frames.Add(BitmapFrame.Create(png));
            var jpgPath = Path.Combine(output, "fixture.jpg");
            using (var jpg = File.Create(jpgPath)) jpeg.Save(jpg);
            foreach (var input in new[] { fixture, jpgPath })
            {
                var projectDir = Path.Combine(output, Path.GetExtension(input).TrimStart('.'));
                var project = ProjectStore.Create(projectDir, input, "Gate 0 codec/viewer smoke");
                var result = new JobRunner().RunAsync(projectDir, worker, CancellationToken.None).GetAwaiter().GetResult();
                if (result.Status != "completed") throw new Exception("Mock did not complete.");
                ProjectWorkflow.SaveBrief(projectDir, "Draft architectural concept — keep the source silhouette.", "Warm modern");
                ProjectWorkflow.ApproveLatest(projectDir);
                var archive = projectDir + ".avproject";
                ProjectArchive.Export(projectDir, archive);
                var restored = projectDir + "-restored ไทย";
                ProjectArchive.Import(archive, restored);
                var recentStore = new RecentProjectsStore(Path.Combine(output, "preferences"));
                var view = new MainWindow(recentStore);
                if (view.Background is not SolidColorBrush backgroundBrush || backgroundBrush.Color != Color.FromRgb(16,23,34))
                    throw new Exception("Top-level window must paint the theme outside its content margin.");
                if (!view.OpenProject(restored)) throw new Exception("Restored project failed to open.");
                if (((TextBox)view.FindName("StyleInput")).Text != "Warm modern" || !((TextBlock)view.FindName("WorkflowLabel")).Text.Contains("approved"))
                    throw new Exception("Draft workflow did not survive archive reopen.");
                if (!((Button)view.FindName("PackButton")).IsEnabled || !((Button)view.FindName("UnpackButton")).IsEnabled)
                    throw new Exception("Archive actions unavailable after project reopen.");
                var before = (BitmapSource)((Image)view.FindName("BeforeImage")).Source;
                var after = (BitmapSource)((Image)view.FindName("AfterImage")).Source;
                if (before.PixelWidth != project.Source.Width || after.PixelHeight != project.Source.Height)
                    throw new Exception("Viewer image dimensions differ.");
                var stride = (before.PixelWidth * before.Format.BitsPerPixel + 7) / 8;
                var a = new byte[stride * before.PixelHeight]; var b = new byte[a.Length];
                before.CopyPixels(a, stride, 0); after.CopyPixels(b, stride, 0);
                if (!a.SequenceEqual(b)) throw new Exception("Viewer decoded pixels differ.");
                var content = (FrameworkElement)view.Content;
                content.Measure(new Size(1060, 660)); content.Arrange(new Rect(0, 0, 1060, 660)); content.UpdateLayout();
                var bitmap = new RenderTargetBitmap(1060, 660, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                var screenshot = Path.Combine(output, Path.GetExtension(input).TrimStart('.') + "-viewer.png");
                using (var file = File.Create(screenshot)) encoder.Save(file);
                // Exercise actual history selection and button handlers, without native file dialogs.
                var second = new JobRunner().RunAsync(restored, worker, CancellationToken.None).GetAwaiter().GetResult();
                var failed = new JobRunner().RunAsync(restored, Path.Combine(output, "missing.dll"), CancellationToken.None).GetAwaiter().GetResult();
                view.OpenProject(restored, failed.Id);
                var history = (ListBox)view.FindName("History");
                if (((Image)view.FindName("AfterImage")).Source != null || ((Button)view.FindName("ApproveButton")).IsEnabled)
                    throw new Exception("Failed attempt presented as an approvable result.");
                history.SelectedIndex = 2; // oldest completed preview, newest first
                if (!((TextBlock)view.FindName("AfterLabel")).Text.Contains(result.Id[..8])) throw new Exception("History selection did not change preview.");
                ((Button)view.FindName("ApproveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (ProjectWorkflow.Load(restored).ApprovedJobId != result.Id) throw new Exception("Wrong selected job approved.");
                ((TextBox)view.FindName("BriefInput")).Text = "Saved when switching ไทย";
                if (!view.OpenProject(projectDir) || ProjectWorkflow.Load(restored).Brief != "Saved when switching ไทย" || ProjectWorkflow.Load(restored).ApprovedJobId != null)
                    throw new Exception("Switch did not save notes and clear approval.");
                ((TextBox)view.FindName("StyleInput")).Text = "";
                if (view.OpenProject(restored) || ((TextBox)view.FindName("StyleInput")).Text != "") throw new Exception("Invalid notes lost on switch.");
                ((TextBox)view.FindName("StyleInput")).Text = "Closing style";
                view.Close();
                if (ProjectWorkflow.Load(projectDir).Style != "Closing style") throw new Exception("Normal close did not save notes.");
                var resume = new MainWindow(recentStore);
                ((Button)resume.FindName("OpenRecentButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (((TextBox)resume.FindName("StyleInput")).Text != "Closing style") throw new Exception("Recent project did not reopen saved notes.");
                ((Button)resume.FindName("ClearRecentButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (recentStore.Load().Count != 0 || !File.Exists(Path.Combine(projectDir, "manifest.json"))) throw new Exception("Clear list changed project files.");
                resume.Close();
                Console.WriteLine("PASS WPF archive/decode/history/approval/notes/recent-project resume " + Path.GetExtension(input));
            }
            var editorRoot = Path.Combine(output, "editor-project");
            var editorProject = ProjectStore.Create(editorRoot, fixture, "Local editor smoke");
            var recipe = ImageEdits.Apply(ImageEdits.Load(editorRoot), new ImageAdjustment(25, true, new ImageRegion(80, 40, 160, 120)));
            ImageEdits.Save(editorRoot, recipe);
            var editor = new ImageEditorWindow(editorRoot);
            var editorContent = (FrameworkElement)editor.Content;
            editorContent.Measure(new Size(960, 650)); editorContent.Arrange(new Rect(0, 0, 960, 650)); editorContent.UpdateLayout();
            var editorNodes = Descendants(editorContent).ToArray();
            // Match the dispatcher context installed by a running WPF Application.
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            var undoButton = editorNodes.OfType<Button>().Single(b => (string)b.Content == "Undo");
            undoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => undoButton.IsEnabled && ImageEdits.Load(editorRoot).Cursor == 0);
            var originalBitmap = new FormatConvertedBitmap(new BitmapImage(new Uri(fixture)), PixelFormats.Bgra32, null, 0);
            var originalPixels = new byte[originalBitmap.PixelWidth * originalBitmap.PixelHeight * 4];
            originalBitmap.CopyPixels(originalPixels, originalBitmap.PixelWidth * 4, 0);
            var preview = editorNodes.OfType<Image>().Single();
            var restoredPixels = new byte[originalPixels.Length];
            ((BitmapSource)preview.Source).CopyPixels(restoredPixels, originalBitmap.PixelWidth * 4, 0);
            if (!originalPixels.SequenceEqual(restoredPixels)) throw new Exception("Editor Undo did not restore original pixels.");
            editorNodes.OfType<Button>().Single(b => (string)b.Content == "Redo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => undoButton.IsEnabled && ImageEdits.Load(editorRoot).Cursor == 1);
            ((BitmapSource)preview.Source).CopyPixels(restoredPixels, originalBitmap.PixelWidth * 4, 0);
            var expectedPixels = ImageEdits.Render(originalPixels, originalBitmap.PixelWidth, originalBitmap.PixelHeight, recipe.States[1]);
            if (!expectedPixels.SequenceEqual(restoredPixels)) throw new Exception("Editor Redo differs from saved mask adjustment.");
            editorNodes.OfType<Button>().Single(b => (string)b.Content == "Save copy").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editorNodes.OfType<Button>().Single(b => (string)b.Content == "New revision").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (LocalPresets.Load(editorRoot).Presets.Length != 2 || LocalPresets.Load(editorRoot).Presets[1].Revision != 2)
                throw new Exception("Preset save/revision buttons did not persist settings.");
            var editedPng = new PngBitmapEncoder(); editedPng.Frames.Add(BitmapFrame.Create((BitmapSource)preview.Source));
            using (var file = File.Create(Path.Combine(output, "local-edit-output.png"))) editedPng.Save(file);
            var editorBitmap = new RenderTargetBitmap(960, 650, 96, 96, PixelFormats.Pbgra32); editorBitmap.Render(editorContent);
            var editorEncoder = new PngBitmapEncoder(); editorEncoder.Frames.Add(BitmapFrame.Create(editorBitmap));
            using (var file = File.Create(Path.Combine(output, "local-editor.png"))) editorEncoder.Save(file);
            editor.Close();
            SynchronizationContext.SetSynchronizationContext(null);
            if (ProjectStore.Hash(ProjectStore.Resolve(editorRoot, editorProject.Source.Path)) != editorProject.Source.Sha256)
                throw new Exception("Editor changed source.");
            Console.WriteLine("PASS WPF local editor rectangle/Undo/Redo persisted state and exact preview pixels");
            var board = new PresentationWindow(editorRoot);
            var boardContent = (FrameworkElement)board.Content;
            boardContent.Measure(new Size(1120, 760)); boardContent.Arrange(new Rect(0, 0, 1120, 760)); boardContent.UpdateLayout();
            var boardNodes = LogicalNodes(boardContent).ToArray();
            var boardWorkspace = (PresentationWorkspace)boardContent;
            var objectMenu = boardNodes.OfType<Image>().Single(i => i.ContextMenu != null).ContextMenu;
            CheckMenu(objectMenu, output);
            boardWorkspace.PlaceText(new Point(10, 10));
            LogicalNodes(boardContent).OfType<TextBox>().Single(b => b.Name == "CanvasText").Text = "CONCEPT 01 — ไทย";
            boardWorkspace.FinishTextEdit(true);
            boardNodes.OfType<TextBox>().Single(b => b.Name == "LayerColor").Text = "#18232D";
            var savedBoard = Presentation.Load(editorRoot);
            var placed = savedBoard.States[savedBoard.Cursor].Layers.Single();
            if (placed.Text != "CONCEPT 01 — ไทย" || PresentationRenderer.SelectionBounds(placed).Width >= placed.Width / 2)
                throw new Exception("Inline text or tight selection failed.");
            boardWorkspace.BeginTextEdit(placed, false);
            LogicalNodes(boardContent).OfType<TextBox>().Single(b => b.Name == "CanvasText").Text = "Cancelled";
            boardWorkspace.FinishTextEdit(false);
            if (Presentation.Load(editorRoot).Cursor != savedBoard.Cursor) throw new Exception("Cancelled text created a revision.");
            boardWorkspace.BeginTextEdit(placed, false);
            LogicalNodes(boardContent).OfType<TextBox>().Single(b => b.Name == "CanvasText").Text = "Revised caption";
            boardWorkspace.FinishTextEdit(true);
            var revised = Presentation.Load(editorRoot);
            if (revised.States[revised.Cursor].Layers.Single() != placed with { Text = "Revised caption" })
                throw new Exception("Editing the caption changed its identity or positioning.");
            boardNodes.OfType<Button>().Single(b => (string)b.Content == "Duplicate").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (Presentation.Load(editorRoot).States.Last().Layers.Length != 2) throw new Exception("Layer duplicate failed.");
            boardNodes.OfType<Button>().Single(b => (string?)b.ToolTip == "Undo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            savedBoard = Presentation.Load(editorRoot);
            if (savedBoard.States[savedBoard.Cursor].Layers.Length != 1) throw new Exception("Board undo failed.");
            board.Close();
            var boardAsset = Presentation.ImportImage(editorRoot, fixture);
            var overlay = new PresentationLayer(Guid.NewGuid().ToString(), "Reference inset", "image", 220, 140, 80, 50, Asset: boardAsset, Attribution: "Original generated test illustration");
            Presentation.Save(editorRoot, Presentation.Apply(savedBoard, savedBoard.States[savedBoard.Cursor].Layers.Append(overlay).ToArray()));
            var boardArchive = Path.Combine(output, "presentation.avproject"); ProjectArchive.Export(editorRoot, boardArchive);
            var boardRestored = Path.Combine(output, "presentation-restored"); ProjectArchive.Import(boardArchive, boardRestored);
            var reopenedBoard = new PresentationWindow(boardRestored);
            var reopenedContent = (FrameworkElement)reopenedBoard.Content;
            reopenedContent.Measure(new Size(1120, 760)); reopenedContent.Arrange(new Rect(0, 0, 1120, 760)); reopenedContent.UpdateLayout();
            var boardScreenshot = new RenderTargetBitmap(1120, 760, 96, 96, PixelFormats.Pbgra32); boardScreenshot.Render(reopenedContent);
            var screenshotEncoder = new PngBitmapEncoder(); screenshotEncoder.Frames.Add(BitmapFrame.Create(boardScreenshot));
            using (var file = File.Create(Path.Combine(output, "presentation-viewer.png"))) screenshotEncoder.Save(file);
            var boardPng = Path.Combine(output, "presentation-output.png");
            PresentationRenderer.ExportPng(boardRestored, Presentation.Load(boardRestored), boardPng);
            var exportedBoard = PresentationRenderer.Decode(boardPng);
            if (exportedBoard.PixelWidth != editorProject.Source.Width || exportedBoard.PixelHeight != editorProject.Source.Height || ProjectStore.Hash(boardPng) == editorProject.Source.Sha256)
                throw new Exception("Board export did not create a composed image at source dimensions.");
            reopenedBoard.Close();
            Console.WriteLine("PASS WPF preset revisions and text/image board live properties/duplicate/undo/archive reopen/PNG export");
            // The same completed-result shape used by the HTTP adapter must open in both workspaces.
            var aiRoot = Path.Combine(output, "ai-result-origin"); ProjectStore.Create(aiRoot, fixture, "AI response handoff fixture");
            var aiId = Guid.NewGuid().ToString("D"); var aiRelative = "ai/" + aiId + ".png";
            Directory.CreateDirectory(Path.Combine(aiRoot, "ai")); File.Copy(boardPng, ProjectStore.Resolve(aiRoot, aiRelative));
            var aiSize = ImageInfo.Read(boardPng);
            var aiRun = new Studio.Core.AiRun(aiId, null, ProjectStore.Load(aiRoot).Source.Sha256, "Simulated response handoff — not a live generation", OpenRouterImageClient.Model,
                "completed", DateTimeOffset.UtcNow, .04m, Output: new(aiRelative, ProjectStore.Hash(boardPng), aiSize.Width, aiSize.Height));
            AiHistory.Save(aiRoot, AiHistory.Load(aiRoot) with { Runs = [aiRun] });
            var aiWork = Path.Combine(output, "ai-editable-project"); AiHistory.CreateWorkingProject(aiRoot, aiId, aiWork);
            var aiEditor = new ImageEditorWindow(aiWork); aiEditor.Close();
            var aiBoard = new PresentationWindow(aiWork); aiBoard.Close();
            var aiWindow = new AiWindow(aiRoot, _ => { });
            if (aiWindow.VisibleSwatchCount(PromptCatalog.Tone) != 5) throw new Exception("Default color tone swatches missing.");
            aiWindow.SelectPromptChoice(PromptCatalog.Tone, "warm");
            if (aiWindow.VisibleSwatchCount(PromptCatalog.Tone) != 5 || aiWindow.SelectedPalette(PromptCatalog.Tone)[0] != "#F0E5D4")
                throw new Exception("Color tone swatches did not update with the dropdown.");
            aiWindow.SelectPromptChoice(PromptCatalog.Materials, "timber");
            if (aiWindow.VisibleSwatchCount(PromptCatalog.Materials) != 5) throw new Exception("Material swatches did not update.");
            var guidedInstructions = aiWindow.CurrentInstructions;
            if (!guidedInstructions.Contains("original camera")) throw new Exception("Guided prompt missing preservation choices.");
            aiWindow.PromptMode.SelectedIndex = 1;
            if (aiWindow.CurrentInstructions.Length != 0) throw new Exception("Manual prompt inherited guided choices.");
            aiWindow.ManualPrompt.Text = "A hand-written architectural instruction only.";
            if (aiWindow.CurrentInstructions != aiWindow.ManualPrompt.Text) throw new Exception("Manual mode combined guided instructions.");
            aiWindow.PromptMode.SelectedIndex = 0;
            if (aiWindow.CurrentInstructions != guidedInstructions) throw new Exception("Guided prompt lost its own state.");
            aiWindow.PromptMode.SelectedIndex = 1;
            if (aiWindow.CurrentInstructions != aiWindow.ManualPrompt.Text) throw new Exception("Manual draft was lost on mode switch.");
            aiWindow.PromptMode.SelectedIndex = 0;
            Screenshot(aiWindow, Path.Combine(output, "modular-prompt-builder.png")); aiWindow.Close();
            var comparison = new BeforeAfterCompare();
            var compareSource = PresentationRenderer.Decode(ProjectStore.Resolve(aiRoot, ProjectStore.Load(aiRoot).Source.Path));
            comparison.SetImages(compareSource, PresentationRenderer.Decode(boardPng));
            comparison.Measure(new Size(800, 500)); comparison.Arrange(new Rect(0, 0, 800, 500)); comparison.UpdateLayout();
            comparison.Position = 25;
            var compareViewport = (Grid)comparison.Children[2];
            var compareResult = (Image)compareViewport.Children[1];
            var clip = (RectangleGeometry)compareResult.Clip;
            if (!((Slider)comparison.Children[1]).IsEnabled || compareResult.ActualWidth <= 0 ||
                Math.Abs(clip.Rect.X / compareResult.ActualWidth - .25) > .001 ||
                Math.Abs(clip.Rect.Width / compareResult.ActualWidth - .75) > .001)
                throw new Exception("Before/after divider does not reveal the selected fraction.");
            if (ProjectStore.Load(aiWork).Source.Sha256 != aiRun.Output!.Sha256) throw new Exception("AI result not used as editable source.");
            Console.WriteLine("PASS WPF AI completed result -> workspace/history -> editor and presentation handoff (simulated)");
            AdvancedEditing(output,fixture);
            ColorClipboardAndExports(output,fixture);
            var preferences = new RecentProjectsStore(Path.Combine(output, "recent-list-check"));
            for (int i = 0; i < 10; i++) preferences.Remember(Path.Combine(output, "project-" + i), "Project " + i);
            preferences.Remember(Path.Combine(output, "project-5"), "Renamed");
            if (preferences.Load().Count != 8 || preferences.Load()[0].Name != "Renamed" || preferences.Load().Count(p => p.Name == "Project 5") != 0)
                throw new Exception("Recent list ordering, capacity or deduplication failed.");
            File.WriteAllText(preferences.FilePath, "invalid json");
            var damaged = new MainWindow(preferences);
            if (!((TextBlock)damaged.FindName("StatusLabel")).Text.Contains("Recent list could not be read")) throw new Exception("Corrupt recent list was not explained.");
            ((Button)damaged.FindName("ClearRecentButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (preferences.Load().Count != 0) throw new Exception("Recent list recovery failed.");
            damaged.Close();
            Console.WriteLine("PASS recent list cap/dedup/corruption recovery without project deletion");
            Console.WriteLine("Offscreen viewer artifacts: " + output);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine("FAIL WPF smoke: " + e); return 1; }
    }

    private static void VerifyImageReview(string output, string fixture)
    {
        var root = Path.Combine(output, "comment-review");
        var project = ProjectStore.Create(root, fixture, "Comment review");
        var basis = PresentationRenderer.Background(root);
        int width = basis.PixelWidth, height = basis.PixelHeight;
        var pixels = ReviewPatch.ReadPixels(basis);
        var comment = ImageReview.Add(root, ReviewPatch.Encode(basis), "Polygon", [new(10, 10), new(55, 10), new(10, 55)],
            "Darken this panel");
        var patch = new byte[45 * 45 * 4];
        Array.Fill(patch, (byte)200);
        var local = ImageReview.ApplyTone(pixels, width, height, comment, new ImageAdjustment(Brightness: -90));
        var ai = ImageReview.ApplyPatch(pixels, width, height, comment, patch);
        bool anyChange = false;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int index = (y * width + x) * 4;
            bool inside = x >= 10 && y >= 10 && x + y < 64;
            if (!inside && (!local.AsSpan(index, 4).SequenceEqual(pixels.AsSpan(index, 4)) ||
                !ai.AsSpan(index, 4).SequenceEqual(pixels.AsSpan(index, 4))))
                throw new Exception("Comment refinement changed protected pixels.");
            if (inside && !local.AsSpan(index, 4).SequenceEqual(pixels.AsSpan(index, 4))) anyChange = true;
        }
        if (!anyChange) throw new Exception("Local draft did not affect the marked area.");
        var flat = Enumerable.Repeat((byte)255, width * height * 4).ToArray();
        var flatBitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, flat, width * 4);
        var route = new ReviewPatch(flatBitmap, comment);
        var crop = Enumerable.Repeat((byte)255, route.Width * route.Height * 4).ToArray();
        var outputBitmap = BitmapSource.Create(route.Width, route.Height, 96, 96, PixelFormats.Bgra32, null, crop, route.Width * 4);
        using var http = new System.Net.Http.HttpClient(new ReviewStub(ReviewPatch.Encode(outputBitmap)));
        var client = new OpenRouterImageClient(http, "bytedance-seed/seedream-5-0-flash");
        var response = route.RenderAsync(client, "test-key", "Darken the selected panel", .02m, CancellationToken.None)
            .GetAwaiter().GetResult();
        if (response.Pixels.Length != patch.Length || response.Run.Status != "completed" || response.Run.ActualUsd != .018m)
            throw new Exception("The simulated AI crop did not return a usable patch.");
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, local, width * 4);
        var draft = ImageReview.SaveDraft(root, comment, ReviewPatch.Encode(image));
        var accepted = ImageReview.Accept(root, draft);
        var archive = Path.Combine(output, "review.avproject");
        ProjectArchive.Export(root, archive);
        var relocated = Path.Combine(output, "review-relocated");
        ProjectArchive.Import(archive, relocated);
        var saved = ImageReview.Load(relocated).Single();
        if (!saved.Accepted || saved.Draft != accepted.Draft || saved.Basis != accepted.Basis ||
            ProjectStore.Hash(ProjectStore.Resolve(relocated, project.Source.Path)) != project.Source.Sha256)
            throw new Exception("Review archive lost the source or accepted draft.");
        try
        {
            ImageReview.SaveDraft(relocated, saved, ReviewPatch.Encode(image));
            throw new Exception("Accepted review could be overwritten.");
        }
        catch (InvalidOperationException) { }
        var view = new ImageReviewWindow(relocated, basis);
        Screenshot(view, Path.Combine(output, "comment-refine.png"));
        view.Close();
        Console.WriteLine("PASS comment snapshots, polygon protection for tone and AI patches, immutable acceptance and portable review");
    }

    private sealed class ReviewStub(byte[] image) : System.Net.Http.HttpMessageHandler
    {
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(
            System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsolutePath;
            if (url.EndsWith("/endpoints", StringComparison.Ordinal))
                return Reply("""
                    {"endpoints":[{"provider_tag":"seed","supported_parameters":{"input_references":{"max":1},"resolution":{"values":["2K"]},"aspect_ratio":{"values":["16:9"]}},"pricing":[{"billable":"output_image","unit":"image","cost_usd":0.018}]}]}
                    """);
            if (request.Method == System.Net.Http.HttpMethod.Get) return Reply("{}");
            var payload = await request.Content!.ReadAsStringAsync(cancellationToken);
            if (!payload.Contains("Darken the selected panel") || !payload.Contains("data:image/png;base64,"))
                throw new Exception("The review did not upload its crop and comment.");
            return Reply(System.Text.Json.JsonSerializer.Serialize(new
            {
                data = new[] { new { b64_json = Convert.ToBase64String(image) } },
                usage = new { cost = .018m }
            }));
        }

        private static System.Net.Http.HttpResponseMessage Reply(string json) =>
            new(System.Net.HttpStatusCode.OK) { Content = new System.Net.Http.StringContent(json) };
    }

    private static void VerifyCredentialSettings(string output)
    {
        var path = Path.Combine(output, "credential-test", "openrouter.key");
        var store = new StudioKey(path);
        var panel = new ApiTokenPanel(store);
        var nodes = LogicalNodes(panel).ToArray();
        var input = nodes.OfType<PasswordBox>().Single();
        var save = nodes.OfType<Button>().Single(b => b.Name == "SaveApiToken");
        const string first = "test-only-not-a-provider-key-1";
        const string second = "test-only-not-a-provider-key-2";
        foreach (var sample in new[] { first, "short", second })
        {
            input.Password = sample;
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var expected = sample == "short" ? first : sample;
            if (store.Load() != expected || File.ReadAllText(path).Contains(expected, StringComparison.Ordinal))
                throw new Exception("Credential storage did not protect or preserve the key.");
        }
        if (input.PasswordChar != '*' || input.Password.Length != 0 || save.IsEnabled)
            throw new Exception("Credential field was not masked and cleared.");
        File.Delete(path);
        Console.WriteLine("PASS masked credential entry, Windows DPAPI round-trip, invalid input and replacement");
    }

    private static void VerifyStorageDialogs(string output)
    {
        var prefsDir = Path.Combine(output, "storage-ui-prefs");
        var customCapture = Directory.CreateDirectory(Path.Combine(output, "custom-capture")).FullName;
        var customInbox = Directory.CreateDirectory(Path.Combine(output, "custom-inbox")).FullName;
        var prefs = new CapturePreferences(prefsDir);

        var defaultDialog = new StorageSettingsDialog(null, prefs, customCapture);
        var defaultNodes = LogicalNodes(defaultDialog).ToArray();
        if (!defaultNodes.OfType<TextBlock>().Any(t => t.Text.Contains("Default AppData fallback", StringComparison.Ordinal)))
            throw new Exception("StorageSettingsDialog did not warn about default AppData fallback.");
        defaultDialog.Close();

        prefs.SaveRoot(customCapture, splitByDate: true);
        prefs.SaveInboxRoot(customInbox);
        var customDialog = new StorageSettingsDialog(null, prefs, customCapture);
        var customNodes = LogicalNodes(customDialog).ToArray();
        if (!customNodes.OfType<TextBox>().Any(t => t.Text == customCapture) ||
            !customNodes.OfType<TextBox>().Any(t => t.Text == customInbox))
            throw new Exception("StorageSettingsDialog did not show configured capture and handoff folders.");
        customDialog.Close();

        // Corrupt settings must not crash StorageSettingsDialog.
        File.WriteAllText(prefs.SettingsFile, "{bad json");
        var corruptDialog = new StorageSettingsDialog(null, prefs, null);
        var corruptNodes = LogicalNodes(corruptDialog).ToArray();
        if (!corruptNodes.OfType<TextBlock>().Any(t => t.Text.Contains("invalid or unreadable", StringComparison.Ordinal)))
            throw new Exception("StorageSettingsDialog did not surface invalid storage settings.");
        corruptDialog.Close();
        Console.WriteLine("PASS StorageSettingsDialog displays default warnings, custom folders, and corrupt-settings recovery");
    }

    private static void CheckMenu(ContextMenu menu, string output)
    {
        menu.IsOpen = true;
        try
        {
            menu.UpdateLayout();
            var copy = menu.Items.OfType<MenuItem>().Single(item => (string)item.Header == "Copy");
            var paste = menu.Items.OfType<MenuItem>().Single(item => (string)item.Header == "Paste");
            paste.IsEnabled = false;
            copy.Focus();
            menu.UpdateLayout();
            foreach (var item in new[] { copy, paste })
            {
                var label = Descendants(item).OfType<TextBlock>().Single(t => t.Text == (string)item.Header);
                var surface = Descendants(item).OfType<Border>().First();
                var foreground = ((SolidColorBrush)label.Foreground).Color;
                var background = ((SolidColorBrush)surface.Background).Color;
                double Luminance(Color color)
                {
                    double Linear(byte channel) => channel <= 10 ? channel / 3294.6 : Math.Pow((channel / 255.0 + .055) / 1.055, 2.4);
                    return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
                }
                if ((Luminance(foreground) + .05) / (Luminance(background) + .05) < 4.5)
                    throw new Exception("Unreadable menu item: " + label.Text);
            }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth), (int)Math.Ceiling(menu.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(menu);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(output, "clipboard-menu.png"));
            encoder.Save(file);
            paste.ClearValue(UIElement.IsEnabledProperty);
        }
        finally { menu.IsOpen = false; }
    }

    private static void AdvancedEditing(string output,string fixture)
    {
        var root=Path.Combine(output,"advanced-editor"); var project=ProjectStore.Create(root,fixture,"Markup and tone tools");
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        var editor=new ImageEditorWindow(root); Screenshot(editor,Path.Combine(output,"advanced-editor.png"));
        var nodes=Descendants((FrameworkElement)editor.Content).ToArray();
        nodes.OfType<TextBox>().Single(b=>b.Name=="ContrastInput").Text="35";
        nodes.OfType<TextBox>().Single(b=>b.Name=="SaturationInput").Text="-40";
        PumpUntil(()=>ImageEdits.Load(root).States.Last().Contrast==35);
        var original=nodes.OfType<CheckBox>().Single(b=>(string)b.Content=="Show original"); original.IsChecked=true;
        byte[] Pixels(BitmapSource image) { var bgra=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0); var bytes=new byte[bgra.PixelWidth*bgra.PixelHeight*4];bgra.CopyPixels(bytes,bgra.PixelWidth*4,0);return bytes; }
        var preview=nodes.OfType<Image>().Single(); var source=Pixels(PresentationRenderer.Decode(ProjectStore.Resolve(root,project.Source.Path)));
        if(!Pixels((BitmapSource)preview.Source).SequenceEqual(source)) throw new Exception("Show original must display exact source pixels.");
        original.IsChecked=false;
        if(Pixels((BitmapSource)preview.Source).SequenceEqual(source) || ImageEdits.Load(root).Cursor!=1) throw new Exception("Original comparison lost current recipe.");
        var looks = nodes.OfType<ComboBox>().Single(c => c.Name == "ToneLook");
        looks.SelectedItem = "Sepia";
        nodes.OfType<Slider>().Single(s => s.Name == "TemperatureSlider").Value = 17;
        nodes.OfType<Slider>().Single(s => s.Name == "ShadowsSlider").Value = 26;
        nodes.OfType<Slider>().Single(s => s.Name == "HighlightsSlider").Value = -34;
        PumpUntil(() => ImageEdits.Load(root).States.Last() is { Look: "Sepia", Shadows: 26, Highlights: -34, Temperature: 17 });
        var grade = ImageEdits.Load(root).States.Last();
        var preset = LocalPresets.Save(root, "Interior", grade);
        var bundle = Path.Combine(output, "interior.arpreset");
        LocalPresets.Export(preset, bundle);
        if (LocalPresets.Apply(LocalPresets.Import(root, bundle), new()) != grade)
            throw new Exception("Portable preset lost grading controls.");
        var exportFile = Path.Combine(output, "graded.png");
        ImageExports.Save(OutputImageRenderer.Render(PresentationRenderer.Background(root), OutputSizes.Load(root)),exportFile,90);
        if (!Pixels((BitmapSource)preview.Source).SequenceEqual(Pixels(PresentationRenderer.Decode(exportFile))))
            throw new Exception("Graded preview differs from saved image.");
        Screenshot(editor,Path.Combine(output,"advanced-editor.png.after.png")); editor.Close(); SynchronizationContext.SetSynchronizationContext(null);
        var shape=new PresentationLayer(Guid.NewGuid().ToString(),"Review rectangle","rectangle",20,20,70,40,Color:"#28BFB2",Filled:true);
        var arrow=shape with { Id=Guid.NewGuid().ToString(),Name="Arrow",Kind="arrow",X=110,Y=30,Width=100,Height=24,Color="#EE5555" };
        var ellipse=shape with { Id=Guid.NewGuid().ToString(),Name="Ellipse",Kind="ellipse",X=210,Y=100,Width=60,Height=40,Color="#F4C361" };
        var number=shape with { Id=Guid.NewGuid().ToString(),Name="Step 1",Kind="number",X=25,Y=140,Width=38,Height=38,Text="1" };
        Presentation.Save(root,Presentation.Apply(Presentation.Load(root),[shape,arrow,ellipse,number]));
        var board=new PresentationWindow(root); Screenshot(board,Path.Combine(output,"advanced-board.png"));
        var boardNodes=LogicalNodes((FrameworkElement)board.Content).ToArray();
        var list=boardNodes.OfType<ListBox>().Single(b => b.Name == "BoardLayers"); list.SelectedIndex=list.Items.Count-1;
        var toolStrip = boardNodes.OfType<ListBox>().Single(b => b.Name == "BoardTools");
        toolStrip.SelectedItem = "Number";
        var workspace = (PresentationWorkspace)board.Content;
        for (int step = 2; step <= 4; step++)
        {
            workspace.AddNumber(new Point(50 * step, 80));
            var saved = Presentation.Load(root);
            if (!Equals(toolStrip.SelectedItem, "Number") || saved.States[saved.Cursor].Layers.Last().Text != step.ToString())
                throw new Exception("Number tool did not continue the sequence.");
        }
        for (int i = 0; i < 3; i++) Click("Undo");
        foreach (var (toolName, kind) in new[] { ("Arrow", "arrow"), ("Rectangle", "rectangle") })
        {
            toolStrip.SelectedItem = toolName;
            workspace.AddShape(new Point(80, 60), new Point(155, 90));
            workspace.AddShape(new Point(90, 125), new Point(165, 150));
            var saved = Presentation.Load(root);
            var drawn = saved.States[saved.Cursor].Layers;
            if (!Equals(toolStrip.SelectedItem, toolName) || drawn.Length != 6 || drawn.TakeLast(2).Any(layer => layer.Kind != kind))
                throw new Exception("Drawing tool did not stay active between shapes.");
            Click("Undo");
            var undoState = Presentation.Load(root);
            if (undoState.States[undoState.Cursor].Layers.Length != 5)
                throw new Exception("Undo did not remove a single drawing.");
            Click("Undo");
        }
        toolStrip.SelectedItem = "Select";
        list.SelectedIndex = list.Items.Count-1;
        var colorField = boardNodes.OfType<TextBox>().Single(b => b.Name == "LayerColor");
        var xField = boardNodes.OfType<TextBox>().Single(b => b.Name == "LayerX");
        var revisionBefore = Presentation.Load(root).Cursor;
        colorField.Text = "#";
        xField.Text = "-";
        if (Presentation.Load(root).Cursor != revisionBefore) throw new Exception("Incomplete input changed the project.");
        colorField.Text = "#3090D0";
        xField.Text = "30";
        var liveImage = boardNodes.OfType<Image>().Single(i => i.Source is DrawingImage);
        var bitmap = new RenderTargetBitmap(project.Source.Width, project.Source.Height, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawImage(liveImage.Source, new Rect(0, 0, project.Source.Width, project.Source.Height));
        bitmap.Render(visual);
        var sample = new byte[4];
        bitmap.CopyPixels(new Int32Rect(40, 40, 1, 1), sample, 4, 0);
        if (!sample.SequenceEqual(new byte[] { 208, 144, 48, 255 })) throw new Exception("Live canvas color did not update.");
        var liveState = Presentation.Load(root);
        if (liveState.States[liveState.Cursor].Layers[0].X != 30) throw new Exception("Inspector move was not saved.");
        xField.Text = "20";
        colorField.Text = "#28BFB2";

        void Click(string label) => boardNodes.OfType<Button>().Single(b=>(string?)b.ToolTip == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var inspector = boardNodes.OfType<TabControl>().Single(t => t.Name == "BoardInspector");
        inspector.SelectedIndex = 1;
        ((FrameworkElement)board.Content).UpdateLayout();
        CheckBox LayerToggle(string name)
        {
            list.UpdateLayout();
            return Descendants(list).OfType<CheckBox>().Single(box => box.Name == name && box.DataContext is PresentationLayer layer && layer.Id == shape.Id);
        }
        void Toggle(string name) => ((System.Windows.Automation.Provider.IToggleProvider)
            new System.Windows.Automation.Peers.CheckBoxAutomationPeer(LayerToggle(name))).Toggle();
        Toggle("Lock");
        Click("Scale +10%");
        var locked=Presentation.Load(root); if(locked.States[locked.Cursor].Layers[0].Width!=70 || !locked.States[locked.Cursor].Layers[0].Locked) throw new Exception("Locked layer was resized.");
        Toggle("Eye");
        var hidden = Presentation.Load(root);
        var hiddenLayers = hidden.States[hidden.Cursor].Layers;
        if (hiddenLayers[0] != (locked.States[locked.Cursor].Layers[0] with { Visible = false }) ||
            !hiddenLayers.Skip(1).SequenceEqual(locked.States[locked.Cursor].Layers.Skip(1)) || LayerToggle("Eye").IsChecked != false)
            throw new Exception("Eye changed the wrong layer, order or lock state.");
        var hiddenImage = PresentationRenderer.Render(root, hidden);
        var baseImage = PresentationRenderer.Background(root);
        byte[] PixelAt(BitmapSource source)
        {
            var pixel = new byte[4];
            new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(40,40,1,1),pixel,4,0);
            return pixel;
        }
        if (!PixelAt(hiddenImage).SequenceEqual(PixelAt(baseImage))) throw new Exception("Hidden shape rendered in output.");
        Screenshot(board,Path.Combine(output,"layers.png"));
        Click("Undo");
        if (LayerToggle("Eye").IsChecked != true) throw new Exception("Undo did not restore the visible eye.");
        Click("Redo");
        Toggle("Eye");
        if (LayerToggle("Eye").IsChecked != true) throw new Exception("Eye did not show the hidden layer again.");
        Toggle("Lock");
        inspector.SelectedIndex = 0;
        Click("Center");
        var centered=Presentation.Load(root); if(centered.States[centered.Cursor].Layers[0].X!=(project.Source.Width-70)/2d) throw new Exception("Board center action failed.");
        Click("Undo"); var undo=Presentation.Load(root); if(undo.States[undo.Cursor].Layers[0].X!=20) throw new Exception("Align undo failed.");
        var export=Path.Combine(output,"advanced-board-output.png"); PresentationRenderer.ExportPng(root,undo,export);
        var image=PresentationRenderer.Decode(export); var pixel=new byte[4]; new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(40,40,1,1),pixel,4,0);
        if(pixel[0]!=178 || pixel[1]!=191 || pixel[2]!=40 || pixel[3]!=255) throw new Exception("Filled markup rendered incorrectly.");
        list.SelectedItem = list.Items.Cast<PresentationLayer>().Single(l => l.Id == arrow.Id);
        boardNodes.OfType<ComboBox>().Single(c => c.Name == "LineStyle").SelectedItem = "Dash-dot";
        Click("Scale +10%");
        var scaledDoc = Presentation.Load(root);
        var scaled = scaledDoc.States[scaledDoc.Cursor].Layers.Single(l => l.Id == arrow.Id);
        if (Math.Abs(scaled.StrokeWidth - arrow.StrokeWidth*1.1) > .0001 || scaled.LineStyle != "Dash-dot" ||
            Math.Abs(scaled.Width - arrow.Width*1.1) > .0001) throw new Exception("Arrow scaling or stroke style failed.");
        foreach (var kind in new[] { "line", "triangle", "double arrow" })
        {
            var outputs = new HashSet<string>();
            foreach (var style in new[] { "Solid", "Dash", "Dot", "Dash-dot" })
            {
                var mark = arrow with { Kind = kind, Filled = false, LineStyle = style };
                var pasted = PresentationClipboard.Decode(root, PresentationClipboard.Encode(root, mark));
                if (pasted.Kind != kind || pasted.LineStyle != style) throw new Exception("Clipboard lost markup style.");
                var drawing = Presentation.Apply(scaledDoc, [mark]);
                outputs.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Pixels(PresentationRenderer.Render(root, drawing)))));
            }
            if (outputs.Count != 4) throw new Exception("Line styles rendered identically on " + kind);
        }
        var archive=Path.Combine(output,"advanced-editing.avproject"); ProjectArchive.Export(root,archive);
        var restored=Path.Combine(output,"advanced-restored"); ProjectArchive.Import(archive,restored);
        var reopened=new PresentationWindow(restored); Screenshot(reopened,Path.Combine(output,"advanced-board-reopened.png"));reopened.Close();board.Close();
        if(ProjectStore.Hash(ProjectStore.Resolve(root,project.Source.Path))!=project.Source.Sha256 || Presentation.Load(restored).States.Last().Layers.Length!=4) throw new Exception("Advanced archive/source integrity failed.");
        Console.WriteLine("PASS WPF advanced tone/original compare, shape pixels, locked resize, alignment Undo and portable markup reopen");
    }
    private static void ColorClipboardAndExports(string output,string fixture)
    {
        var root=Path.Combine(output,"color-export");var project=ProjectStore.Create(root,fixture,"Typography, color and export sizes");
        var shape=new PresentationLayer(Guid.NewGuid().ToString(),"Concept caption","text",10,10,280,70,Text:"ARCHITECTURE · ออกแบบ",Color:"#28BFB2",FontFamily:"Sarabun");
        Presentation.Save(root,Presentation.Apply(Presentation.Load(root),[shape]));
        foreach(var family in new[] { "Sarabun","Lato","Crimson Text" })
        {
            var typeface=new Typeface(StudioFonts.Resolve(family),FontStyles.Italic,FontWeights.Bold,FontStretches.Normal);
            if(!typeface.TryGetGlyphTypeface(out var glyph) || !glyph.FontUri.ToString().Contains("Studio.Desktop",StringComparison.OrdinalIgnoreCase)) throw new Exception("Bundled font did not load: "+family);
            if(family=="Sarabun" && !glyph.CharacterToGlyphMap.ContainsKey('ก')) throw new Exception("Bundled Thai glyph missing.");
        }
        var board=new PresentationWindow(root);Screenshot(board,Path.Combine(output,"color-board.png"));
        var nodes=LogicalNodes((FrameworkElement)board.Content).ToArray();
        nodes.OfType<Slider>().Single(s=>s.Name=="OpacitySlider").Value=37.5;
        nodes.OfType<ComboBox>().Single(c=>c.Name=="FontFamilyPicker").SelectedItem="Lato";
        nodes.OfType<ComboBox>().Single(c=>c.Name=="FontWeightPicker").SelectedItem="Bold";
        nodes.OfType<ComboBox>().Single(c=>c.Name=="TextAlignPicker").SelectedItem="Center";
        nodes.OfType<Slider>().Single(s=>s.Name=="FontSizeSlider").Value=32;
        var state=Presentation.Load(root);var layer=state.States[state.Cursor].Layers.Single();
        if(layer.Opacity!=.375 || layer.FontFamily!="Lato" || layer.FontWeight!="Bold" || layer.TextAlign!="Center" || layer.FontSize!=32) throw new Exception("Typography/opacity controls did not persist.");
        var cmykMode=nodes.OfType<ComboBox>().Single(c=>c.ItemsSource is string[] values && values.SequenceEqual(new[] { "RGB","CMYK" }));cmykMode.SelectedItem="CMYK";
        var channel=nodes.OfType<Slider>().Single(s=>s.Name=="ColorChannel3");if(channel.Maximum!=100) throw new Exception("CMYK sliders need percent ranges.");channel.Value=10;
        Screenshot(board,Path.Combine(output,"color-board-cmyk.png"));
        var panel=nodes.OfType<Expander>().Single(e=>(string)e.Header=="Export size · pixels / ratio");panel.IsExpanded=true;
        Screenshot(board,Path.Combine(output,"output-controls.png"));nodes=LogicalNodes((FrameworkElement)board.Content).ToArray();
        nodes.OfType<ComboBox>().Single(c=>ReferenceEquals(c.ItemsSource,OutputSizes.Presets)).SelectedIndex=1;
        nodes.OfType<Button>().Single(b=>(string)b.Content=="Apply output size").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(OutputSizes.Load(root).Width!=1920 || OutputSizes.Load(root).Height!=1080) throw new Exception("Output preset action failed.");
        var resized=OutputImageRenderer.Render(PresentationRenderer.Render(root,Presentation.Load(root)),OutputSizes.Load(root));
        foreach(var extension in new[] { ".png",".jpg",".tif",".bmp" })
        {
            var path=Path.Combine(output,"board-1920x1080"+extension);ImageExports.Save(resized,path,82);
            using var stream=File.OpenRead(path);var frame=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
            if(frame.PixelWidth!=1920 || frame.PixelHeight!=1080) throw new Exception("Wrong export dimensions: "+extension);
        }
        byte[] alphaPixels=[0,0,0,0,255,0,0,255];var alphaImage=BitmapSource.Create(2,1,96,96,PixelFormats.Bgra32,null,alphaPixels,8);
        foreach(var extension in new[] { ".png",".tif",".jpg",".bmp" })
        {
            var path=Path.Combine(output,"alpha-check"+extension);ImageExports.Save(alphaImage,path,100);
            using var stream=File.OpenRead(path);var image=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
            var bytes=new byte[8];new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0).CopyPixels(bytes,8,0);
            if(extension is ".png" or ".tif" ? bytes[3]!=0 : bytes[3]!=255 || bytes[0]<230 || bytes[1]<230 || bytes[2]<230) throw new Exception("Alpha handling failed: "+extension);
        }
        // Exercise portable object payloads without replacing the user's OS clipboard.
        var other=Path.Combine(output,"clipboard-destination");ProjectStore.Create(other,fixture,"Clipboard destination");
        var vector=PresentationClipboard.Decode(other,PresentationClipboard.Encode(root,layer));
        if(vector.Id==layer.Id || vector.Text!=layer.Text || vector.Locked || vector.FontFamily!="Lato") throw new Exception("Vector copy payload failed.");
        var asset=Presentation.ImportImage(root,fixture);var imageLayer=shape with { Kind="image",Asset=asset };
        var pasted=PresentationClipboard.Decode(other,PresentationClipboard.Encode(root,imageLayer));
        if(pasted.Asset?.Sha256!=asset.Sha256 || pasted.Asset.Path==asset.Path || !File.Exists(ProjectStore.Resolve(other,pasted.Asset.Path))) throw new Exception("Cross-project image payload failed.");
        var editor=new ImageEditorWindow(other);Screenshot(editor,Path.Combine(output,"editor-tabs.png"));
        var tabs=(TabControl)editor.Content;tabs.SelectedIndex=1;
        Screenshot(editor,Path.Combine(output,"editor-objects.png"));var editorNodes=Descendants((FrameworkElement)editor.Content).ToArray();
        var workspace = editorNodes.OfType<PresentationWorkspace>().Single();
        workspace.PlaceText(new Point(10, 10));
        LogicalNodes(workspace).OfType<TextBox>().Single(b => b.Name == "CanvasText").Text = "Editor caption";
        workspace.FinishTextEdit(true);
        if(Presentation.Load(other).States.Last().Layers.Length!=1) throw new Exception("Editor object tools did not use shared layers.");
        editorNodes.OfType<Button>().Single(b=>(string?)b.ToolTip == "Remove layer").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(Presentation.Load(other).States.Last().Layers.Length!=0) throw new Exception("Editor object delete failed.");
        editorNodes.OfType<Button>().Single(b=>(string?)b.ToolTip == "Undo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(Presentation.Load(other).States[Presentation.Load(other).Cursor].Layers.Length!=1) throw new Exception("Editor object delete Undo failed.");
        editor.Close();board.Close();
        Console.WriteLine("PASS bundled fonts/color wheel/CMYK/opacity sliders, editor objects, portable clipboard, pixel presets and PNG/JPEG/TIFF/BMP decode+alpha");
    }
    private static int VerifyLiveAi(string root)
    {
        var run = AiHistory.Load(root).Runs.Last(r => r.Status == "completed");
        var evidence = Path.Combine(Path.GetDirectoryName(root)!, "ai-handoff-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(evidence);
        var working = Path.Combine(evidence, "working-project"); AiHistory.CreateWorkingProject(root, run.Id, working);
        var original = PresentationRenderer.Decode(ProjectStore.Resolve(root, run.Output!.Path));
        var editor = new ImageEditorWindow(working);
        Screenshot(editor, Path.Combine(evidence, "editor.png")); editor.Close();
        var recipe = ImageEdits.Load(working); ImageEdits.Save(working, ImageEdits.Apply(recipe, new ImageAdjustment(3)));
        var caption = new PresentationLayer(Guid.NewGuid().ToString("D"), "AI concept label", "text", 40, 35,
            original.PixelWidth - 80, 100, Text: "AI MATERIAL STUDY / 01", FontSize: 38, Color: "#18232D");
        Presentation.Save(working, Presentation.Apply(Presentation.Load(working), [caption]));
        var board = new PresentationWindow(working); Screenshot(board, Path.Combine(evidence, "board.png")); board.Close();
        PresentationRenderer.ExportPng(working, Presentation.Load(working), Path.Combine(evidence, "edited-board.png"));
        var aiView = new AiWindow(root, _ => { }); Screenshot(aiView, Path.Combine(evidence, "ai-history.png")); aiView.Close();
        var archive = Path.Combine(evidence, "live-ai.avproject"); ProjectArchive.Export(root, archive);
        var restored = Path.Combine(evidence, "restored-ai"); ProjectArchive.Import(archive, restored);
        if (AiHistory.Load(restored).Runs.Last().Output!.Sha256 != run.Output.Sha256) throw new Exception("Live AI archive differs.");
        ProjectArchive.Export(working, Path.Combine(evidence, "editable-board.avproject"));
        var restoredWork = Path.Combine(evidence, "restored-work"); ProjectArchive.Import(Path.Combine(evidence, "editable-board.avproject"), restoredWork);
        var reopen = new PresentationWindow(restoredWork); reopen.Close();
        if (ProjectStore.Load(restoredWork).Source.Sha256 != run.Output.Sha256 || AiHistory.Load(restoredWork).OriginRunId != run.Id) throw new Exception("Live AI working lineage lost.");
        Console.WriteLine("PASS REAL AI response -> decoded history -> editor -> applied local edit -> board PNG -> archive -> reopen with lineage");
        Console.WriteLine("Evidence: " + evidence); return 0;
    }

    private static void Screenshot(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(1120, 760)); content.Arrange(new Rect(0, 0, 1120, 760)); content.UpdateLayout();
        var visual = new DrawingVisual(); using(var drawing = visual.RenderOpen()) drawing.DrawRectangle(window.Background,null,new Rect(0,0,1120,760));
        var bitmap = new RenderTargetBitmap(1120, 760, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); bitmap.Render(content);
        var corner = new byte[4]; bitmap.CopyPixels(new Int32Rect(2,2,1,1),corner,4,0);
        if(corner[0] != 34 || corner[1] != 23 || corner[2] != 16 || corner[3] != 255) throw new Exception("Outer window margin has an incorrect background.");
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(path); encoder.Save(file);
    }

    private static IEnumerable<DependencyObject> LogicalNodes(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in LogicalNodes(child)) yield return descendant;
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void PumpUntil(Func<bool> complete)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        bool passed = false;
        timer.Tick += (_, _) => { if ((passed = complete()) || DateTime.UtcNow > deadline) frame.Continue = false; };
        timer.Start(); System.Windows.Threading.Dispatcher.PushFrame(frame); timer.Stop();
        if (!passed) throw new Exception("Editor action timed out.");
    }
}
