using System.Windows;
using System.Windows.Controls;
using YtDlpAudio.UI.ViewModels;

namespace YtDlpAudio.UI.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly Func<LoginWindow> _loginWindowFactory;
    private bool _closeAllowed;

    public MainWindow(MainViewModel viewModel, Func<LoginWindow> loginWindowFactory)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _loginWindowFactory = loginWindowFactory;
        DataContext = _viewModel;

        _viewModel.RequestLoginDialog += ShowLoginDialogAsync;
        _viewModel.RequestClearQueueConfirmation += ConfirmClearQueueAsync;
        _viewModel.RequestQueueSaveOnCloseConfirmation += ConfirmQueueSaveOnCloseAsync;
        Loaded += async (_, _) => await _viewModel.InitializeCommand.ExecuteAsync(null);
        Closing += OnWindowClosing;
    }

    private async void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closeAllowed)
        {
            return;
        }

        // Hold the window open while we ask about saving the queue (and persist settings).
        e.Cancel = true;
        bool proceed = await _viewModel.PrepareForCloseAsync();
        if (proceed)
        {
            _closeAllowed = true;
            Close();
        }
    }

    private Task<QueueSavePromptResult> ConfirmQueueSaveOnCloseAsync(int unfinishedCount, bool isDownloading)
    {
        string message = isDownloading
            ? $"Downloads are running and {unfinishedCount} queue item(s) are unfinished. Closing will cancel the downloads. Save the queue so it can be restored next start?"
            : $"{unfinishedCount} queue item(s) are unfinished. Save the queue so it can be restored next start?";
        var result = MessageBox.Show(
            this,
            message,
            "Save download queue",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question,
            MessageBoxResult.Yes);
        return Task.FromResult(result switch
        {
            MessageBoxResult.Yes => QueueSavePromptResult.Save,
            MessageBoxResult.No => QueueSavePromptResult.Discard,
            _ => QueueSavePromptResult.Cancel
        });
    }

    private void QueueDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _viewModel.SetSelectedQueueTracks(QueueDataGrid.SelectedItems
            .Cast<TrackItemViewModel>());
    }

    private Task<bool> ConfirmClearQueueAsync(int rowCount)
    {
        var result = MessageBox.Show(
            this,
            $"Remove all {rowCount} rows from the queue? Downloaded files will not be deleted.",
            "Clear download queue",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        return Task.FromResult(result == MessageBoxResult.Yes);
    }

    private Task ShowLoginDialogAsync()
    {
        var loginWin = _loginWindowFactory();
        loginWin.Owner = this;
        loginWin.ShowDialog();
        return Task.CompletedTask;
    }
}
