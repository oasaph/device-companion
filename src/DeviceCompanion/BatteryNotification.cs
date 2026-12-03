// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Threading;

namespace DeviceCompanion
{
    internal sealed class BatteryNotification : IDisposable
    {
        private Window notification;
        private bool disposed;
        internal void ShowNotification(string title, string message)
        {
            Dispatcher.UIThread.VerifyAccess();
            if (disposed) return;
            if (notification == null)
            {
                notification = new Window { ShowActivated = false, ShowInTaskbar = true, Topmost = true, Width = 380,
                    SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
                Ui.Style(notification);
                notification.Closed += (_, _) => notification = null;
                notification.KeyDown += (_, e) => { if (e.Key == Key.Escape) { notification?.Close(); e.Handled = true; } };
            }
            notification.Title = title;
            notification.Content = Ui.Scroll(Ui.Stack(Ui.Text(title, 22), Ui.Text(message),
                Ui.Button(L.Get("Core.DismissNotification"), () => notification?.Close())));
            var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            var screen = owner == null ? notification.Screens.Primary : notification.Screens.ScreenFromWindow(owner);
            if (screen != null)
            {
                notification.MaxWidth = Math.Max(1, screen.WorkingArea.Width / screen.Scaling - 36);
                notification.MaxHeight = Math.Max(1, screen.WorkingArea.Height / screen.Scaling - 36);
            }
            if (!notification.IsVisible)
            {
                if (owner?.IsVisible == true) notification.Show(owner);
                else notification.Show();
            }
        }
        public void Dispose() { if (disposed) return; disposed = true; notification?.Close(); }
    }
}
