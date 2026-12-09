using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using ApiTester.Models;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace ApiTester.Services
{
    public class PersistenceService : IPersistenceService
    {
        internal string? LastLocalPath { get; private set; }

        private static IStorageProvider StorageProvider =>
            (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow?.StorageProvider
            ?? throw new IOException("The main window is unavailable.");

        public async Task SaveAsync(HttpRequestPersistentDataModel dataToSave)
        {
            LastLocalPath = null;
            var storageProvider = StorageProvider;
            var saveFilePickerOptions = new FilePickerSaveOptions
            {
                DefaultExtension = "json",
                FileTypeChoices = new List<FilePickerFileType>
                {
                    new FilePickerFileType("JSON Files") { Patterns = new[] { "*.json" } }
                }
            };

            var file = await storageProvider.SaveFilePickerAsync(saveFilePickerOptions);

            if (file is not null)
            {
                string json = JsonConvert.SerializeObject(dataToSave, Formatting.Indented);

                await using var stream = await file.OpenWriteAsync();
                if (stream.CanSeek) stream.SetLength(0);
                using var streamWriter = new StreamWriter(stream);

                await streamWriter.WriteAsync(json);
                await streamWriter.FlushAsync();
                LastLocalPath = file.TryGetLocalPath();
            }
        }

        public async Task<HttpRequestPersistentDataModel?> LoadAsync()
        {
            LastLocalPath = null;
            var storageProvider = StorageProvider;
            var openFilePickerOptions = new FilePickerOpenOptions
            {
                AllowMultiple = false,
                FileTypeFilter = new List<FilePickerFileType>
                {
                    new FilePickerFileType("JSON Files") { Patterns = new[] { "*.json" } }
                }
            };

            var result = await storageProvider.OpenFilePickerAsync(openFilePickerOptions);

            if (result != null && result.Count > 0)
            {
                var file = result[0];
                await using var stream = await file.OpenReadAsync();
                using var streamReader = new StreamReader(stream);
                string json = await streamReader.ReadToEndAsync();

                var data = JsonConvert.DeserializeObject<HttpRequestPersistentDataModel>(json);
                if (data != null) LastLocalPath = file.TryGetLocalPath();
                return data;
            }

            return null;
        }

        internal async Task<HttpRequestPersistentDataModel?> LoadPathAsync(string path)
        {
            var json = await File.ReadAllTextAsync(path);
            return JsonConvert.DeserializeObject<HttpRequestPersistentDataModel>(json);
        }
    }
}