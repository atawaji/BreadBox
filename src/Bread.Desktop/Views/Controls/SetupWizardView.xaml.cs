namespace Bread.Desktop.Views.Controls;

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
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
        IsVisibleChanged += OnIsVisibleChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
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

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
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
        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(() =>
            {
                if (IsVisible && WizardCard.Visibility == Visibility.Visible)
                {
                    WizardCard.Focus();
                }
            }));
    }
}
