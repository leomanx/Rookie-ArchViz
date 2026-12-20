using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Win32;
using Studio.Contracts;
using Studio.Core;
namespace RevitBridge;

public sealed class Application : IExternalApplication
{
    private long lastInboxCheck;
    private Task<(string Folder, RevitImageRequest Request)[]>? inboxScan;
    private bool importing;
    public Result OnStartup(UIControlledApplication app)
    {
        var apiBuild = FileVersionInfo.GetVersionInfo(typeof(Document).Assembly.Location).FileVersion;
#if NET10_0_OR_GREATER
        const string expectedBuild = "26.5.10.38";
#else
        const string expectedBuild = "26.4.0.32";
#endif
        if (apiBuild != expectedBuild)
        {
            TaskDialog.Show("Studio", $"ArchViz Studio expects Revit {expectedBuild}. Detected {apiBuild}. Rebuild the bridge for this update.");
            return Result.Cancelled;
        }
        const string tab = "ArchViz Studio";
        try { app.CreateRibbonTab(tab); } catch (Autodesk.Revit.Exceptions.ArgumentException) { }
        var panel = app.CreateRibbonPanel(tab, "Capture");
        AddButton<SendToStudio>(panel, "StudioCapture", "Send to\nStudio", RibbonIcons.Capture,
            "Capture the active drawing, 3D view or sheet as an image and open it in ArchViz Studio.");
        AddButton<ChooseCaptureFolder>(panel, "StudioCaptureFolder", "Capture\nFolder", RibbonIcons.Folder,
            "Choose where ArchViz Studio stores new captures.", availableWithoutDocument: true);
        AddButton<ReceiveImage>(panel, "StudioReceive", "Receive\nimage", RibbonIcons.Receive,
            "Import a queued Studio image or update an existing draft board.");
        AddButton<OpenStudio>(panel, "StudioOpen", "Open\nStudio", RibbonIcons.Studio,
            "Open ArchViz Studio without capturing the current view.", availableWithoutDocument: true);
        app.Idling += OnIdling;
        return Result.Succeeded;
    }
    private static void AddButton<T>(RibbonPanel panel, string id, string label, string glyph, string tooltip,
        bool availableWithoutDocument = false) where T : IExternalCommand
    {
        var button = new PushButtonData(id, label, typeof(Application).Assembly.Location, typeof(T).FullName!)
        {
            Image = RibbonIcons.Render(glyph, 16),
            LargeImage = RibbonIcons.Render(glyph, 32),
            ToolTip = tooltip
        };
        if (availableWithoutDocument) button.AvailabilityClassName = typeof(CaptureFolderAvailability).FullName!;
        panel.AddItem(button);
    }

    public Result OnShutdown(UIControlledApplication app) { app.Idling -= OnIdling; return Result.Succeeded; }
    private void OnIdling(object? sender, Autodesk.Revit.UI.Events.IdlingEventArgs e)
    {
        if (importing || sender is not UIApplication ui || ui.ActiveUIDocument == null) return;
        if (inboxScan == null)
        {
            if (Environment.TickCount64 - lastInboxCheck < 3000) return;
            lastInboxCheck = Environment.TickCount64;
            inboxScan = Task.Run(RevitReturn.ReadCurrentInboxes);
            return;
        }
        if (!inboxScan.IsCompleted) return;
        var completed = inboxScan;
        inboxScan = null;
        importing = true;
        try { ReceiveImage.Process(ui, false, completed.GetAwaiter().GetResult()); }
        catch { /* The next scan can recover from an unavailable inbox. */ }
        finally { importing = false; }
    }
}

