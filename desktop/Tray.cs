using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

partial class Studio
{
    Forms.NotifyIcon tray;
    bool exitRequested;

    void ShowCloseChoice()
    {
        var body = new StackPanel();
        var note = Add(body, Txt("Minimize to keep the mixer and global shortcuts running in the background.", 14, Muted));
        note.TextWrapping = TextWrapping.Wrap;
        var row = Add(body, Gap(Col(0, 10, 0), 0, 20));
        Add(row, Btn("Exit", ExitFader));
        Add(row, Btn("Minimize to tray", MinimizeToTray, Pink, Ink), 2);
        ShowPanel("Close Fader?", "\uE7E8", body, 464);
    }

    void ExitFader()
    {
        if (packBusy) return;
        exitRequested = true;
        Close();
    }

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);

    Drawing.Icon TrayImage()
    {
        // Copy the WPF cat logo into an owned icon and release the temporary HICON.
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(Brand.IconImage(Forms.SystemInformation.SmallIconSize.Width)));
        using (var stream = new MemoryStream())
        {
            png.Save(stream);
            stream.Position = 0;
            using (var bitmap = new Drawing.Bitmap(stream))
            {
                IntPtr handle = bitmap.GetHicon();
                try { return (Drawing.Icon)Drawing.Icon.FromHandle(handle).Clone(); }
                finally { DestroyIcon(handle); }
            }
        }
    }

    void MinimizeToTray()
    {
        if (tray == null)
        {
            tray = new Forms.NotifyIcon { Text = "Fader" };
            try
            {
                tray.Icon = TrayImage();
                tray.ContextMenu = new Forms.ContextMenu(new[] {
                    new Forms.MenuItem(L("Open"), (s,e) => OpenFromTray()) { DefaultItem = true },
                    new Forms.MenuItem("-"),
                    new Forms.MenuItem(L("Exit"), (s,e) => ExitFader())
                });
                tray.MouseClick += (s,e) => {
                    if (e.Button == Forms.MouseButtons.Left) OpenFromTray();
                };
            }
            catch { DisposeTray(); throw; }
        }
        tray.ContextMenu.MenuItems[0].Text = L("Open");
        tray.ContextMenu.MenuItems[2].Text = L("Exit");
        tray.Visible = true;
        CloseOverlay();
        Hide();
    }

    void OpenFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        tray.Visible = false;
    }

    void DisposeTray()
    {
        if (tray == null) return;
        var icon = tray.Icon;
        var menu = tray.ContextMenu;
        tray.Dispose();
        if (menu != null) menu.Dispose();
        if (icon != null) icon.Dispose();
        tray = null;
    }
}
