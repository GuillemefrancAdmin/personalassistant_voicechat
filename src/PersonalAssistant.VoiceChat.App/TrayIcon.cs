using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App;

/// <summary>The app's icon in the notification area (next to the clock): its tooltip says what the assistant is doing, a
/// click shows the window, and a right-click opens « Afficher », « Mains libres » and « Quitter ». The only class that uses
/// Windows Forms (WPF has no notification-area icon). Create it on the UI thread; <see cref="Dispose"/> removes the icon,
/// so none is left behind when the app ends.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _listening;
    private readonly string _appName;

    public event Action? ShowRequested;
    public event Action? ToggleListeningRequested;
    public event Action? QuitRequested;

    public TrayIcon(string appName)
    {
        _appName = appName;
        var show = new Forms.ToolStripMenuItem(Strings.Common_Afficher) { Font = new Drawing.Font(Forms.SystemInformation.MenuFont, Drawing.FontStyle.Bold) };
        show.Click += (_, _) => ShowRequested?.Invoke();
        _listening = new Forms.ToolStripMenuItem(Strings.TrayIcon_MainsLibres);
        _listening.Click += (_, _) => ToggleListeningRequested?.Invoke();
        var quit = new Forms.ToolStripMenuItem(Strings.TrayIcon_Quitter);
        quit.Click += (_, _) => QuitRequested?.Invoke();
        _menu = new Forms.ContextMenuStrip();
        _menu.Items.AddRange([show, _listening, new Forms.ToolStripSeparator(), quit]);
        _icon = new Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = TrayText.Tooltip(appName, ""),
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowRequested?.Invoke();
        };
    }

    /// <summary>The icon from the exe's resources, at the size Windows asks for here (the 16 px drawing at 100 % scale).</summary>
    private static Drawing.Icon LoadIcon()
    {
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Resources/app.ico")).Stream;
        using (stream) return new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    /// <summary>The tooltip (the name and <paramref name="state"/>) and the check of « Mains libres ».</summary>
    public void SetState(string state, bool listening)
    {
        var text = TrayText.Tooltip(_appName, state);
        if (text != _icon.Text) AppLog.Write($"tray: \"{text}\"{(listening ? " (Mains libres coché)" : "")}");
        _icon.Text = text;
        _listening.Checked = listening;
    }

    /// <summary>A balloon notice from the icon (the first time the window goes to the notification area).</summary>
    public void Notify(string title, string text) => _icon.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
