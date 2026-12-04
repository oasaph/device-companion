// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace DeviceCompanion
{
    internal interface IViewFile : IDisposable
    {
        string Name { get; }
        Task<Stream> OpenWriteAsync();
    }

    // Only the external interaction boundary is replaceable; views retain their handlers and serialization.
    internal class ViewDialogs
    {
        internal static ViewDialogs Default { get; } = new();
        internal virtual Task<bool> Confirm(Window owner, string title, string message, string accept = null, string cancel = null) => Ui.Confirm(owner, title, message, accept, cancel);
        internal virtual Task Message(Window owner, string title, string message) => Ui.Message(owner, title, message);
        internal virtual bool CanSave(TopLevel owner) => owner.StorageProvider.CanSave;
        internal virtual bool CanOpen(TopLevel owner) => owner.StorageProvider.CanOpen;
        internal virtual async Task<IViewFile> Save(TopLevel owner, FilePickerSaveOptions options)
        {
            var file = await owner.StorageProvider.SaveFilePickerAsync(options);
            return file == null ? null : new PickedFile(file);
        }
        internal virtual async Task<IReadOnlyList<IViewFile>> Open(TopLevel owner, FilePickerOpenOptions options)
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(options);
            if (files.Count == 0) return Array.Empty<IViewFile>();
            var result = new IViewFile[files.Count];
            for (int i = 0; i < files.Count; i++) result[i] = new PickedFile(files[i]);
            return result;
        }
        internal virtual Task ShowDialog(Window dialog, Window owner) => dialog.ShowDialog(owner);

        private sealed class PickedFile : IViewFile
        {
            private readonly IStorageFile file;
            internal PickedFile(IStorageFile file) { this.file = file; }
            public string Name => file.Name;
            public Task<Stream> OpenWriteAsync() => file.OpenWriteAsync();
            public void Dispose() => file.Dispose();
        }
    }
}
