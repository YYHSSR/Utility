using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Utility.App.Localization;
using Utility.App.Views;
using Utility.App.ViewModels;

namespace Utility.App;

public partial class MainWindow : Window
{
    private static readonly IEasingFunction PageEase = new CubicEase { EasingMode = EasingMode.EaseOut };

    private readonly UserControl?[] _pages = new UserControl[MainViewModel.NavLast + 1];

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ShowPage(viewModel);
        PreviewKeyDown += (_, e) => OnShortcutKey(viewModel, e);

        Loaded += async (_, _) =>
        {
            await viewModel.RunSafelyAsync(viewModel.InitializeAsync);
            // Startup data (power fields, app list) is in now: lay the other pages out again with it in idle time.
            PrewarmPages(viewModel);
        };
        StateChanged += (_, _) =>
        {
            viewModel.SetWindowVisibility(WindowState != WindowState.Minimized && IsVisible);
            UpdateMaximizedLayout();
        };
        IsVisibleChanged += (_, _) => viewModel.SetWindowVisibility(WindowState != WindowState.Minimized && IsVisible);
        Closed += (_, _) => viewModel.Dispose();
        SourceInitialized += (_, _) => ApplyDwmAttributes();

        // Once the window is on screen: place the nav highlight, then build the remaining pages in idle time.
        ContentRendered += (_, _) =>
        {
            MoveNavHighlight(animate: false);
            PrewarmPages(viewModel);
        };
        NavLayer.SizeChanged += (_, _) => MoveNavHighlight(animate: false);

