using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ApiTester.ViewModels;
using ApiTester.Services;

namespace ApiTester.Views;

public partial class MainWindow : Window
{
    private const double CompactWidth = 940;

    public MainWindow()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyWorkspaceWidth(e.NewSize.Width);
        DataContextChanged += (_, _) => ApplyWorkspaceWidth(Bounds.Width);
    }

    private void ApplyWorkspaceWidth(double width)
    {
        if (width > 0 && DataContext is MainWindowViewModel vm)
            vm.IsCompact = width < CompactWidth;
    }

    private void ToggleCollection_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.CollectionPaneVisible = !vm.CollectionPaneVisible;
    }

    private async void OpenCollectionFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { Title = "Open ApiTester collection folder", AllowMultiple = false });
            if (folders.Count == 0) return;
            if (folders[0].TryGetLocalPath() is not { } path)
            { vm.CollectionStatus = "Choose a local folder."; return; }
            await vm.OpenCollectionFolderAsync(path);
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException or System.InvalidOperationException)
        { vm.CollectionStatus = "The folder picker could not open this folder."; }
    }

    private async void RefreshCollection_Click(object? sender, RoutedEventArgs e)
    { if (DataContext is MainWindowViewModel vm) await vm.RefreshCollectionAsync(); }

    private async void OpenCollectionRequest_Click(object? sender, RoutedEventArgs e)
    { if (DataContext is MainWindowViewModel vm) await vm.LoadCollectionRequestAsync(); }

    private async void CollectionTree_DoubleTapped(object? sender, TappedEventArgs e)
    { if (DataContext is MainWindowViewModel vm && vm.CanOpenCollectionRequest) await vm.LoadCollectionRequestAsync(); }

    private async void CollectionTree_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not MainWindowViewModel vm || !vm.CanOpenCollectionRequest) return;
        e.Handled = true;
        await vm.LoadCollectionRequestAsync();
    }

    private async void SaveCollectionRequest_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && await vm.SaveCollectionRequestAsync(update: false))
            CollectionSaveButton.Flyout?.Hide();
    }

    private async void UpdateCollectionRequest_Click(object? sender, RoutedEventArgs e)
    { if (DataContext is MainWindowViewModel vm) await vm.SaveCollectionRequestAsync(update: true); }

    private async void Url_PastingFromClipboard(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox url || Clipboard is not { } clipboard || DataContext is not MainWindowViewModel vm)
            return;

        e.Handled = true;
        var before = (url.Text, url.SelectionStart, url.SelectionEnd);
        try
        {
            var pasted = await clipboard.GetTextAsync();
            if (string.IsNullOrEmpty(pasted) || DataContext != vm ||
                before != (url.Text, url.SelectionStart, url.SelectionEnd)) return;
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
