using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Studio.Core;

namespace Studio.Desktop;

public sealed class AiWindow : StudioWindow
{
    private readonly string root;
    private readonly ApiTokenPanel credentials = new(StudioKey.ForCurrentUser, allowTemporary: true);
    private readonly TextBox prompt = new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 110, MaxLength = 8000,
        IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    private readonly ListBox history = new() { DisplayMemberPath = "Label" };
    private readonly TextBlock historyHeader = new() { Text = "AI RUN HISTORY", FontSize = 11, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock selectedSummary = new() { Text = "No AI result selected", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly BeforeAfterCompare comparison = new();
    private BitmapSource? selectedImage;
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly CheckBox refine = new() { Content = "Use selected AI result as input for refinement", Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button runButton = new() { Content = "Preflight and render one image", Padding = new Thickness(12, 9, 12, 9) };
    private readonly Button workButton = new() { Content = "Edit / board", Padding = new Thickness(10, 6, 10, 6), ToolTip = "Open selected AI result as a new working project for editing or presentation board" };
    private readonly Button sendRevit = new() { Content = "Send to Revit", Padding = new Thickness(10, 6, 10, 6) };
    private readonly Button review = new() { Content = "Export AI review", Padding = new Thickness(10, 6, 10, 6) };
    private readonly Button cancelButton = new() { Content = "Cancel", IsEnabled = false, Padding = new Thickness(10, 9, 10, 9), Margin = new Thickness(8, 0, 0, 0) };
    private CancellationTokenSource? stop;
    private readonly Action<string> open;
    private readonly ComboBox models = new() { ItemsSource = AiOptions.Models, SelectedItem = AiOptions.Get(OpenRouterImageClient.Model) };
    private readonly PromptCatalog catalog = PromptCatalog.Load();
    private readonly Dictionary<string, ComboBox> selectors = [];
    private readonly Dictionary<string, WrapPanel> palettePreviews = [];
    private readonly ComboBox quickPreset = new();
    private readonly TextBox additional = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 64, MaxLength = 1500, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly CheckBox preserveMaterials = new() { Content = "Preserve existing materials and colors", IsChecked = true, Margin = new Thickness(0, 6, 0, 4) };
    private readonly TextBox manualPrompt = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 220, MaxLength = 8000, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TabControl promptMode = new() { SelectedIndex = 0 };
    private readonly TextBlock promptWarning = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    private readonly TextBox budget = new() { Text = "0.20", Width = 68, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock modelNote = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) };

    internal string CurrentInstructions => promptMode.SelectedIndex == 1 ? manualPrompt.Text : prompt.Text;
    internal TabControl PromptMode => promptMode;
    internal TextBox ManualPrompt => manualPrompt;
    internal IReadOnlyList<string> SelectedPalette(string category) =>
        (selectors[category].SelectedItem as PromptOption)?.Palette ?? [];
    internal int VisibleSwatchCount(string category) => palettePreviews[category].Children.OfType<Border>().Count();
    internal void SelectPromptChoice(string category, string id) => selectors[category].SelectedItem = catalog.Choice(category, id);

    private sealed record Row(AiRun Run)
    {
        public string Label => $"{Run.CreatedUtc:u}  •  {Run.Status}{(Run.ErrorCode == null ? "" : " (" + Run.ErrorCode + ")")}  •  {Run.Id[..8]}  •  {Run.Model}  •  {(Run.ParentId == null ? "source" : "refine")}  •  ${Run.ActualUsd?.ToString() ?? "?"}";
    }

    public AiWindow(string root, Action<string> open)
    {
        this.root = root;
        this.open = open;
        Title = "ArchViz Studio • AI exploration";
        Width = 1420; Height = 920; MinWidth = 1040; MinHeight = 720;

        var surface = (Brush?)TryFindResource("StudioSurface") ?? Brushes.DimGray;
        var muted = (Brush?)TryFindResource("StudioMuted") ?? Brushes.Gray;
        var accent = (Brush?)TryFindResource("StudioAccent") ?? Brushes.Turquoise;
        var projectAccent = (Brush?)TryFindResource("ProjectAccent") ?? Brushes.DeepSkyBlue;
        var exportAccent = (Brush?)TryFindResource("ExportAccent") ?? Brushes.Khaki;
        var bg = (Brush?)TryFindResource("StudioBackground") ?? Brushes.Black;

        modelNote.Foreground = muted;
        promptWarning.Foreground = exportAccent;
        historyHeader.Foreground = muted;
        selectedSummary.Foreground = muted;

        var layout = new DockPanel { Margin = new Thickness(16), Background = bg };
        Content = layout;

        // ── Top compact header bar ───────────────────────────────────────────────
        var headerBar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var toggleControls = new Button { Content = "Hide controls", Padding = new Thickness(10, 6, 10, 6), VerticalAlignment = VerticalAlignment.Center };
        ActionVisual.Apply(toggleControls, "Project", "M2,3 L16,3 M2,9 L16,9 M2,15 L16,15");
        DockPanel.SetDock(toggleControls, Dock.Right);
        headerBar.Children.Add(toggleControls);

        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock { Text = "AI EXPLORATION", FontSize = 21, FontWeight = FontWeights.SemiBold });
        titleStack.Children.Add(new TextBlock
        {
            Text = $"Project folder: {Path.GetFullPath(root)} ({CapturePreferences.DescribeLocation(root).Summary}) · AI renders save inside ai\\",
            Foreground = muted, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 12, 0)
        });
        headerBar.Children.Add(titleStack);
        DockPanel.SetDock(headerBar, Dock.Top);
        layout.Children.Add(headerBar);

        // ── Bottom status bar ────────────────────────────────────────────────────
        var statusBar = new Border
        {
            Background = surface, CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 10, 0, 0),
            Child = status
        };
        DockPanel.SetDock(statusBar, Dock.Bottom);
        layout.Children.Add(statusBar);