        _toastTimer.Tick += OnToastTimerTick;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedNavIndex))
            {
                // Keyboard shortcuts switch instantly (no motion on keyboard actions); clicks get the transition.
                var animate = !_instantNav;
                _instantNav = false;
                ShowPage(viewModel);
                if (animate)
                    AnimatePageIn();
                else
                    ResetPageTransition();
                // After bindings and layout have caught up, so the checked nav item has its final position.
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MoveNavHighlight(animate));
                return;
            }
            if (e.PropertyName != nameof(MainViewModel.StatusMessage))
                return;
            if (Dispatcher.CheckAccess())
                ShowToast(viewModel.StatusMessage);
            else
                Dispatcher.BeginInvoke(() => ShowToast(viewModel.StatusMessage));
        };
    }

    private bool _instantNav;
    private UserControl? _shownPage;

    private void ShowPage(MainViewModel model)
    {
        var page = _pages[model.SelectedNavIndex] ??= CreatePage(model, model.SelectedNavIndex);
        if (page.Parent is null)
            PageStack.Children.Add(page);
        if (_shownPage is not null && !ReferenceEquals(_shownPage, page))
            _shownPage.Visibility = Visibility.Collapsed;
        page.Visibility = Visibility.Visible;
        _shownPage = page;
    }

    private static UserControl CreatePage(MainViewModel model, int index) => index switch
    {
        MainViewModel.NavDashboard => new DashboardView(),
        MainViewModel.NavProfiles => new ProfilesView(),
        MainViewModel.NavFanCurves => new FanCurvesView(),
        // Battery page also hosts the graphics mode card (NavGraphics is redirected to it).
        MainViewModel.NavBattery => new BatteryView(),
        MainViewModel.NavCleanup => new CleanupView { DataContext = model.Cleanup },
        MainViewModel.NavSoftware => new SoftwareView(),
        MainViewModel.NavDrivers => new DriversView(),
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    // ---------------- Page pre-warming ----------------
    // A first visit used to build and lay out the page on the click (25–73 ms, i.e. several dropped frames before
    // the transition could start). Each unvisited page is now built and laid out once in idle time, one page per
    // idle slot so input is handled between them, and then parked Collapsed in PageStack. Pages are never moved
    // between parents, which would force a full re-layout on every show.

    private static readonly int[] WarmOrder =
    [
        MainViewModel.NavProfiles, MainViewModel.NavBattery, MainViewModel.NavCleanup,
        MainViewModel.NavSoftware, MainViewModel.NavDrivers
    ];

    private void PrewarmPages(MainViewModel model)
    {
        foreach (var index in WarmOrder)
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => WarmPage(model, index));
    }

    private void WarmPage(MainViewModel model, int index)
    {
        // Skip the page on screen; a page built earlier is laid out again so rows bound to newly loaded data exist.
        if (!IsVisible)
            return;
        var page = _pages[index] ??= CreatePage(model, index);
        if (ReferenceEquals(_shownPage, page))
            return;
        page.Visibility = Visibility.Hidden; // laid out with templates applied, but not drawn or clickable
        if (page.Parent is null)
            PageStack.Children.Add(page);
        PageStack.UpdateLayout();
        if (!ReferenceEquals(_shownPage, page))
            page.Visibility = Visibility.Collapsed;
    }

    // ---------------- Sliding nav highlight ----------------
    // One raised pill behind the checked item. It glides from where it is now (no fixed start, so rapid clicks
    // retarget smoothly), with a duration scaled by the distance; keyboard switches and resizes jump.

    private void MoveNavHighlight(bool animate)
    {
        var target = NavPanel.Children.OfType<RadioButton>().FirstOrDefault(button => button.IsChecked == true);
        if (target is null || !target.IsVisible || target.ActualHeight <= 0)
        {
            NavHighlight.Opacity = 0;
            return;
        }

        var y = target.TranslatePoint(new Point(0, 0), NavLayer).Y;
        NavHighlight.Height = target.ActualHeight;
        var current = NavHighlightOffset.Y;
        if (!animate || !AnimationsEnabled || NavHighlight.Opacity < 0.5)
        {
            NavHighlightOffset.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            NavHighlightOffset.Y = y;
            NavHighlight.Opacity = 1;
            return;
        }

        var fraction = Math.Clamp(Math.Abs(y - current) / 320, 0, 1);
        var duration = TimeSpan.FromMilliseconds(140 + (1 - Math.Pow(1 - fraction, 3)) * 100);
        NavHighlightOffset.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(y, duration) { EasingFunction = PageEase }, HandoffBehavior.SnapshotAndReplace);
    }

    // ---------------- Keyboard shortcuts ----------------
    // Ctrl+1..6 open the sidebar pages in order; F5 refreshes what the current page shows.

    private static readonly int[] ShortcutPages =
    [
        MainViewModel.NavDashboard, MainViewModel.NavProfiles, MainViewModel.NavBattery,
        MainViewModel.NavCleanup, MainViewModel.NavSoftware, MainViewModel.NavDrivers
    ];

    private void OnShortcutKey(MainViewModel model, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            var slot = key switch
            {
                >= System.Windows.Input.Key.D1 and <= System.Windows.Input.Key.D6 => key - System.Windows.Input.Key.D1,
                >= System.Windows.Input.Key.NumPad1 and <= System.Windows.Input.Key.NumPad6 => key - System.Windows.Input.Key.NumPad1,
                _ => -1
            };
            if (slot >= 0)
            {
                if (model.SelectedNavIndex != ShortcutPages[slot])
                {
                    _instantNav = true;
                    model.SelectedNavIndex = ShortcutPages[slot];
                }
                e.Handled = true;
            }
            return;
        }

        if (key != System.Windows.Input.Key.F5 || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.None)
            return;
        System.Windows.Input.ICommand? refresh = model.SelectedNavIndex switch
        {
            MainViewModel.NavDashboard => model.RefreshAllCommand,
            MainViewModel.NavProfiles => model.RefreshLiveThermalCommand,
            MainViewModel.NavBattery => model.RefreshBatteryCommand,
            MainViewModel.NavSoftware => model.Uninstall.RefreshAppsCommand,
            MainViewModel.NavDrivers => model.DriverUpdates.ScanCommand,
            _ => null
        };
        if (refresh?.CanExecute(null) == true)
            refresh.Execute(null);
        e.Handled = refresh is not null;
    }

    /// <summary>Windows "show animations" setting; when off, transitions jump to their end state.</summary>
    private static bool AnimationsEnabled => SystemParameters.ClientAreaAnimation;

    // ---------------- Action toast ----------------
    // Bottom-left feedback after an operation. Stays long enough to read (scaled by text length),
    // pauses while hovered, and fades out on its own. Animations start from the current values,
    // so a new message arriving mid-fade simply glides back in.

    private readonly DispatcherTimer _toastTimer = new();
    private int _toastGeneration;

    private static TimeSpan ToastDuration(string text) =>
        TimeSpan.FromMilliseconds(Math.Clamp(2600 + text.Length * 60, 3000, 8000));

    private void ShowToast(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            HideToast();
            return;
        }

        _toastGeneration++;
        ToastText.Text = text.Trim();
        var problem = LooksLikeProblem(ToastText.Text);
        var tone = (System.Windows.Media.Brush)FindResource(problem ? "WarningBrush" : "SuccessBrush");
        ToastBar.Background = tone;
        ToastIcon.Foreground = tone;
        ToastIcon.Text = problem ? "" : "";
        // Windows animations off: keep the fade (it explains the change), drop the movement.
        var move = AnimationsEnabled;
        if (Toast.Visibility != Visibility.Visible || Toast.Opacity < 0.01)
        {
            Toast.BeginAnimation(OpacityProperty, null);
            ToastOffset.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            Toast.Opacity = 0;
            ToastOffset.Y = move ? 10 : 0;
            Toast.Visibility = Visibility.Visible;
        }

        // From whatever is on screen: a new message during the fade-out glides back in instead of restarting.
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)) { EasingFunction = PageEase });
        if (move)
            ToastOffset.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(240)) { EasingFunction = PageEase });

        _toastTimer.Stop();
        _toastTimer.Interval = ToastDuration(ToastText.Text);
        _toastTimer.Start();
    }

    // Status messages are plain text; failures and refusals get the warning tone instead of a green check.
    private static readonly string[] ProblemWords =
        ["失败", "错误", "无法", "未能", "拒绝", "不可用", "failed", "error", "unable", "denied", "unavailable"];

    private static bool LooksLikeProblem(string text) =>
        ProblemWords.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    private void OnToastTimerTick(object? sender, EventArgs e)
    {
        _toastTimer.Stop();
        if (Toast.IsMouseOver)
        {
            // Reading it: check again shortly instead of pulling it away.
            _toastTimer.Interval = TimeSpan.FromMilliseconds(1200);
            _toastTimer.Start();
            return;
        }

        HideToast();
    }

    private void OnToastClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => HideToast();

    private System.Windows.Threading.DispatcherTimer? _copiedTimer;

    /// <summary>Copies the device name; the icon shows a check for a moment as confirmation.</summary>
    private void OnCopyDeviceClick(object sender, RoutedEventArgs e)
    {
        var text = (DataContext as MainViewModel)?.MachineBannerText;
        if (string.IsNullOrWhiteSpace(text))
            return;
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return; // Clipboard held by another app: nothing was copied, so no confirmation.
        }

        CopyDeviceButton.Content = "\uE73E";
        CopyDeviceButton.Tag = "copied";
        if (_copiedTimer is null)
        {
            _copiedTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            _copiedTimer.Tick += (_, _) =>
            {
                _copiedTimer.Stop();
                CopyDeviceButton.Content = "\uE8C8";
                CopyDeviceButton.Tag = null;
            };
        }
        _copiedTimer.Stop();
        _copiedTimer.Start();
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        if (Toast.Visibility != Visibility.Visible)
            return;

        var generation = ++_toastGeneration;
        // Exit is shorter than the entry (~2/3) and eases out like every other UI motion; no ease-in on UI.
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(130)) { EasingFunction = PageEase };
        fade.Completed += (_, _) =>
        {
            if (generation == _toastGeneration)
                Toast.Visibility = Visibility.Collapsed;
        };
        Toast.BeginAnimation(OpacityProperty, fade);
        if (AnimationsEnabled)
            ToastOffset.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new DoubleAnimation(6, TimeSpan.FromMilliseconds(130)) { EasingFunction = PageEase });
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void UpdateMaximizedLayout()
    {
        // A maximized WindowChrome window extends past the monitor by the resize frame; pad it back in.
        var maximized = WindowState == WindowState.Maximized;
        var frame = SystemParameters.WindowResizeBorderThickness;
        RootGrid.Margin = maximized
            ? new Thickness(frame.Left + 1, frame.Top + 1, frame.Right + 1, frame.Bottom + 1)
            : new Thickness(0);
        MaxRestoreButton.Content = maximized ? "" : "";
        MaxRestoreButton.ToolTip = Loc.Get(maximized ? "TipRestore" : "TipMaximize");
    }

    /// <summary>
    /// Page entrance: new page appears transparent and 10px low, then after one frame
    /// fades and rises in. Animations start from the current values, so fast clicking never jumps.
    /// </summary>
    private void AnimatePageIn()
    {
        if (!IsLoaded)
            return;

        // Windows animations off: keep a short fade, drop the 10px rise.
        var move = AnimationsEnabled;
        PageHost.BeginAnimation(OpacityProperty, null);
        PageOffset.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
        PageHost.Opacity = 0;
        PageOffset.Y = move ? 10 : 0;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(170)) { EasingFunction = PageEase });
            if (move)
                PageOffset.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                    new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { EasingFunction = PageEase });
        });
    }

    /// <summary>Keyboard switches: show the page at rest, cancelling a transition still in flight.</summary>
    private void ResetPageTransition()
    {
        PageHost.BeginAnimation(OpacityProperty, null);
        PageOffset.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
        PageHost.Opacity = 1;
        PageOffset.Y = 0;
    }

    private void ApplyDwmAttributes()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            ApplyThemeFrame(hwnd);
            int round = DwmwcpRound;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
        }
        catch (Exception)
        {
            // Older Windows builds ignore or reject these attributes; the window still works.
        }
    }

    /// <summary>Light system frame (title bar of dialogs, resize border) matching the Daylight theme.</summary>
    internal static void ApplyThemeFrame(IntPtr hwnd)
    {
        try
        {
            int dark = 0;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            int border = 0x00E3DDDA; // COLORREF (BGR) for #DADDE3
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(int));
            int caption = 0x00F7F5F4; // #F4F5F7
            DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref caption, sizeof(int));
        }
        catch (Exception)
        {
            // Not supported on this Windows build; the default frame stays.
        }
    }

    private const int DwmwaCaptionColor = 35;

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
