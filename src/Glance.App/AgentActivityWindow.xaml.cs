using Glance.App.ViewModels;
using Glance.Core.Agents;

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Glance.App;

/// <summary>
/// A window with the calls of the agents. It refreshes every 2 seconds while it is open.
/// </summary>
public sealed partial class AgentActivityWindow : Window
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

    private readonly DispatcherQueueTimer _timer;
    private bool _isRefreshing;

    public AgentActivityWindow(AuditLog log)
    {
        ViewModel = new AgentActivityViewModel(log);
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 700));
        SessionsSource.Source = ViewModel.Sessions;
        Calls.ItemsSource = SessionsSource.View;

        // Connected here and not in XAML, as in MainWindow.
        Calls.ItemClick += OnCallClick;
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = RefreshInterval;
        _timer.Tick += (_, _) => _ = RefreshAsync();
        Closed += (_, _) => _timer.Stop();
        _timer.Start();
        _ = RefreshAsync();
    }

    /// <summary>
    /// The user clicked a call that has SQL. Gets the audit entry of the call.
    /// </summary>
    public event EventHandler<AuditEntry>? OpenSqlRequested;

    public AgentActivityViewModel ViewModel { get; }

    /// <summary>
    /// Uses the theme of the main window.
    /// </summary>
    public void SetTheme(ElementTheme theme, Microsoft.UI.Windowing.TitleBarTheme titleBarTheme)
    {
        ((FrameworkElement)Content).RequestedTheme = theme;
        AppWindow.TitleBar.PreferredTheme = titleBarTheme;
    }

    private async Task RefreshAsync()
    {
        // A slow read must not start a second read.
        if (_isRefreshing)
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            await ViewModel.RefreshAsync(CancellationToken.None);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void OnCallClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AuditItemViewModel { HasSql: true } item)
        {
            OpenSqlRequested?.Invoke(this, item.Entry);
        }
    }
}