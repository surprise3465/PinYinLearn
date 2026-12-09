using System.Windows.Controls;
using PinYinLearn.Parent.ViewModels;

namespace PinYinLearn.Parent.Views;

public partial class StudioView : UserControl
{
    private readonly StudioViewModel _viewModel;

    public StudioView(string serverUrl)
    {
        InitializeComponent();
        _viewModel = new StudioViewModel(serverUrl);
        DataContext = _viewModel;
        Loaded += async (_, _) => await _viewModel.InitializeAsync();
    }

    private void LoadSample_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        _viewModel.LoadSample();
    }
}
