using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Slate.Core;

namespace Slate.App;

public partial class MainWindow : Window
{
    private readonly Settings settings = Settings.Load();
    private BoardDocument board = BoardDocument.Create();
    private readonly BoardHistory history = new();
    private int pageIndex;
    private string? filePath;
    private bool dirty, ready, syncing;
    private readonly DispatcherTimer autosave = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer playbackTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch playbackClock = new();
    private double replaySeconds, replayDuration, replaySpeed = 1;
    private double[] replayStarts = [];
    private List<BoardItem> replayItems = [];
    private bool updatingReplaySlider;
    private BoardTool? heldTool;
    private BoardPage CurrentPage => board.Pages[pageIndex];
    private static readonly string[] Palette = ["#243247", "#FFFFFF", "#386F64", "#3276CC", "#8B5DC4", "#DE5F64", "#E99A38", "#F2D657"];

    public MainWindow(string? initialFile)
    {
        InitializeComponent();
        Icon = LoadIcon();
        ApplyTheme(); BuildPalette(); InitializeFillControls();
        Surface.EditStarted += () => { history.Push(board); };
        Surface.Edited += MarkEdited;
        Surface.SelectionChanged += UpdateSelectionStatus;
        Surface.TextRequested += AddText;
        Surface.ViewChanged += MarkViewChanged;
        Surface.MouseDoubleClickCompat(EditTextUnderMouse);
        autosave.Tick += (_, _) => SaveCurrent(false);
        playbackTimer.Tick += (_, _) => AdvanceReplay();
        PreviewKeyUp += Window_KeyUp;
        Deactivated += (_, _) => { EndOpacityEdit(); RestoreHeldTool(); Surface.FinishGesture(); if (dirty) SaveCurrent(false); };
        Loaded += (_, _) =>
        {
            ready = true;
            Surface.Cursor = Cursors.Cross;
            var recovery = Path.Combine(Settings.DataDirectory, "Recovery.slate");
            if (initialFile is null && File.Exists(recovery) && LoadBoard(recovery))
            {
                filePath = NewBoardPath(); board.Name += " (recovered)"; BoardName.Text = board.Name; dirty = true;
                if (SaveCurrent(true)) StatusText.Text = "Recovered your board from the last local safety save.";
                UpdateZoomLabel(); Surface.Focus(); return;
            }
            var path = initialFile ?? settings.LastFile;
            if (path is not null && File.Exists(path))
            {
                if (!LoadBoard(path)) StartBoard();
            }
            else StartBoard();
            UpdateZoomLabel(); Surface.Focus();
        };
    }

    private static ImageSource? LoadIcon()
    {
        try { return BitmapFrame.Create(new Uri("pack://application:,,,/Slate;component/Assets/Slate.ico")); }
        catch { return null; }
    }

    private void StartBoard()
    {
        ExitReplay(); board = BoardDocument.Create(); history.Clear(); pageIndex = 0;
        filePath = NewBoardPath(); dirty = true; RefreshBoard(); SaveCurrent(true);
    }