[Transaction(TransactionMode.Manual)]
public sealed class ReceiveImage : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    { try { Process(data.Application, true); return Result.Succeeded; } catch { message = "Could not import Studio image. Check the active project and inbox image."; return Result.Failed; } }
    internal static void Process(UIApplication app, bool manual, (string Folder, RevitImageRequest Request)[]? snapshot = null)
    {
        var ui = app.ActiveUIDocument;
        if (ui == null || ui.Document.IsFamilyDocument || ui.Document.IsReadOnly || ui.Document.IsModifiable) return;
        var doc = ui.Document;
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(doc.CreationGUID.ToString()))).ToLowerInvariant();
        var entries = snapshot ?? RevitReturn.ReadCurrentInboxes();
        foreach (var (folder, candidate) in entries)
        {
            if (candidate.Status != "pending" || candidate.DocumentFingerprint != null && candidate.DocumentFingerprint != fingerprint) continue;
            // Same-user handoff may be processed by more than one Revit process; claim exclusively.
            FileStream claim;
            try { claim = new FileStream(ProjectStore.Resolve(folder,"receive.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); } catch(IOException) { continue; }
            using (claim)
            {
                var request = RevitReturn.ReadReceipt(folder);
                if (request != candidate) continue;
                try
                {
                    var existingBoard = FindDraftBoard(doc, entries.Select(entry => entry.Request), request);
                    bool update = false;
                    using var confirm = new TaskDialog("ArchViz Studio")
                    {
                        MainInstruction = "Save image into this Revit project?",
                        MainContent = RevitReturn.ViewName(request) + "\nTarget: " + doc.Title
                    };
                    if (existingBoard is { } board)
                    {
                        confirm.MainContent += "\nExisting draft: " + board.View.Name;
                        confirm.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Update existing draft board",
                            "Reuse the same Rendering view and image entry.");
                        confirm.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Create a separate rendering");
                        confirm.CommonButtons = TaskDialogCommonButtons.Cancel;
                        var response = confirm.Show();
                        if (response is not (TaskDialogResult.CommandLink1 or TaskDialogResult.CommandLink2))
                        { RevitReturn.Write(folder, request with { Status = "declined" }); return; }
                        update = response == TaskDialogResult.CommandLink1;
                    }
                    else
                    {
                        confirm.MainContent += "\nCreates a separate Rendering view.";
                        confirm.CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No;
                        if (confirm.Show() != TaskDialogResult.Yes)
                        { RevitReturn.Write(folder, request with { Status = "declined" }); return; }
                    }
                    SaveImage(ui, folder, request, update ? existingBoard : null);
                }
                catch
                {
                    RevitReturn.Write(folder, request with { Status = "failed" });
                    TaskDialog.Show("Studio", "Could not save the image. Check the draft board and Studio inbox, then try again.");
                }
                return;
            }
        }
        if(manual) TaskDialog.Show("Studio", "No pending images for this project. Open the source Revit document, or send a new image from Studio.");
    }

    private sealed record DraftBoard(RevitImageRequest Receipt, ImageView View, ImageType Type);

    private static DraftBoard? FindDraftBoard(Document doc, IEnumerable<RevitImageRequest> receipts, RevitImageRequest request)
    {
        foreach (var receipt in RevitReturn.PreviousBoards(receipts, request))
        {
            if (doc.GetElement(receipt.RevitViewId!) is not ImageView view ||
                doc.GetElement(view.ImageInstanceId) is not ImageInstance instance ||
                doc.GetElement(instance.GetTypeId()) is not ImageType type ||
                type.Source != ImageTypeSource.Import) continue;
            var recordedName = RevitReturn.ViewName(receipt);
            if (view.Name != recordedName || type.Name != recordedName) continue;
            // Reloading a shared ImageType would also affect its other placements.
            bool shared = new FilteredElementCollector(doc).OfClass(typeof(ImageInstance))
                .Any(element => element.Id != instance.Id && element.GetTypeId() == type.Id);
            if (!shared) return new(receipt, view, type);
        }
        return null;
    }

    private static void SaveImage(UIDocument ui, string folder, RevitImageRequest request, DraftBoard? draft)
    {
        var doc = ui.Document;
        int collision = 1;
        var receipt = request;
        if (draft != null)
            receipt = request with { UpdatedViewName = draft.View.Name };
        else if (request.Naming is { } naming)
        {
            var existing = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View))
                .Concat(new FilteredElementCollector(doc).OfClass(typeof(ImageType))).Select(element => element.Name),
                StringComparer.OrdinalIgnoreCase);
            while (existing.Contains(RevitReturn.ViewName(receipt)))
                receipt = request with { Naming = naming with { Collision = ++collision } };
        }
        var path = RevitReturn.PrepareImportImage(folder, request, collision, draft?.Receipt);
        var name = RevitReturn.ViewName(receipt);
        using var options = new ImageTypeOptions(path, false, ImageTypeSource.Import);
        using var transaction = new Transaction(doc, draft == null ? "ArchViz Studio — save image" : "ArchViz Studio — update draft board");
        if (transaction.Start() != TransactionStatus.Started) throw new InvalidOperationException("Cannot start image transaction.");
        ImageView imageView;
        if (draft != null)
        {
            draft.Type.ReloadFrom(options);
            draft.Type.Name = name;
            imageView = draft.View;
        }
        else
        {
            imageView = ImageView.Create(doc, options);
            imageView.Name = name;
            if (doc.GetElement(imageView.ImageInstanceId) is not ImageInstance instance ||
                doc.GetElement(instance.GetTypeId()) is not ImageType imageType)
                throw new InvalidOperationException("Imported image type not found.");
            imageType.Name = name;
        }
        var id = imageView.UniqueId;
        if (transaction.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Transaction not committed.");
        RevitReturn.Write(folder, receipt with { Status = "imported", RevitViewId = id });
        try { ui.RequestViewChange(imageView); }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException) { } // The import is committed even if the UI cannot switch views.
    }

}

