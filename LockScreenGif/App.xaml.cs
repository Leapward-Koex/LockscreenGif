using System.Diagnostics;
using System.Runtime.InteropServices;
using LockscreenGif.Activation;
using LockscreenGif.Contracts.Services;
using LockscreenGif.Helpers;
using LockscreenGif.Localization;
using LockscreenGif.Models;
using LockscreenGif.Notifications;
using LockscreenGif.Services;
using LockscreenGif.Services.Analytics;
using LockscreenGif.Services.Diagnostics;
using LockscreenGif.Services.Lockscreen;
using LockscreenGif.ViewModels;
using LockscreenGif.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace LockscreenGif;

// To learn more about WinUI 3, see https://docs.microsoft.com/windows/apps/winui/winui3/.
public partial class App : Application
{
    // The .NET Generic Host provides dependency injection, configuration, logging, and other services.
    // https://docs.microsoft.com/dotnet/core/extensions/generic-host
    // https://docs.microsoft.com/dotnet/core/extensions/dependency-injection
    // https://docs.microsoft.com/dotnet/core/extensions/configuration
    // https://docs.microsoft.com/dotnet/core/extensions/logging
    private static IHost? _host;
    private readonly TaskCompletionSource _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static T GetService<T>()
        where T : class
    {
        return (_host ?? throw new InvalidOperationException("App services have not been initialized.")).Services.GetRequiredService<T>();
    }

    public static WindowEx MainWindow { get; private set; } = null!;

    public static UIElement? AppTitlebar { get; set; }

    public App()
    {
#if LOCALIZATION_UI_TESTS
        try
        {
            InitializeApp();
        }
        catch (Exception ex)
        {
            File.WriteAllText(@"C:\Results\startup-exception.txt", ex.ToString());
            File.WriteAllText(@"C:\Results\result.txt", "FAIL");
            Environment.Exit(1);
        }
#else
        InitializeApp();
#endif
        _initialized.SetResult();
    }

    private void InitializeApp()
    {
        Loc.Initialize(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LockscreenGif", "language.json"),
            () => Windows.System.UserProfile.GlobalizationPreferences.Languages
        );
        InitializeComponent();
        _host = Microsoft
            .Extensions.Hosting.Host.CreateDefaultBuilder()
            .UseContentRoot(AppContext.BaseDirectory)
            .ConfigureServices(
                (context, services) =>
                {
                    // Default Activation Handler
                    services.AddTransient<ActivationHandler<LaunchActivatedEventArgs>, DefaultActivationHandler>();

                    // Other Activation Handlers
                    services.AddTransient<IActivationHandler, AppNotificationActivationHandler>();

                    // Services
                    services.AddSingleton(_ => new AnalyticsService(
                        AnalyticsOptions.ForBuild(
                            BuildInfo.IsGitHubActionsBuild,
                            context.Configuration["Analytics:ProductionProjectToken"] ?? string.Empty,
                            context.Configuration["Analytics:DevelopmentProjectToken"] ?? string.Empty,
                            context.Configuration["Analytics:Host"] ?? string.Empty
                        ),
                        Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "LockscreenGif",
                            "analytics.json"
                        ),
                        BuildInfo.Version,
                        Environment.OSVersion.Version.ToString()
#if LOCALIZATION_UI_TESTS
                        ,
                        allowSending: false
#endif
                    ));
                    services.AddSingleton<IAppNotificationService, AppNotificationService>();
                    services.AddSingleton<IErrorReporter>(sp => sp.GetRequiredService<AnalyticsService>());
                    services.AddSingleton<IThemeSelectorService, ThemeSelectorService>();
                    services.AddSingleton<IActivationService, ActivationService>();
                    services.AddSingleton<IPageService, PageService>();
                    services.AddSingleton<INavigationService, NavigationService>();
                    services.AddSingleton(_ => new LockscreenPreferences(
                        Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "LockscreenGif",
                            "lockscreen.json"
                        )
                    ));
                    services.AddSingleton(_ => new VideoEditingPreferences(
                        Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "LockscreenGif",
                            "video-editing.json"
                        )
                    ));
                    services.AddSingleton<HardwareDecodingCapabilityService>();
                    services.AddSingleton<ILockscreenService, LockscreenService>();
                    services.AddSingleton<WindowsSessionMonitor>();
                    services.AddSingleton<PrivilegedSessionFactory>();
                    services.AddSingleton<LockscreenVerificationService>();
                    services.AddSingleton<WindowsImageFeatureService>();
                    services.AddSingleton(sp => new DiagnosticsSessionService(
                        sp.GetRequiredService<ILockscreenService>(),
                        sp.GetRequiredService<WindowsSessionMonitor>(),
                        sp.GetRequiredService<PrivilegedSessionFactory>(),
                        sp.GetRequiredService<LockscreenVerificationService>(),
                        sp.GetRequiredService<IErrorReporter>(),
                        () => sp.GetRequiredService<WindowsImageFeatureService>().IsBusy
                    ));
                    services.AddTransient<DiagnosticsViewModel>();
                    services.AddTransient<DiagnosticsPage>();