        // ── Main resizable 2-pane split workspace ────────────────────────────────
        var controlsColumn = new ColumnDefinition { Width = new GridLength(460), MinWidth = 340, MaxWidth = 1050 };
        var splitterColumn = new ColumnDefinition { Width = new GridLength(8) };
        var savedControlsWidth = controlsColumn.Width;
        var controlsCollapsed = false;

        var workspace = new Grid();
        workspace.ColumnDefinitions.Add(controlsColumn);
        workspace.ColumnDefinitions.Add(splitterColumn);
        workspace.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 300 });
        layout.Children.Add(workspace);

        // ── LEFT PANE: Model + Prompt Builder + Sticky Render CTA ────────────────
        var leftPane = new DockPanel();
        Grid.SetColumn(leftPane, 0);
        workspace.Children.Add(leftPane);

        // Sticky render CTA card at bottom of left pane
        var ctaStack = new StackPanel();
        ctaStack.Children.Add(refine);
        var ctaButtons = new DockPanel();
        DockPanel.SetDock(cancelButton, Dock.Right);
        ctaButtons.Children.Add(cancelButton);
        ctaButtons.Children.Add(runButton);
        ctaStack.Children.Add(ctaButtons);
        var ctaCard = new Border
        {
            Background = surface, BorderBrush = new SolidColorBrush(Color.FromRgb(45, 64, 87)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12), Margin = new Thickness(0, 10, 4, 0),
            Child = ctaStack
        };
        DockPanel.SetDock(ctaCard, Dock.Bottom);
        leftPane.Children.Add(ctaCard);

        // Scrollable controls inside left pane
        var leftStack = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        var leftScroll = new ScrollViewer
        {
            Content = leftStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        leftPane.Children.Add(leftScroll);

        // Section 1: MODEL & BUDGET
        var modelStack = new StackPanel();
        modelStack.Children.Add(new TextBlock { Text = "01  MODEL & BUDGET", Foreground = accent, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        models.Margin = new Thickness(0, 0, 0, 8);
        modelStack.Children.Add(models);

        var budgetRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        budgetRow.Children.Add(new TextBlock { Text = "Max estimate $", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        budgetRow.Children.Add(budget);
        var estimateButton = new Button { Content = "Check estimate", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(8, 0, 0, 0) };
        budgetRow.Children.Add(estimateButton);
        modelStack.Children.Add(budgetRow);
        modelStack.Children.Add(modelNote);
        leftStack.Children.Add(Card(modelStack, surface));

        // Section 2: PROMPT BUILDER
        var promptCardStack = new StackPanel();
        promptCardStack.Children.Add(new TextBlock { Text = "02  PROMPT BUILDER", Foreground = projectAccent, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });

        var guidedContent = new StackPanel { Margin = new Thickness(8) };
        var manualContent = new StackPanel { Margin = new Thickness(8) };
        promptMode.Items.Add(new TabItem { Header = "Guided · dropdowns", Content = guidedContent });
        promptMode.Items.Add(new TabItem { Header = "Manual · custom", Content = manualContent });
        promptMode.SelectedIndex = 0;
        promptCardStack.Children.Add(promptMode);

        // Guided: Quick preset row
        var presetRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var reset = new Button { Content = "Reset", Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(8, 0, 0, 0), ToolTip = "Reset all guided choices to defaults" };
        DockPanel.SetDock(reset, Dock.Right);
        presetRow.Children.Add(reset);
        var presetLabel = new TextBlock { Text = "Preset", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = muted, FontSize = 11 };
        DockPanel.SetDock(presetLabel, Dock.Left);
        presetRow.Children.Add(presetLabel);
        quickPreset.ItemsSource = catalog.QuickPresets;
        presetRow.Children.Add(quickPreset);
        guidedContent.Children.Add(presetRow);

        // Guided: 2-column aligned primary choices
        var primary = new UniformGrid { Columns = 2 };
        guidedContent.Children.Add(primary);
        var advanced = new UniformGrid { Columns = 2 };

        var editAccent = (Brush?)TryFindResource("EditAccent") ?? Brushes.Plum;

        void AddChoice(string category, string label, Panel parent, string iconData, Brush iconBrush, string tip)
        {
            var group = new StackPanel { Margin = new Thickness(0, 0, 8, 8), ToolTip = tip };
            var labelRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
            labelRow.Children.Add(new System.Windows.Shapes.Path
            {
                Width = 12, Height = 12, Margin = new Thickness(0, 0, 5, 0),
                Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
                Stroke = iconBrush, StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Data = Geometry.Parse(iconData)
            });
            labelRow.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = muted, VerticalAlignment = VerticalAlignment.Center });
            group.Children.Add(labelRow);
            var box = new ComboBox { ItemsSource = catalog.Choices(category), SelectedIndex = 0 };
            selectors[category] = box;
            group.Children.Add(box);
            parent.Children.Add(group);
            if (category is PromptCatalog.Tone or PromptCatalog.Materials)
            {
                var swatches = new WrapPanel { Margin = new Thickness(0, 5, 0, 0), ToolTip = "Sample palette for visual reference; colors are not sent as separate AI parameters" };
                palettePreviews[category] = swatches;
                group.Children.Add(swatches);
                void UpdateSwatches()
                {
                    swatches.Children.Clear();
                    var colors = (box.SelectedItem as PromptOption)?.Palette;
                    if (colors is not { Length: > 0 })
                    {
                        swatches.Children.Add(new TextBlock { Text = "Colors from source", FontSize = 10, Foreground = muted });
                        return;
                    }
                    foreach (var hex in colors)
                        swatches.Children.Add(new Border
                        {
                            Width = 22, Height = 14, Margin = new Thickness(0, 0, 3, 0), CornerRadius = new CornerRadius(3),
                            BorderBrush = new SolidColorBrush(Color.FromRgb(82, 103, 128)), BorderThickness = new Thickness(1),
                            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                            ToolTip = hex
                        });
                }
                box.SelectionChanged += (_, _) => UpdateSwatches();
                UpdateSwatches();
            }
        }

        // Core 8 choices with semantic vector icons & hover guidance
        AddChoice(PromptCatalog.Operation, "Task", primary,
            "M8,1 A7,7 0 1 0 8,15 A7,7 0 1 0 8,1 M8,4.5 A3.5,3.5 0 1 0 8,11.5 A3.5,3.5 0 1 0 8,4.5 M8,8 L8,8.1", accent,
            "Goal of this render (e.g. material study, lighting study, concept exploration)");
        AddChoice(PromptCatalog.Scene, "Scene type", primary,
            "M1,3 L15,3 L15,13 L1,13 Z M1,10 L5,6 L9,10 L11.5,8 L15,11", accent,
            "Interior, exterior, aerial, or auto-detected from the source image");
        AddChoice(PromptCatalog.Architecture, "Architectural style", primary,
            "M2,14 L14,14 M3,6 L13,6 M8,2 L2,6 L14,6 Z M4.5,6 L4.5,14 M8,6 L8,14 M11.5,6 L11.5,14", projectAccent,
            "Architectural language or preserve the original model's style");
        AddChoice(PromptCatalog.Mood, "Mood", primary,
            "M8,1 L9.6,5.8 L14.5,7.5 L9.6,9.2 L8,14 L6.4,9.2 L1.5,7.5 L6.4,5.8 Z", exportAccent,
            "Overall atmosphere and emotional tone of the image");
        AddChoice(PromptCatalog.Tone, "Color tone", primary,
            "M8,1.5 C4.5,6 3,8.2 3,10.5 A5,5 0 0 0 13,10.5 C13,8.2 11.5,6 8,1.5 Z", exportAccent,
            "Color temperature and palette direction (swatches shown below)");
        AddChoice(PromptCatalog.Lighting, "Lighting", primary,
            "M8,4.5 A3.5,3.5 0 1 0 8,11.5 A3.5,3.5 0 1 0 8,4.5 M8,1 L8,2.5 M8,13.5 L8,15 M1,8 L2.5,8 M13.5,8 L15,8 M3,3 L4.2,4.2 M11.8,11.8 L13,13 M13,3 L11.8,4.2 M4.2,11.8 L3,13", exportAccent,
            "Time of day and daylight / artificial light direction");
        AddChoice(PromptCatalog.Visualization, "Visualization style", primary,
            "M2,13 L5,12 L13,4 L10,1 L2,9 Z M9,2 L12,5", editAccent,
            "Rendering medium (photorealistic, architectural illustration, sketch, etc.)");
        AddChoice(PromptCatalog.Freedom, "Design freedom", primary,
            "M2,4 L14,4 M2,8 L14,8 M2,12 L14,12 M5,2.5 L5,5.5 M10,6.5 L10,9.5 M7,10.5 L7,13.5", editAccent,
            "How strictly AI should keep original geometry vs explore creative changes");

        // Advanced 11 choices with matching subtle vector icons
        AddChoice(PromptCatalog.Environment, "Environment", advanced,
            "M1,13 L15,13 M3,13 L3,7 L7,7 L7,13 M9,13 L9,4 L13,4 L13,13", projectAccent,
            "Surrounding urban, suburban, coastal, or natural setting");
        AddChoice(PromptCatalog.Typology, "Project typology", advanced,
            "M2,2 L7,2 L7,7 L2,7 Z M9,2 L14,2 L14,7 L9,7 Z M2,9 L7,9 L7,14 L2,14 Z M9,9 L14,9 L14,14 L9,14 Z", projectAccent,
            "Building program (residential, commercial, hospitality, cultural, etc.)");
        AddChoice(PromptCatalog.Materials, "Material direction", advanced,
            "M8,1.5 L14.5,5 L8,8.5 L1.5,5 Z M1.5,8.5 L8,12 L14.5,8.5 M1.5,11.5 L8,15 L14.5,11.5", projectAccent,
            "Primary material palette emphasis (swatches shown below)");
        AddChoice(PromptCatalog.Weather, "Weather", advanced,
            "M4.5,12 L11.5,12 A3,3 0 0 0 11.5,6 A4,4 0 0 0 4,5.5 A3,3 0 0 0 4.5,12 Z", exportAccent,
            "Sky and atmospheric weather condition");
        AddChoice(PromptCatalog.Season, "Season", advanced,
            "M8,14 L8,7 M8,7 C4,7 2.5,4.5 3,2 C6,2 8,4 8,7 Z M8,8 C11.5,8 13,5.5 13,3.5 C10.5,3.5 8.5,5.5 8,8 Z", exportAccent,
            "Seasonal foliage and light character");
        AddChoice(PromptCatalog.Landscape, "Landscape", advanced,
            "M1,13 L6,5 L9.5,10 L11.5,7.5 L15,13 Z", projectAccent,
            "Site planting, hardscape, and terrain character");
        AddChoice(PromptCatalog.Entourage, "Entourage", advanced,
            "M8,3 A2,2 0 1 0 8,7 A2,2 0 1 0 8,3 M4,14 C4,10.5 6,9 8,9 C10,9 12,10.5 12,14", accent,
            "People, vehicles, or keep scene clean without entourage");
        AddChoice(PromptCatalog.Occupancy, "Occupancy", advanced,
            "M2,13 L2,8 L14,8 L14,13 M4,8 L4,5 L12,5 L12,8", accent,
            "Furnishing and interior/exterior staging density");
        AddChoice(PromptCatalog.Camera, "Camera", advanced,
            "M1.5,5 L4.5,5 L6,3 L10,3 L11.5,5 L14.5,5 L14.5,13 L1.5,13 Z M8,6.5 A2.5,2.5 0 1 0 8,11.5 A2.5,2.5 0 1 0 8,6.5", editAccent,
            "Lens perspective and framing character");
        AddChoice(PromptCatalog.PostProcessing, "Post-processing", advanced,
            "M2,14 L10,6 M11,2 L11.5,4 L13.5,4.5 L11.5,5 L11,7 L10.5,5 L8.5,4.5 L10.5,4 Z", editAccent,
            "Photographic contrast, grading, and finish");
        AddChoice(PromptCatalog.Detail, "Detail level", advanced,
            "M7,2 A5,5 0 1 0 7,12 A5,5 0 1 0 7,2 M11,11 L14.5,14.5", editAccent,
            "Surface crispness and architectural detail density");

        var advancedStack = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        advancedStack.Children.Add(advanced);
        advancedStack.Children.Add(preserveMaterials);
        advancedStack.Children.Add(new TextBlock { Text = "Additional instructions (optional)", FontSize = 11, Foreground = muted, Margin = new Thickness(0, 4, 0, 3) });
        advancedStack.Children.Add(ResizableTextBox(additional, 48, 360));
        guidedContent.Children.Add(new Expander
        {
            Header = "Advanced · context, materials, camera & notes",
            Foreground = (Brush?)TryFindResource("StudioText") ?? Brushes.White,
            Content = advancedStack,
            Margin = new Thickness(0, 4, 0, 8)
        });

        guidedContent.Children.Add(promptWarning);
        guidedContent.Children.Add(new TextBlock { Text = "Generated instructions (read-only · drag corner to resize)", FontSize = 11, Foreground = muted, Margin = new Thickness(0, 6, 0, 4) });
        guidedContent.Children.Add(ResizableTextBox(prompt, 64, 520));

        manualContent.Children.Add(new TextBlock
        {
            Text = "Write the complete prompt below. Guided dropdowns and quick presets are ignored in Manual mode.",
            Foreground = muted, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
        });
        manualContent.Children.Add(ResizableTextBox(manualPrompt, 100, 600));

        leftStack.Children.Add(Card(promptCardStack, surface));

        // Section 3: Collapsible API token & Recovery utilities
        leftStack.Children.Add(Card(new Expander
        {
            Header = "OpenRouter API token",
            Foreground = muted,
            Content = new Border { Margin = new Thickness(0, 8, 0, 0), Child = credentials }
        }, surface));

        var recover = new Button { Content = "Recover interrupted entries", Padding = new Thickness(10, 6, 10, 6), HorizontalAlignment = HorizontalAlignment.Left };
        ActionVisual.Apply(recover, "Project", ActionVisual.Undo);
        leftStack.Children.Add(Card(new Expander
        {
            Header = "Recovery · interrupted requests",
            Foreground = muted,
            Content = new Border { Margin = new Thickness(0, 8, 0, 0), Child = recover }
        }, surface));

        // ── VERTICAL SPLITTER ────────────────────────────────────────────────────
        var splitter = new GridSplitter
        {
            Width = 8, HorizontalAlignment = HorizontalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Background = surface, ToolTip = "Drag to resize the controls panel"
        };
        Grid.SetColumn(splitter, 1);
        workspace.Children.Add(splitter);

        // ── RIGHT PANE: Result Actions + Before/After Canvas + History ───────────
        var rightPane = new DockPanel { Margin = new Thickness(4, 0, 0, 0) };
        Grid.SetColumn(rightPane, 2);
        workspace.Children.Add(rightPane);

        // Result toolbar card at top of right pane
        var resultBar = new DockPanel();
        var resultButtons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        workButton.Margin = new Thickness(0, 0, 6, 0);
        sendRevit.Margin = new Thickness(0, 0, 6, 0);
        resultButtons.Children.Add(workButton);
        resultButtons.Children.Add(sendRevit);
        resultButtons.Children.Add(review);
        DockPanel.SetDock(resultButtons, Dock.Right);
        resultBar.Children.Add(resultButtons);
        resultBar.Children.Add(selectedSummary);
        var resultCard = new Border
        {
            Background = surface, CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 10),
            Child = resultBar
        };
        DockPanel.SetDock(resultCard, Dock.Top);
        rightPane.Children.Add(resultCard);

        // Vertical split between Before/After canvas and History
        var rightSplit = new Grid();
        rightSplit.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 240 });
        rightSplit.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
        rightSplit.RowDefinitions.Add(new RowDefinition { Height = new GridLength(138), MinHeight = 84, MaxHeight = 320 });
        rightPane.Children.Add(rightSplit);

        Grid.SetRow(comparison, 0);
        rightSplit.Children.Add(comparison);

        var historySplitter = new GridSplitter
        {
            Height = 8, HorizontalAlignment = HorizontalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Background = surface, ToolTip = "Drag to resize AI run history"
        };
        Grid.SetRow(historySplitter, 1);
        rightSplit.Children.Add(historySplitter);

        var historyDock = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        historyHeader.Margin = new Thickness(0, 0, 0, 6);
        DockPanel.SetDock(historyHeader, Dock.Top);
        historyDock.Children.Add(historyHeader);
        historyDock.Children.Add(history);
        Grid.SetRow(historyDock, 2);
        rightSplit.Children.Add(historyDock);

        // ── Apply semantic button visuals ────────────────────────────────────────
        ActionVisual.Apply(runButton, "Render", ActionVisual.Render);
        ActionVisual.Apply(workButton, "Edit", ActionVisual.Edit);
        ActionVisual.Apply(cancelButton, "Danger", ActionVisual.Stop);
        ActionVisual.Apply(reset, "Project", ActionVisual.Undo);
        ActionVisual.Apply(review, "Export", ActionVisual.Export);
        ActionVisual.Apply(sendRevit, "Export", ActionVisual.Export);

        // ── Event wiring ─────────────────────────────────────────────────────────
        toggleControls.Click += (_, _) =>
        {
            controlsCollapsed = !controlsCollapsed;
            if (controlsCollapsed)
            {
                if (controlsColumn.Width.Value > 0) savedControlsWidth = controlsColumn.Width;
                controlsColumn.MinWidth = 0;
                controlsColumn.Width = new GridLength(0);
                splitterColumn.Width = new GridLength(0);
                leftPane.Visibility = splitter.Visibility = Visibility.Collapsed;
                toggleControls.Content = "Show controls";
            }
            else
            {
                leftPane.Visibility = splitter.Visibility = Visibility.Visible;
                controlsColumn.MinWidth = 340;
                controlsColumn.Width = savedControlsWidth;
                splitterColumn.Width = new GridLength(8);
                toggleControls.Content = "Hide controls";
            }
        };

        Dictionary<string, string> Selection() => selectors.ToDictionary(kv => kv.Key, kv => ((PromptOption)kv.Value.SelectedItem).Id);
        void BuildInstructions()
        {
            if (selectors.Count != PromptCatalog.Categories.Length) return;
            var built = catalog.Compose(Selection(), preserveMaterials.IsChecked == true, additional.Text);
            promptWarning.Text = built.Warnings.Count == 0
                ? "Prompt choices express intent; AI can still alter geometry or camera."
                : string.Join(" ", built.Warnings);
            prompt.Text = built.Prompt;
        }

        bool applyingPreset = false;
        foreach (var box in selectors.Values)
            box.SelectionChanged += (_, _) => { if (!applyingPreset) quickPreset.SelectedIndex = -1; BuildInstructions(); };
        quickPreset.SelectionChanged += (_, _) =>
        {
            if (quickPreset.SelectedItem is not PromptQuickPreset preset) return;
            applyingPreset = true;
            foreach (var (category, id) in preset.Selections) selectors[category].SelectedItem = catalog.Choice(category, id);
            applyingPreset = false;
            BuildInstructions();
        };
        preserveMaterials.Checked += (_, _) => BuildInstructions();
        preserveMaterials.Unchecked += (_, _) => BuildInstructions();
        additional.TextChanged += (_, _) => BuildInstructions();
        reset.Click += (_, _) =>
        {
            applyingPreset = true;
            foreach (var (category, id) in catalog.Defaults()) selectors[category].SelectedItem = catalog.Choice(category, id);
            applyingPreset = false;
            quickPreset.SelectedIndex = -1;
            preserveMaterials.IsChecked = true;
            additional.Clear();
            BuildInstructions();
        };

        models.SelectionChanged += (_, _) => { if (models.SelectedItem is AiModelOption model) modelNote.Text = model.PricingNote; };
        if (models.SelectedItem is AiModelOption initialModel) modelNote.Text = initialModel.PricingNote;
        estimateButton.Click += async (_, _) =>
        {
            if (models.SelectedItem is not AiModelOption model) return;
            estimateButton.IsEnabled = false;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                using var http = CreateHttp();
                var estimate = await new OpenRouterImageClient(http, model.Id).Estimate(timeout.Token);
                if (Equals(models.SelectedItem, model))
                    modelNote.Text = $"Planning estimate: ${estimate:0.####} for one image. " + model.PricingNote;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException
                or InvalidOperationException or KeyNotFoundException or System.Text.Json.JsonException or FormatException)
            {
                if (Equals(models.SelectedItem, model))
                    modelNote.Text = "Could not confirm capabilities and price. Check the connection or select another model.";
            }
            finally { estimateButton.IsEnabled = true; }
        };

        sendRevit.Click += (_, _) =>
        {
            if (stop != null || Selected is not { Output: { } output } run) { status.Text = "Select a completed result first."; return; }
            try
            {
                var stage = run.ParentId == null ? "Render" : "Refine";
                var dialog = new RevitNameDialog(this, ProjectStore.Load(root).Name, stage);
                if (dialog.ShowDialog() != true) return;
                var naming = new RevitImageNaming(stage, dialog.IncludeDate, RunId: run.Id, ParentRunId: run.ParentId, Model: run.Model);
                var folder = RevitReturn.Enqueue(root, output.Path, dialog.Label, naming: naming);
                status.Text = $"Queued for Revit · {RevitReturn.ViewName(RevitReturn.Load(folder))} · Saved in {Path.GetDirectoryName(folder)}";
            }
            catch { status.Text = "Could not send image to Revit. Check project and local inbox permissions."; }
        };

        review.Click += (_, _) =>
        {
            if (stop != null) return;
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Offline AI review|*.html", DefaultExt = ".html", FileName = "Studio-AI-review.html" };
            if (dialog.ShowDialog(this) != true) return;
            try { AiReview.Export(root, dialog.FileName); status.Text = "AI review saved: " + dialog.FileName; }
            catch { status.Text = "Review export failed. Choose a new file and check project history."; }
        };

        recover.Click += (_, _) =>
        {
            if (stop != null) return;
            try { AiHistory.Recover(root); Refresh(); status.Text = "Interrupted entries recorded as failed. No request sent; check provider charges before retry."; }
            catch { status.Text = "Project busy or invalid; cannot recover."; }
        };

        var sourceImage = PresentationRenderer.Decode(ProjectStore.Resolve(root, ProjectStore.Load(root).Source.Path));
        history.SelectionChanged += (_, _) =>
        {
            try
            {
                selectedImage = Selected?.Output is { } asset ? PresentationRenderer.Decode(ProjectStore.Resolve(root, asset.Path)) : null;
                comparison.SetImages(sourceImage, selectedImage);
                UpdateSelectionActions();
            }
            catch
            {
                selectedImage = null;
                comparison.SetImages(sourceImage, null);
                UpdateSelectionActions();
                status.Text = "Output could not be decoded.";
            }
        };
        comparison.SetImages(sourceImage, null);

        cancelButton.Click += (_, _) => RequestCancellation();
        runButton.Click += async (_, _) => await Render();
        workButton.Click += (_, _) =>
        {
            if (stop != null || Selected?.Output == null || selectedImage == null) return;
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Choose parent folder for new AI working project" };
            var parentDir = Path.GetDirectoryName(Path.GetFullPath(root));
            try
            {
                var configured = CapturePreferences.ForCurrentUser().GetDestination(useDocument: false);
                if (configured.IsConfigured && Directory.Exists(configured.Folder)) parentDir = configured.Folder;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { }
            if (!string.IsNullOrWhiteSpace(parentDir) && Directory.Exists(parentDir)) picker.InitialDirectory = parentDir;
            if (picker.ShowDialog(this) != true) return;
            try
            {
                var destination = Path.Combine(picker.FolderName, "AI-work-" + Guid.NewGuid().ToString("N"));
                AiHistory.CreateWorkingProject(root, Selected.Id, destination);
                Close();
                open(destination);
            }
            catch { status.Text = "Cannot create working project. Check permissions and output image."; }
        };

        Closing += (_, e) => { if (stop != null) { e.Cancel = true; RequestCancellation(); } };
        BuildInstructions();
        Refresh();
        UpdateSelectionActions();
        status.Text = "Choose a model and prompt, then preflight. Every paid request requires explicit confirmation; no automatic retries.";
    }

    private static UIElement ResizableTextBox(TextBox box, double minHeight, double maxHeight)
    {
        var panel = new StackPanel();
        panel.Children.Add(box);

        var gripTemplate = new ControlTemplate(typeof(Thumb));
        var rootBorder = new FrameworkElementFactory(typeof(Border));
        rootBorder.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(24, 34, 49)));
        rootBorder.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(51, 70, 94)));
        rootBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1, 0, 1, 1));
        rootBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(0, 0, 4, 4));

        var inner = new FrameworkElementFactory(typeof(Grid));
        var centerPill = new FrameworkElementFactory(typeof(Border));
        centerPill.SetValue(Border.WidthProperty, 34.0);
        centerPill.SetValue(Border.HeightProperty, 3.0);
        centerPill.SetValue(Border.CornerRadiusProperty, new CornerRadius(1.5));
        centerPill.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(110, 134, 162)));
        centerPill.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        centerPill.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        inner.AppendChild(centerPill);

        var cornerGlyph = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        cornerGlyph.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M9,1 L1,9 M9,5 L5,9"));
        cornerGlyph.SetValue(System.Windows.Shapes.Shape.StrokeProperty, new SolidColorBrush(Color.FromRgb(147, 167, 192)));
        cornerGlyph.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.3);
        cornerGlyph.SetValue(System.Windows.Shapes.Shape.StrokeStartLineCapProperty, PenLineCap.Round);
        cornerGlyph.SetValue(System.Windows.Shapes.Shape.StrokeEndLineCapProperty, PenLineCap.Round);
        cornerGlyph.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        cornerGlyph.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        cornerGlyph.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 4, 0));
        inner.AppendChild(cornerGlyph);

        rootBorder.AppendChild(inner);
        gripTemplate.VisualTree = rootBorder;

        var grip = new Thumb
        {
            Height = 13,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Cursor = System.Windows.Input.Cursors.SizeNS,
            ToolTip = "Drag up or down to resize prompt box",
            Template = gripTemplate
        };
        grip.DragDelta += (_, e) =>
        {
            var current = double.IsNaN(box.Height) ? box.ActualHeight : box.Height;
            box.Height = Math.Clamp(current + e.VerticalChange, minHeight, maxHeight);
        };
        panel.Children.Add(grip);
        return panel;
    }

    private static Border Card(UIElement child, Brush surface) => new()
    {
        Background = surface, CornerRadius = new CornerRadius(8),
        Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 10),
        Child = child
    };

    private AiRun? Selected => (history.SelectedItem as Row)?.Run;

    private void UpdateSelectionActions()
    {
        var hasResult = stop == null && Selected?.Output != null && selectedImage != null;
        workButton.IsEnabled = hasResult;
        sendRevit.IsEnabled = hasResult;
        selectedSummary.Text = Selected is { } run
            ? $"Selected: {run.Id[..8]} · {run.Status} · {run.Model} · ${run.ActualUsd?.ToString() ?? "?"}"
            : "No AI result selected yet";
    }

    public async Task CheckConfiguredKey(CancellationToken ct)
    { using var http = CreateHttp(); await new OpenRouterImageClient(http).CheckKey(credentials.ResolveKey(), ct); }

    private static HttpClient CreateHttp() => new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(4) };

    private void Refresh()
    {
        var runs = AiHistory.Load(root).Runs.Reverse().Select(r => new Row(r)).ToArray();
        history.ItemsSource = runs;
        history.SelectedIndex = runs.Length > 0 ? 0 : -1;
        historyHeader.Text = runs.Length == 0 ? "AI RUN HISTORY (empty)" : $"AI RUN HISTORY ({runs.Length})";
        UpdateSelectionActions();
    }

    private async void RequestCancellation()
    {
        if (stop is not { IsCancellationRequested: false } active) return;
        cancelButton.IsEnabled = false;
        status.Text = "Cancelling. A sent request may still be billed.";
        await active.CancelAsync();
    }

    private async Task Render()
    {
        if (stop != null) return;
        if (credentials.IsChecking) { status.Text = "Wait for the key check to finish."; return; }
        string secret;
        try { secret = credentials.ResolveKey(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or System.ComponentModel.Win32Exception)
        { status.Text = "Could not read the saved key. Open OpenRouter API token to replace it."; return; }
        var instructions = CurrentInstructions;
        if (!StudioKey.IsValidInput(secret) || string.IsNullOrWhiteSpace(instructions))
        { status.Text = promptMode.SelectedIndex == 1 ? "Set an OpenRouter key and write a manual prompt first." : "Set an OpenRouter key and choose guided instructions first."; return; }
        var parent = refine.IsChecked == true ? Selected : null;
        if (refine.IsChecked == true && parent?.Output == null) { status.Text = "Select a completed result to refine."; return; }
        if (models.SelectedItem is not AiModelOption profile) { status.Text = "Select a model first."; return; }
        if (!decimal.TryParse(budget.Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var ceiling) || ceiling <= 0 || ceiling > 5)
        { status.Text = "Max planning estimate must be $0.01–$5.00. This is not an account billing cap."; return; }
        stop = new();
        credentials.IsEnabled = false;
        models.IsEnabled = quickPreset.IsEnabled = budget.IsEnabled = promptMode.IsEnabled = false;
        foreach (var selector in selectors.Values) selector.IsEnabled = false;
        runButton.IsEnabled = workButton.IsEnabled = sendRevit.IsEnabled = history.IsEnabled = prompt.IsEnabled = manualPrompt.IsEnabled = refine.IsEnabled = false;
        cancelButton.IsEnabled = true;
        try
        {
            using var http = CreateHttp();
            var client = new OpenRouterImageClient(http, profile.Id);
            await client.CheckKey(secret, stop.Token);
            var estimate = await client.Estimate(stop.Token);
            if (estimate > ceiling) { status.Text = $"Planning estimate ${estimate:0.####} exceeds your ${ceiling} threshold. No request sent."; return; }
            if (MessageBox.Show(this, $"Upload {(parent == null ? "this project's source image" : "selected AI result " + parent.Id[..8])} and {(promptMode.SelectedIndex == 1 ? "Manual prompt only" : "Guided dropdown prompt only")} to OpenRouter → {profile.Provider}.\nModel: {profile.Id}\nOne image, {profile.Resolution ?? "provider default size"}, 16:9. Planning estimate ${estimate:0.####}.\n{profile.PricingNote}\nEstimate is not an account spending cap. Cancellation may still be billed. No retry/fallback.\nProceed?", "Confirm image upload and paid request", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            status.Text = "AI request running…";
            var token = stop.Token;
            var result = await Task.Run(() => client.Run(root, secret, instructions, parent?.Id, estimate, token));
            Refresh();
            status.Text = $"{result.Status}: {result.ErrorCode} • reported cost {result.ActualUsd?.ToString() ?? "unknown"}. Result retained in project history.";
        }
        catch (HttpRequestException e) { status.Text = $"Authentication/connection failed: HTTP {(int?)e.StatusCode}. Check key; no automatic retry."; }
        catch (OperationCanceledException) { status.Text = "Cancelled. Check history before attempting another paid request."; }
        catch { status.Text = "Preflight or persistence failed. Check key, project, capabilities and price; no automatic retry."; }
        finally
        {
            secret = "";
            stop.Dispose();
            stop = null;
            credentials.IsEnabled = true;
            models.IsEnabled = quickPreset.IsEnabled = budget.IsEnabled = promptMode.IsEnabled = true;
            foreach (var selector in selectors.Values) selector.IsEnabled = true;
            runButton.IsEnabled = history.IsEnabled = prompt.IsEnabled = manualPrompt.IsEnabled = refine.IsEnabled = true;
            cancelButton.IsEnabled = false;
            UpdateSelectionActions();
        }
    }
}
