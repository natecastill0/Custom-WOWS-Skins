using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

public enum AppPage { Studio, Library, Models, Game, Settings }

public enum NoticeKind { Info, Success, Warning, Error }

public sealed class MainViewModel : ObservableObject
{
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(7) };
    private AppPage _page = AppPage.Studio;
    private bool _noticeOpen;
    private NoticeKind _noticeKind;
    private string _noticeTitle = "";
    private string _noticeMessage = "";

    public MainViewModel(AppSettings settings)
    {
        Settings = settings;
        Game = new GameViewModel(this);
        Library = new LibraryViewModel(this);
        Studio = new StudioViewModel(this);
        Models = new ModelsViewModel(this);
        SettingsPage = new SettingsViewModel(this);
        CloseNoticeCommand = new RelayCommand(() => NoticeOpen = false);
        _noticeTimer.Tick += (_, _) => { _noticeTimer.Stop(); NoticeOpen = false; };
    }

    public AppSettings Settings { get; }
    public StudioViewModel Studio { get; }
    public LibraryViewModel Library { get; }
    public GameViewModel Game { get; }
    public ModelsViewModel Models { get; }
    public SettingsViewModel SettingsPage { get; }
    public ICommand CloseNoticeCommand { get; }

    public AppPage Page
    {
        get => _page;
        set
        {
            if (!Set(ref _page, value)) return;
            if (value == AppPage.Library) Library.Refresh();
            if (value == AppPage.Game) Game.RefreshInstalled();
            if (value == AppPage.Models) Models.OpenRemembered();
        }
    }

    public bool NoticeOpen { get => _noticeOpen; set => Set(ref _noticeOpen, value); }
    public NoticeKind NoticeKind { get => _noticeKind; private set => Set(ref _noticeKind, value); }
    public string NoticeTitle { get => _noticeTitle; private set => Set(ref _noticeTitle, value); }
    public string NoticeMessage { get => _noticeMessage; private set => Set(ref _noticeMessage, value); }

    /// <summary>Shows a message bar. Info and success messages close after a few seconds.</summary>
    public void Notify(NoticeKind kind, string title, string message = "")
    {
        void Show()
        {
            _noticeTimer.Stop();
            NoticeKind = kind; NoticeTitle = title; NoticeMessage = message; NoticeOpen = true;
            if (kind is NoticeKind.Info or NoticeKind.Success) _noticeTimer.Start();
        }
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Show(); else dispatcher.Invoke(Show);
    }

    public void ReportError(string title, Exception ex)
    {
        AppPaths.Log(ex);
        Notify(NoticeKind.Error, title, ex.Message);
    }
}
