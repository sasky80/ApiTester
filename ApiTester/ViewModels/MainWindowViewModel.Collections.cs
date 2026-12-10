using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ApiTester.Services;
using Newtonsoft.Json;
using ReactiveUI;

namespace ApiTester.ViewModels;

public partial class MainWindowViewModel
{
    private RequestCollection? _collection;
    private IReadOnlyList<CollectionNode> _collectionNodes = [];
    private CollectionNode? _selectedCollectionNode;
    private string? _loadedCollectionFile;
    private byte[]? _loadedCollectionHash;
    private string _collectionQuery = "", _collectionStatus = "", _newCollectionRequest = "";
    private bool _collectionPaneVisible;
    private int _collectionRevision, _scanRevision;

    public bool CollectionPaneVisible
    {
        get => _collectionPaneVisible;
        set
        {
            this.RaiseAndSetIfChanged(ref _collectionPaneVisible, value);
            this.RaisePropertyChanged(nameof(ShowWorkbench));
            this.RaisePropertyChanged(nameof(CollectionToggleLabel));
        }
    }
    private bool _isCompact;
    public bool IsCompact
    {
        get => _isCompact;
        set
        {
            if (_isCompact == value) return;
            this.RaiseAndSetIfChanged(ref _isCompact, value);
            if (value) CollectionPaneVisible = false;
            this.RaisePropertyChanged(nameof(ShowWorkbench));
            this.RaisePropertyChanged(nameof(CollectionToggleLabel));
        }
    }
    public bool ShowWorkbench => !IsCompact || !CollectionPaneVisible;
    public string CollectionToggleLabel => IsCompact && CollectionPaneVisible ? "Back to request" : "Collections";

    public bool HasCollection => _collection != null;
    public string CollectionLabel => _collection == null ? "No folder open" :
        Path.GetFileName(Path.TrimEndingDirectorySeparator(_collection.Root));
    public string CollectionPath => _collection?.Root ?? "";
    public string LoadedCollectionFile => _loadedCollectionFile ?? "";
    public bool CanUpdateCollectionRequest => _loadedCollectionFile != null && _loadedCollectionHash != null;
    public bool CanOpenCollectionRequest => SelectedCollectionNode?.IsRequest == true;

    public IReadOnlyList<CollectionNode> CollectionNodes
    {
        get => _collectionNodes;
        private set => this.RaiseAndSetIfChanged(ref _collectionNodes, value);
    }
    public CollectionNode? SelectedCollectionNode
    {
        get => _selectedCollectionNode;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedCollectionNode, value);
            this.RaisePropertyChanged(nameof(CanOpenCollectionRequest));
        }
    }

    public string CollectionQuery
    {
        get => _collectionQuery;
        set
        {
            this.RaiseAndSetIfChanged(ref _collectionQuery, value ?? "");
            _ = RefreshCollectionAsync(debounce: true);
        }
    }

    public string CollectionStatus
    {
        get => _collectionStatus;
        internal set => this.RaiseAndSetIfChanged(ref _collectionStatus, value);
    }

    public string NewCollectionRequest
    {
        get => _newCollectionRequest;
        set => this.RaiseAndSetIfChanged(ref _newCollectionRequest, value ?? "");
    }

    private void DetachCollectionDocument()
    {
        _loadedCollectionFile = null;
        _loadedCollectionHash = null;
        this.RaisePropertyChanged(nameof(LoadedCollectionFile));
        this.RaisePropertyChanged(nameof(CanUpdateCollectionRequest));
    }

    private void SetLoadedDocument(string path, byte[] hash)
    {
        _loadedCollectionFile = path;
        _loadedCollectionHash = hash;
        this.RaisePropertyChanged(nameof(LoadedCollectionFile));
        this.RaisePropertyChanged(nameof(CanUpdateCollectionRequest));
    }

    internal async Task OpenCollectionFolderAsync(string localPath, bool remember = true)
    {
        try
        {
            var next = new RequestCollection(localPath);
            _collectionRevision++;
            _collection = next;
            DetachCollectionDocument();
            SelectedCollectionNode = null;
            this.RaiseAndSetIfChanged(ref _collectionQuery, "", nameof(CollectionQuery));
            CollectionPaneVisible = true;
            this.RaisePropertyChanged(nameof(HasCollection));
            this.RaisePropertyChanged(nameof(CollectionLabel));
            this.RaisePropertyChanged(nameof(CollectionPath));
            if (remember)
            {
                try { SaveWorkspaceSettings(_devBase, _testBase); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await RefreshCollectionAsync();
                    CollectionStatus = "Folder opened, but could not be remembered for next time.";
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            CollectionStatus = "Could not open that local folder.";
            return;
        }
        await RefreshCollectionAsync();
    }

    internal async Task RefreshCollectionAsync(bool debounce = false)
    {
        if (_collection is not { } collection) return;
        var scan = ++_scanRevision;
        if (debounce) await Task.Delay(150);
        if (scan != _scanRevision) return;
        var query = CollectionQuery;
        try
        {
            var results = await Task.Run(() => collection.Scan(query));
            if (scan != _scanRevision) return;
            CollectionNodes = results;
            CollectionStatus = results.Count > 0 ? "" : string.IsNullOrWhiteSpace(query)
                ? "No .request.json files yet. Save the current request to start a collection."
                : "No requests match the search.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (scan == _scanRevision)
            {
                CollectionNodes = [];
                CollectionStatus = "Cannot scan this folder. Check access or open a smaller folder.";
            }
        }
    }

    internal async Task LoadCollectionRequestAsync()
    {
        if (_collection is not { } collection || SelectedCollectionNode?.RelativePath is not { } path) return;
        var revision = ++_collectionRevision;
        try
        {
            var request = await collection.ReadAsync(path);
            if (revision != _collectionRevision) return;
            FromPersistentDataModel(request.Data);
            SetLoadedDocument(path, request.Hash);
            CollectionStatus = "";
            if (IsCompact) CollectionPaneVisible = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
        { if (revision == _collectionRevision) CollectionStatus = "Cannot open the collection request. Check the file format and access."; }
    }

    internal async Task<bool> SaveCollectionRequestAsync(bool update)
    {
        if (_collection is not { } collection) return false;
        if (update && !CanUpdateCollectionRequest) return false;
        if (!update && string.IsNullOrWhiteSpace(NewCollectionRequest))
        { CollectionStatus = "Enter a request name, for example Orders/List."; return false; }
        var relative = update ? _loadedCollectionFile! : RequestCollection.NormalizeNewName(NewCollectionRequest);
        var revision = _collectionRevision;
        try
        {
            await collection.SaveAsync(relative, ToPersistentDataModel(), update ? _loadedCollectionHash : null);
            var saved = await collection.ReadAsync(relative);
            if (revision != _collectionRevision) return true;
            SetLoadedDocument(relative, saved.Hash);
            NewCollectionRequest = "";
            await RefreshCollectionAsync();
            if (revision == _collectionRevision) CollectionStatus = $"Saved {relative}.";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
        {
            if (revision == _collectionRevision) CollectionStatus = ex is FormatException ? ex.Message : update
                ? "Could not update. The file may have changed on disk; reopen it before retrying."
                : "Could not save. Check the name, folder access, and whether the file already exists.";
            return false;
        }
    }
}
