using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Studio.Core;

namespace Studio.Desktop;

public sealed class PresentationWindow : StudioWindow
{
    public PresentationWindow(string root)
    {
        Title="Presentation board — local layers"; Width=1380;Height=920;MinWidth=1000;MinHeight=720;
        Content=new PresentationWorkspace(root);
    }
}

public sealed class PresentationWorkspace : UserControl
{
    private readonly string root;
    private PresentationDocument document;
    private readonly BitmapSource background;
    private readonly Image preview = new() { Stretch = Stretch.Uniform };
    private readonly ListBox layers = new() { Name = "BoardLayers" };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Dictionary<string, TextBox> fields = new();
    private readonly StudioColorPicker colorPicker = new();
    private readonly StackPanel typography = new();
    private readonly StackPanel strokeControls = new();
    private readonly StackPanel imageControls = new();
    private readonly StackPanel badgeControls = new();
    private readonly Expander inkSection = new() { Margin = new Thickness(0, 8, 0, 8) };
    private readonly TextBlock selectionTitle = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
    private readonly StackPanel properties = new();
    private readonly TextBlock noSelection = new() { Text = "Select an object on the canvas.", TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox fontFamily=new() { Name="FontFamilyPicker",ItemsSource=StudioFonts.Families,SelectedItem="Sarabun",Margin=new Thickness(0,0,0,6) };
    private readonly ComboBox fontWeight=new() { Name="FontWeightPicker",ItemsSource=new[] { "Normal","Bold" },SelectedIndex=0,Width=100 };
    private readonly ComboBox textAlign=new() { Name="TextAlignPicker",ItemsSource=new[] { "Left","Center","Right" },SelectedIndex=0,Width=110 };
    private readonly CheckBox italic=new() { Content="Italic",Margin=new Thickness(10,0,0,0) };
    private readonly ComboBox lineStyle = new() { Name="LineStyle", ItemsSource=new[] { "Solid", "Dash", "Dot", "Dash-dot" }, SelectedIndex=0 };
    private readonly CheckBox filled = new() { Content="Fill shape",Margin=new Thickness(0,5,0,5) };
    private readonly CheckBox snap = new() { Content="Snap 10 px",Margin=new Thickness(8,0,8,0) };
    private readonly ListBox tool = new() { Name = "BoardTools", ItemsSource = new[] { "Select", "Text", "Line", "Arrow", "Double arrow", "Rectangle", "Ellipse", "Triangle", "Number" },
        SelectedIndex = 0, Margin = new Thickness(0, 0, 8, 4), Padding = new Thickness(2) };
    private readonly Canvas overlay = new() { IsHitTestVisible=false };
    private readonly Canvas textOverlay = new() { ClipToBounds = true };
    private TextBox? textEditor;
    private PresentationLayer? editingText;
    private ImageSource? previewBeforeEditing;
    private bool addingText;
    private readonly System.Windows.Shapes.Polygon outline = new() { Stroke=Brushes.Turquoise,StrokeThickness=1.5,StrokeDashArray=new DoubleCollection { 4,3 },Fill=Brushes.Transparent,Visibility=Visibility.Collapsed };
    private readonly ZoomViewport viewport;
    private Point? dragStart;
    private PresentationLayer? dragLayer;
    private readonly Dictionary<string, BitmapSource> assets = new();
    private bool syncing;
    private PresentationLayer? pending;
    private ImageSource? beforeDrag;
    private int pasteCount;
    private PresentationLayer[] Current => document.States[document.Cursor].Layers;
    private PresentationLayer? Selected => layers.SelectedItem as PresentationLayer;

    public PresentationWorkspace(string projectRoot)
    {
        root = projectRoot; document = Presentation.Load(root); background = PresentationRenderer.Background(root);
        var layout = new DockPanel { Margin = new Thickness(10), Background = (Brush?)TryFindResource("StudioBackground") ?? Brushes.White }; Content = layout;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); layout.Children.Add(top);
        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) }; top.Children.Add(actions);
        var strip = new FrameworkElementFactory(typeof(StackPanel));
        strip.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        tool.ItemsPanel = new ItemsPanelTemplate(strip);
        tool.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        tool.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        System.Windows.Automation.AutomationProperties.SetName(tool, "Canvas tool");
        actions.Children.Add(tool);
        Button(actions, "Add PNG/JPEG", AddImage, "Image");
        AddToolbarGap(actions);
        Button(actions, "Undo", () => Commit(Presentation.Undo(document)), "");
        Button(actions, "Redo", () => Commit(Presentation.Redo(document)), "");
        Button(actions, "Fit view", FitView, "Fit");
        AddToolbarGap(actions);
        Button(actions, "Export board", Export, "Export");
        Button(actions, "Send board to Revit", () =>
        {
            try
            {
                var dialog = new RevitNameDialog(Window.GetWindow(this), ProjectStore.Load(root).Name, "Board");
                if (dialog.ShowDialog() != true) return;
                var file = "outputs/board-" + Guid.NewGuid().ToString("N") + ".png";
                Directory.CreateDirectory(ProjectStore.Resolve(root,"outputs"));
                PresentationRenderer.ExportPng(root, document, ProjectStore.Resolve(root,file));
                var naming = new RevitImageNaming("Board", dialog.IncludeDate, RunId: AiHistory.Load(root).OriginRunId);
                var folder = RevitReturn.Enqueue(root, file, dialog.Label, naming: naming);
                status.Text = $"Queued for Revit · {RevitReturn.ViewName(RevitReturn.Load(folder))} · Saved in {Path.GetDirectoryName(folder)}";
            }
            catch { status.Text = "Could not queue board for Revit. Check project and inbox permissions."; }
        }, "Revit");
        top.Children.Add(new Expander { Header="Export size · pixels / ratio",Content=new OutputSizeControl(root),Margin=new Thickness(0,0,0,8) });
        status.Text = $"Board layers save automatically in {Path.GetFullPath(root)}";
        DockPanel.SetDock(status, Dock.Bottom); layout.Children.Add(status);
        var workspace = new Grid();
        workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(268), MinWidth = 220, MaxWidth = 540 });
        workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        workspace.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 300 });
        layout.Children.Add(workspace);
        var splitter = new GridSplitter { Width = 8, HorizontalAlignment = HorizontalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Background = (Brush?)TryFindResource("StudioSurface") ?? Brushes.DimGray, ToolTip = "Drag to resize the inspector" };
        Grid.SetColumn(splitter, 1); workspace.Children.Add(splitter);
        var inspector = new StackPanel { Margin = new Thickness(8) };
        inspector.Children.Add(noSelection);
        inspector.Children.Add(properties);
        var details = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
        var scroll = new ScrollViewer { Content = inspector, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var objects = new DockPanel { Margin = new Thickness(8) };
        layers.ItemTemplate = (DataTemplate)FindResource("LayerRow");
        ScrollViewer.SetHorizontalScrollBarVisibility(layers, ScrollBarVisibility.Disabled);
        layers.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(ToggleLayerState));
        layers.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(ToggleLayerState));
        var layerActions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(layerActions, Dock.Bottom); objects.Children.Add(layerActions); objects.Children.Add(layers);
        Button(layerActions, "Bring forward", () => Reorder(1), "Up");
        Button(layerActions, "Send backward", () => Reorder(-1), "Down");
        var tabs = new TabControl { Name = "BoardInspector" };
        tabs.Items.Add(new TabItem { Header = "Properties", Content = scroll });
        tabs.Items.Add(new TabItem { Header = "Layers", Content = objects });
        workspace.Children.Add(tabs);
        layers.SelectionChanged += (_, _) => { if (!syncing) Populate(); };
        AddField(details, "Name", "Layer name");
        AddField(details, "X", "X"); AddField(details, "Y", "Y");
        AddField(details, "Width", "Width"); AddField(details, "Height", "Height");
        var objectActions = new WrapPanel();
        properties.Children.Add(selectionTitle);
        properties.Children.Add(objectActions);
        Button(objectActions, "Duplicate", Duplicate);
        Button(objectActions, "Remove layer", Remove, "Delete");
        var objectMenu = EditorMenu();
        AddMenu("Copy", CopyObject); AddMenu("Paste", PasteObject);
        void AddMenu(string label, Action action) { var item = new MenuItem { Header = label, InputGestureText = label == "Copy" ? "Ctrl+C" : "Ctrl+V" }; item.Click += (_, _) => action(); objectMenu.Items.Add(item); }
        preview.ContextMenu = objectMenu;

        AddField(badgeControls, "Badge", "Badge label");
        properties.Children.Add(badgeControls);
        properties.Children.Add(typography);
        typography.Children.Add(new TextBlock { Text="Typography",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,10,0,6) });
        typography.Children.Add(fontFamily);
        var fontStyle = new WrapPanel();
        fontStyle.Children.Add(fontWeight);
        fontStyle.Children.Add(italic);
        typography.Children.Add(fontStyle);
        typography.Children.Add(textAlign);
        AddNumericField(typography,"FontSize","Font size (px)",1,512,[12,14,16,18,24,32,48,64,72,96,128,192,256]);
        fields["Color"]=colorPicker.HexInput;


        inkSection.Content = colorPicker; properties.Children.Add(inkSection);
        AddNumericField(details,"Rotation","Rotation (degrees)",-360,360,[-180,-90,-45,0,45,90,180]);
        properties.Children.Add(strokeControls);
        AddNumericField(strokeControls,"StrokeWidth","Stroke width (px)",.5,100,[1,2,3,4,6,8,12,16]); strokeControls.Children.Add(new TextBlock { Text="Line style" });
        strokeControls.Children.Add(lineStyle); strokeControls.Children.Add(filled);
        var align = new WrapPanel(); details.Children.Add(new TextBlock { Text="Align to canvas",Margin=new Thickness(0,12,0,6),FontWeight=FontWeights.SemiBold }); details.Children.Add(align);
        foreach(var edge in new[] { "Left","Center","Right","Top","Middle","Bottom" }) Button(align,edge,()=> { if(Selected is { } layer) Replace(PresentationTools.Align(layer,edge,background.PixelWidth,background.PixelHeight)); });
        details.Children.Add(imageControls);
        Button(imageControls,"Fit image proportions",()=> { if(Selected is { } layer) Replace(PresentationTools.FitImage(layer)); });
        Button(details,"Scale +10%",()=>ScaleSelection(1.1)); Button(details,"Scale −10%",()=>ScaleSelection(1/1.1));
        AddField(details, "Attribution", "Attribution"); details.Children.Add(snap);
        properties.Children.Add(new Expander { Header = "Arrange & details", Content = details });
        var canvas=new Grid(); canvas.Children.Add(preview); canvas.Children.Add(overlay); overlay.Children.Add(outline); canvas.Children.Add(textOverlay);
        viewport=new ZoomViewport(canvas); Grid.SetColumn(viewport, 2); workspace.Children.Add(viewport);
        preview.SizeChanged += (_,_)=> { DrawSelection(); PositionTextEditor(); };
        preview.MouseLeftButtonDown += (_, e) =>
        {
            if (!ImageBounds().Contains(e.GetPosition(preview))) return;
            var point=ToPixel(e.GetPosition(preview));
            preview.Focus();
            if ((string)tool.SelectedItem == "Text") { PlaceText(point); e.Handled = true; return; }
            if((string)tool.SelectedItem == "Number") { AddNumber(point); e.Handled=true; return; }
            if((string)tool.SelectedItem == "Select")
            {
                layers.SelectedItem = Current.Reverse().FirstOrDefault(layer => layer.Visible && HitLayer(layer, point));
                if (Selected is not { Locked: false } selected) return;
                if (e.ClickCount == 2 && selected.Kind == "text")
                {
                    BeginTextEdit(selected, false);
                    e.Handled = true;
                    return;
                }
            }
            dragStart = point; dragLayer = Selected; preview.Focus(); preview.CaptureMouse(); e.Handled=true;
        };
        preview.Focusable=true;
        preview.MouseMove += (_,e)=>
        {
            if(dragStart is not { } start) return;
            var end=ToPixel(e.GetPosition(preview));
            var layer=(string)tool.SelectedItem == "Select" && dragLayer != null ? PresentationTools.Move(dragLayer,end.X-start.X,end.Y-start.Y,snap.IsChecked==true ? 10 : 0) : DraftShape(start,end);
            beforeDrag ??= preview.Source;
            ShowLayers((string)tool.SelectedItem == "Select" ? Current.Select(item => item.Id == layer.Id ? layer : item) : Current.Append(layer));
            DrawSelection(layer);
        };
        preview.MouseLeftButtonUp += (_, e) =>
        {
            if (dragStart is not { } start) return;
            var end=ToPixel(e.GetPosition(preview)); var previous=dragLayer;
            dragStart=null; dragLayer=null; preview.ReleaseMouseCapture();
            if(Math.Abs(end.X-start.X)+Math.Abs(end.Y-start.Y)>1)
            {
                if((string)tool.SelectedItem=="Select" && previous != null) Replace(PresentationTools.Move(previous,end.X-start.X,end.Y-start.Y,snap.IsChecked==true ? 10 : 0));
                else AddShape(start, end);
            }
            DrawSelection(); e.Handled=true;
        };
        preview.LostMouseCapture += (_, _) => { dragStart = null; dragLayer = null; if (beforeDrag != null) preview.Source = beforeDrag; beforeDrag = null; DrawSelection(); };
        tool.SelectionChanged += (_,_) =>
        {
            if (dragStart != null) { dragStart=null;dragLayer=null;preview.ReleaseMouseCapture();DrawSelection(); }
            var active = (string)tool.SelectedItem;
            preview.Cursor = active == "Text" ? Cursors.IBeam : active == "Select" ? Cursors.Arrow : Cursors.Cross;
            status.Text = active switch
            {
                "Select" => "Drag to move · Double-click text to edit",
                "Text" => "Click to type · Enter saves · Shift+Enter adds a line · Esc cancels",
                "Number" => "Click to place numbered steps · Esc to finish",
                _ => "Drag to draw · repeat for more · Esc to select"
            };
        };
        WireProperties();
        PreviewKeyDown += BoardKey;
        ShowLayers(Current); Refresh();
        status.Text = "Double-click text to edit · drag to move · Ctrl+wheel to zoom";
    }
    private ContextMenu EditorMenu() => new() { Style = (Style)FindResource("EditorContextMenu") };

    private static void AddToolbarGap(Panel toolbar) => toolbar.Children.Add(new Border
    {
        Width = 1, Margin = new Thickness(4, 5, 10, 9),
        Background = new SolidColorBrush(Color.FromRgb(52, 73, 97))
    });
    private static void Button(Panel panel, string label, Action action, string? caption = null)
    {
        var button = new Button { Content = caption ?? label, ToolTip = label, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 6, 4) };
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        var group = label.StartsWith("Export") || label.StartsWith("Send board") ? "Export" : label == "Remove layer" ? "Danger" : "Edit";
        var glyph = label switch
        {
            "Add PNG/JPEG" => "M1,2 L17,2 17,16 1,16 Z M2,13 L7,8 10,11 13,7 16,11",
            "Fit view" => "M2,7 L2,2 7,2 M11,2 L16,2 16,7 M16,11 L16,16 11,16 M7,16 L2,16 2,11",
            "Remove layer" => "M4,5 L14,5 M7,3 L11,3 M5,5 L6,16 12,16 13,5",

            "Undo" => ActionVisual.Undo,
            "Redo" => ActionVisual.Redo,
            _ when group == "Export" => ActionVisual.Export,
            _ => null
        };
        button.SetResourceReference(StyleProperty, group + "Button");
        if (glyph != null) ActionVisual.SetIcon(button, Geometry.Parse(glyph));
        button.Click += (_, _) => action(); panel.Children.Add(button);
    }
    private void AddField(Panel panel, string key, string label, bool multiline = false)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 5, 0, 1) });
        var box = new TextBox { Name = "Layer" + key, Height = multiline ? 60 : 32, AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MaxLength = key == "Text" ? 2000 : key == "Attribution" ? 500 : 100 };
        fields[key] = box;
        if(key is "X" or "Y" or "Width" or "Height")
        {
            var row=new DockPanel();var minus=new System.Windows.Controls.Button { Content="−",Width=34,Padding=new Thickness(4) };var plus=new System.Windows.Controls.Button { Content="+",Width=34,Padding=new Thickness(4) };
            void Step(int delta) { if(double.TryParse(box.Text,CultureInfo.InvariantCulture,out var n)) box.Text=Math.Clamp(n+delta*(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1),key is "Width" or "Height" ? 1 : -32768,32768).ToString("0.###",CultureInfo.InvariantCulture); }
            minus.Click += (_,_)=>Step(-1);plus.Click += (_,_)=>Step(1);DockPanel.SetDock(minus,Dock.Left);DockPanel.SetDock(plus,Dock.Right);row.Children.Add(minus);row.Children.Add(plus);row.Children.Add(box);panel.Children.Add(row);
        }
        else panel.Children.Add(box);
    }
    private void AddNumericField(Panel panel,string key,string label,double min,double max,double[] presets)
    {
        panel.Children.Add(new TextBlock { Text=label,Margin=new Thickness(0,8,0,4) });
        var slider=new Slider { Name=key+"Slider",Minimum=min,Maximum=max,TickFrequency=key=="StrokeWidth" ? .5 : 1,IsSnapToTickEnabled=true };
        panel.Children.Add(slider);
        var row=new StackPanel { Orientation=Orientation.Horizontal };panel.Children.Add(row);
        var options=new ComboBox { ItemsSource=presets,Width=90,Margin=new Thickness(0,0,8,0) };row.Children.Add(options);
        var input=new TextBox { Name="Layer"+key,Width=90 };fields[key]=input;row.Children.Add(input);
        bool sync=false;
        input.TextChanged += (_,_)=> { if(sync) return;if(double.TryParse(input.Text,CultureInfo.InvariantCulture,out var n) && double.IsFinite(n) && n>=min && n<=max) { sync=true;slider.Value=n;options.SelectedItem=presets.Contains(n) ? n : null;sync=false; } };
        slider.ValueChanged += (_,_)=> { if(sync) return;sync=true;input.Text=slider.Value.ToString("0.###",CultureInfo.InvariantCulture);options.SelectedItem=presets.Contains(slider.Value) ? slider.Value : null;sync=false; };
        options.SelectionChanged += (_,_)=> { if(!sync && options.SelectedItem is double n) input.Text=n.ToString(CultureInfo.InvariantCulture); };
    }
    private void Populate()
    {
        syncing = true;
        try { PopulateFields(); } finally { syncing = false; }
    }
    private void PopulateFields()
    {
        properties.Visibility = Selected == null ? Visibility.Collapsed : Visibility.Visible;
        noSelection.Visibility = Selected == null ? Visibility.Visible : Visibility.Collapsed;
        typography.Visibility = Selected?.Kind is "text" or "number" ? Visibility.Visible : Visibility.Collapsed;
        if (Selected is not { } layer) { foreach (var box in fields.Values) box.Text = ""; DrawSelection(); return; }
        selectionTitle.Text = layer.Name;
        badgeControls.Visibility = layer.Kind == "number" ? Visibility.Visible : Visibility.Collapsed;
        fields["Badge"].Text = layer.Text;
        textAlign.Visibility = layer.Kind == "text" ? Visibility.Visible : Visibility.Collapsed;
        strokeControls.Visibility = layer.Kind is "arrow" or "double arrow" or "line" or "rectangle" or "ellipse" or "triangle" ? Visibility.Visible : Visibility.Collapsed;
        filled.Visibility = layer.Kind is "rectangle" or "ellipse" or "triangle" ? Visibility.Visible : Visibility.Collapsed;
        imageControls.Visibility = layer.Kind == "image" ? Visibility.Visible : Visibility.Collapsed;
        inkSection.Header = layer.Kind == "image" ? "Opacity" : "Color & opacity";
        colorPicker.SetOpacityOnly(layer.Kind == "image");
        fields["Name"].Text = layer.Name; fields["Color"].Text = layer.Color;
        fields["Attribution"].Text = layer.Attribution;
        lineStyle.SelectedItem=layer.LineStyle; filled.IsChecked=layer.Filled; fields["StrokeWidth"].Text=layer.StrokeWidth.ToString(CultureInfo.InvariantCulture);
        fontFamily.SelectedItem=layer.FontFamily;fontWeight.SelectedItem=layer.FontWeight;textAlign.SelectedItem=layer.TextAlign;italic.IsChecked=layer.Italic;
        foreach (var pair in new[] { ("X", layer.X), ("Y", layer.Y), ("Width", layer.Width), ("Height", layer.Height), ("FontSize", layer.FontSize), ("Rotation", layer.Rotation) })
            fields[pair.Item1].Text = pair.Item2.ToString("0.###", CultureInfo.InvariantCulture);
        colorPicker.SetColor(layer.Color,layer.Opacity);
        DrawSelection();
    }
    private void Refresh(string? selectedId = null)
    {
        selectedId ??= Selected?.Id;
        layers.ItemsSource = Current.Reverse().ToArray(); layers.SelectedItem = Current.FirstOrDefault(l => l.Id == selectedId) ?? Current.LastOrDefault();
        Populate();
    }
    private void Commit(PresentationDocument next, string? selectedId = null)
    {
        try
        {
            Presentation.Save(root, next); document = next; ShowLayers(Current); Refresh(selectedId);
            status.Text = $"Saved • {Current.Length} layers • revision {document.Cursor + 1}/{document.States.Length}";
        }
        catch { status.Text = "Layer change could not be saved. Check valid dimensions, text/color, layer limit, image files and project lock."; }
    }
    private void Change(PresentationLayer[] next, string? selectedId = null)
    {
        if (next.Length > 32) { status.Text = "This draft supports up to 32 layers."; return; }
        Commit(Presentation.Apply(document, next), selectedId);
    }
    private void Replace(PresentationLayer layer)
    {
        var previous=Current.FirstOrDefault(l=>l.Id==layer.Id);
        if(previous==layer) return;
        if(previous?.Locked == true && layer != (previous with { Locked=false })) { status.Text="Layer is locked. Unlock the layer before editing."; return; }
        Change(Current.Select(l => l.Id == layer.Id ? layer : l).ToArray(), layer.Id);
    }
    internal void PlaceText(Point point)
    {
        if (Current.Length >= 32) { status.Text = "Maximum 32 layers."; return; }
        var fontSize = Math.Clamp(background.PixelWidth / 28.0, 12, 160);
        point.X = Math.Min(point.X, Math.Max(0, background.PixelWidth - 4 * fontSize));
        point.Y = Math.Min(point.Y, Math.Max(0, background.PixelHeight - 1.5 * fontSize));
        var layer = new PresentationLayer(Guid.NewGuid().ToString("D"), "Text", "text", point.X, point.Y,
            Math.Clamp(background.PixelWidth - point.X, 1, 32768), Math.Clamp(background.PixelHeight - point.Y, 1, 32768),
            FontSize: fontSize, FontFamily: "Sarabun");
        tool.SelectedIndex = 0;
        BeginTextEdit(layer, true);
    }

    internal void BeginTextEdit(PresentationLayer layer, bool isNew)
    {
        var face = PresentationRenderer.LayerTypeface(layer);
        previewBeforeEditing = preview.Source;
        if (!isNew) ShowLayers(Current.Where(item => item.Id != layer.Id));
        editingText = layer;
        addingText = isNew;
        textEditor = new TextBox
        {
            Name = "CanvasText", Text = layer.Text, AcceptsReturn = true, MaxLength = 2000,
            TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = face.FontFamily, FontWeight = face.Weight, FontStyle = face.Style,
            Opacity = layer.Opacity,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(layer.Color)),
            Background = new SolidColorBrush(Color.FromArgb(32, 50, 190, 177)),
            TextAlignment = PresentationRenderer.LayerTextAlignment(layer)
        };
        var textMenu = EditorMenu();
        foreach (var command in new[] { ApplicationCommands.Undo, ApplicationCommands.Cut, ApplicationCommands.Copy,
                                        ApplicationCommands.Paste, ApplicationCommands.SelectAll })
            textMenu.Items.Add(new MenuItem { Header = command.Text, Command = command, CommandTarget = textEditor });
        textEditor.ContextMenu = textMenu;
        textOverlay.Children.Add(textEditor);
        textEditor.LostKeyboardFocus += (_, _) => { if (!textMenu.IsOpen) FinishTextEdit(true); };
        textEditor.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape || e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                e.Handled = true;
                FinishTextEdit(e.Key == Key.Enter);
                preview.Focus();
            }
        };
        PositionTextEditor();
        DrawSelection();
        textEditor.Focus();
        textEditor.CaretIndex = textEditor.Text.Length;
    }

    private void PositionTextEditor()
    {
        if (textEditor == null || editingText is not { } layer) return;
        var bounds = ImageBounds();
        var scale = bounds.Width / background.PixelWidth;
        Canvas.SetLeft(textEditor, bounds.X + layer.X * scale);
        Canvas.SetTop(textEditor, bounds.Y + layer.Y * scale);
        textEditor.Width = Math.Max(1, layer.Width * scale);
        textEditor.MaxHeight = Math.Max(24, layer.Height * scale);
        textEditor.FontSize = Math.Max(1, layer.FontSize * scale);
        textEditor.RenderTransform = new RotateTransform(layer.Rotation, layer.Width * scale / 2, layer.Height * scale / 2);
    }

    internal void FinishTextEdit(bool save)
    {
        if (textEditor is not { } editor || editingText is not { } layer) return;
        var isNew = addingText;
        textEditor = null;
        editingText = null;
        textOverlay.Children.Remove(editor);
        preview.Source = previewBeforeEditing;
        previewBeforeEditing = null;
        if (save && editor.Text != layer.Text && (!isNew || !string.IsNullOrWhiteSpace(editor.Text)))
        {
            var updated = layer with { Text = editor.Text };
            if (isNew) Change(Current.Append(updated).ToArray(), updated.Id);
            else Replace(updated);
        }
        DrawSelection();
    }
    private void AddImage()
    {
        if (Current.Length >= 32) { status.Text = "This draft supports up to 32 layers."; return; }
        var dialog = new OpenFileDialog { Filter = "Your images|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            PresentationRenderer.Decode(dialog.FileName);
            var asset = Presentation.ImportImage(root, dialog.FileName);
            double scale = Math.Min(1, Math.Min(background.PixelWidth / 2.0 / asset.Width, background.PixelHeight / 2.0 / asset.Height));
            var layer = new PresentationLayer(Guid.NewGuid().ToString("D"), "Image overlay", "image", 10, 10, Math.Max(1, asset.Width * scale), Math.Max(1, asset.Height * scale), Asset: asset);
            Change(Current.Append(layer).ToArray(), layer.Id);
        }
        catch { status.Text = "Image import failed. Use a valid PNG/JPEG and writable project folder."; }
    }
    private void Duplicate()
    {
        if (Selected is not { } layer) return;
        var copy = layer with { Id = Guid.NewGuid().ToString("D"), Name = (layer.Name + " copy")[..Math.Min(100, layer.Name.Length + 5)], X = Math.Min(32768,layer.X + 10), Y = Math.Min(32768,layer.Y + 10), Locked=false };
        Change(Current.Append(copy).ToArray(), copy.Id);
    }
    private void CopyObject()
    {
        if(Selected is not { } layer) { status.Text="Select an object first.";return; }
        try { Clipboard.SetData(PresentationClipboard.Format,PresentationClipboard.Encode(root,layer));pasteCount=0;status.Text="Object copied. Ctrl+V pastes an editable copy, including image assets."; }
        catch { status.Text="Copy failed. Clipboard may be busy, or image exceeds 16 MiB."; }
    }
    private void PasteObject()
    {
        if(Current.Length>=32) { status.Text="Maximum 32 layers.";return; }
        try
        {
            var copy=PresentationClipboard.Read(root);int offset=10*(++pasteCount);
            copy=copy with { X=Math.Clamp(copy.X+offset,-32768,32768),Y=Math.Clamp(copy.Y+offset,-32768,32768) };
            Change(Current.Append(copy).ToArray(),copy.Id);
        }
        catch { status.Text="Cannot paste. Copy a Studio object or image; supported clipboard images are limited to 16 MiB."; }
    }
    private void Remove() { if (Selected is { Locked:false } layer) Change(Current.Where(l => l.Id != layer.Id).ToArray()); else status.Text="Select an unlocked layer to remove."; }
    private void ToggleLayerState(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not CheckBox { DataContext: PresentationLayer target } toggle) return;
        if (toggle.IsChecked is not bool value || !Current.Contains(target)) return;
        var updated = toggle.Name switch
        {
            "Lock" => target with { Locked = value },
            "Eye" => target with { Visible = value },
            _ => target
        };
        if (updated == target) return;
        e.Handled = true;
        var restoreFocus = toggle.IsKeyboardFocused;
        Change(Current.Select(layer => layer.Id == target.Id ? updated : layer).ToArray(), Selected?.Id);
        // Keyboard users can toggle the same row again after the list is refreshed.
        layers.UpdateLayout();
        if (layers.ItemContainerGenerator.ContainerFromItem(Current.First(l => l.Id == target.Id)) is ListBoxItem row)
        {
            var presenter = VisualTreeHelper.GetChild(row, 0) as Border;
            if (presenter?.Child is ContentPresenter content && layers.ItemTemplate.FindName(toggle.Name, content) is CheckBox refreshed)
            {
                refreshed.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
                if (restoreFocus) refreshed.Focus();
            }
        }
    }

    private void Reorder(int offset)
    {
        if (Selected is not { Locked:false } layer) return;
        var next = Current.ToArray(); int index = Array.FindIndex(next, l => l.Id == layer.Id), destination = index + offset;
        if (destination < 0 || destination >= next.Length) return;
        (next[index], next[destination]) = (next[destination], next[index]); Change(next, layer.Id);
    }
    private void ShowLayers(IEnumerable<PresentationLayer> items)
    {
        BitmapSource Asset(string path)
        {
            if (!assets.TryGetValue(path, out var bitmap))
                assets[path] = bitmap = PresentationRenderer.Decode(ProjectStore.Resolve(root, path));
            return bitmap;
        }
        preview.Source = new DrawingImage(PresentationRenderer.Draw(items, background, Asset));
    }

    private void WireProperties()
    {
        foreach (var (key, box) in fields)
        {
            if (key == "Color") continue;
            box.TextChanged += (_, _) => EditProperty(layer =>
            {
                if (key == "Badge") return layer with { Text = box.Text };
                if (key == "Name") return string.IsNullOrWhiteSpace(box.Text) || box.Text.Length > 100 ? layer : layer with { Name = box.Text };
                if (key == "Attribution") return box.Text.Length <= 500 ? layer with { Attribution = box.Text } : layer;
                if (!double.TryParse(box.Text, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n)) return layer;
                return key switch
                {
                    "X" when n is >= -32768 and <= 32768 => layer with { X = n },
                    "Y" when n is >= -32768 and <= 32768 => layer with { Y = n },
                    "Width" when n is >= 1 and <= 32768 => layer with { Width = n },
                    "Height" when n is >= 1 and <= 32768 => layer with { Height = n },
                    "FontSize" when n is >= 1 and <= 512 => layer with { FontSize = n },
                    "Rotation" when n is >= -360 and <= 360 => layer with { Rotation = n },
                    "StrokeWidth" when n is >= .5 and <= 100 => layer with { StrokeWidth = n },
                    _ => layer
                };
            });
        }
        colorPicker.Changed += () => EditProperty(l => l with { Color = colorPicker.HexInput.Text, Opacity = colorPicker.OpacityValue });
        fontFamily.SelectionChanged += (_, _) => EditProperty(l => l with { FontFamily = (string)fontFamily.SelectedItem });
        fontWeight.SelectionChanged += (_, _) => EditProperty(l => l with { FontWeight = (string)fontWeight.SelectedItem });
        textAlign.SelectionChanged += (_, _) => EditProperty(l => l with { TextAlign = (string)textAlign.SelectedItem });
        void Toggle(CheckBox box, Func<PresentationLayer, PresentationLayer> edit)
        {
            box.Checked += (_, _) => EditProperty(edit);
            box.Unchecked += (_, _) => EditProperty(edit);
        }
        Toggle(italic, l => l with { Italic = italic.IsChecked == true });
        Toggle(filled, l => l with { Filled = filled.IsChecked == true });
        lineStyle.SelectionChanged += (_, _) => EditProperty(l => l with { LineStyle = (string)lineStyle.SelectedItem });
        properties.AddHandler(Mouse.LostMouseCaptureEvent, new MouseEventHandler((_, _) => SaveProperty()), true);
        Unloaded += (_, _) => SaveProperty();
    }

    private void EditProperty(Func<PresentationLayer, PresentationLayer> edit)
    {
        if (syncing || (pending ?? Selected) is not { } old) return;
        var layer = edit(old);
        if (layer == old) return;
        if (old.Locked && layer != (old with { Locked = false })) { Populate(); status.Text = "Unlock this layer to edit it."; return; }
        pending = layer;
        ShowLayers(Current.Select(item => item.Id == layer.Id ? layer : item));
        DrawSelection(layer);
        if (!properties.IsMouseCaptureWithin) SaveProperty();
    }

    private void SaveProperty()
    {
        if (pending is not { } layer) return;
        pending = null;
        try
        {
            var next = Presentation.Apply(document, Current.Select(item => item.Id == layer.Id ? layer : item).ToArray());
            Presentation.Save(root, next);
            document = next;
            syncing = true;
            try
            {
                layers.ItemsSource = Current.Reverse().ToArray();
                layers.SelectedItem = layer;
            }
            finally { syncing = false; }
            selectionTitle.Text = layer.Name;
            status.Text = $"Saved · {layer.Name}";
        }
        catch
        {
            ShowLayers(Current); Populate();
            status.Text = "Could not save the layer. Check project access.";
        }
    }
    private Rect ImageBounds()
    {
        double scale = Math.Min(preview.ActualWidth / background.PixelWidth, preview.ActualHeight / background.PixelHeight);
        return new Rect((preview.ActualWidth - background.PixelWidth * scale) / 2, (preview.ActualHeight - background.PixelHeight * scale) / 2, background.PixelWidth * scale, background.PixelHeight * scale);
    }
    private Point ToPixel(Point point)
    {
        var bounds=ImageBounds(); double scale=bounds.Width/background.PixelWidth;
        return scale <= 0 ? new Point() : new Point(Math.Clamp((point.X-bounds.X)/scale,0,background.PixelWidth),Math.Clamp((point.Y-bounds.Y)/scale,0,background.PixelHeight));
    }
    private void FitView() => viewport.Fit();
    internal void AddShape(Point start, Point end)
    {
        var shape = DraftShape(start, end);
        Change(Current.Append(shape).ToArray(), shape.Id);
    }

    private PresentationLayer DraftShape(Point start, Point end)
    {
        var kind=((string)tool.SelectedItem).ToLowerInvariant();
        string color=fields["Color"].Text;
        if(color.Length != 7 || color[0] != '#' || !color[1..].All(Uri.IsHexDigit)) color="#28BFB2";
        double stroke=double.TryParse(fields["StrokeWidth"].Text,CultureInfo.InvariantCulture,out var weight) && weight is >= .5 and <= 100 ? weight : 3;
        var layer=new PresentationLayer(Guid.NewGuid().ToString("D"),kind,kind,Math.Min(start.X,end.X),Math.Min(start.Y,end.Y),Math.Max(1,Math.Abs(end.X-start.X)),Math.Max(1,Math.Abs(end.Y-start.Y)),Color:color,StrokeWidth:stroke,LineStyle:lineStyle.SelectedItem as string ?? "Solid",Filled:filled.IsChecked==true);
        if(kind is "arrow" or "double arrow" or "line")
        {
            double length=Math.Max(1,(end-start).Length),height=kind=="line" ? Math.Max(4,stroke) : Math.Max(20,stroke*5);
            layer=layer with { X=(start.X+end.X-length)/2,Y=(start.Y+end.Y-height)/2,Width=length,Height=height,Rotation=Math.Atan2(end.Y-start.Y,end.X-start.X)*180/Math.PI };
        }
        return layer;
    }
    internal void AddNumber(Point point)
    {
        int number=Current.Where(l=>l.Kind=="number").Select(l=>int.TryParse(l.Text,out var n) && n is > 0 and < 99999 ? n : 0).DefaultIfEmpty().Max()+1;
        double size=Math.Clamp(background.PixelWidth*.025,28,96);
        var layer=new PresentationLayer(Guid.NewGuid().ToString("D"),"Step "+number,"number",point.X-size/2,point.Y-size/2,size,size,Text:number.ToString(),FontSize:size*.5,Color:"#0C8F88",FontFamily:"Sarabun",FontWeight:"Bold");
        Change(Current.Append(layer).ToArray(),layer.Id);
    }
    private void DrawSelection(PresentationLayer? layer = null)
    {
        layer ??= Selected; var bounds=ImageBounds();
        if(editingText != null || layer==null || !layer.Visible || bounds.Width<=0) { outline.Visibility=Visibility.Collapsed; return; }
        double scale=bounds.Width/background.PixelWidth,radians=layer.Rotation*Math.PI/180;
        var origin=preview.TranslatePoint(new Point(bounds.X,bounds.Y),overlay);
        var points=new PointCollection();
        var box = PresentationRenderer.SelectionBounds(layer);
        foreach(var corner in new[] { box.TopLeft, box.TopRight, box.BottomRight, box.BottomLeft })
        {
            double dx=corner.X-layer.Width/2,dy=corner.Y-layer.Height/2;
            points.Add(new Point(origin.X+(layer.X+layer.Width/2+dx*Math.Cos(radians)-dy*Math.Sin(radians))*scale,origin.Y+(layer.Y+layer.Height/2+dx*Math.Sin(radians)+dy*Math.Cos(radians))*scale));
        }
        outline.Points=points; outline.Stroke=layer.Locked ? Brushes.Orange : Brushes.Turquoise; outline.Visibility=Visibility.Visible;
    }
    private static bool HitLayer(PresentationLayer layer, Point point)
    {
        if (layer.Kind != "text") return PresentationTools.Contains(layer, point.X, point.Y);
        var rotation = new RotateTransform(-layer.Rotation, layer.Width / 2, layer.Height / 2);
        var local = rotation.Transform(new Point(point.X - layer.X, point.Y - layer.Y));
        var bounds = PresentationRenderer.SelectionBounds(layer);
        bounds.Inflate(3, 3);
        return bounds.Contains(local);
    }
    private void ScaleSelection(double factor)
    {
        if(Selected is not { Locked:false } layer) return;
        double width=Math.Clamp(layer.Width*factor,1,32768),height=Math.Clamp(layer.Height*factor,1,32768);
        Replace(layer with { X=layer.X+(layer.Width-width)/2,Y=layer.Y+(layer.Height-height)/2,Width=width,Height=height,
            StrokeWidth=layer.Kind is "image" or "text" ? layer.StrokeWidth : Math.Clamp(layer.StrokeWidth*factor,.5,100),
            FontSize=layer.Kind is "number" or "text" ? Math.Clamp(layer.FontSize*factor,1,512) : layer.FontSize });
    }
    private void BoardKey(object sender, KeyEventArgs e)
    {
        if (pending != null) SaveProperty();
        if(e.OriginalSource is TextBoxBase or PasswordBox or ComboBox or ComboBoxItem || properties.IsKeyboardFocusWithin && Keyboard.FocusedElement is Slider) return;
        bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if(e.Key==Key.Escape) { dragStart=null;dragLayer=null;preview.ReleaseMouseCapture();tool.SelectedIndex=0;DrawSelection(); }
        else if(ctrl && e.Key==Key.Z) Commit(Presentation.Undo(document));
        else if(ctrl && e.Key==Key.Y) Commit(Presentation.Redo(document));
        else if(ctrl && e.Key==Key.D) Duplicate();
        else if(ctrl && e.Key==Key.C) CopyObject();
        else if(ctrl && e.Key==Key.V) PasteObject();
        else if(e.Key==Key.Delete) Remove();
        else if(e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            if(Selected is { } layer)
            {
                int step=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
                Replace(PresentationTools.Move(layer,e.Key==Key.Left ? -step : e.Key==Key.Right ? step : 0,e.Key==Key.Up ? -step : e.Key==Key.Down ? step : 0));
            }
        }
        else if (e.Key == Key.F2 && Selected is { Kind: "text", Locked: false, Visible: true } layer) BeginTextEdit(layer, false);
        else if(!ctrl && e.Key is Key.V or Key.T or Key.A or Key.R or Key.N) tool.SelectedItem=e.Key switch { Key.T=>"Text",Key.A=>"Arrow",Key.R=>"Rectangle",Key.N=>"Number",_=>"Select" };
        else return;
        e.Handled=true;
    }
    private void Export()
    {
        var dialog = ImageExports.Dialog(root,"Studio-board");
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { var size=OutputSizes.Load(root);ImageExports.Save(OutputImageRenderer.Render(PresentationRenderer.Render(root,document,background),size),dialog.FileName,size.JpegQuality);status.Text = "Board exported: " + dialog.FileName; }
        catch { status.Text = "Export failed. Choose a new filename and verify project files."; }
    }
}
