using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using RiotAutoLogin.Utilities;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Forms;
using Path = System.IO.Path;

namespace RiotAutoLogin
{
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        // DllImports to bring a window to the front.
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        
        // Data and configuration fields.
        private List<Account> _accounts = new List<Account>();
        // System Tray Icon
        private NotifyIcon? _notifyIcon;

        // Global Hotkey Service
        private GlobalHotkeyService? _hotkeyService;
        private HotkeySettings _hotkeySettings = new HotkeySettings();
        private readonly string _hotkeySettingsFilePath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            BuildChannel.DataDirectoryName, "hotkey_settings.json");

        // Update Service
        private UpdateService? _updateService;
        private UpdateNotificationWindow? _updateNotificationWindow;

        private bool _suppressAutoAcceptEvents = false;
        private string _selectedAvatarPath = string.Empty;
        private string _selectedRegion = "eun1";
        private QuickLoginWindow? _quickLoginWindow;
        private readonly CancellationTokenSource _lifetimeCts = new();
        private CancellationTokenSource? _loginCts;
        private bool _startupInitialized;
        private bool _suppressStartupToggleEvents;
        private bool _isLoginInProgress;

        public MainWindow()
        {
            InitializeComponent();
            InitializeQuickLoginLayoutPreview();
            UpdateSettingsCategory();
            if (BuildChannel.IsDevelopment)
            {
                Title = "Riot Auto Login · DEV";
                txtAppName.Text = "Riot Auto Login · DEV";
            }
            DataContext = this;

            LoadAccounts();
            LoadHotkeySettings();
            InitializeStatistics();
            RefreshUI();
            
            this.Closing += MainWindow_Closing;
            this.KeyDown += MainWindow_KeyDown;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            // Screen.WorkingArea is in physical pixels; WPF sizes are DIPs.
            // Keep the first window inside the current monitor even at high DPI.
            var work = Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(this);
            MinWidth = Math.Min(MinWidth, work.Width / dpi.DpiScaleX);
            MinHeight = Math.Min(MinHeight, work.Height / dpi.DpiScaleY);
            Width = Math.Min(Width, work.Width / dpi.DpiScaleX);
            Height = Math.Min(Height, work.Height / dpi.DpiScaleY);
            InitializeHotkeyService();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            if (mainTabs != null)
            {
                var placement = ActualWidth < 1100 ? Dock.Top : Dock.Left;
                if (mainTabs.TabStripPlacement != placement)
                {
                    mainTabs.TabStripPlacement = placement;
                    bool compact = placement == Dock.Top;
                    AppHeader.Padding = compact ? new Thickness(12, 8, 12, 8) : new Thickness(18, 14, 18, 14);
                    AppHeader.Margin = compact ? new Thickness(12, 12, 12, 0) : new Thickness(16, 16, 16, 0);
                    HeaderLogo.Width = HeaderLogo.Height = compact ? 34 : 42;
                    txtAppName.FontSize = compact ? 20 : 21;
                    mainTabs.Margin = compact ? new Thickness(12, 8, 12, 12) : new Thickness(16, 14, 16, 16);
                }
            }
        }
            
        private void RefreshUI()
        {
            RefreshAccountLists();
            UpdateTotalGameStats();
            UpdateHotkeyDisplay();
            UpdateStartupModeUI();
            SetAutoAcceptUiPendingClientCheck();
        }

        private NotifyIcon CreateNotifyIcon()
        {
            var icon = new NotifyIcon();

            try
            {
                // Try to load the custom icon from embedded resources first
                var resourceStream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/resources/logoAcc.ico"));
                if (resourceStream != null)
                {
                    icon.Icon = new System.Drawing.Icon(resourceStream.Stream);
                    Console.WriteLine("Custom system tray icon (logoAcc.ico) loaded from resources successfully.");
                }
                else
                {
                    // Try to load from file path as fallback
                    string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "resources", "logoAcc.ico");
                    if (File.Exists(iconPath))
                    {
                        icon.Icon = new System.Drawing.Icon(iconPath);
                        Console.WriteLine("Custom system tray icon (logoAcc.ico) loaded from file path successfully.");
                    }
                    else
                    {
                        Console.WriteLine($"Custom icon not found at: {iconPath}");
                        // Fallback to system icon
                        icon.Icon = System.Drawing.SystemIcons.Application;
                        Console.WriteLine("Fallback system tray icon (SystemIcons.Application) loaded.");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading custom system tray icon: {ex.Message}");
                try
                {
                    // Attempt to load a generic system icon as a fallback
                    icon.Icon = System.Drawing.SystemIcons.Application;
                    Console.WriteLine("Fallback system tray icon (SystemIcons.Application) loaded.");
                }
                catch (Exception exSysIcon)
                {
                    Console.WriteLine($"Error loading fallback system tray icon: {exSysIcon.Message}");
                    // If even this fails, the tray icon likely won't show, but the app might still run.
                }
            }
            
            icon.Text = "Riot Auto Login";

            // Handle double-click to show the main window
            icon.DoubleClick += (s, args) => ShowMainWindow();

            // Context menu for the tray icon
            icon.ContextMenuStrip = new ContextMenuStrip();
            icon.ContextMenuStrip.Items.Add("Show", null, (s, args) => ShowMainWindow());
            icon.ContextMenuStrip.Items.Add("Exit", null, (s, args) => ExitApplication());
            return icon;
        }

        private void InitializeHotkeyService()
        {
            _hotkeyService?.Dispose(); // Dispose existing if any

            _hotkeyService = new GlobalHotkeyService(this);
            // Use _hotkeySettings.Modifier and _hotkeySettings.VirtualKey
            bool registered = _hotkeyService.Register(_hotkeySettings.Modifier, _hotkeySettings.VirtualKey); 
            if (registered)
            {
                _hotkeyService.HotkeyPressed += OnHotkeyPressed;
                Console.WriteLine($"Hotkey {_hotkeySettings.DisplayName} registered.");
            }
            else
            {
                Console.WriteLine($"Failed to register hotkey {_hotkeySettings.DisplayName}. It might be in use by another application.");
                string shortcut = _hotkeySettings.DisplayName;
                Dispatcher.InvokeAsync(() =>
                {
                    if (IsVisible)
                        System.Windows.MessageBox.Show(this, $"Failed to register hotkey: {shortcut}. It might already be in use.", "Hotkey Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            }
            UpdateHotkeyDisplay(); // Update the label in settings
        }

        private UpdateService EnsureUpdateService()
        {
            if (_updateService != null)
                return _updateService;

            // Configured for GitHub repository: https://github.com/KratosCube/RiotAutoLogin
            _updateService = new UpdateService("KratosCube", "RiotAutoLogin");
            
            // Subscribe to update events
            _updateService.UpdateAvailable += OnUpdateAvailable;
            _updateService.UpdateProgressChanged += OnUpdateProgressChanged;
            UpdateUpdateNotificationUi();
            var previousFailure = StandaloneUpdater.TakeFailureMessage();
            if (!string.IsNullOrWhiteSpace(previousFailure))
                Dispatcher.BeginInvoke(new Action(() => System.Windows.MessageBox.Show(this, previousFailure,
                    "Update failed", MessageBoxButton.OK, MessageBoxImage.Warning)));
            
            Console.WriteLine("Update service initialized");
            return _updateService;
        }

        private void OnUpdateAvailable(UpdateInfo updateInfo)
        {
            // Show update notification on UI thread
            Dispatcher.Invoke(() =>
            {
                try
                {
                    UpdateService? updateService = _updateService;
                    if (updateService == null)
                        return;

                    if (_updateNotificationWindow?.IsVisible == true)
                    {
                        _updateNotificationWindow.Activate();
                        return;
                    }

                    var updateWindow = new UpdateNotificationWindow(updateInfo, updateService);
                    _updateNotificationWindow = updateWindow;
                    updateWindow.Owner = this;
                    updateWindow.NotificationPreferenceChanged += _ => UpdateUpdateNotificationUi();
                    updateWindow.Closed += (_, _) =>
                    {
                        if (ReferenceEquals(_updateNotificationWindow, updateWindow))
                            _updateNotificationWindow = null;
                    };
                    updateWindow.Show();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error showing update notification: {ex.Message}");
                }
            });
        }

        private void OnUpdateProgressChanged(UpdateProgress progress)
        {
            // Log update progress
            Console.WriteLine($"Update progress: {progress.Status} - {progress.Message}");
        }

        private async void btnCheckUpdates_Click(object sender, RoutedEventArgs e)
        {
            UpdateService? updateService = _updateService;
            if (updateService == null)
                return;

            try
            {
                // Disable the button during check
                btnCheckUpdates.IsEnabled = false;
                btnCheckUpdates.Content = "Checking...";
                
                Console.WriteLine("🔄 Manual update check requested...");
                var info = await updateService.CheckForUpdatesAsync(manual: true);
                if (!string.IsNullOrEmpty(info.ErrorMessage))
                    txtUpdateCheckStatus.Text = info.ErrorMessage;
                else if (!info.CanInstall)
                    txtUpdateCheckStatus.Text = "You have the latest available version, including minor updates.";
                else
                    txtUpdateCheckStatus.Text = "An update is available. See the update window.";
                
                // Reset button
                btnCheckUpdates.IsEnabled = true;
                btnCheckUpdates.Content = "Check for Updates";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error during manual update check: {ex.Message}");
                System.Windows.MessageBox.Show($"Failed to check for updates: {ex.Message}", 
                    "Update Check Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                
                // Reset button
                btnCheckUpdates.IsEnabled = true;
                btnCheckUpdates.Content = "Check for Updates";
            }
        }

        private void OnHotkeyPressed()
        {
            if (_quickLoginWindow is { IsVisible: true })
            {
                _quickLoginWindow.Close();
                return;
            }
            ShowQuickLoginPopup();
        }

        private void ShowQuickLoginPopup()
        {
            if (_accounts.Count == 0) return;

            _quickLoginWindow?.Close();
            var chooser = new QuickLoginWindow(_accounts);
            _quickLoginWindow = chooser;
            chooser.Closed += (_, _) =>
            {
                if (ReferenceEquals(_quickLoginWindow, chooser)) _quickLoginWindow = null;
            };
            chooser.AccountSelected += async account => await StartLoginAsync(account);
            chooser.ShowCenteredOnCursor();
        }

        private void ShowMainWindow()
        {
            this.Show();
            this.WindowState = WindowState.Normal;
            this.Activate();
            SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle); // Bring to front
            if (_notifyIcon != null)
                _notifyIcon.Visible = false;
        }

        private void ExitApplication()
        {
            _hotkeyService?.Dispose(); // Dispose hotkey service
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false; // Hide it explicitly before disposing
                _notifyIcon.Dispose(); 
                _notifyIcon = null; // Set to null after disposal
            }
            System.Windows.Application.Current.Shutdown();
        }
        
        protected override void OnStateChanged(EventArgs e)
        {
            // Allow normal minimize to taskbar - don't hide to tray
            // Only the close button (X) should hide to tray, which is handled in MainWindow_Closing
            base.OnStateChanged(e);
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (_startupInitialized)
                return;

            _startupInitialized = true;
            CancellationToken lifetimeToken = _lifetimeCts.Token;
            Console.WriteLine("🚀 Application shell loaded. Starting deferred services...");

            // Let the account cards paint before starting client monitors.
            await System.Windows.Threading.Dispatcher.Yield(
                System.Windows.Threading.DispatcherPriority.ContextIdle);
            if (lifetimeToken.IsCancellationRequested)
                return;

            if (_leagueConfigSettings.Value.Enabled)
                _ = RefreshPersistentSettingsAsync();
            LoadAutoPickSettings();
            UpdateCurrentVersionDisplay();

            AutoAcceptDeclineGuardService.Start();
            _ = Task.Run(() => MonitorLeagueClientAsync(lifetimeToken), lifetimeToken);
            StartAutomaticAccountInfoRefresh();
            StartWaitingTimeTracking();

            _ = SyncGreyscreenStatsAfterStartupAsync(lifetimeToken);
            _ = CheckForUpdatesAfterStartupAsync(lifetimeToken);

            // Start auto-pick monitor if any auto-pick feature is enabled
            if (_autoPickSettings.AutoPickEnabled || _autoPickSettings.AutoBanEnabled || _autoPickSettings.AutoSpellsEnabled)
            {
                StartAutoPickMonitor();
            }

            Console.WriteLine("🎉 Application is ready; background initialization is running.");
        }

        private async Task SyncGreyscreenStatsAfterStartupAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(750, cancellationToken);
                if (await UIService.TrySyncGreyscreenStatsAsync(_accounts, cancellationToken))
                {
                    UpdateTotalGameStats();
                    RefreshAccountLists();
                    SaveAccounts();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Greyscreen stats sync failed: {ex.Message}");
            }
        }

        private async Task CheckForUpdatesAfterStartupAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(1500, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                var service = EnsureUpdateService();
                if (service.ShouldCheckForUpdates())
                    await service.CheckForUpdatesAsync(manual: false, cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Update check failed: {ex.Message}");
            }
        }

        #region Window Control Event Handlers


        private void btnSelectAvatar_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Image files (*.jpg, *.jpeg, *.png)|*.jpg;*.jpeg;*.png"
            };
            if (openFileDialog.ShowDialog() == true)
            {
                _selectedAvatarPath = openFileDialog.FileName;
                UpdateAvatarPreview(_selectedAvatarPath);
            }
        }

        private void btnMinimize_Click(object sender, RoutedEventArgs e)
        {
            this.WindowState = WindowState.Minimized;
        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        #endregion

        #region Manage Accounts Event Handlers

        private void btnAddAccount_Click(object sender, RoutedEventArgs e)
        {
            if (!AccountService.CanSave) { ShowAccountStorageStatus(); return; }
            if (string.IsNullOrWhiteSpace(txtAccountLogin.Text) ||
                string.IsNullOrWhiteSpace(txtGameName.Text) ||
                string.IsNullOrWhiteSpace(txtTagLine.Text) ||
                string.IsNullOrWhiteSpace(txtAccountPassword.Password))
            {
                System.Windows.MessageBox.Show("Please enter account login, game name, tagline, and password.",
                    "Validation Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            string region = _selectedRegion;
            var newAccount = new Account
            {
                AccountName = txtAccountLogin.Text,
                GameName = txtGameName.Text,
                TagLine = txtTagLine.Text,
                Region = region,
                EncryptedPassword = EncryptionService.EncryptString(txtAccountPassword.Password),
                AvatarPath = _selectedAvatarPath
            };

            var updated = _accounts.Append(newAccount).ToList();
            if (!SaveAccounts(updated, notifyUser: true)) return;
            _accounts = updated;
            RefreshAccountLists();
            UpdateTotalGameStats();

            System.Windows.MessageBox.Show("Account added successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
            StartOpponentRankRefresh(force: true);
        }

        private void btnUpdateAccount_Click(object sender, RoutedEventArgs e)
        {
            if (lbAccounts.SelectedItem is Account selected)
            {
                if (!AccountService.CanSave) { ShowAccountStorageStatus(); return; }
                var edited = JsonSerializer.Deserialize(JsonSerializer.Serialize(selected, StartupJson.Default.Account), StartupJson.Default.Account)!;
                edited.AnnualCs = selected.AnnualCs;
                edited.SelectedQueue = selected.SelectedQueue;
                string region = _selectedRegion;
                edited.AccountName = txtAccountLogin.Text;
                edited.UpdateRiotId(txtGameName.Text, txtTagLine.Text, region);
                if (!string.IsNullOrWhiteSpace(txtAccountPassword.Password))
                {
                    edited.EncryptedPassword = EncryptionService.EncryptString(txtAccountPassword.Password);
                }
                if (!string.IsNullOrWhiteSpace(_selectedAvatarPath))
                {
                    edited.AvatarPath = _selectedAvatarPath;
                }
                var updated = _accounts.Select(account => ReferenceEquals(account, selected) ? edited : account).ToList();
                if (!SaveAccounts(updated, notifyUser: true)) return;
                _accounts = updated;
                RefreshAccountLists();
                lbAccounts.SelectedItem = edited;
                UpdateTotalGameStats();
                StartOpponentRankRefresh(force: true);
            }
            else
            {
                System.Windows.MessageBox.Show("Select an account from the list to update.");
            }
        }

        private void btnDeleteAccount_Click(object sender, RoutedEventArgs e)
        {
            if (lbAccounts.SelectedItem is Account selected)
            {
                var updated = _accounts.Where(account => !ReferenceEquals(account, selected)).ToList();
                if (!SaveAccounts(updated, notifyUser: true)) return;
                _accounts = updated;
                RefreshAccountLists();
                UpdateTotalGameStats();
            }
            else
            {
                System.Windows.MessageBox.Show("Select an account from the list to delete.");
            }
        }

        private void lbAccounts_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (lbAccounts.SelectedItem is Account selected)
            {
                txtAccountLogin.Text = selected.AccountName;
                txtGameName.Text = selected.GameName;
                txtTagLine.Text = selected.TagLine;
                txtAccountPassword.Password = string.Empty;

                _selectedAvatarPath = selected.AvatarPath;
                UpdateAvatarPreview(selected.AvatarPath);

                // Sync region back to form + internal state
                string region = (selected.Region ?? string.Empty).Trim().ToLowerInvariant();
                _selectedRegion = region == "euw1" ? "euw1" : "eun1";

                if (btnEUW != null && btnEUNE != null)
                {
                    btnEUW.IsChecked = _selectedRegion == "euw1";
                    btnEUNE.IsChecked = _selectedRegion == "eun1";
                }

            }
        }

        private void UpdateAvatarPreview(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                imgAvatarPreview.Source = null;
                return;
            }

            try
            {
                BitmapImage bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 60;
                bmp.EndInit();
                bmp.Freeze();
                imgAvatarPreview.Source = bmp;
            }
            catch (Exception ex)
            {
                Console.WriteLine("Error loading avatar: " + ex.Message);
                imgAvatarPreview.Source = null;
            }
        }

        private void RefreshAccountLists()
        {
            foreach (Account account in _accounts)
            {
                if (account.SelectedQueue == SelectedStatsQueue) continue;
                account.SelectedQueue = SelectedStatsQueue;
                account.RefreshRankDisplay();
            }
            UIService.RefreshAccountLists(this, _accounts);
            ApplyQuickLoginLayoutPreview();
        }

        private void LoadAccounts()
        {
            _accounts = AccountService.LoadAccounts();
            ShowAccountStorageStatus();
        }

        private bool SaveAccounts(List<Account>? accounts = null, bool notifyUser = false)
        {
            bool saved = AccountService.SaveAccounts(accounts ?? _accounts);
            ShowAccountStorageStatus();
            if (!saved && notifyUser)
                System.Windows.MessageBox.Show(this, AccountService.StorageError ?? "Accounts could not be saved. Reload the account file first.",
                    "Account storage", MessageBoxButton.OK, MessageBoxImage.Error);
            return saved;
        }

        private void ShowAccountStorageStatus()
        {
            string? error = AccountService.StorageError;
            accountStorageNotice.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
            txtAccountStorageStatus.Text = error == null ? "" : error +
                (AccountService.RecoveryPath is { } recovery ? $"\nRecovery copy: {recovery}" : "") +
                (AccountService.CanSave ? "\nCheck the data folder's permissions and free space, then use Add, Save or Delete again. The failed change was not applied." :
                    "\nOpen the data folder, repair or restore accounts.json, then choose Reload accounts.");
            btnReloadAccounts.Visibility = AccountService.CanSave ? Visibility.Collapsed : Visibility.Visible;
            btnAddAccount.IsEnabled = btnUpdateAccount.IsEnabled = btnDeleteAccount.IsEnabled = AccountService.CanSave;
        }

        private void ReloadAccounts_Click(object sender, RoutedEventArgs e)
        {
            LoadAccounts();
            RefreshAccountLists();
            UpdateTotalGameStats();
        }

        private void OpenAccountDataFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(AccountService.DataDirectory);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AccountService.DataDirectory) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(this, ex.Message, "Account data folder", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        #endregion

        #region Login Tab Event Handlers

        private async void AccountCard_MouseDown(object sender, MouseButtonEventArgs e)
        {
            // This method only handles MANAGE ACCOUNTS cards now
            if (sender is Border clickedBorder && clickedBorder.Tag is Account account)
            {
                Console.WriteLine($"Manage account card clicked: {account.GameName}");
                lbAccounts.SelectedItem = account;
            }
        }

        private async void LoginCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button clickedButton && clickedButton.Tag is Account account)
            {
                Console.WriteLine($"🎯 LOGIN card clicked: {account.GameName}");
                await StartLoginAsync(account);
            }
        }

        private async Task StartLoginAsync(Account account)
        {
            if (_isLoginInProgress)
                return;

            _isLoginInProgress = true;
            _loginCts?.Dispose();
            _loginCts = new CancellationTokenSource();
            icLoginAccounts.IsEnabled = false;
            icLoginAccounts.Opacity = 0.72;
            Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;

            try
            {
                SetLoginStatus($"Preparing {account.GameName}…", Color.FromRgb(216, 60, 69), Color.FromRgb(53, 32, 39));

                string password = EncryptionService.DecryptString(account.EncryptedPassword);
                if (string.IsNullOrEmpty(password))
                {
                    SetLoginStatus("Could not decrypt this account", Color.FromRgb(255, 108, 117), Color.FromRgb(58, 29, 34));
                    System.Windows.MessageBox.Show(
                        "The saved password could not be decrypted. Update the account and save its password again.",
                        "Login Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }

                var progress = new Progress<RiotLoginProgress>(loginProgress =>
                {
                    Color indicator = loginProgress.Stage == RiotLoginStage.Completed
                        ? Color.FromRgb(61, 220, 151)
                        : Color.FromRgb(216, 60, 69);
                    SetLoginStatus(loginProgress.Message, indicator, Color.FromRgb(53, 32, 39));
                });

                RiotLoginResult result = await RiotClientAutomationService.LaunchAndLoginAsync(
                    account.AccountName,
                    password,
                    progress,
                    _loginCts.Token,
                    account.Region, account.GameName, account.TagLine);

                if (result.Success)
                {
                    SetLoginStatus(result.AlreadySignedIn ? "Already signed in" : "Sign-in submitted", Color.FromRgb(61, 220, 151), Color.FromRgb(25, 55, 46));
                }
                else
                {
                    SetLoginStatus("Login needs attention", Color.FromRgb(255, 108, 117), Color.FromRgb(58, 29, 34));
                    if (IsLoaded && !_loginCts.IsCancellationRequested)
                    {
                        System.Windows.MessageBox.Show(result.Message, "Login Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in login process: {ex.Message}");
                SetLoginStatus("Login failed", Color.FromRgb(255, 108, 117), Color.FromRgb(58, 29, 34));
            }
            finally
            {
                _isLoginInProgress = false;
                icLoginAccounts.IsEnabled = true;
                icLoginAccounts.Opacity = 1;
                Mouse.OverrideCursor = null;
            }
        }

        private void SetLoginStatus(string message, Color indicatorColor, Color backgroundColor)
        {
            txtLoginStatus.Text = message;
            loginStatusIndicator.Fill = new SolidColorBrush(indicatorColor);
            loginStatusPill.Background = new SolidColorBrush(backgroundColor);
        }

        private async void lbLoginAccounts_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (lbLoginAccounts.SelectedItem is Account account)
            {
                Console.WriteLine($"Double-click login for: {account.GameName}");
                await StartLoginAsync(account);
            }
        }

        private async void btnCheckRank_Click(object sender, RoutedEventArgs e)
        {
            await UpdateAllAccountsAsync();
            RefreshAccountLists();
            UpdateTotalGameStats();
            SaveAccounts();
        }

        #endregion

        #region Update All Accounts
        private async void btnRefreshQuickStats_Click(object sender, RoutedEventArgs e)
        {
            btnRefreshQuickStats.IsEnabled = false;

            try
            {
                await UpdateAllAccountsAsync();
                RefreshAccountLists();
                UpdateTotalGameStats();
                SaveAccounts();
            }
            finally
            {
                btnRefreshQuickStats.IsEnabled = true;
            }
        }
        // Account edits, applying completed lookups and saving the cards share the UI dispatcher.
        private Task UpdateAllAccountsAsync(bool onlyStale = false) =>
            Dispatcher.InvokeAsync<Task>(() =>
            {
                StartOpponentRankRefresh(force: !onlyStale);
                return AccountService.UpdateAllAccountsAsync(_accounts.ToList(), onlyStale);
            }).Task.Unwrap();

        private void UpdateTotalGameStats()
        {
            UIService.UpdateTotalGameStats(this, _accounts, SelectedStatsQueue);
            int synced = _accounts.Count(a => a.QueueRanks.ContainsKey(SelectedStatsQueue));
            rankStatsPage.ToolTip = $"Selected ranked queue · {synced}/{_accounts.Count} accounts synced. Rank totals are for the current ranked period. Greyscreen uses recent client history.";
        }

        #endregion

        #region Riot Client Automation and Settings

        private void TabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.Source == mainTabs && mainTabs.SelectedItem == PerformanceTab)
            {
                if (performanceHost.Content is Controls.PerformanceView view) view.RefreshAccounts();
                else performanceHost.Content = new Controls.PerformanceView(() => _accounts.ToArray(), _lifetimeCts.Token);
                return;
            }
            if (SettingsTab == null || e.Source != mainTabs || mainTabs.SelectedItem != SettingsTab)
                return;

            LoadHotkeySettings();
            UpdateHotkeyDisplay();
            UpdateStartupModeUI();
            InitializeSettingsExtras();
            UpdateSettingsCategory();
            EnsureUpdateService();

            ShowSavedApiKeyStatus();
            _ = RefreshPersistentSettingsAsync();
        }

        private void ShowSavedApiKeyStatus()
        {
            string saved = ApiKeyManager.GetApiKey();
            txtApiKey.Clear();
            txtApiKeyStatus.Text = saved.Length > 0
                ? $"API key saved (ending {saved.Substring(Math.Max(0, saved.Length - 4))}). Enter a new key to replace it."
                : "No API key saved. Enter a key to enable API statistics.";
            btnSaveApiKey.IsEnabled = false;
        }

        private void ApiKey_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (btnSaveApiKey != null) btnSaveApiKey.IsEnabled = ApiKeyManager.IsReplacement(txtApiKey.Text);
        }

        private void btnSaveApiKey_Click(object sender, RoutedEventArgs e)
        {
            string apiKey = txtApiKey.Text.Trim();
            if (!ApiKeyManager.IsReplacement(apiKey)) return;
            if (ApiKeyManager.SaveApiKey(apiKey))
            {
                ShowSavedApiKeyStatus();
                StartOpponentRankRefresh(force: true);
                txtApiKeyStatus.Text = "API key saved successfully. " + txtApiKeyStatus.Text;
            }
            else
            {
                txtApiKeyStatus.Text = "Failed to save the API key. Your previously saved key is unchanged. Try again.";
            }
        }

        private void btnEUW_Checked(object sender, RoutedEventArgs e)
        {
            _selectedRegion = "euw1";
            if (btnEUNE != null)
                btnEUNE.IsChecked = false;
        }

        private void btnEUNE_Checked(object sender, RoutedEventArgs e)
        {
            _selectedRegion = "eun1";
            if (btnEUW != null)
                btnEUW.IsChecked = false;
        }

        private void tglAutoAccept_Checked(object sender, RoutedEventArgs e)
        {
            if (_suppressAutoAcceptEvents)
                return;

            _hotkeySettings.AutoAcceptEnabled = true;
            SaveHotkeySettings();

            tglAutoAccept.Content = "ON";

            if (LCUService.CheckIfLeagueClientIsOpen())
            {
                if (AutoAcceptDeclineGuardService.IsManualDeclineActive)
                {
                    LCUService.StopAutoAccept();
                    autoAcceptStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(244, 201, 93));
                    txtAutoAcceptStatus.Text = "This match was declined. Auto-accept will resume for the next ReadyCheck.";
                }
                else
                {
                    LCUService.StartAutoAccept();
                    autoAcceptStatusIndicator.Fill = new SolidColorBrush(Colors.LimeGreen);
                    txtAutoAcceptStatus.Text = "Auto-accept is active - will accept game matches automatically";
                }
            }
            else
            {
                autoAcceptStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(112, 112, 112));
                txtAutoAcceptStatus.Text = "Auto-accept is enabled and will activate when League Client starts.";
            }
        }

        private void tglAutoAccept_Unchecked(object sender, RoutedEventArgs e)
        {
            if (_suppressAutoAcceptEvents)
                return;

            _hotkeySettings.AutoAcceptEnabled = false;
            SaveHotkeySettings();

            LCUService.StopAutoAccept();
            tglAutoAccept.Content = "OFF";
            autoAcceptStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(112, 112, 112));

            if (LCUService.CheckIfLeagueClientIsOpen())
            {
                txtAutoAcceptStatus.Text = "Auto-accept is inactive. Enable to automatically accept game matches.";
            }
            else
            {
                txtAutoAcceptStatus.Text = "League Client is not running. Start League of Legends to use auto-accept.";
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            // This method is called when the window is truly closing (e.g., after Application.Shutdown() is called).
            // Ensure resources are released here.
            _quickLoginWindow?.Close();
            _waitingStatsTimer?.Stop();
            _waitingTimeMonitor?.Dispose();
            _loginCts?.Cancel();
            _loginCts?.Dispose();
            _lifetimeCts.Cancel();
            _lifetimeCts.Dispose();
            _hotkeyService?.Dispose(); 
            _notifyIcon?.Dispose(); 
            
            // Cleanup update service events
            if (_updateService != null)
            {
                _updateService.UpdateAvailable -= OnUpdateAvailable;
                _updateService.UpdateProgressChanged -= OnUpdateProgressChanged;
                _updateService.Dispose();
            }
            
            LCUService.StopAutoAccept();
            AutoAcceptDeclineGuardService.Stop();
            _remotePickServerService.Stop();
            StopAutoPickMonitor();
            base.OnClosed(e);
        }

        private async Task MonitorLeagueClientAsync(CancellationToken cancellationToken)
        {
            (bool Open, bool Enabled, bool Declined, bool Active)? previousUi = null;
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    bool isLeagueOpen = LCUService.CheckIfLeagueClientIsOpen();

                    var currentUi = (isLeagueOpen, _hotkeySettings.AutoAcceptEnabled, AutoAcceptDeclineGuardService.IsManualDeclineActive, LCUService.IsAutoAcceptActive);
                    if (previousUi != currentUi)
                    {
                        previousUi = currentUi;
                        // Avoid repeating WPF property changes and allocations while idle in the tray.
                        await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                        {
                            _suppressAutoAcceptEvents = true;
                            try
                            {
                                tglAutoAccept.IsEnabled = isLeagueOpen;
                                tglAutoAccept.IsChecked = _hotkeySettings.AutoAcceptEnabled;
                                tglAutoAccept.Content = _hotkeySettings.AutoAcceptEnabled ? "ON" : "OFF";

                                if (isLeagueOpen)
                                {
                                    if (_hotkeySettings.AutoAcceptEnabled &&
                                        !AutoAcceptDeclineGuardService.IsManualDeclineActive)
                                    {
                                        LCUService.StartAutoAccept();
                                        autoAcceptStatusIndicator.Fill = new SolidColorBrush(Colors.LimeGreen);
                                        txtAutoAcceptStatus.Text = "Auto-accept is active - will accept game matches automatically";
                                    }
                                    else if (AutoAcceptDeclineGuardService.IsManualDeclineActive)
                                    {
                                        LCUService.StopAutoAccept();
                                        autoAcceptStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(244, 201, 93));
                                        txtAutoAcceptStatus.Text = "This match was declined. Auto-accept will resume for the next ReadyCheck.";
                                    }
                                    else
                                    {
                                        LCUService.StopAutoAccept();
                                        autoAcceptStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(112, 112, 112));
                                        txtAutoAcceptStatus.Text = "Auto-accept is inactive. Enable to automatically accept game matches.";
                                    }
                                }
                                else
                                {
                                    LCUService.StopAutoAccept();
                                    autoAcceptStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(112, 112, 112));
                                    txtAutoAcceptStatus.Text = _hotkeySettings.AutoAcceptEnabled
                                        ? "Auto-accept is enabled and will activate when League Client starts."
                                        : "League Client is not running. Start League of Legends to use auto-accept.";
                                }
                            }
                            finally
                            {
                                _suppressAutoAcceptEvents = false;
                            }
                        });
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Error monitoring League client: " + ex.Message);
                }

                await Task.Delay(5000, cancellationToken);
            }
        }

        #endregion

        private AutoPickSettings _autoPickSettings = new AutoPickSettings();
        public AutoPickSettings AutoPickSettings => _autoPickSettings;

        private BitmapImage? _primaryChampionImage;
        public BitmapImage? PrimaryChampionImage
        {
            get { return _primaryChampionImage; }
            set
            {
                _primaryChampionImage = value;
                OnPropertyChanged(nameof(PrimaryChampionImage));
            }
        }

        private string _primaryChampionName = "Select Champion";
        public string PrimaryChampionName
        {
            get { return _primaryChampionName; }
            set
            {
                _primaryChampionName = value;
                OnPropertyChanged(nameof(PrimaryChampionName));
            }
        }

        // Add similar properties for SecondaryChampionImage, SecondaryChampionName, 
        // BanChampionImage, BanChampionName, Spell1Image, Spell1Name, Spell2Image, Spell2Name

        // INotifyPropertyChanged implementation
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        // Event handlers for UI controls
        private void primaryChampCard_MouseDown(object sender, MouseButtonEventArgs e)
        {
            SelectChampion(true, "Select Primary Champion", (champion) =>
            {
                try
                {
                    // Save to settings
                    _autoPickSettings.PickChampionId = champion.Id;
                    _autoPickSettings.PickChampionName = champion.Name;

                    // Update UI properties
                    PrimaryChampionName = champion.Name;
                    PrimaryChampionImage = champion.Image;

                    // Update the card directly
                    UpdateChampionCard(primaryChampCard, champion.Name, champion.Image);

                    SaveAutoPickSettings();

                    // Log for debugging
                    Console.WriteLine($"Updated primary champion: {champion.Name}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error setting champion: {ex.Message}");
                    System.Windows.MessageBox.Show($"Error setting champion: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            });
        }

        private void secondaryChampCard_MouseDown(object sender, MouseButtonEventArgs e)
        {
            SelectChampion(true, "Select Secondary Champion", (champion) =>
            {
                _autoPickSettings.SecondaryChampionId = champion.Id;
                _autoPickSettings.SecondaryChampionName = champion.Name;
                SecondaryChampionName = champion.Name;
                SecondaryChampionImage = champion.Image;
                UpdateChampionCard(secondaryChampCard, champion.Name, champion.Image);
                SaveAutoPickSettings();
            });
        }
        private void UpdateChampionCard(Border card, string championName, BitmapImage championImage)
        {
            // Find the Image and TextBlock in the card
            Image imageControl = null;
            TextBlock textBlock = null;

            // Check if the card has children
            if (VisualTreeHelper.GetChildrenCount(card) > 0)
            {
                // Get the first child (should be a Grid)
                var child = VisualTreeHelper.GetChild(card, 0);

                if (child is Grid grid)
                {
                    // Now loop through the grid children
                    foreach (var gridChild in grid.Children)
                    {
                        if (gridChild is Image img)
                            imageControl = img;
                        else if (gridChild is TextBlock txt)
                            textBlock = txt;
                    }
                }
            }

            // Update directly
            if (imageControl != null)
                imageControl.Source = championImage;

            if (textBlock != null)
                textBlock.Text = championName;
        }
        private void banChampCard_MouseDown(object sender, MouseButtonEventArgs e)
        {
            SelectChampion(true, "Select Champion to Ban", (champion) =>
            {
                _autoPickSettings.BanChampionId = champion.Id;
                _autoPickSettings.BanChampionName = champion.Name;
                BanChampionName = champion.Name;
                BanChampionImage = champion.Image;
                UpdateChampionCard(banChampCard, champion.Name, champion.Image);
                SaveAutoPickSettings();
            });
        }

        private void spell1Card_MouseDown(object sender, MouseButtonEventArgs e)
        {
            SelectChampion(false, "Select Summoner Spell 1", (spell) =>
            {
                _autoPickSettings.SummonerSpell1Id = spell.Id;
                _autoPickSettings.SummonerSpell1Name = spell.Name;
                Spell1Name = spell.Name;
                Spell1Image = spell.Image;
                UpdateChampionCard(spell1Card, spell.Name, spell.Image);
                SaveAutoPickSettings();
            });
        }

        private void spell2Card_MouseDown(object sender, MouseButtonEventArgs e)
        {
            SelectChampion(false, "Select Summoner Spell 2", (spell) =>
            {
                _autoPickSettings.SummonerSpell2Id = spell.Id;
                _autoPickSettings.SummonerSpell2Name = spell.Name;
                Spell2Name = spell.Name;
                Spell2Image = spell.Image;
                UpdateChampionCard(spell2Card, spell.Name, spell.Image);
                SaveAutoPickSettings();
            });
        }

        private void SelectChampion(bool isChampionSelect, string title, Action<dynamic> onSelect)
        {
            var window = new ChampionSelectWindow(isChampionSelect, title)
            {
                Owner = this
            };

            if (window.ShowDialog() == true && window.SelectedItem != null)
            {
                onSelect(window.SelectedItem);
            }
        }

        // Settings handlers
        private void chkAutoPickEnabled_Checked(object sender, RoutedEventArgs e)
        {
            _autoPickSettings.AutoPickEnabled = true;
            SaveAutoPickSettings();

            // Start the champion select monitor
            StartAutoPickMonitor();
        }

        private void chkAutoPickEnabled_Unchecked(object sender, RoutedEventArgs e)
        {
            _autoPickSettings.AutoPickEnabled = false;
            SaveAutoPickSettings();

            // Stop the champion select monitor if other features are also disabled
            if (!_autoPickSettings.AutoBanEnabled && !_autoPickSettings.AutoSpellsEnabled)
            {
                StopAutoPickMonitor();
            }
        }

        // Add similar handlers for other checkboxes and settings

        // Delay adjustment handlers
        private void btnIncreaseHoverDelay_Click(object sender, RoutedEventArgs e)
        {
            int delay = int.Parse(txtPickHoverDelay.Text);
            delay += 100;
            txtPickHoverDelay.Text = delay.ToString();
            _autoPickSettings.PickHoverDelayMs = delay;
            SaveAutoPickSettings();
        }

        private void btnDecreaseHoverDelay_Click(object sender, RoutedEventArgs e)
        {
            int delay = int.Parse(txtPickHoverDelay.Text);
            delay = Math.Max(0, delay - 100);
            txtPickHoverDelay.Text = delay.ToString();
            _autoPickSettings.PickHoverDelayMs = delay;
            SaveAutoPickSettings();
        }

        // Add similar handlers for other delay buttons

        // Auto-pick monitoring logic
        private CancellationTokenSource? _autoPickCts;

        private void StartAutoPickMonitor()
        {
            if (_autoPickCts != null)
                return;

            _autoPickCts = new CancellationTokenSource();
            Task.Run(() => MonitorChampionSelectAsync(_autoPickCts.Token));
        }

        private void StopAutoPickMonitor()
        {
            _autoPickCts?.Cancel();
            _autoPickCts?.Dispose();
            _autoPickCts = null;
        }

        private async Task MonitorChampionSelectAsync(CancellationToken cancellationToken)
        {
            bool pickSelectedInCurrentSession = false;
            bool banSelectedInCurrentSession = false;
            bool spellsSelectedInCurrentSession = false;
            string currentChatRoom = "";

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    if (!LCUService.IsLeagueOpen || !LCUService.CheckIfLeagueClientIsOpen())
                    {
                        await Task.Delay(2000, cancellationToken);
                        continue;
                    }

                    string gamePhase = await LCUService.GetCurrentGamePhaseAsync();

                    if (gamePhase == "ChampSelect")
                    {
                        // Handle champion select actions
                        var result = await HandleChampionSelectAsync(
                            pickSelectedInCurrentSession,
                            banSelectedInCurrentSession,
                            spellsSelectedInCurrentSession,
                            currentChatRoom, cancellationToken);

                        // Update local variables with the returned values
                        pickSelectedInCurrentSession = result.pickSelected;
                        banSelectedInCurrentSession = result.banSelected;
                        spellsSelectedInCurrentSession = result.spellsSelected;
                        currentChatRoom = result.chatRoom;
                        await Task.Delay(500, cancellationToken);
                    }
                    else
                    {
                        // Reset flags when we're not in champion select
                        pickSelectedInCurrentSession = false;
                        banSelectedInCurrentSession = false;
                        spellsSelectedInCurrentSession = false;
                        currentChatRoom = "";

                        await Task.Delay(2000, cancellationToken);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Cancellation requested
                    break;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error in champion select monitor: {ex.Message}");
                    await Task.Delay(2000, cancellationToken);
                }
            }
        }

        private async Task<(bool pickSelected, bool banSelected, bool spellsSelected, string chatRoom)> HandleChampionSelectAsync(
    bool pickSelectedInCurrentSession,
    bool banSelectedInCurrentSession,
    bool spellsSelectedInCurrentSession,
    string currentChatRoom, CancellationToken cancellationToken)
        {
            try
            {
                // Get champion select session info
                string[] champSelectSession = LCUService.ClientRequest("GET", "lol-champ-select/v1/session");
                if (champSelectSession[0] != "200")
                    return (pickSelectedInCurrentSession, banSelectedInCurrentSession, spellsSelectedInCurrentSession, currentChatRoom);

                // Check if this is a new champion select session
                string chatRoomId = "";
                using (JsonDocument doc = JsonDocument.Parse(champSelectSession[1]))
                {
                    if (doc.RootElement.TryGetProperty("chatDetails", out var chatDetails) &&
                        chatDetails.TryGetProperty("multiUserChatId", out var multiUserChatId))
                    {
                        chatRoomId = multiUserChatId.GetString();
                    }
                }

                if (currentChatRoom != chatRoomId)
                {
                    // Reset flags for new champion select
                    pickSelectedInCurrentSession = false;
                    banSelectedInCurrentSession = false;
                    spellsSelectedInCurrentSession = false;
                    currentChatRoom = chatRoomId;
                }

                // Handle summoner spells if enabled and not already selected
                if (_autoPickSettings.AutoSpellsEnabled && !spellsSelectedInCurrentSession)
                {
                    if (_autoPickSettings.SummonerSpell1Id > 0)
                    {
                        bool success = LCUService.SelectSummonerSpell(_autoPickSettings.SummonerSpell1Id, 1);
                        if (success)
                            Console.WriteLine("Selected summoner spell 1");
                    }

                    if (_autoPickSettings.SummonerSpell2Id > 0)
                    {
                        bool success = LCUService.SelectSummonerSpell(_autoPickSettings.SummonerSpell2Id, 2);
                        if (success)
                            Console.WriteLine("Selected summoner spell 2");
                    }

                    spellsSelectedInCurrentSession = true;
                }

                // Check if it's our turn to pick or ban
                var (isMyTurn, actId, actionType) = await LCUService.GetChampSelectTurnAsync();

                if (isMyTurn)
                {
                    if (actionType == "pick" && _autoPickSettings.AutoPickEnabled && !pickSelectedInCurrentSession)
                    {
                        pickSelectedInCurrentSession = await HandlePickAsync(actId, cancellationToken);
                    }
                    else if (actionType == "ban" && _autoPickSettings.AutoBanEnabled && !banSelectedInCurrentSession)
                    {
                        await HandleBanAsync(actId);
                        banSelectedInCurrentSession = true;
                    }
                }

                return (pickSelectedInCurrentSession, banSelectedInCurrentSession, spellsSelectedInCurrentSession, currentChatRoom);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error handling champion select: {ex.Message}");
                return (pickSelectedInCurrentSession, banSelectedInCurrentSession, spellsSelectedInCurrentSession, currentChatRoom);
            }
        }

        private async Task<bool> HandlePickAsync(string actId, CancellationToken cancellationToken)
        {
            try
            {
                return await AutoPickService.PickAsync(_autoPickSettings, actId,
                    (championId, actionId, complete) => LCUService.SelectChampion(championId, actionId, complete), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                Console.WriteLine($"Error handling pick: {ex.Message}");
                return false;
            }
        }

        private async Task HandleBanAsync(string actId)
        {
            try
            {
                // Hover ban after delay
                if (_autoPickSettings.BanHoverDelayMs > 0)
                    await Task.Delay(_autoPickSettings.BanHoverDelayMs);

                if (_autoPickSettings.BanChampionId > 0)
                {
                    bool hoverSuccess = LCUService.SelectChampion(_autoPickSettings.BanChampionId, actId);
                    Console.WriteLine($"Hovering ban: {hoverSuccess}");

                    // Lock in ban
                    if (_autoPickSettings.InstantBan)
                    {
                        bool lockSuccess = LCUService.SelectChampion(_autoPickSettings.BanChampionId, actId, true);
                        Console.WriteLine($"Locking in ban: {lockSuccess}");
                    }
                    else if (_autoPickSettings.BanLockDelayMs > 0)
                    {
                        await Task.Delay(_autoPickSettings.BanLockDelayMs);
                        bool lockSuccess = LCUService.SelectChampion(_autoPickSettings.BanChampionId, actId, true);
                        Console.WriteLine($"Locking in ban after delay: {lockSuccess}");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error handling ban: {ex.Message}");
            }
        }

        // Load and save auto-pick settings
        private void LoadAutoPickSettings()
        {
            try
            {
                string filePath = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    BuildChannel.DataDirectoryName, "autopick_settings.json");

                if (System.IO.File.Exists(filePath))
                {
                    string json = System.IO.File.ReadAllText(filePath);
                    _autoPickSettings = JsonSerializer.Deserialize<AutoPickSettings>(json) ?? new AutoPickSettings();

                    // Update UI
                    UpdateAutoPickUI();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading auto-pick settings: {ex.Message}");
            }
        }

        private void SaveAutoPickSettings()
        {
            try
            {
                string directory = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    BuildChannel.DataDirectoryName);

                if (!System.IO.Directory.Exists(directory))
                    System.IO.Directory.CreateDirectory(directory);

                string filePath = System.IO.Path.Combine(directory, "autopick_settings.json");
                string json = JsonSerializer.Serialize(_autoPickSettings, new JsonSerializerOptions { WriteIndented = true });
                System.IO.File.WriteAllText(filePath, json);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error saving auto-pick settings: {ex.Message}");
            }
        }
        private void UpdateAutoPickUI()
        {
            // Update checkboxes
            chkAutoPickEnabled.IsChecked = _autoPickSettings.AutoPickEnabled;
            chkAutoBanEnabled.IsChecked = _autoPickSettings.AutoBanEnabled;
            chkAutoSpellsEnabled.IsChecked = _autoPickSettings.AutoSpellsEnabled;
            chkInstantLock.IsChecked = _autoPickSettings.InstantLock;
            chkInstantBan.IsChecked = _autoPickSettings.InstantBan;

            // Update delay inputs
            txtPickHoverDelay.Text = _autoPickSettings.PickHoverDelayMs.ToString();
            txtPickLockDelay.Text = _autoPickSettings.PickLockDelayMs.ToString();
            txtBanHoverDelay.Text = _autoPickSettings.BanHoverDelayMs.ToString();
            txtBanLockDelay.Text = _autoPickSettings.BanLockDelayMs.ToString();

            // Restore the saved selections for the auto-pick monitor.
            PrimaryChampionName = string.IsNullOrEmpty(_autoPickSettings.PickChampionName) ?
                "Select Champion" : _autoPickSettings.PickChampionName;

            SecondaryChampionName = string.IsNullOrEmpty(_autoPickSettings.SecondaryChampionName) ?
                "Select Champion" : _autoPickSettings.SecondaryChampionName;

            BanChampionName = string.IsNullOrEmpty(_autoPickSettings.BanChampionName) ?
                "Select Champion" : _autoPickSettings.BanChampionName;

            Spell1Name = string.IsNullOrEmpty(_autoPickSettings.SummonerSpell1Name) ?
                "Select Spell" : _autoPickSettings.SummonerSpell1Name;

            Spell2Name = string.IsNullOrEmpty(_autoPickSettings.SummonerSpell2Name) ?
                "Select Spell" : _autoPickSettings.SummonerSpell2Name;
        }

        private BitmapImage? _secondaryChampionImage;
        public BitmapImage? SecondaryChampionImage
        {
            get { return _secondaryChampionImage; }
            set
            {
                _secondaryChampionImage = value;
                OnPropertyChanged(nameof(SecondaryChampionImage));
            }
        }

        private string _secondaryChampionName = "Select Champion";
        public string SecondaryChampionName
        {
            get { return _secondaryChampionName; }
            set
            {
                _secondaryChampionName = value;
                OnPropertyChanged(nameof(SecondaryChampionName));
            }
        }

        private BitmapImage? _banChampionImage;
        public BitmapImage? BanChampionImage
        {
            get { return _banChampionImage; }
            set
            {
                _banChampionImage = value;
                OnPropertyChanged(nameof(BanChampionImage));
            }
        }

        private string _banChampionName = "Select Champion";
        public string BanChampionName
        {
            get { return _banChampionName; }
            set
            {
                _banChampionName = value;
                OnPropertyChanged(nameof(BanChampionName));
            }
        }

        private BitmapImage? _spell1Image;
        public BitmapImage? Spell1Image
        {
            get { return _spell1Image; }
            set
            {
                _spell1Image = value;
                OnPropertyChanged(nameof(Spell1Image));
            }
        }

        private string _spell1Name = "Select Spell";
        public string Spell1Name
        {
            get { return _spell1Name; }
            set
            {
                _spell1Name = value;
                OnPropertyChanged(nameof(Spell1Name));
            }
        }

        private BitmapImage? _spell2Image;
        public BitmapImage? Spell2Image
        {
            get { return _spell2Image; }
            set
            {
                _spell2Image = value;
                OnPropertyChanged(nameof(Spell2Image));
            }
        }

        private string _spell2Name = "Select Spell";
        public string Spell2Name
        {
            get { return _spell2Name; }
            set
            {
                _spell2Name = value;
                OnPropertyChanged(nameof(Spell2Name));
            }
        }

        private void btnDecreaseBanHoverDelay_Click(object sender, RoutedEventArgs e)
        {
            int delay = int.Parse(txtBanHoverDelay.Text);
            delay = Math.Max(0, delay - 100);
            txtBanHoverDelay.Text = delay.ToString();
            _autoPickSettings.BanHoverDelayMs = delay;
            SaveAutoPickSettings();
        }

        private void btnIncreaseBanHoverDelay_Click(object sender, RoutedEventArgs e)
        {
            int delay = int.Parse(txtBanHoverDelay.Text);
            delay += 100;
            txtBanHoverDelay.Text = delay.ToString();
            _autoPickSettings.BanHoverDelayMs = delay;
            SaveAutoPickSettings();
        }

        private void btnDecreaseBanLockDelay_Click(object sender, RoutedEventArgs e)
        {
            int delay = int.Parse(txtBanLockDelay.Text);
            delay = Math.Max(0, delay - 100);
            txtBanLockDelay.Text = delay.ToString();
            _autoPickSettings.BanLockDelayMs = delay;
            SaveAutoPickSettings();
        }

        private void btnIncreaseBanLockDelay_Click(object sender, RoutedEventArgs e)
        {
            int delay = int.Parse(txtBanLockDelay.Text);
            delay += 100;
            txtBanLockDelay.Text = delay.ToString();
            _autoPickSettings.BanLockDelayMs = delay;
            SaveAutoPickSettings();
        }

        private void btnDecreaseLockDelay_Click(object sender, RoutedEventArgs e)
        {
            int delay = int.Parse(txtPickLockDelay.Text);
            delay = Math.Max(0, delay - 100);
            txtPickLockDelay.Text = delay.ToString();
            _autoPickSettings.PickLockDelayMs = delay;
            SaveAutoPickSettings();
        }

        private void btnIncreaseLockDelay_Click(object sender, RoutedEventArgs e)
        {
            int delay = int.Parse(txtPickLockDelay.Text);
            delay += 100;
            txtPickLockDelay.Text = delay.ToString();
            _autoPickSettings.PickLockDelayMs = delay;
            SaveAutoPickSettings();
        }

        private void chkAutoBanEnabled_Checked(object sender, RoutedEventArgs e)
        {
            _autoPickSettings.AutoBanEnabled = true;
            SaveAutoPickSettings();

            // Start the champion select monitor
            StartAutoPickMonitor();
        }

        private void chkAutoBanEnabled_Unchecked(object sender, RoutedEventArgs e)
        {
            _autoPickSettings.AutoBanEnabled = false;
            SaveAutoPickSettings();

            // Stop the champion select monitor if other features are also disabled
            if (!_autoPickSettings.AutoPickEnabled && !_autoPickSettings.AutoSpellsEnabled)
            {
                StopAutoPickMonitor();
            }
        }

        private void chkAutoSpellsEnabled_Checked(object sender, RoutedEventArgs e)
        {
            _autoPickSettings.AutoSpellsEnabled = true;
            SaveAutoPickSettings();

            // Start the champion select monitor
            StartAutoPickMonitor();
        }

        private void chkAutoSpellsEnabled_Unchecked(object sender, RoutedEventArgs e)
        {
            _autoPickSettings.AutoSpellsEnabled = false;
            SaveAutoPickSettings();

            // Stop the champion select monitor if other features are also disabled
            if (!_autoPickSettings.AutoPickEnabled && !_autoPickSettings.AutoBanEnabled)
            {
                StopAutoPickMonitor();
            }
        }

        private void chkInstantLock_Checked(object sender, RoutedEventArgs e)
        {
            _autoPickSettings.InstantLock = true;
            SaveAutoPickSettings();
        }

        private void chkInstantLock_Unchecked(object sender, RoutedEventArgs e)
        {
            _autoPickSettings.InstantLock = false;
            SaveAutoPickSettings();
        }

        private void chkInstantBan_Checked(object sender, RoutedEventArgs e)
        {
            _autoPickSettings.InstantBan = true;
            SaveAutoPickSettings();
        }

        private void chkInstantBan_Unchecked(object sender, RoutedEventArgs e)
        {
            _autoPickSettings.InstantBan = false;
            SaveAutoPickSettings();
        }

        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // Check if the window is actually closing or just being hidden
            if (this.IsVisible) // Or any other condition that implies it's not a true exit
            {
                e.Cancel = true; // Prevent the window from closing
                _notifyIcon ??= CreateNotifyIcon();
                _notifyIcon.Visible = true;
                this.Hide();
                Console.WriteLine("MainWindow_Closing: Hid to system tray.");
            }
            else
            {
                // This means the application is actually exiting (e.g., via tray menu)
                Console.WriteLine("MainWindow_Closing: Application is exiting.");
                _hotkeyService?.Dispose();
                if (_notifyIcon != null)
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                    _notifyIcon = null;
                }
                // No System.Windows.Application.Current.Shutdown(); here, 
                // as it will be called by the ExitApplication method or by WPF itself on natural shutdown.
            }
        }

        private void LoadHotkeySettings()
        {
            try
            {
                if (File.Exists(_hotkeySettingsFilePath))
                {
                    string json = File.ReadAllText(_hotkeySettingsFilePath);
                    if (string.IsNullOrWhiteSpace(json))
                    {
                        Console.WriteLine("Hotkey settings file is empty. Using defaults and will save them.");
                        _hotkeySettings = new HotkeySettings(); // Use defaults
                        _hotkeySettings.Modifier = GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT;
                        // RunOnStartup is false by default
                        // Save settings to create a valid file for next time.
                        SaveHotkeySettings(); 
                    }
                    else
                    {
                        var loadedSettings = JsonSerializer.Deserialize(json, StartupJson.Default.HotkeySettings);
                        if (loadedSettings != null)
                        {
                            _hotkeySettings = loadedSettings;
                            // Ensure modifier is always Ctrl + Alt, overriding any saved modifier value for simplicity
                            _hotkeySettings.Modifier = GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT;
                        }
                        else // Deserialization returned null (e.g. invalid JSON content like "null" string)
                        {
                            Console.WriteLine("Failed to deserialize hotkey settings (returned null). Using defaults for this session. Original file NOT overwritten.");
                            _hotkeySettings = new HotkeySettings(); // Use defaults
                            _hotkeySettings.Modifier = GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT;
                            // RunOnStartup is false by default
                            // DO NOT SAVE here to avoid overwriting a potentially recoverable file
                        }
                    }
                }
                else // File does not exist
                {
                    Console.WriteLine("Hotkey settings file not found. Using defaults and creating a new file.");
                    _hotkeySettings = new HotkeySettings(); // Use defaults if file doesn't exist
                    _hotkeySettings.Modifier = GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT;
                    // RunOnStartup is false by default
                    SaveHotkeySettings(); // Save to create the file
                }
            }
            catch (JsonException jsonEx)
            {
                Console.WriteLine($"Error deserializing hotkey settings (JsonException): {jsonEx.Message}. Using defaults for this session. Original file NOT overwritten.");
                _hotkeySettings = new HotkeySettings(); 
                _hotkeySettings.Modifier = GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT;
                // RunOnStartup is false by default
                // DO NOT SAVE here to avoid overwriting a potentially recoverable file
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Generic error loading hotkey settings: {ex.Message}. Using defaults for this session. Original file NOT overwritten.");
                _hotkeySettings = new HotkeySettings(); 
                _hotkeySettings.Modifier = GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT;
                // RunOnStartup is false by default
                 // DO NOT SAVE here to avoid overwriting a potentially recoverable file
            }
            if (_hotkeySettings.PreferredFlashSlot is not (1 or 2))
                _hotkeySettings.PreferredFlashSlot = 2;
            _hotkeySettings.GameStartAlertRepeatCount = ClampGameStartAlertRepeatCount(_hotkeySettings.GameStartAlertRepeatCount);
            _hotkeySettings.StartupMode = StartupManager.CurrentMode;
            _hotkeySettings.RunOnStartup = _hotkeySettings.StartupMode == StartupMode.WindowsSignIn;
            // UI updates are now handled by the caller (e.g., constructor or TabControl_SelectionChanged)
        }

        private void SaveHotkeySettings()
        {
            try
            {
                _hotkeySettings.Modifier = GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT;
                string keyChar = txtHotkeyKey.Text.ToUpper();
                if (!string.IsNullOrEmpty(keyChar) && keyChar.Length == 1)
                {
                    _hotkeySettings.VirtualKey = GlobalHotkeyService.GetVirtualKeyCode(keyChar[0]);
                }
                else
                {
                    _hotkeySettings.VirtualKey = GlobalHotkeyService.VK_L;
                    txtHotkeyKey.Text = "L"; 
                }
                _hotkeySettings.DisplayName = $"Ctrl + Alt + {txtHotkeyKey.Text.ToUpper()}";
                // RunOnStartup is already set in _hotkeySettings by its toggle's event handler

                string json = JsonSerializer.Serialize(_hotkeySettings, StartupJson.Default.HotkeySettings);
                Directory.CreateDirectory(Path.GetDirectoryName(_hotkeySettingsFilePath)!); 
                File.WriteAllText(_hotkeySettingsFilePath, json);
                Console.WriteLine($"Settings saved: Hotkey={_hotkeySettings.DisplayName}, RunOnStartup={_hotkeySettings.RunOnStartup}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error saving settings: {ex.Message}");
                System.Windows.MessageBox.Show($"Error saving settings: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void UpdateHotkeyDisplay()
        {
            // Ensure UI elements are available before trying to update them.
            // This is important if called early in startup.
            if (txtHotkeyKey == null || lblCurrentHotkey == null) 
            {
                Console.WriteLine("UpdateHotkeyDisplay: UI elements not ready yet.");
                return;
            }

            string keyChar = GlobalHotkeyService.GetKeyFromVirtualCode(_hotkeySettings.VirtualKey);
            if (string.IsNullOrEmpty(keyChar) || _hotkeySettings.VirtualKey == 0) 
            {
                keyChar = "L"; 
                _hotkeySettings.VirtualKey = GlobalHotkeyService.VK_L; 
            }
            txtHotkeyKey.Text = keyChar;
            lblCurrentHotkey.Text = $"Current Hotkey: Ctrl + Alt + {keyChar}";
            _hotkeySettings.DisplayName = lblCurrentHotkey.Text.Replace("Current Hotkey: ", "");
            Console.WriteLine($"Hotkey display updated: {_hotkeySettings.DisplayName}");
        }

        private void UpdateStartupModeUI()
        {
            if (startupModeSelector == null) return;
            _hotkeySettings.StartupMode = StartupManager.CurrentMode;
            _hotkeySettings.RunOnStartup = _hotkeySettings.StartupMode == StartupMode.WindowsSignIn;
            _suppressStartupToggleEvents = true;
            try { startupModeSelector.SelectedValue = _hotkeySettings.StartupMode; }
            finally { _suppressStartupToggleEvents = false; }
            txtStartupHint.Text = StartupManager.LastError ?? (_hotkeySettings.StartupMode switch
            {
                StartupMode.WindowsSignIn => "Open Riot Auto Login when you sign in to Windows.",
                StartupMode.RiotClient => "A small background watcher starts at Windows sign-in and opens the app with Riot Client.",
                _ => "Open the app yourself. No startup watcher runs."
            });
        }

        private void btnSaveHotkey_Click(object sender, RoutedEventArgs e)
        {
            string newKey = txtHotkeyKey.Text.ToUpper();
            if (string.IsNullOrEmpty(newKey) || newKey.Length > 1 || !char.IsLetterOrDigit(newKey[0]))
            {
                System.Windows.MessageBox.Show("Please enter a single valid letter or digit for the hotkey.", "Invalid Hotkey", MessageBoxButton.OK, MessageBoxImage.Warning);
                txtHotkeyKey.Text = GlobalHotkeyService.GetKeyFromVirtualCode(_hotkeySettings.VirtualKey); 
                return;
            }

            uint newVirtualKey = GlobalHotkeyService.GetVirtualKeyCode(newKey[0]);
            uint fixedModifier = GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT;

            _hotkeyService?.Unregister();

            _hotkeySettings.Modifier = fixedModifier;
            _hotkeySettings.VirtualKey = newVirtualKey;
            _hotkeySettings.DisplayName = $"Ctrl + Alt + {newKey}";

            if (_hotkeyService != null)
            {
                bool registered = _hotkeyService.Register(_hotkeySettings.Modifier, _hotkeySettings.VirtualKey);
                if (registered)
                {
                    Console.WriteLine($"New hotkey registered: {_hotkeySettings.DisplayName}");
                    SaveHotkeySettings(); 
                    UpdateHotkeyDisplay(); 
                    System.Windows.MessageBox.Show($"Hotkey updated to: {_hotkeySettings.DisplayName}", "Hotkey Saved", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    Console.WriteLine($"Failed to register new hotkey: {_hotkeySettings.DisplayName}.");
                    LoadHotkeySettings(); 
                    InitializeHotkeyService(); 
                    System.Windows.MessageBox.Show($"Failed to register hotkey: Ctrl + Alt + {newKey}. It might be in use. Reverted to previous or default.", "Hotkey Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else
            {
                Console.WriteLine("Hotkey service is null. Cannot save or register hotkey.");
                 System.Windows.MessageBox.Show("Hotkey service is not available. Cannot save hotkey.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void StartupMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressStartupToggleEvents || !IsLoaded || startupModeSelector.SelectedValue is not StartupMode mode) return;
            bool saved = StartupManager.TrySetMode(mode);
            string? error = StartupManager.LastError;
            UpdateStartupModeUI();
            if (saved) SaveHotkeySettings();
            else txtStartupHint.Text = "Could not change automatic startup: " + error;
        }

        private void txtHotkeyKey_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            // Allow only a single alphanumeric character
            if (e.Text.Length == 1 && char.IsLetterOrDigit(e.Text[0]))
            {
                // If TextBox already has text, replace it (effectively ensuring only one char)
                if (txtHotkeyKey.Text.Length > 0)
                {
                    txtHotkeyKey.Text = ""; 
                }
                // e.Handled will be false, allowing the input
            }
            else
            {
                e.Handled = true; // Disallow input
            }
        }
        private void btnMaximize_Click(object sender, RoutedEventArgs e) => ToggleWindowSize();
        private void ToggleWindowSize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void DragHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ClickCount == 2) { ToggleWindowSize(); e.Handled = true; }
                else if (e.ButtonState == MouseButtonState.Pressed)
                {
                    if (WindowState == WindowState.Maximized)
                    {
                        double fraction = e.GetPosition(this).X / ActualWidth;
                        var screen = PointToScreen(e.GetPosition(this));
                        var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                        var point = transform.Transform(screen);
                        WindowState = WindowState.Normal;
                        Left = point.X - RestoreBounds.Width * fraction; Top = point.Y - 36;
                    }
                    DragMove();
                }
            }
            catch
            {
                // ignore drag exceptions
            }
        }

        private void SetAutoAcceptUiPendingClientCheck()
        {
            _suppressAutoAcceptEvents = true;
            try
            {
                tglAutoAccept.IsChecked = _hotkeySettings.AutoAcceptEnabled;
                tglAutoAccept.Content = _hotkeySettings.AutoAcceptEnabled ? "ON" : "OFF";
                tglAutoAccept.IsEnabled = false;
                autoAcceptStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(112, 112, 112));
                txtAutoAcceptStatus.Text = "Checking League Client in the background…";
            }
            finally
            {
                _suppressAutoAcceptEvents = false;
            }
        }
        private async void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // Enable Enter key for quick login when an account is selected
            if (e.Key == Key.Enter && lbLoginAccounts?.SelectedItem is Account account)
            {
                Console.WriteLine($"Enter key pressed for login: {account.GameName}");
                await StartLoginAsync(account);
                e.Handled = true;
            }
        }

    }
}
