namespace Bread.Desktop.Views.Controls;

using System.ComponentModel;
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Bread.Desktop.ViewModels;

/// <summary>
/// First-run setup wizard overlay. State and commands live in <see cref="SetupViewModel"/>;
/// this code-behind only moves keyboard focus into the card when the wizard opens.
/// </summary>
public partial class SetupWizardView : UserControl
{
    private SetupViewModel? _viewModel;

    public SetupWizardView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        PropertyChanged += OnPropertyChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as SetupViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && IsVisible)
        {
            FocusCard();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SetupViewModel.IsOpen) && _viewModel?.IsOpen == true)
        {
            FocusCard();
        }
    }

    private void FocusCard()
    {
        Dispatcher.UIThread.Post(
            () =>
            {
                if (IsVisible && WizardCard.IsVisible)
                {
                    WizardCard.Focus();
                }
            },
            DispatcherPriority.Input);
    }
}
