namespace Bread.Desktop.Views.Pages;

using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Bread.Desktop.ViewModels;

/// <summary>
/// Visual mapper page. Hosts the keyboard, mouse and controller 3D views, the binding list,
/// live mouse feedback, layout correction and the shared circular-motion editor.
/// </summary>
public partial class VisualMapperPage : UserControl
{
    private const double WideLayoutThreshold = 1120.0;

    private VisualMapperViewModel? _mapper;

    public VisualMapperPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += OnSizeChanged;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel main)
        {
            _mapper = main.VisualMapper;
            DataContext = _mapper;
        }
        else
        {
            _mapper = DataContext as VisualMapperViewModel;
        }

        ApplyLayoutMode();
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e)
    {
        _mapper = null;
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ApplyLayoutMode();
    }

    private void ApplyLayoutMode()
    {
        _mapper?.SetWideLayout(Bounds.Width >= WideLayoutThreshold);
    }
}