                    // Views and ViewModels
                    services.AddTransient<MainViewModel>();
                    services.AddTransient<MainPage>();
                    services.AddTransient<SettingsViewModel>();
                    services.AddTransient<SettingsPage>();

                    // Configuration
                    services.Configure<LocalSettingsOptions>(context.Configuration.GetSection(nameof(LocalSettingsOptions)));
                }
            )
            .Build();

        MainWindow = new MainWindow();
        App.GetService<IAppNotificationService>().Initialize();
        Logger.CleanupOldLogFiles();
        UnhandledException += App_UnhandledException;
        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;

        Logger.Info($"App starting up. Version {BuildInfo.Version}. Windows {Environment.OSVersion}.");
        FfmpegService.CleanupTempDirectories();
        GifSkiService.CleanupTempDirectories();
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        HandleCrash(e.Exception, handledOnUIThread: true);
        e.Handled = true;
    }

    private void CurrentDomain_UnhandledException(object s, System.UnhandledExceptionEventArgs e)
    {
        HandleCrash((Exception)e.ExceptionObject, handledOnUIThread: false);
    }

    private void TaskScheduler_UnobservedTaskException(object? s, UnobservedTaskExceptionEventArgs e)
    {
        HandleCrash(e.Exception, handledOnUIThread: false);
        e.SetObserved();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);
        // COM initialization can pump the activation callback while the window's
        // constructor is still on the stack. Resume on the UI dispatcher once it is ready.
        await _initialized.Task;
        await App.GetService<IActivationService>().ActivateAsync(args);
#if LOCALIZATION_UI_TESTS
        await LocalizationScenario.RunAsync((ShellPage)MainWindow.Content);
#else
        GetService<WindowsSessionMonitor>().Start(WindowNative.GetWindowHandle(MainWindow));
        MainWindow.AppWindow.Closing += MainWindow_Closing;
        if (MainWindow.Content is ShellPage shell)
        {
            shell.InitializeAnalytics();
        }
        if (!_closePending)
        {
            _ = GetService<HardwareDecodingCapabilityService>().EnsureCheckedAsync();
            GetService<AnalyticsService>().Track(AnalyticsEvent.AppOpened);
            (MainWindow.Content as ShellPage)?.StartPageAnalytics();
        }
#endif
    }

    private static void CreateDump(Exception exception)
    {
        var dumpFilePath = Path.Combine(Logger.GetLogPath(), "CrashDump.dmp");

        using var fs = new FileStream(dumpFilePath, FileMode.Create);
        var process = Process.GetCurrentProcess();
        DumpCreator.MiniDumpWriteDump(
            process.Handle,
            (uint)process.Id,
            fs.SafeFileHandle,
            DumpCreator.Typ.MiniDumpNormal,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero
        );
    }

    private void HandleCrash(Exception ex, bool handledOnUIThread)
    {
#if LOCALIZATION_UI_TESTS
        File.AppendAllText(@"C:\Results\startup-exception.txt", ex.ToString());
        File.WriteAllText(@"C:\Results\result.txt", "FAIL");
        Environment.Exit(1);
#endif
        try
        {
            GetService<AnalyticsService>().TrackFailure(AnalyticsEvent.AppError, ex, handled: false);
        }
        catch
        {
            // Analytics must never interfere with crash handling.
        }
        try
        {
            GetService<DiagnosticsSessionService>().Interrupt($"App error: {ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}");
        }
        catch (Exception recordingError)
        {
            Logger.Error("Could not checkpoint diagnostics during crash", recordingError);
        }
        try
        {
            CreateDump(ex);
        }
        catch (Exception dumpError)
        {
            Logger.Error("Could not create crash dump", dumpError);
        }
        Logger.Fatal("App encountered a fatal exception", ex);

        // Show a simple dialog – can't use MessageBox.Show from WinUI,
        // so call the Win32 API directly or use a ContentDialog.
        ShowDialog(ex);

        StopAnalytics();
        Environment.Exit(1);
    }

    private static void StopAnalytics()
    {
        try
        {
            GetService<AnalyticsService>().Stop();
        }
        catch
        {
            // Closing the app must never wait for analytics delivery or cleanup.
        }
    }

    private static void ShowDialog(Exception ex)
    {
        const uint MB_ICONERROR = 0x00000010u;
        const uint MB_OK = 0x00000000u;

        var hwnd = WindowNative.GetWindowHandle(MainWindow);
        _ = MessageBox(
            hwnd,
            $"{Loc.Get("App_FatalMessage")}\n\n{ex.Message}\n\n{ex.StackTrace}",
            Loc.Get("App_FatalTitle"),
            MB_ICONERROR | MB_OK
        );
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);
}
