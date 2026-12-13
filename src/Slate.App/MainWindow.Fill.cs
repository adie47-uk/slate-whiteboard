using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Slate.Core;

namespace Slate.App;

public partial class MainWindow
{
    private bool syncingFill, opacityEditing, opacityChanged;

    private void InitializeFillControls()
    {
        Surface.SelectionChanged += SyncFillControls;
        AddHandler(PreviewMouseUpEvent, new MouseButtonEventHandler((_, _) => EndOpacityEdit()), true);
        FillOpacitySlider.LostMouseCapture += (_, _) => EndOpacityEdit();
        SyncFillControls();
    }

    private void SyncFillControls()
    {
        var shapes = Surface.Selected.Where(i => i.Kind is ItemKind.Rectangle or ItemKind.Ellipse).ToArray();
        var first = shapes.FirstOrDefault();
        var mixedEnabled = first is not null && shapes.Any(i => i.Filled != first.Filled);
        var mixed = first is not null && shapes.Any(i => i.Filled != first.Filled || (i.FillColor ?? i.Color) != (first.FillColor ?? first.Color) || i.FillOpacity != first.FillOpacity);
        syncingFill = true;
        FillBox.IsThreeState = mixedEnabled;
        FillBox.IsChecked = mixedEnabled ? null : first?.Filled ?? Surface.FillShapes;
        FillColorSwatch.Background = BoardRenderer.Brush(first is null ? Surface.FillColor : first.FillColor ?? first.Color);
        FillOpacitySlider.Value = (first?.FillOpacity ?? Surface.FillOpacity) * 100;
        FillOpacityLabel.Text = $"{FillOpacitySlider.Value:0}%";
        FillTargetLabel.Text = shapes.Length == 0 ? "New shapes" : $"{shapes.Length} selected shape{(shapes.Length == 1 ? "" : "s")}{(mixed ? " · mixed fills" : "")}";
        syncingFill = false;
    }

    private void Fill_Changed(object sender, RoutedEventArgs e)
    {
        if (!ready || syncingFill || Surface.Playback || FillBox.IsChecked is null) return;
        EndOpacityEdit();
        Surface.FillShapes = FillBox.IsChecked == true;
        Surface.ApplyShapeFill(filled: Surface.FillShapes);
        SyncFillControls();
    }

    private void FillColor_Click(object sender, RoutedEventArgs e)
    {
        if (Surface.Playback) return;
        EndOpacityEdit();
        var selected = Surface.Selected.FirstOrDefault(i => i.Kind is ItemKind.Rectangle or ItemKind.Ellipse);
        var color = NativeColorDialog.Show(this, selected is null ? Surface.FillColor : selected.FillColor ?? selected.Color);
        if (color is null) return;
        Surface.FillColor = color; Surface.FillShapes = true;
        syncingFill = true; FillBox.IsThreeState = false; FillBox.IsChecked = true; FillColorSwatch.Background = BoardRenderer.Brush(color); syncingFill = false;
        Surface.ApplyShapeFill(filled: true, color: color);
        SyncFillControls();
    }

    private void FillOpacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!ready || syncingFill || Surface.Playback) return;
        Surface.FillOpacity = e.NewValue / 100; Surface.FillShapes = true;
        syncingFill = true; FillBox.IsThreeState = false; FillBox.IsChecked = true; syncingFill = false;
        FillOpacityLabel.Text = $"{e.NewValue:0}%";
        Surface.ApplyShapeFill(filled: true, opacity: Surface.FillOpacity);
    }

    private void BeginOpacityEdit()
    {
        if (!ready || syncingFill || opacityEditing || Surface.Playback) return;
        Surface.FinishGesture();
        opacityEditing = true; opacityChanged = false; Surface.BeginStyleEdit();
    }
    private void EndOpacityEdit()
    {
        if (!opacityEditing) return;
        opacityEditing = false; Surface.EndStyleEdit();
        if (opacityChanged) { RefreshPages(); UpdateHistory(); SyncFillControls(); }
        opacityChanged = false;
    }
    private void OpacityEdit_Start(object sender, MouseButtonEventArgs e) => BeginOpacityEdit();
    private void OpacityEdit_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown) BeginOpacityEdit();
    }
    private void OpacityEdit_KeyUp(object sender, KeyEventArgs e) => EndOpacityEdit();
    private void OpacityEdit_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => EndOpacityEdit();
}