[Transaction(TransactionMode.ReadOnly)]
public sealed class OpenStudio : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        try
        {
            var desktop=Path.Combine(Path.GetDirectoryName(typeof(Application).Assembly.Location)!,"studio","Studio.Desktop.exe");
            Process.Start(new ProcessStartInfo(desktop){UseShellExecute=false}); return Result.Succeeded;
        }
        catch { message="Studio executable is missing or cannot start. Repair the ArchViz Studio package."; return Result.Failed; }
    }
}

public sealed class CaptureFolderAvailability : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) => true;
}

[Transaction(TransactionMode.ReadOnly)]
public sealed class ChooseCaptureFolder : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        var ui = data.Application;
        return Show(ui, ui.ActiveUIDocument?.Document) ? Result.Succeeded : Result.Cancelled;

    }

    internal static string Fingerprint(Document doc) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(doc.CreationGUID.ToString()))).ToLowerInvariant();

    internal static bool Show(UIApplication ui, Document? doc) =>
        new CaptureStorageDialog(ui.MainWindowHandle, CapturePreferences.ForCurrentUser(),
            doc == null ? null : Fingerprint(doc), doc?.Title).ShowDialog() == true;

}

[Transaction(TransactionMode.ReadOnly)]
public sealed class SendToStudio : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        var ui = data.Application.ActiveUIDocument;
        if (ui?.ActiveView is not { IsTemplate: false } view || !SupportsCapture(view))
        {
            TaskDialog.Show("Studio", "Open a model view, plan, elevation, section, detail, drafting view, legend or sheet, then Send to Studio.");
            return Result.Cancelled;
        }
        var stage = Path.Combine(Path.GetTempPath(), "StudioCapture-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (view is View3D modelView && !HasVisibleModelContent(modelView))
            { TaskDialog.Show("Studio", "No visible model elements were found. Check visibility, section box and linked models, then capture again."); return Result.Cancelled; }
            var source = CaptureSourceView(view);
            var preferences = CapturePreferences.ForCurrentUser();
            var date = DateOnly.FromDateTime(DateTime.Now);
            var root = ConfirmDestination(data.Application, view.Document, preferences, source.DocumentFingerprint!, date);
            if (root == null) return Result.Cancelled;
            Directory.CreateDirectory(stage);
            using var options = new ImageExportOptions
            {
                ExportRange = ExportRange.CurrentView, FilePath = Path.Combine(stage,"capture"),
                HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG,
                ZoomType = ZoomFitType.FitToPage, FitDirection = FitDirectionType.Horizontal, PixelSize = 1920,
                ImageResolution = ImageResolution.DPI_150
            };
            // All Revit access stays in this synchronous external-command API context.
            ui.Document.ExportImage(options);
            var images = Directory.GetFiles(stage, "*.png");
            if (images.Length != 1) throw new IOException("Expected one exported PNG.");
            ProjectStore.Create(root, images[0], view.Name[..Math.Min(view.Name.Length, 200)], source);
            var desktop = Path.Combine(Path.GetDirectoryName(typeof(Application).Assembly.Location)!, "studio", "Studio.Desktop.exe");
            if (File.Exists(desktop))
            {
                try
                {
                    var start = new ProcessStartInfo(desktop) { UseShellExecute = false };
                    start.ArgumentList.Add(root); Process.Start(start);
                }
                catch
                {
                    ShowSavedProject(root, "Studio could not start. Open the saved project folder below.");
                }
            }
            else ShowSavedProject(root, "Open this saved project in Standalone Studio.");
            return Result.Succeeded;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            message = "Revit could not export the active view as an image. Open an exportable drawing, sheet or 3D view and try again.";
            return Result.Failed;
        }
        catch { message = "Studio capture failed. Confirm image export is available and the capture/Temp folders are writable. Use Capture Folder to repair an invalid destination setting."; return Result.Failed; }
        finally
        {
            // Only remove files from the unique staging directory created by this command.
            if (Directory.Exists(stage))
            {
                try { foreach (var file in Directory.GetFiles(stage)) File.Delete(file); Directory.Delete(stage); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static string? ConfirmDestination(UIApplication ui, Document doc, CapturePreferences preferences, string fingerprint, DateOnly date)
    {
        while (true)
        {
            CaptureDestination? destination = null;
            try { destination = preferences.GetDestination(fingerprint); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { }
            if (destination is not { IsConfigured: true } || !Directory.Exists(destination.Folder))
            {
                if (!ChooseCaptureFolder.Show(ui, doc)) return null;
                continue;
            }
            var folder = CapturePreferences.DestinationFolder(destination, date);
            var drive = CapturePreferences.DescribeLocation(destination.Folder);
            using var confirm = new TaskDialog("ArchViz Studio")
            {
                MainInstruction = "Where this capture will be saved",
                MainContent = $"{folder}\n{drive.Summary}\nA new project folder will contain the source PNG and Studio edits.",
                ExpandedContent = "Capture files include the source PNG and the project manifest.",
                CommonButtons = TaskDialogCommonButtons.Cancel
            };
            confirm.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Capture and open Studio");
            confirm.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Change capture folder");
            switch (confirm.Show())
            {
                case TaskDialogResult.CommandLink1: return preferences.NewProjectPath(destination, date);
                case TaskDialogResult.CommandLink2:
                    if (!ChooseCaptureFolder.Show(ui, doc)) return null;
                    break;
                default: return null;
            }
        }
    }

    private static bool SupportsCapture(View view) => view.ViewType is ViewType.ThreeD or ViewType.FloorPlan or
        ViewType.CeilingPlan or ViewType.EngineeringPlan or ViewType.AreaPlan or ViewType.Elevation or ViewType.Section or
        ViewType.Detail or ViewType.DraftingView or ViewType.Legend or ViewType.DrawingSheet or ViewType.Rendering;

    private static SourceView CaptureSourceView(View view)
    {
        var fingerprint = ChooseCaptureFolder.Fingerprint(view.Document);
        var version = FileVersionInfo.GetVersionInfo(typeof(Document).Assembly.Location).FileVersion!;
        if (view is View3D modelView)
        {
            var orientation = modelView.GetOrientation();
            static double[] Vector(XYZ value) => [value.X, value.Y, value.Z];
            return new("Autodesk Revit", version, fingerprint, view.UniqueId, modelView.IsPerspective ? "perspective" : "orthographic",
                Vector(orientation.EyePosition), Vector(orientation.ForwardDirection), Vector(orientation.UpDirection));
        }

        var projection = view is ViewPlan or ViewSection ? "orthographic" : "unknown";
        return new("Autodesk Revit", version, fingerprint, view.UniqueId, projection,
            CameraUnits: "unknown", ViewKind: view.ViewType.ToString());
    }

    private static bool HasVisibleModelContent(View3D view)
    {
        using var visible = new FilteredElementCollector(view.Document, view.Id);
        using var options = new Options { View = view, IncludeNonVisibleObjects = false };
        return visible.WhereElementIsNotElementType().Any(element => HasVisibleModelContent(element, view, options));
    }

    private static void ShowSavedProject(string root, string instruction)
    {
        using var dialog = new TaskDialog("Studio")
        {
            MainInstruction = "Snapshot saved",
            MainContent = instruction,
            ExpandedContent = root,
            CommonButtons = TaskDialogCommonButtons.Close
        };
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Open saved project folder");
        if (dialog.Show() != TaskDialogResult.CommandLink1) return;
        try
        {
            // This path was allocated and validated by CapturePreferences/ProjectStore.
            // Open the folder itself; never interpret it as executable or shell arguments.
            Process.Start(new ProcessStartInfo(root) { UseShellExecute = true });
        }
        catch
        {
            TaskDialog.Show("Studio", "The snapshot remains saved. Open Capture Folder to locate its project subfolder.");
        }
    }

    private static bool HasVisibleModelContent(Element element, View3D view, Options options)
    {
        // Levels, grids, reference planes and survey markers are not an architectural model.
        if (element is DatumPlane or BasePoint || element.Category?.CategoryType != CategoryType.Model || element.get_BoundingBox(view) == null)
            return false;
        // Linked-only scenes must remain capturable without recursively exporting linked models.
        if (element is RevitLinkInstance) return true;
        using var geometry = element.get_Geometry(options);
        return HasRenderableGeometry(geometry);
    }

    private static bool HasRenderableGeometry(GeometryElement? geometry, int depth = 0)
    {
        if (geometry == null || depth > 32) return false;
        foreach (var item in geometry)
        {
            if (item is Solid solid && solid.Faces.Size > 0 || item is Mesh mesh && mesh.NumTriangles > 0 || item is Curve curve && curve.IsBound || item is PolyLine line && line.NumberOfCoordinates > 1)
                return true;
            if (item is GeometryInstance instance)
            {
                using var nested = instance.GetInstanceGeometry();
                if (HasRenderableGeometry(nested, depth + 1)) return true;
            }
        }
        return false;
    }
}
