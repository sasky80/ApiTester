using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ApiTester.ViewModels;
using ApiTester.Services;

namespace ApiTester.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private async void Url_PastingFromClipboard(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox url || Clipboard is not { } clipboard || DataContext is not MainWindowViewModel vm)
            return;

        e.Handled = true;
        try
        {
            var pasted = await clipboard.GetTextAsync();
            if (string.IsNullOrEmpty(pasted) || !url.IsFocused) return;
            if (CurlImport.LooksLikeCommand(pasted))
            {
                vm.ImportCurl(pasted);
                return;
            }
            url.SelectedText = pasted.Trim();
        }
        catch (System.Exception)
        {
            vm.ValidationStatus = "Could not read the clipboard.";
        }
    }

    private void ImportCurl_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.ImportCurl(vm.CurlText))
            ImportButton.Flyout?.Hide();
    }

    private void RunBatch_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var command = (System.Windows.Input.ICommand)vm.BatchCommand;
        if (!command.CanExecute(null)) return;
        RunButton.Flyout?.Hide();
        command.Execute(null);
    }

    private void OpenRecentRequest_Click(object? sender, RoutedEventArgs e) => OpenRequest(RecentRequestList);
    private void OpenRecentFile_Click(object? sender, RoutedEventArgs e) => OpenFile(RecentFileList);

    private void RecentRequest_DoubleTapped(object? sender, TappedEventArgs e) => OpenRequest(sender);
    private void RecentFile_DoubleTapped(object? sender, TappedEventArgs e) => OpenFile(sender);

    private void RecentRequest_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OpenRequest(sender); e.Handled = true; }
    }

    private void RecentFile_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OpenFile(sender); e.Handled = true; }
    }

    private void OpenRequest(object? sender)
    {
        if (DataContext is MainWindowViewModel vm &&
            sender is ListBox { SelectedItem: RecentRequest item } &&
            (vm.OpenRecentCommand as System.Windows.Input.ICommand).CanExecute(item))
            (vm.OpenRecentCommand as System.Windows.Input.ICommand).Execute(item);
    }

    private void OpenFile(object? sender)
    {
        if (DataContext is MainWindowViewModel vm &&
            sender is ListBox { SelectedItem: RecentFile item } &&
            (vm.OpenRecentFileCommand as System.Windows.Input.ICommand).CanExecute(item))
            (vm.OpenRecentFileCommand as System.Windows.Input.ICommand).Execute(item);
    }
}
