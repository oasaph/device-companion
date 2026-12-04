// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace DeviceCompanion
{
    internal static class ViewTestSupport
    {
        internal static void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException("View regression: " + message); }
        internal static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
        internal static Button Button(Control owner, string key) => owner.GetLogicalDescendants().OfType<Button>().Single(button =>
            button.Content is TextBlock text && text.Text == L.Get(key));
        internal static void Click(Control owner, string key) => Button(owner, key).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        internal static void Drain() => Dispatcher.UIThread.RunJobs();
        internal static void Until(Func<bool> complete)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!complete())
            {
                Drain();
                if (DateTime.UtcNow > deadline) throw new TimeoutException("View handler did not complete");
                Thread.Sleep(1);
            }
            Drain();
        }
        internal static string TempDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(), "device-companion-view-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }
        internal sealed class Dialogs : ViewDialogs
        {
            internal bool SaveAvailable = true, OpenAvailable = true;
            internal Func<Task<bool>> Confirmation = () => Task.FromResult(false);
            internal Func<Task<IViewFile>> SaveFile = () => Task.FromResult<IViewFile>(null);
            internal Func<Task<IReadOnlyList<IViewFile>>> OpenFiles = () => Task.FromResult<IReadOnlyList<IViewFile>>(Array.Empty<IViewFile>());
            internal readonly List<(string Title, string Body)> Messages = new();
            internal int Confirmations, Saves, Opens;
            internal Window Preview;
            internal FilePickerSaveOptions SaveOptions;
            internal FilePickerOpenOptions OpenOptions;
            internal override bool CanSave(TopLevel owner) => SaveAvailable;
            internal override bool CanOpen(TopLevel owner) => OpenAvailable;
            internal override Task<bool> Confirm(Window owner, string title, string message, string accept = null, string cancel = null)
            { Confirmations++; return Confirmation(); }
            internal override Task Message(Window owner, string title, string message)
            { Messages.Add((title, message)); return Task.CompletedTask; }
            internal override Task<IViewFile> Save(TopLevel owner, FilePickerSaveOptions options)
            { Saves++; SaveOptions = options; return SaveFile(); }
            internal override Task<IReadOnlyList<IViewFile>> Open(TopLevel owner, FilePickerOpenOptions options)
            { Opens++; OpenOptions = options; return OpenFiles(); }
            internal override Task ShowDialog(Window dialog, Window owner)
            { Preview = dialog; return dialog.ShowDialog(owner); }
        }
        internal sealed class StorageFile : IViewFile
        {
            internal readonly string FilePath;
            internal bool Disposed;
            internal Exception WriteError;
            internal StorageFile(string path) { FilePath = path; }
            public string Name => System.IO.Path.GetFileName(FilePath);
            public Task<Stream> OpenWriteAsync() => WriteError == null
                ? Task.FromResult<Stream>(new FileStream(FilePath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
                : Task.FromException<Stream>(WriteError);
            public void Dispose() { Disposed = true; }
        }
    }
}