    private string NewBoardPath()
    {
        var directory = string.IsNullOrWhiteSpace(settings.BoardDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Slate Boards") : settings.BoardDirectory;
        var name = "Board " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
        var path = Path.Combine(directory, name + ".slate");
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(directory, $"{name} ({i}).slate");
        return path;
    }

    private bool LoadBoard(string path)
    {
        try
        {
            var loaded = BoardStore.Load(path);
            // Decode assets before replacing the live document, so a bad image cannot strand it.
            foreach (var page in loaded.Pages) _ = BoardRenderer.Rasterize(page, .1);
            var backup = loaded.SourceVersion < 3 ? BoardStore.BackupLegacyFile(path, loaded.SourceVersion) : null;
            ExitReplay(); board = loaded; history.Clear(); pageIndex = 0; filePath = Path.GetFullPath(path); dirty = false;
            settings.Remember(filePath); RefreshBoard(); SetSavedLabel();
            if (backup is not null) { MarkEdited(); StatusText.Text = "Board upgraded with its appearance preserved. Original backed up to " + backup; }
            return true;
        }
        catch (Exception e) { Error("Couldn’t open this board", e); return false; }
    }

    private void RefreshBoard()
    {
        syncing = true;
        BoardName.Text = board.Name;
        pageIndex = Math.Clamp(pageIndex, 0, board.Pages.Count - 1);
        Surface.SetPage(CurrentPage);
        PageSizeBox.SelectedIndex = Math.Abs(CurrentPage.Width - 1056) < 1 ? 2 : Math.Abs(CurrentPage.Width - 816) < 1 ? 3 : CurrentPage.Width > CurrentPage.Height ? 0 : 1;
        PatternBox.SelectedIndex = (int)CurrentPage.Pattern;
        PaperBox.SelectedIndex = CurrentPage.Background == "#FFF9EA" ? 1 : CurrentPage.Background == "#202B3B" ? 2 : 0;
        syncing = false;
        RefreshPages(); UpdateHistory(); UpdateTitle(); UpdateHint(); RebuildRecentMenu(); UpdateZoomLabel();
    }

    private void RefreshPages()
    {
        syncing = true;
        PagesList.ItemsSource = board.Pages.Select((page, index) => new PagePreview($"{index + 1:00}   {page.Name}", BoardRenderer.Rasterize(page, .14))).ToList();
        PagesList.SelectedIndex = pageIndex;
        syncing = false;
        PageStatus.Text = $"∞  Canvas {pageIndex + 1} of {board.Pages.Count}  ·  {CurrentPage.Items.Count} objects";
    }

    private void MarkEdited()
    {
        dirty = true; autosave.Stop(); autosave.Start();
        SaveLabel.Text = "●  Saving automatically…"; SaveLabel.Foreground = (Brush)FindResource("MutedBrush");
        UpdateHistory(); UpdateHint(); UpdateTitle();
        if (opacityEditing) opacityChanged = true; else RefreshPages();
        UpdateNavigation(); Surface.InvalidateVisual();
    }

    private void MarkViewChanged()
    {
        UpdateZoomLabel();
        if (!ready || syncing || Surface.Playback) return;
        dirty = true; autosave.Stop(); autosave.Start();
        SaveLabel.Text = "●  Saving automatically…";
        SaveLabel.Foreground = (Brush)FindResource("MutedBrush");
    }

    private bool SaveCurrent(bool showError)
    {
        autosave.Stop();
        if (!ready || !dirty) return true;
        try
        {
            filePath ??= NewBoardPath();
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            BoardStore.Save(filePath, board); dirty = false;
            settings.Remember(filePath); SetSavedLabel(); UpdateTitle(); RebuildRecentMenu();
            ClearRecovery();
            return true;
        }
        catch (Exception e)
        {
            SaveLabel.Text = "●  Save failed — File → Save a copy to choose another location";
            SaveLabel.Foreground = BoardRenderer.Brush("#DE5F64"); SaveLabel.ToolTip = e.Message;
            // Keep a second local recovery file when a removable or protected target is unavailable.
            try
            {
                Directory.CreateDirectory(Settings.DataDirectory);
                BoardStore.Save(Path.Combine(Settings.DataDirectory, "Recovery.slate"), board);
            }
            catch { }
            if (showError)
            {
                Error("Automatic save couldn’t finish. Use File → Save a copy to choose a writable folder. Keep Slate open until your board is saved.", e);
            }
            return false;
        }
    }

    private void SetSavedLabel()
    {
        SaveLabel.Text = "✓  Saved locally  ·  " + DateTime.Now.ToString("HH:mm");
        SaveLabel.Foreground = (Brush)FindResource("MutedBrush"); SaveLabel.ToolTip = filePath;
    }
    private void ClearRecovery()
    {
        var recovery = Path.Combine(Settings.DataDirectory, "Recovery.slate");
        if (!string.Equals(filePath, recovery, StringComparison.OrdinalIgnoreCase))
            try { File.Delete(recovery); } catch { }
    }

    private bool Flush()
    {
        EndOpacityEdit(); Surface.FinishGesture(); CommitName(); return SaveCurrent(true);
    }
    private void UpdateTitle() => Title = $"{board.Name} — Slate";
    private void UpdateHistory() { UndoButton.IsEnabled = UndoMenu.IsEnabled = history.CanUndo && !Surface.Playback; RedoButton.IsEnabled = RedoMenu.IsEnabled = history.CanRedo && !Surface.Playback; }
    private void UpdateHint() => HintPanel.Visibility = CurrentPage.Items.Count == 0 && !Surface.Playback ? Visibility.Visible : Visibility.Collapsed;
    private void UpdateSelectionStatus()
    {
        StatusText.Text = Surface.Selected.Count > 0
            ? $"{Surface.Selected.Count} selected  ·  Drag to move  ·  Corner handle to resize  ·  Delete to remove"
            : Surface.Tool switch
            {
                BoardTool.Pen => "Pen  ·  Draw with mouse or stylus  ·  Ctrl+wheel to zoom",
                BoardTool.Highlighter => "Highlighter  ·  Translucent ink for emphasis",
                BoardTool.Eraser => "Object eraser  ·  Touch a stroke, shape or image to remove it",
                BoardTool.Select => "Select  ·  Click an object or drag a box  ·  Ctrl+click to add to selection",
                BoardTool.Hand => "Pan  ·  Drag in any direction  ·  Ctrl+wheel to zoom",
                BoardTool.Text => "Text  ·  Click the page to add a label  ·  Double-click with Select to edit",
                _ => "Drag to draw  ·  Hold Shift for a square, circle or snapped line"
            };
    }

    private void BuildPalette()
    {
        foreach (var color in Palette)
        {
            var button = new Button { Width = 23, Height = 23, Margin = new Thickness(0, 0, 5, 0), Padding = new Thickness(3), Background = BoardRenderer.Brush(color), Tag = color,
                ToolTip = color == "#FFFFFF" ? "White ink (for dark paper)" : color, BorderThickness = new Thickness(color == Surface.InkColor ? 3 : 1), BorderBrush = BoardRenderer.Brush("#9AAABD"),
                Content = new System.Windows.Shapes.Ellipse { Width = 13, Height = 13, Fill = BoardRenderer.Brush(color) } };
            button.Background = Brushes.Transparent;
            System.Windows.Automation.AutomationProperties.SetName(button, "Ink colour " + color);
            button.Click += (_, _) => SetInkColor(color);
            ColorsPanel.Children.Add(button);
        }
    }

    private void SetInkColor(string color, bool applyToSelection = true)
    {
        Surface.InkColor = color;
        foreach (var button in ColorsPanel.Children.OfType<Button>()) button.BorderThickness = new Thickness((string)button.Tag == color ? 3 : 1);
        CustomColorButton.ToolTip = "Custom ink: " + color;
        if (applyToSelection) { EndOpacityEdit(); Surface.ApplyShapeOutline(color); }
    }

    private void ApplyTheme()
    {
        var dark = settings.Dark;
        var colors = new Dictionary<string, string>
        {
            ["ShellBrush"] = dark ? "#171E29" : "#F7F8FA", ["PanelBrush"] = dark ? "#202A38" : "#FFFFFF",
            ["CanvasBrush"] = dark ? "#121A25" : "#E9EDF2", ["TextBrush"] = dark ? "#EDF1F7" : "#243247",
            ["MutedBrush"] = dark ? "#A3B1C3" : "#68778B", ["BorderBrush"] = dark ? "#364253" : "#DEE4EC",
            ["HoverBrush"] = dark ? "#2D3A4C" : "#EDF2F7", ["AccentBrush"] = dark ? "#72C6B2" : "#386F64",
            ["AccentSoftBrush"] = dark ? "#263F3F" : "#E5F1ED"
        };
        foreach (var (key, color) in colors) Application.Current.Resources[key] = BoardRenderer.Brush(color);
        ThemeButton.Content = dark ? "☀  Light" : "☾  Dark";
    }

    private void New_Click(object sender, RoutedEventArgs e) { if (Flush()) StartBoard(); }
    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!Flush()) return;
        var dialog = new OpenFileDialog { Filter = "Slate boards (*.slate)|*.slate", Title = "Open a Slate board", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) LoadBoard(dialog.FileName);
    }
    private void RebuildRecentMenu()
    {
        RecentMenu.Items.Clear();
        foreach (var path in settings.RecentFiles.Where(File.Exists))
        {
            var item = new MenuItem { Header = Path.GetFileNameWithoutExtension(path).Replace("_", "__"), ToolTip = path };
            item.Click += (_, _) => { if (Flush()) LoadBoard(path); };
            RecentMenu.Items.Add(item);
        }
        RecentMenu.IsEnabled = RecentMenu.Items.Count > 0;
    }
    private void Save_Click(object sender, RoutedEventArgs e) => Flush();
    private void SaveCopy_Click(object sender, RoutedEventArgs e)
    {
        Surface.FinishGesture(); CommitName();
        var dialog = new SaveFileDialog { Filter = "Slate board (*.slate)|*.slate", DefaultExt = ".slate", FileName = SafeName(board.Name), Title = "Save a copy — continue editing the copy", AddExtension = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            // Save the original first when possible; the copy remains available after a failed original save.
            if (dirty) SaveCurrent(false);
            BoardStore.Save(dialog.FileName, board); filePath = dialog.FileName; dirty = false;
            settings.Remember(filePath); SetSavedLabel(); UpdateTitle(); RebuildRecentMenu();
            ClearRecovery();
        }
        catch (Exception error) { Error("Couldn’t save this copy", error); }
    }
    private static string SafeName(string name) => string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
    private void ShowFolder_Click(object sender, RoutedEventArgs e)
    {
        if (filePath is null || !Flush()) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true }); }
        catch (Exception error) { Error("Couldn’t open Explorer", error); }
    }
    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose where Slate saves new boards", InitialDirectory = Directory.Exists(settings.BoardDirectory) ? settings.BoardDirectory : "" };
        if (dialog.ShowDialog(this) == true) { settings.BoardDirectory = dialog.FolderName; settings.Save(); StatusText.Text = "New boards will save to " + dialog.FolderName; }
    }
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();
    private void BoardName_LostFocus(object sender, RoutedEventArgs e) { if (ready) CommitName(); }
    private void CommitName()
    {
        var name = string.IsNullOrWhiteSpace(BoardName.Text) ? "Untitled board" : BoardName.Text.Trim();
        if (name != board.Name) { history.Push(board); board.Name = name; MarkEdited(); }
        BoardName.Text = name;
    }
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ready) return;
        ExitReplay(); if (!Flush()) { e.Cancel = true; return; }
        settings.LastFile = filePath; settings.Save(); autosave.Stop(); playbackTimer.Stop();
    }

    private void Tool_Checked(object sender, RoutedEventArgs e)
    {
        if (!ready || sender is not RadioButton button || !Enum.TryParse<BoardTool>(button.Tag as string, out var tool)) return;
        Surface.FinishGesture(); Surface.Tool = tool;
        Surface.Cursor = tool == BoardTool.Hand ? Cursors.ScrollAll : tool == BoardTool.Select ? Cursors.Arrow : Cursors.Cross;
        if (tool == BoardTool.Highlighter && Surface.InkColor == Palette[0]) SetInkColor("#F2D657", false);
        if (tool == BoardTool.Pen && Surface.InkColor == "#F2D657") SetInkColor(CurrentPage.Background == "#202B3B" ? "#FFFFFF" : Palette[0], false);
        Surface.ClearSelection(); UpdateSelectionStatus(); Surface.Focus();
    }
    private void ChooseTool(BoardTool tool)
    {
        foreach (var radio in ToolsPanel.Children.OfType<RadioButton>()) if ((string)radio.Tag == tool.ToString()) radio.IsChecked = true;
    }
    private void Thickness_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ready && ThicknessBox.SelectedItem is ComboBoxItem item) Surface.Thickness = double.Parse((string)item.Content, CultureInfo.InvariantCulture);
    }
    private void CustomColor_Click(object sender, RoutedEventArgs e)
    {
        var color = NativeColorDialog.Show(this, Surface.InkColor);
        if (color is not null) SetInkColor(color);
    }
    private void Theme_Click(object sender, RoutedEventArgs e) { settings.Dark = !settings.Dark; settings.Save(); ApplyTheme(); }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (Surface.Playback) return; EndOpacityEdit(); Surface.FinishGesture(); if (!history.CanUndo) return;
        RestoreHistory(history.Undo(board));
    }
    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        if (Surface.Playback) return; EndOpacityEdit(); Surface.FinishGesture(); if (!history.CanRedo) return;
        RestoreHistory(history.Redo(board));
    }
    private void RestoreHistory(BoardDocument restored)
    {
        var views = board.Pages.ToDictionary(p => p.Id, p => p.View);
        foreach (var page in restored.Pages) if (views.TryGetValue(page.Id, out var view)) page.View = view;
        board = restored; RefreshBoard(); MarkEdited();
    }
    private void Delete_Click(object sender, RoutedEventArgs e) => Surface.DeleteSelected();
    private void Duplicate_Click(object sender, RoutedEventArgs e) => Surface.DuplicateSelected();
    private void SelectAll_Click(object sender, RoutedEventArgs e) { if (!Surface.Playback) { ChooseTool(BoardTool.Select); Surface.SelectAll(); } }
    private void BringFront_Click(object sender, RoutedEventArgs e) => ReorderSelected(true);
    private void SendBack_Click(object sender, RoutedEventArgs e) => ReorderSelected(false);
    private void ReorderSelected(bool front)
    {
        if (Surface.Playback || Surface.Selected.Count == 0) return;
        history.Push(board); var selected = CurrentPage.Items.Where(Surface.Selected.Contains).ToList();
        CurrentPage.Items.RemoveAll(Surface.Selected.Contains);
        if (front) CurrentPage.Items.AddRange(selected); else CurrentPage.Items.InsertRange(0, selected);
        MarkEdited();
    }
    private void ClearPage_Click(object sender, RoutedEventArgs e)
    {
        if (Surface.Playback || CurrentPage.Items.Count == 0) return;
        if (MessageBox.Show(this, "Clear every object on this canvas? You can undo this.", "Clear page", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Surface.FinishGesture(); history.Push(board); CurrentPage.Items.Clear(); Surface.ClearSelection(); MarkEdited();
    }

    private void Pages_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || syncing || PagesList.SelectedIndex < 0) return;
        var target = PagesList.SelectedIndex; Surface.FinishGesture(); ExitReplay(); pageIndex = target; RefreshBoard();
    }
    private void AddPage_Click(object sender, RoutedEventArgs e)
    {
        if (!CanAddPage()) return;
        Surface.FinishGesture(); ExitReplay(); history.Push(board);
        var page = new BoardPage { Name = $"Canvas {board.Pages.Count + 1}", Width = CurrentPage.Width, Height = CurrentPage.Height, Background = CurrentPage.Background, Pattern = CurrentPage.Pattern };
        board.Pages.Insert(pageIndex + 1, page); pageIndex++; RefreshBoard(); MarkEdited(); FitPage();
    }
    private void DuplicatePage_Click(object sender, RoutedEventArgs e)
    {
        if (!CanAddPage()) return;
        Surface.FinishGesture(); ExitReplay(); history.Push(board);
        var copy = JsonSerializer.Deserialize<BoardPage>(JsonSerializer.SerializeToUtf8Bytes(CurrentPage, BoardJson.Options), BoardJson.Options)!;
        copy.Id = Guid.NewGuid(); copy.Name += " copy";
        foreach (var item in copy.Items) item.Id = Guid.NewGuid();
        board.Pages.Insert(pageIndex + 1, copy); pageIndex++; RefreshBoard(); MarkEdited();
    }
    private bool CanAddPage()
    {
        if (board.Pages.Count < 500) return true;
        MessageBox.Show(this, "This board has reached 500 pages. Create a new board to keep going.", "Slate", MessageBoxButton.OK, MessageBoxImage.Information); return false;
    }
    private void DeletePage_Click(object sender, RoutedEventArgs e)
    {
        Surface.FinishGesture(); ExitReplay();
        if (CurrentPage.Items.Count > 0 && MessageBox.Show(this, "Delete this canvas? You can undo this.", "Delete page", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        history.Push(board);
        if (board.Pages.Count > 1) { board.Pages.RemoveAt(pageIndex); pageIndex = Math.Min(pageIndex, board.Pages.Count - 1); }
        else { board.Pages[0] = new BoardPage { Width = CurrentPage.Width, Height = CurrentPage.Height }; }
        RefreshBoard(); MarkEdited(); FitPage();
    }
    private void MovePageUp_Click(object sender, RoutedEventArgs e) => MovePage(-1);
    private void MovePageDown_Click(object sender, RoutedEventArgs e) => MovePage(1);
    private void MovePage(int direction)
    {
        var target = pageIndex + direction;
        if (target < 0 || target >= board.Pages.Count) return;
        Surface.FinishGesture(); ExitReplay(); history.Push(board);
        (board.Pages[pageIndex], board.Pages[target]) = (board.Pages[target], board.Pages[pageIndex]);
        pageIndex = target; RefreshBoard(); MarkEdited();
    }
    private void PageSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || syncing || PageSizeBox.SelectedIndex < 0 || Surface.Playback) return;
        var sizes = new (double W, double H)[] { (1122.52, 793.70), (793.70, 1122.52), (1056, 816), (816, 1056) };
        var size = sizes[PageSizeBox.SelectedIndex];
        if (CurrentPage.Width == size.W && CurrentPage.Height == size.H) return;
        history.Push(board);
        CurrentPage.Width = size.W; CurrentPage.Height = size.H; MarkEdited();
        StatusText.Text = "Export paper changed. The whole canvas will scale to fit when you export or print.";
    }
    private void Pattern_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || syncing || PatternBox.SelectedIndex < 0 || Surface.Playback) return;
        history.Push(board); CurrentPage.Pattern = (PagePattern)PatternBox.SelectedIndex; MarkEdited();
    }
    private void Paper_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || syncing || PaperBox.SelectedIndex < 0 || Surface.Playback) return;
        history.Push(board); CurrentPage.Background = new[] { "#FFFFFF", "#FFF9EA", "#202B3B" }[PaperBox.SelectedIndex];
        if (PaperBox.SelectedIndex == 2 && Surface.InkColor == Palette[0]) SetInkColor("#FFFFFF", false);
        else if (PaperBox.SelectedIndex != 2 && Surface.InkColor == "#FFFFFF") SetInkColor(Palette[0], false);
        MarkEdited();
    }

    private void FitPage()
    {
        if (!ready || Surface.ActualWidth < 1) return;
        Surface.FitDrawing(); UpdateZoomLabel();
    }
    private void SetZoom(double zoom)
    {
        Surface.SetZoom(zoom); UpdateZoomLabel();
    }
    private void UpdateZoomLabel()
    {
        ZoomButton.Content = Surface.Zoom < .01 ? $"{Surface.Zoom * 100:G3}%" : $"{Surface.Zoom:P0}";
        UpdateNavigation();
    }
    private void Fit_Click(object sender, RoutedEventArgs e) => FitPage();
    private void ActualSize_Click(object sender, RoutedEventArgs e) => SetZoom(1);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(Surface.Zoom * 1.2);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(Surface.Zoom / 1.2);
    private void Canvas_SizeChanged(object sender, SizeChangedEventArgs e) { if (ready) UpdateZoomLabel(); }
    private void Canvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) Surface.SetZoom(Surface.Zoom * (e.Delta > 0 ? 1.12 : 1 / 1.12), e.GetPosition(Surface));
        else if (Mouse.RightButton == MouseButtonState.Pressed || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) Surface.PanBy(e.Delta, 0);
        else Surface.PanBy(0, e.Delta);
        e.Handled = true;
    }

    private void AddText(Point point)
    {
        if (Surface.Playback) return;
        var text = Prompt("Add a text label", "Enter your text. Drag its corner in Select to resize the text box.", "", true);
        if (string.IsNullOrEmpty(text)) return;
        history.Push(board);
        var size = Surface.TextSize;
        var item = new BoardItem { Kind = ItemKind.Text, X = point.X, Y = point.Y, Text = text, Color = Surface.InkColor, FontSize = size,
            Width = Math.Clamp(text.Split('\n').Max(l => l.Length) * size * .56 + 12, 180, 600),
            Height = Math.Max(size * 1.5, (text.Count(c => c == '\n') + 1) * size * 1.5 + 8) };
        CurrentPage.Items.Add(item); ChooseTool(BoardTool.Select); Surface.ClearSelection(); Surface.Selected.Add(item); MarkEdited(); UpdateSelectionStatus();
    }
    private void EditTextUnderMouse(Point point)
    {
        if (Surface.Playback || Surface.Tool != BoardTool.Select) return;
        point = Surface.ToCanvas(point);
        var item = CurrentPage.Items.LastOrDefault(i => i.Kind == ItemKind.Text && BoardRenderer.Hit(i, point));
        if (item is null) return;
        Surface.FinishGesture();
        var text = Prompt("Edit text label", "Update your text.", item.Text, true);
        if (text is null || text == item.Text) return;
        history.Push(board); item.Text = text; item.Height = Math.Max(item.Height, (text.Count(c => c == '\n') + 1) * item.FontSize * 1.5 + 8); MarkEdited();
    }

    private void InsertImage_Click(object sender, RoutedEventArgs e)
    {
        if (Surface.Playback) return;
        var dialog = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff", Title = "Insert an image" };
        if (dialog.ShowDialog(this) == true) LoadImageFile(dialog.FileName);
    }
    private void LoadImageFile(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 40_000_000) throw new InvalidDataException("Choose an image smaller than 40 MB.");
            using var stream = File.OpenRead(path);
            AddImage(BoardRenderer.DecodeImage(stream));
        }
        catch (Exception error) { Error("Couldn’t insert this image", error); }
    }
    private void Paste_Click(object sender, RoutedEventArgs e)
    {
        if (Surface.Playback) return;
        try
        {
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } image) AddImage(image);
            else if (Clipboard.ContainsFileDropList())
            {
                var path = Clipboard.GetFileDropList().Cast<string>().FirstOrDefault(p => IsImage(p));
                if (path is not null) LoadImageFile(path); else StatusText.Text = "Copy an image, then paste it here.";
            }
            else StatusText.Text = "Copy an image or screenshot, then paste it here with Ctrl+V.";
        }
        catch (Exception error) { Error("Couldn’t read the clipboard. Try copying the image again.", error); }
    }
    private void AddImage(BitmapSource bitmap)
    {
        if (Surface.Playback) return;
        Surface.FinishGesture();
        if (bitmap.PixelWidth > 2400 || bitmap.PixelHeight > 2400)
        {
            var scale = Math.Min(2400d / bitmap.PixelWidth, 2400d / bitmap.PixelHeight);
            bitmap = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
        }
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = new MemoryStream(); png.Save(stream);
        var ratio = Math.Min(Math.Min(Surface.ActualWidth * .6 / Surface.Zoom / bitmap.PixelWidth, Surface.ActualHeight * .6 / Surface.Zoom / bitmap.PixelHeight), 1);
        var width = bitmap.PixelWidth * ratio; var height = bitmap.PixelHeight * ratio;
        var item = new BoardItem { Kind = ItemKind.Image, X = CurrentPage.View.CenterX - width / 2, Y = CurrentPage.View.CenterY - height / 2, Width = width, Height = height, ImageData = Convert.ToBase64String(stream.ToArray()) };
        history.Push(board); CurrentPage.Items.Add(item); ChooseTool(BoardTool.Select); Surface.ClearSelection(); Surface.Selected.Add(item); MarkEdited(); UpdateSelectionStatus();
    }
    private static bool IsImage(string path) => new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    private void Window_DragOver(object sender, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        if (files[0].EndsWith(".slate", StringComparison.OrdinalIgnoreCase)) { if (Flush()) LoadBoard(files[0]); }
        else if (!Surface.Playback) foreach (var image in files.Where(IsImage)) LoadImageFile(image);
        e.Handled = true;
    }

    private void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        Surface.FinishGesture(); CommitName();
        var dialog = new SaveFileDialog { Filter = "PDF document (*.pdf)|*.pdf", DefaultExt = ".pdf", AddExtension = true, FileName = SafeName(board.Name), Title = "Export every page to PDF" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            PdfExporter.Save(dialog.FileName, board.Pages.Select(BoardRenderer.PdfPage));
            StatusText.Text = $"Exported {board.Pages.Count} page(s) to {dialog.FileName}";
        }
        catch (Exception error) { Error("Couldn’t export the PDF", error); }
        finally { Mouse.OverrideCursor = null; }
    }
    private void ExportPng_Click(object sender, RoutedEventArgs e)
    {
        Surface.FinishGesture();
        var dialog = new SaveFileDialog { Filter = "PNG image (*.png)|*.png", DefaultExt = ".png", AddExtension = true, FileName = $"{SafeName(board.Name)} - page {pageIndex + 1}", Title = "Export the complete current canvas" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(BoardRenderer.Rasterize(CurrentPage)));
            AtomicFile.Write(dialog.FileName, encoder.Save); StatusText.Text = "Exported the complete canvas to " + dialog.FileName;
        }
        catch (Exception error) { Error("Couldn’t export this PNG", error); }
    }
    private void Print_Click(object sender, RoutedEventArgs e)
    {
        Surface.FinishGesture(); var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        try
        {
            var document = new System.Windows.Documents.FixedDocument();
            foreach (var page in board.Pages)
            {
                var fixedPage = new System.Windows.Documents.FixedPage { Width = dialog.PrintableAreaWidth, Height = dialog.PrintableAreaHeight };
                var image = new Image { Source = BoardRenderer.Rasterize(page), Width = dialog.PrintableAreaWidth, Height = dialog.PrintableAreaHeight, Stretch = Stretch.Uniform };
                fixedPage.Children.Add(image); var content = new System.Windows.Documents.PageContent(); content.Child = fixedPage; document.Pages.Add(content);
            }
            dialog.PrintDocument(document.DocumentPaginator, board.Name);
        }
        catch (Exception error) { Error("Couldn’t print this board", error); }
    }

    private void Replay_Click(object sender, RoutedEventArgs e)
    {
        if (Surface.Playback) { ExitReplay(); return; }
        Surface.FinishGesture(); Surface.ClearSelection();
        replayItems = CurrentPage.Items.OrderBy(i => i.CreatedOrder).ToList();
        Surface.ReplayOrder = replayItems;
        replayStarts = new double[replayItems.Count + 1];
        for (var i = 0; i < replayItems.Count; i++)
        {
            var item = replayItems[i];
            replayStarts[i + 1] = replayStarts[i] + (item.Kind == ItemKind.Ink ? Math.Clamp(item.Points.Count / 100d, .18, 12) : .5);
        }
        replayDuration = replayStarts[^1]; replaySeconds = 0;
        Surface.Playback = true; Surface.VisibleItems = Surface.PartialPoints = 0;
        Surface.FrameReplay(); UpdateZoomLabel();
        ReplayStrip.Visibility = Visibility.Visible; ToolsPanel.IsEnabled = OptionsPanel.IsEnabled = FillOptionsPanel.IsEnabled = false;
        UpdateHistory(); UpdateHint(); ReplaySlider.Maximum = Math.Max(.001, replayDuration); UpdateReplayFrame();
        if (replayDuration > 0) { playbackClock.Restart(); playbackTimer.Start(); PlayButton.Content = "Ⅱ  Pause"; }
        else { PlayButton.Content = "▷  Play"; StatusText.Text = "This canvas is empty. Exit replay and draw something first."; }
    }
    private void AdvanceReplay()
    {
        replaySeconds = Math.Min(replayDuration, replaySeconds + playbackClock.Elapsed.TotalSeconds * replaySpeed); playbackClock.Restart(); UpdateReplayFrame();
        if (replaySeconds >= replayDuration) PauseReplay();
    }
    private void UpdateReplayFrame()
    {
        var count = 0;
        while (count < replayItems.Count && replayStarts[count + 1] <= replaySeconds) count++;
        Surface.VisibleItems = count; Surface.PartialPoints = 0;
        if (count < replayItems.Count && replayItems[count].Kind == ItemKind.Ink)
        {
            var fraction = (replaySeconds - replayStarts[count]) / Math.Max(.001, replayStarts[count + 1] - replayStarts[count]);
            Surface.PartialPoints = Math.Max(1, (int)(replayItems[count].Points.Count * fraction));
        }
        updatingReplaySlider = true; ReplaySlider.Value = replaySeconds; updatingReplaySlider = false;
        ReplayTime.Text = $"{FormatTime(replaySeconds)} / {FormatTime(replayDuration)}";
        StatusText.Text = $"Replay  ·  {count} of {CurrentPage.Items.Count} objects  ·  Your saved board is unchanged"; Surface.InvalidateVisual();
    }
    private static string FormatTime(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture);
    private void PauseReplay() { playbackTimer.Stop(); playbackClock.Stop(); PlayButton.Content = "▷  Play"; }
    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (!Surface.Playback || replayDuration == 0) return;
        if (playbackTimer.IsEnabled) { PauseReplay(); return; }
        if (replaySeconds >= replayDuration) replaySeconds = 0;
        playbackClock.Restart(); playbackTimer.Start(); PlayButton.Content = "Ⅱ  Pause";
    }
    private void RestartReplay_Click(object sender, RoutedEventArgs e)
    {
        if (!Surface.Playback) return; replaySeconds = 0; UpdateReplayFrame();
        if (replayDuration > 0) { playbackClock.Restart(); playbackTimer.Start(); PlayButton.Content = "Ⅱ  Pause"; }
    }
    private void ReplaySlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!ready || !Surface.Playback || updatingReplaySlider) return;
        replaySeconds = e.NewValue; playbackClock.Restart(); UpdateReplayFrame();
    }
    private void Speed_Changed(object sender, SelectionChangedEventArgs e) { if (ready) replaySpeed = new[] { .5, 1d, 2, 4 }[Math.Max(0, SpeedBox.SelectedIndex)]; }
    private void ExitReplay_Click(object sender, RoutedEventArgs e) => ExitReplay();
    private void ExitReplay()
    {
        playbackTimer.Stop(); playbackClock.Stop();
        if (!Surface.Playback) return;
        Surface.Playback = false; ReplayStrip.Visibility = Visibility.Collapsed; ToolsPanel.IsEnabled = OptionsPanel.IsEnabled = FillOptionsPanel.IsEnabled = true;
        Surface.RestoreEditingView(); UpdateZoomLabel();
        Surface.InvalidateVisual(); UpdateHistory(); UpdateHint(); UpdateSelectionStatus();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (!ready) return;
        if (Keyboard.FocusedElement is TextBox)
        {
            if (e.Key == Key.Enter && Keyboard.FocusedElement == BoardName) { CommitName(); Surface.Focus(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Escape) { ExitReplay(); Surface.FinishGesture(); Surface.ClearSelection(); e.Handled = true; return; }
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control); var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.N: New_Click(this, e); break;
                case Key.O: Open_Click(this, e); break;
                case Key.S: if (shift) SaveCopy_Click(this, e); else Save_Click(this, e); break;
                case Key.Z: if (shift) Redo_Click(this, e); else Undo_Click(this, e); break;
                case Key.Y: Redo_Click(this, e); break;
                case Key.V: Paste_Click(this, e); break;
                case Key.A: SelectAll_Click(this, e); break;
                case Key.D: Duplicate_Click(this, e); break;
                case Key.E: ExportPdf_Click(this, e); break;
                case Key.P: Print_Click(this, e); break;
                case Key.D0: FitPage(); break;
                case Key.D1: SetZoom(1); break;
                default: return;
            }
            e.Handled = true; return;
        }
        if (Surface.Playback) { if (e.Key == Key.Space) { PlayPause_Click(this, e); e.Handled = true; } return; }
        if (Keyboard.FocusedElement is ButtonBase or ComboBox or ComboBoxItem or MenuItem or Slider or ScrollBar) return;
        switch (e.Key)
        {
            case Key.V: ChooseTool(BoardTool.Select); break;
            case Key.P: ChooseTool(BoardTool.Pen); break;
            case Key.H: ChooseTool(BoardTool.Highlighter); break;
            case Key.E: ChooseTool(BoardTool.Eraser); break;
            case Key.L: ChooseTool(BoardTool.Line); break;
            case Key.A: ChooseTool(BoardTool.Arrow); break;
            case Key.R: ChooseTool(BoardTool.Rectangle); break;
            case Key.O: ChooseTool(BoardTool.Ellipse); break;
            case Key.T: ChooseTool(BoardTool.Text); break;
            case Key.Space: if (!e.IsRepeat) { heldTool = Surface.Tool; ChooseTool(BoardTool.Hand); } break;
            case Key.Delete: Surface.DeleteSelected(); break;
            case Key.Left: Surface.Nudge(shift ? -10 : -1, 0); break;
            case Key.Right: Surface.Nudge(shift ? 10 : 1, 0); break;
            case Key.Up: Surface.Nudge(0, shift ? -10 : -1); break;
            case Key.Down: Surface.Nudge(0, shift ? 10 : 1); break;
            case Key.F1: Help_Click(this, e); break;
            default: return;
        }
        e.Handled = true;
    }
    private void Window_KeyUp(object sender, KeyEventArgs e) { if (e.Key == Key.Space && heldTool.HasValue) { RestoreHeldTool(); e.Handled = true; } }
    private void RestoreHeldTool() { if (heldTool is { } tool) { heldTool = null; ChooseTool(tool); } }

    private string? Prompt(string title, string description, string initial, bool multiline)
    {
        var dialog = new Window { Title = title, Owner = this, Width = 480, Height = multiline ? 310 : 205, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var panel = new DockPanel { Margin = new Thickness(22) };
        var descriptionText = new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 13) }; DockPanel.SetDock(descriptionText, Dock.Top); panel.Children.Add(descriptionText);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) }; DockPanel.SetDock(buttons, Dock.Bottom);
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        var ok = new Button { Content = "Done", IsDefault = !multiline, MinWidth = 80, Background = (Brush)FindResource("AccentSoftBrush") };
        buttons.Children.Add(cancel); buttons.Children.Add(ok); panel.Children.Add(buttons);
        var text = new TextBox { Text = initial, AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden, MaxLength = multiline ? 10000 : 120 };
        panel.Children.Add(text); dialog.Content = panel;
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => { text.Focus(); text.SelectAll(); };
        return dialog.ShowDialog() == true ? text.Text : null;
    }
    private void Help_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "Welcome to Slate — a quiet place for your ideas.\n\n" +
            "Your board saves automatically after each edit, and when you close Slate. New boards live in Documents\\Slate Boards. File → Save a copy lets you choose another file. The last board reopens next time.\n\n" +
            "DRAW: Pen (P), highlighter (H), object eraser (E). Stylus pressure is supported; the pen’s eraser end also erases. Touch contacts don’t draw ink.\n\n" +
            "SHAPES: Line (L), arrow (A), rectangle (R), ellipse (O), text (T). Hold Shift for a square, circle or a snapped line. Shape fill has its own colour picker and 0–100% opacity. Select existing rectangles/ellipses to edit their fills; the ink palette changes their outlines.\n\n" +
            "SELECT (V): Click or drag a box. Ctrl+click for multiple objects. Drag to move; use the corner handle to resize. Images keep their proportions unless you hold Shift. Double-click text to edit it. Ctrl+D duplicates; Delete removes.\n\n" +
            "IMAGES: Ctrl+V pastes a copied image or screenshot. You can also drop an image onto the canvas.\n\n" +
            "INFINITE CANVAS: Hold the right mouse button and drag to pan. Right-button + wheel moves left/right; wheel alone moves up/down. You can also hold Space and drag, use middle mouse, or Shift+wheel. Scrollbars at the bottom and right have draggable thumbs and arrows you can hold. Their range grows as you move. Ctrl+wheel zooms; Ctrl+0 frames the whole drawing. The navigation hint stays visible on the canvas. Each canvas remembers its view. Ctrl+Z undoes, Ctrl+Y redoes.\n\n" +
            "REPLAY: Watch the current objects appear in their drawing order, with pause, restart, speed and scrub controls. Deleted objects are excluded; moved objects replay at their final position.\n\n" +
            "SHARE: The Export paper setting chooses A4 or Letter, portrait or landscape. PDF scales each complete canvas to fit one sheet, with margins and preserved proportions. PNG exports the current canvas fitted to the same paper. Both use 192 dpi. Keep the .slate file to edit later. Nothing is uploaded.",
            "Getting started with Slate", MessageBoxButton.OK, MessageBoxImage.Information);
    }
    private void About_Click(object sender, RoutedEventArgs e) => MessageBox.Show(this, "Slate 1.2.1\nA quiet place for your ideas.\n\nInfinite canvas. Native Windows desktop whiteboarding.\nLocal files. Automatic saving. No accounts.\nBuilt with .NET and WPF.", "About Slate", MessageBoxButton.OK, MessageBoxImage.Information);
    private void Error(string title, Exception error) => MessageBox.Show(this, title + "\n\n" + error.Message, "Slate", MessageBoxButton.OK, MessageBoxImage.Error);
    private sealed record PagePreview(string Label, BitmapSource Thumbnail);
}

internal static class SurfaceExtensions
{
    public static void MouseDoubleClickCompat(this BoardSurface surface, Action<Point> callback)
    {
        surface.AddHandler(UIElement.MouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) => { if (e.ClickCount == 2) callback(e.GetPosition(surface)); }), true);
    }
}
