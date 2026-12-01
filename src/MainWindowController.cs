using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PingRoster
{
    /// <summary>
    /// Coordinates the WPF main window loaded from embedded XAML, manages live
    /// validation, throttles high-throughput scan updates onto the UI thread,
    /// and handles filtering, re-pinging, clipboard copy, and CSV export.
    /// </summary>
    public sealed class MainWindowController
    {
        // Windows 11 DWM attributes used to enforce a light caption bar matching the UI canvas.
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;
        private const int DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly Window _window;
        private readonly NetworkScanner _scanner = new NetworkScanner();

        private readonly TextBox _txtIpInput;
        private readonly Border _badgeTargetCount;
        private readonly TextBlock _txtTargetCount;
        private readonly Button _btnStartStop;
        private readonly System.Windows.Shapes.Path _iconStartStop;
        private readonly TextBlock _txtStartStop;
        private readonly Button _btnClear;
        private readonly Button _btnDetectLocal;
        private readonly Border _bannerError;
        private readonly TextBlock _txtErrorMessage;

        private readonly ComboBox _cmbTimeout;
        private readonly ComboBox _cmbConcurrency;
        private readonly ComboBox _cmbRetries;
        private readonly CheckBox _chkResolveHostname;
        private readonly CheckBox _chkShowOffline;

        private readonly TextBlock _txtStatScanned;
        private readonly TextBlock _txtStatOnline;
        private readonly TextBlock _txtStatOffline;
        private readonly TextBlock _txtStatAvgLatency;

        private readonly Grid _panelProgress;
        private readonly TextBlock _txtProgressStatus;
        private readonly TextBlock _txtProgressPercent;
        private readonly ProgressBar _scanProgressBar;

        private readonly TextBlock _txtTableTitle;
        private readonly TextBlock _txtVisibleCount;
        private readonly TextBox _txtSearch;
        private readonly Button _btnCopyIps;
        private readonly Button _btnExportCsv;
        private readonly DataGrid _resultsGrid;
        private readonly StackPanel _emptyStatePanel;
        private readonly TextBlock _txtEmptyTitle;
        private readonly TextBlock _txtEmptySubtitle;

        private readonly MenuItem _menuCopyIp;
        private readonly MenuItem _menuCopyRow;
        private readonly MenuItem _menuReping;
        private readonly MenuItem _menuOpenHttp;
        private readonly MenuItem _menuOpenHttps;

        private readonly ObservableCollection<PingResultItem> _items = new ObservableCollection<PingResultItem>();
        private readonly ICollectionView _itemsView;
        // O(1) lookup by numeric IPv4 address (accessed exclusively on the UI thread) so
        // delayed DNS/ARP enrichment updates existing rows without scanning the collection.
        private readonly Dictionary<uint, PingResultItem> _itemByIp = new Dictionary<uint, PingResultItem>();

        // Lock-free queues decouple background ping workers from WPF layout updates:
        // _uiPumpTimer drains batches every 50 ms so large /16 scans keep the UI responsive.
        private readonly ConcurrentQueue<HostQueueEntry> _pendingRows = new ConcurrentQueue<HostQueueEntry>();
        private readonly ConcurrentQueue<EnrichQueueEntry> _pendingEnrichments = new ConcurrentQueue<EnrichQueueEntry>();

        private readonly DispatcherTimer _uiPumpTimer;
        private readonly DispatcherTimer _parseDebounceTimer;

        private CancellationTokenSource _scanCts;
        private Stopwatch _scanWatch;
        private bool _isScanning;
        private bool _hasScannedOnce;
        private bool _storeOfflineDuringCurrentScan;

        private int _totalTargets;
        private int _scannedCount;
        private int _onlineCount;
        private int _offlineCount;
        private long _latencySum;
        private int _latencyCount;
        private string _lastCurrentIp = string.Empty;

        private sealed class HostQueueEntry
        {
            public IPAddress Ip;
            public SinglePingOutcome Outcome;
            public string Timestamp;
        }

        private sealed class EnrichQueueEntry
        {
            public uint IpNumeric;
            public string Hostname;
            public string MacAddress;
        }

        public Window Window { get { return _window; } }

        public MainWindowController()
        {
            _window = LoadWindowFromEmbeddedXaml();
            TrySetWindowIcon(_window);

            _txtIpInput = (TextBox)_window.FindName("TxtIpInput");
            _badgeTargetCount = (Border)_window.FindName("BadgeTargetCount");
            _txtTargetCount = (TextBlock)_window.FindName("TxtTargetCount");
            _btnStartStop = (Button)_window.FindName("BtnStartStop");
            _iconStartStop = (System.Windows.Shapes.Path)_window.FindName("IconStartStop");
            _txtStartStop = (TextBlock)_window.FindName("TxtStartStop");
            _btnClear = (Button)_window.FindName("BtnClear");
            _btnDetectLocal = (Button)_window.FindName("BtnDetectLocal");
            _bannerError = (Border)_window.FindName("BannerError");
            _txtErrorMessage = (TextBlock)_window.FindName("TxtErrorMessage");

            _cmbTimeout = (ComboBox)_window.FindName("CmbTimeout");
            _cmbConcurrency = (ComboBox)_window.FindName("CmbConcurrency");
            _cmbRetries = (ComboBox)_window.FindName("CmbRetries");
            _chkResolveHostname = (CheckBox)_window.FindName("ChkResolveHostname");
            _chkShowOffline = (CheckBox)_window.FindName("ChkShowOffline");

            _txtStatScanned = (TextBlock)_window.FindName("TxtStatScanned");
            _txtStatOnline = (TextBlock)_window.FindName("TxtStatOnline");
            _txtStatOffline = (TextBlock)_window.FindName("TxtStatOffline");
            _txtStatAvgLatency = (TextBlock)_window.FindName("TxtStatAvgLatency");

            _panelProgress = (Grid)_window.FindName("PanelProgress");
            _txtProgressStatus = (TextBlock)_window.FindName("TxtProgressStatus");
            _txtProgressPercent = (TextBlock)_window.FindName("TxtProgressPercent");
            _scanProgressBar = (ProgressBar)_window.FindName("ScanProgressBar");

            _txtTableTitle = (TextBlock)_window.FindName("TxtTableTitle");
            _txtVisibleCount = (TextBlock)_window.FindName("TxtVisibleCount");
            _txtSearch = (TextBox)_window.FindName("TxtSearch");
            _btnCopyIps = (Button)_window.FindName("BtnCopyIps");
            _btnExportCsv = (Button)_window.FindName("BtnExportCsv");
            _resultsGrid = (DataGrid)_window.FindName("ResultsGrid");
            _emptyStatePanel = (StackPanel)_window.FindName("EmptyStatePanel");
            _txtEmptyTitle = (TextBlock)_window.FindName("TxtEmptyTitle");
            _txtEmptySubtitle = (TextBlock)_window.FindName("TxtEmptySubtitle");

            _menuCopyIp = (MenuItem)_window.FindName("MenuCopyIp");
            _menuCopyRow = (MenuItem)_window.FindName("MenuCopyRow");
            _menuReping = (MenuItem)_window.FindName("MenuReping");
            _menuOpenHttp = (MenuItem)_window.FindName("MenuOpenHttp");
            _menuOpenHttps = (MenuItem)_window.FindName("MenuOpenHttps");

            _itemsView = CollectionViewSource.GetDefaultView(_items);
            _itemsView.Filter = FilterResultItem;
            // Default to ascending numeric IP order so rows and '#' stay synchronized
            // with IP addresses regardless of asynchronous reply arrival order.
            _itemsView.SortDescriptions.Add(new SortDescription("IpNumeric", ListSortDirection.Ascending));
            _resultsGrid.ItemsSource = _itemsView;
            if (_resultsGrid.Columns.Count > 1)
            {
                _resultsGrid.Columns[1].SortDirection = ListSortDirection.Ascending;
            }

            _uiPumpTimer = new DispatcherTimer(DispatcherPriority.Normal);
            _uiPumpTimer.Interval = TimeSpan.FromMilliseconds(50);
            _uiPumpTimer.Tick += UiPumpTimer_Tick;

            // Debounce live IP parsing while typing so rapid keystrokes over large ranges do not lag.
            _parseDebounceTimer = new DispatcherTimer(DispatcherPriority.Background);
            _parseDebounceTimer.Interval = TimeSpan.FromMilliseconds(120);
            _parseDebounceTimer.Tick += ParseDebounceTimer_Tick;

            WireEvents();
            UpdateEmptyState();
        }

        /// <summary>
        /// Loads the WPF Window tree directly from the embedded MainWindow.xaml resource
        /// so compilation requires only csc.exe without MSBuild BAML markup compilation.
        /// </summary>
        private static Window LoadWindowFromEmbeddedXaml()
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var stream = asm.GetManifestResourceStream("MainWindow.xaml"))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("Embedded MainWindow.xaml resource could not be found.");
                }
                return (Window)XamlReader.Load(stream);
            }
        }

        private static void TrySetWindowIcon(Window window)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var stream = asm.GetManifestResourceStream("app.ico"))
                {
                    if (stream != null)
                    {
                        window.Icon = BitmapFrame.Create(stream);
                    }
                }
            }
            catch
            {
            }
        }

        private void WireEvents()
        {
            _window.SourceInitialized += Window_SourceInitialized;
            _window.Closing += Window_Closing;

            _txtIpInput.TextChanged += TxtIpInput_TextChanged;
            _txtIpInput.PreviewKeyDown += TxtIpInput_PreviewKeyDown;

            _btnStartStop.Click += BtnStartStop_Click;
            _btnClear.Click += BtnClear_Click;
            _btnDetectLocal.Click += BtnDetectLocal_Click;

            _chkShowOffline.Checked += ChkShowOffline_Changed;
            _chkShowOffline.Unchecked += ChkShowOffline_Changed;

            _txtSearch.TextChanged += TxtSearch_TextChanged;
            _btnCopyIps.Click += BtnCopyIps_Click;
            _btnExportCsv.Click += BtnExportCsv_Click;

            _resultsGrid.MouseDoubleClick += ResultsGrid_MouseDoubleClick;
            _resultsGrid.ContextMenuOpening += ResultsGrid_ContextMenuOpening;

            _menuCopyIp.Click += MenuCopyIp_Click;
            _menuCopyRow.Click += MenuCopyRow_Click;
            _menuReping.Click += MenuReping_Click;
            _menuOpenHttp.Click += MenuOpenHttp_Click;
            _menuOpenHttps.Click += MenuOpenHttps_Click;
        }

        /// <summary>
        /// Applies light-mode DWM titlebar styling and rounded corners on Windows 11;
        /// unsupported attributes fail silently on Windows 10.
        /// </summary>
        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            try
            {
                var hwnd = new WindowInteropHelper(_window).Handle;
                if (hwnd == IntPtr.Zero) return;

                int lightMode = 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref lightMode, sizeof(int));

                int roundPref = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref roundPref, sizeof(int));

                // #F4F6FA expressed as Win32 COLORREF (0x00BBGGRR).
                int captionColor = 0x00FAF6F4;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));

                // #0F172A expressed as Win32 COLORREF (0x00BBGGRR).
                int textColor = 0x002A170F;
                DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColor, sizeof(int));
            }
            catch
            {
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_scanCts != null)
            {
                try { _scanCts.Cancel(); }
                catch { }
            }
        }

        private void TxtIpInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            _bannerError.Visibility = Visibility.Collapsed;
            _parseDebounceTimer.Stop();
            _parseDebounceTimer.Start();
        }

        private void ParseDebounceTimer_Tick(object sender, EventArgs e)
        {
            _parseDebounceTimer.Stop();
            UpdateTargetCountPreview();
        }

        /// <summary>
        /// Updates the target counter pill quietly as the user types without showing
        /// intrusive error banners until a scan is explicitly triggered.
        /// </summary>
        private void UpdateTargetCountPreview()
        {
            string text = _txtIpInput.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                SetTargetBadge("0 IPs", "#F1F5F9", "#E2E8F0", "#475569");
                return;
            }

            var parsed = IpParser.Parse(text);
            if (parsed.ExceededLimit)
            {
                SetTargetBadge("Limit exceeded (max 65,536)", "#FEF2F2", "#FECACA", "#B91C1C");
                return;
            }

            if (parsed.Addresses.Count > 0 && parsed.Errors.Count == 0)
            {
                string label = parsed.Addresses.Count == 1
                    ? "1 IP ready"
                    : string.Format("{0:N0} IPs ready", parsed.Addresses.Count);
                SetTargetBadge(label, "#EFF6FF", "#BFDBFE", "#1D4ED8");
            }
            else if (parsed.Addresses.Count > 0)
            {
                SetTargetBadge(string.Format("{0:N0} IPs (+{1} invalid)", parsed.Addresses.Count, parsed.Errors.Count), "#FFFBEB", "#FDE68A", "#B45309");
            }
            else
            {
                SetTargetBadge("Typing...", "#F1F5F9", "#E2E8F0", "#64748B");
            }
        }

        private void SetTargetBadge(string text, string bgHex, string borderHex, string fgHex)
        {
            _txtTargetCount.Text = text;
            _badgeTargetCount.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bgHex));
            _badgeTargetCount.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderHex));
            _txtTargetCount.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fgHex));
        }

        private void TxtIpInput_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Pressing Enter starts the scan immediately; Shift+Enter preserves multi-line entry.
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                if (!_isScanning)
                {
                    StartScan();
                }
            }
        }

        private void BtnStartStop_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning)
            {
                StopScan();
            }
            else
            {
                StartScan();
            }
        }

        private void BtnClear_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;

            ClearResults();
            _hasScannedOnce = false;
            _panelProgress.Visibility = Visibility.Collapsed;
            _txtStatScanned.Text = "0 / 0";
            _txtStatOnline.Text = "0";
            _txtStatOffline.Text = "0";
            _txtStatAvgLatency.Text = "—";
            _bannerError.Visibility = Visibility.Collapsed;
            UpdateEmptyState();
        }

        private void BtnDetectLocal_Click(object sender, RoutedEventArgs e)
        {
            var subnets = IpParser.DetectLocalSubnets();
            if (subnets.Count == 0)
            {
                ShowValidationError("No active local IPv4 network adapter was detected.");
                return;
            }

            if (subnets.Count == 1)
            {
                FillInputWithRange(subnets[0].RangeText);
                return;
            }

            // When multiple adapters are active (e.g., Wi-Fi + VPN), let the user choose.
            var menu = new ContextMenu();
            foreach (var sub in subnets)
            {
                var item = new MenuItem { Header = sub.DisplayName, Tag = sub.RangeText };
                item.Click += delegate(object s, RoutedEventArgs args)
                {
                    var mi = s as MenuItem;
                    if (mi != null && mi.Tag is string)
                    {
                        FillInputWithRange((string)mi.Tag);
                    }
                };
                menu.Items.Add(item);
            }
            menu.PlacementTarget = _btnDetectLocal;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void FillInputWithRange(string rangeText)
        {
            _txtIpInput.Text = rangeText;
            _txtIpInput.Focus();
            _txtIpInput.CaretIndex = _txtIpInput.Text.Length;
            _bannerError.Visibility = Visibility.Collapsed;
            UpdateTargetCountPreview();
        }

        private void ChkShowOffline_Changed(object sender, RoutedEventArgs e)
        {
            bool showOffline = _chkShowOffline.IsChecked == true;
            _txtTableTitle.Text = showOffline ? "All Scan Results" : "Responding Devices";
            RenumberRowIndices(0);
            RefreshTableView();
        }

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            RefreshTableView();
        }

        private bool FilterResultItem(object obj)
        {
            var item = obj as PingResultItem;
            if (item == null) return false;

            bool showOffline = _chkShowOffline.IsChecked == true;
            if (!showOffline && !item.IsOnline)
            {
                return false;
            }

            string query = _txtSearch.Text;
            if (string.IsNullOrWhiteSpace(query)) return true;

            query = query.Trim();
            return ContainsIgnoreCase(item.IpAddress, query)
                || ContainsIgnoreCase(item.Hostname, query)
                || ContainsIgnoreCase(item.MacAddress, query)
                || ContainsIgnoreCase(item.StatusText, query);
        }

        private static bool ContainsIgnoreCase(string source, string term)
        {
            if (string.IsNullOrEmpty(source)) return false;
            return source.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Validates input targets, initializes counters and UI pump timers, and runs
        /// the asynchronous ICMP scan until completion or cancellation.
        /// </summary>
        private async void StartScan()
        {
            string rawInput = _txtIpInput.Text;
            if (string.IsNullOrWhiteSpace(rawInput))
            {
                ShowValidationError("Please enter at least one IP address or range (e.g., 192.168.1.1-254).");
                _txtIpInput.Focus();
                return;
            }

            var parsed = IpParser.Parse(rawInput);
            if (parsed.Errors.Count > 0)
            {
                ShowValidationError(string.Join("\n", parsed.Errors.Take(4)));
                return;
            }

            if (parsed.Addresses.Count == 0)
            {
                ShowValidationError("No valid IP addresses found to scan.");
                return;
            }

            _bannerError.Visibility = Visibility.Collapsed;
            ClearResults();

            int timeoutMs = GetSelectedTagInt(_cmbTimeout, 1000);
            int concurrency = GetSelectedTagInt(_cmbConcurrency, 64);
            int attempts = GetSelectedTagInt(_cmbRetries, 1);
            bool resolveHostnames = _chkResolveHostname.IsChecked == true;
            // Only allocate row objects for offline hosts when the user explicitly requests
            // them, keeping memory usage low during large /16 scans.
            _storeOfflineDuringCurrentScan = _chkShowOffline.IsChecked == true;

            _totalTargets = parsed.Addresses.Count;
            _scannedCount = 0;
            _onlineCount = 0;
            _offlineCount = 0;
            _latencySum = 0;
            _latencyCount = 0;
            _lastCurrentIp = string.Empty;
            _hasScannedOnce = true;

            _isScanning = true;
            SetScanningUiState(true);

            _panelProgress.Visibility = Visibility.Visible;
            _scanProgressBar.Foreground = (Brush)_window.FindResource("AccentBlue");
            _scanProgressBar.Value = 0;
            _txtProgressPercent.Text = "0%";
            _txtProgressStatus.Text = string.Format("Starting scan for {0:N0} IP address(es)...", _totalTargets);
            _txtStatScanned.Text = string.Format("0 / {0:N0}", _totalTargets);
            _txtStatOnline.Text = "0";
            _txtStatOffline.Text = "0";
            _txtStatAvgLatency.Text = "—";
            UpdateEmptyState();

            _scanCts = new CancellationTokenSource();
            _scanWatch = Stopwatch.StartNew();
            _uiPumpTimer.Start();

            bool wasCancelled = false;
            try
            {
                await _scanner.RunScanAsync(
                    parsed.Addresses,
                    timeoutMs,
                    concurrency,
                    attempts,
                    resolveHostnames,
                    OnHostCompletedBackground,
                    OnScanProgressBackground,
                    OnHostEnrichmentBackground,
                    _scanCts.Token);
            }
            catch (OperationCanceledException)
            {
                wasCancelled = true;
            }
            catch (Exception ex)
            {
                ShowValidationError("An error occurred during scan: " + ex.Message);
            }
            finally
            {
                if (_scanCts != null && _scanCts.IsCancellationRequested)
                {
                    wasCancelled = true;
                }

                _scanWatch.Stop();
                _uiPumpTimer.Stop();
                DrainPendingQueues();
                UpdateStatsAndProgressUi();

                _isScanning = false;
                SetScanningUiState(false);

                double elapsedSec = _scanWatch.Elapsed.TotalSeconds;
                if (wasCancelled)
                {
                    _scanProgressBar.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F59E0B"));
                    _txtProgressStatus.Text = string.Format("Scan stopped ({0:0.0} s • {1:N0} / {2:N0} IPs scanned • {3:N0} online)",
                        elapsedSec, _scannedCount, _totalTargets, _onlineCount);
                }
                else
                {
                    _scanProgressBar.Value = 100;
                    _txtProgressPercent.Text = "100%";
                    _scanProgressBar.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#16A34A"));
                    _txtProgressStatus.Text = string.Format("Scan completed ({0:0.0} s • {1:N0} host(s) responded)",
                        elapsedSec, _onlineCount);
                }

                if (_scanCts != null)
                {
                    _scanCts.Dispose();
                    _scanCts = null;
                }

                UpdateEmptyState();
            }
        }

        private void StopScan()
        {
            if (_scanCts != null && !_scanCts.IsCancellationRequested)
            {
                _txtProgressStatus.Text = "Stopping scan...";
                _btnStartStop.IsEnabled = false;
                _scanCts.Cancel();
            }
        }

        private void OnHostCompletedBackground(IPAddress ip, SinglePingOutcome outcome)
        {
            if (outcome.Success)
            {
                Interlocked.Add(ref _latencySum, outcome.RoundtripTime);
                Interlocked.Increment(ref _latencyCount);
            }

            if (outcome.Success || _storeOfflineDuringCurrentScan)
            {
                _pendingRows.Enqueue(new HostQueueEntry
                {
                    Ip = ip,
                    Outcome = outcome,
                    Timestamp = DateTime.Now.ToString("HH:mm:ss")
                });
            }
        }

        private void OnScanProgressBackground(ScanProgressInfo info)
        {
            Volatile.Write(ref _scannedCount, info.ScannedCount);
            Volatile.Write(ref _onlineCount, info.OnlineCount);
            Volatile.Write(ref _offlineCount, info.OfflineCount);
            Volatile.Write(ref _lastCurrentIp, info.CurrentIp);
        }

        private void OnHostEnrichmentBackground(IPAddress ip, string hostname, string mac)
        {
            _pendingEnrichments.Enqueue(new EnrichQueueEntry
            {
                IpNumeric = IpParser.IpToUint32(ip),
                Hostname = hostname,
                MacAddress = mac
            });
        }

        private void UiPumpTimer_Tick(object sender, EventArgs e)
        {
            DrainPendingQueues();
            UpdateStatsAndProgressUi();
        }

        /// <summary>
        /// Moves queued probe results and DNS/MAC enrichments into the observable
        /// table collection on the UI thread in ascending numeric IP order.
        /// </summary>
        private void DrainPendingQueues()
        {
            bool addedAny = false;
            int minModifiedIndex = int.MaxValue;
            HostQueueEntry entry;
            while (_pendingRows.TryDequeue(out entry))
            {
                uint ipNum = IpParser.IpToUint32(entry.Ip);
                if (_itemByIp.ContainsKey(ipNum)) continue;

                var item = CreateResultItem(entry.Ip, ipNum, entry.Outcome, entry.Timestamp);
                int insertIdx = FindInsertIndex(ipNum);
                _itemByIp[ipNum] = item;
                _items.Insert(insertIdx, item);
                if (insertIdx < minModifiedIndex)
                {
                    minModifiedIndex = insertIdx;
                }
                addedAny = true;
            }

            EnrichQueueEntry enrich;
            while (_pendingEnrichments.TryDequeue(out enrich))
            {
                PingResultItem existing;
                if (_itemByIp.TryGetValue(enrich.IpNumeric, out existing))
                {
                    existing.Hostname = string.IsNullOrEmpty(enrich.Hostname) ? "—" : enrich.Hostname;
                    existing.MacAddress = string.IsNullOrEmpty(enrich.MacAddress) ? "—" : enrich.MacAddress;
                }
            }

            if (addedAny)
            {
                RenumberRowIndices(minModifiedIndex);
                UpdateVisibleCountAndButtons();
                UpdateEmptyState();
            }
        }

        /// <summary>
        /// Binary-searches _items by IpNumeric so each host is inserted directly
        /// into its sorted IP position regardless of which ICMP echo returned first.
        /// </summary>
        private int FindInsertIndex(uint ipNumeric)
        {
            int low = 0;
            int high = _items.Count - 1;
            while (low <= high)
            {
                int mid = low + ((high - low) >> 1);
                uint midVal = _items[mid].IpNumeric;
                if (midVal < ipNumeric)
                {
                    low = mid + 1;
                }
                else if (midVal > ipNumeric)
                {
                    high = mid - 1;
                }
                else
                {
                    return mid;
                }
            }
            return low;
        }

        private void RenumberRowIndices(int startIndex)
        {
            bool showOffline = _chkShowOffline.IsChecked == true;
            if (!showOffline && _storeOfflineDuringCurrentScan)
            {
                startIndex = 0;
            }
            if (startIndex < 0) startIndex = 0;

            int seq = startIndex;
            for (int i = startIndex; i < _items.Count; i++)
            {
                var row = _items[i];
                if (showOffline || row.IsOnline)
                {
                    row.Index = ++seq;
                }
                else
                {
                    row.Index = 0;
                }
            }
        }

        private PingResultItem CreateResultItem(IPAddress ip, uint ipNum, SinglePingOutcome outcome, string timestamp)
        {
            bool resolveHost = _chkResolveHostname.IsChecked == true;
            return new PingResultItem
            {
                Index = 0,
                IpAddress = ip.ToString(),
                IpNumeric = ipNum,
                IsOnline = outcome.Success,
                StatusText = outcome.Success ? "Online" : outcome.StatusDescription,
                LatencyMs = outcome.Success ? outcome.RoundtripTime : long.MaxValue,
                LatencyDisplay = outcome.Success ? (outcome.RoundtripTime == 0 ? "< 1 ms" : outcome.RoundtripTime + " ms") : "—",
                LatencyLevel = GetLatencyLevel(outcome.Success, outcome.RoundtripTime),
                TtlDisplay = outcome.Success && outcome.Ttl > 0 ? outcome.Ttl.ToString() : "—",
                Hostname = outcome.Success ? (resolveHost ? "Resolving..." : "—") : "—",
                MacAddress = outcome.Success ? "..." : "—",
                RespondedAt = timestamp
            };
        }

        private static string GetLatencyLevel(bool isOnline, long ms)
        {
            if (!isOnline) return "Offline";
            if (ms <= 20) return "Fast";
            if (ms < 100) return "Medium";
            return "Slow";
        }

        private void UpdateStatsAndProgressUi()
        {
            int scanned = Volatile.Read(ref _scannedCount);
            int online = Volatile.Read(ref _onlineCount);
            int offline = Volatile.Read(ref _offlineCount);
            long latSum = Interlocked.Read(ref _latencySum);
            int latCount = Volatile.Read(ref _latencyCount);
            string currentIp = Volatile.Read(ref _lastCurrentIp);

            _txtStatScanned.Text = string.Format("{0:N0} / {1:N0}", scanned, _totalTargets);
            _txtStatOnline.Text = string.Format("{0:N0}", online);
            _txtStatOffline.Text = string.Format("{0:N0}", offline);

            if (latCount > 0)
            {
                long avg = latSum / latCount;
                _txtStatAvgLatency.Text = avg == 0 ? "< 1 ms" : avg + " ms";
            }
            else
            {
                _txtStatAvgLatency.Text = "—";
            }

            if (_totalTargets > 0)
            {
                double pct = (scanned * 100.0) / _totalTargets;
                _scanProgressBar.Value = pct;
                _txtProgressPercent.Text = string.Format("{0:0}%", Math.Floor(pct));
            }

            if (_isScanning && !string.IsNullOrEmpty(currentIp))
            {
                _txtProgressStatus.Text = string.Format("Scanning: {0}  ({1:N0} / {2:N0})", currentIp, scanned, _totalTargets);
            }
        }

        private void ClearResults()
        {
            HostQueueEntry dummyHost;
            while (_pendingRows.TryDequeue(out dummyHost)) { }
            EnrichQueueEntry dummyEnrich;
            while (_pendingEnrichments.TryDequeue(out dummyEnrich)) { }

            _items.Clear();
            _itemByIp.Clear();
            UpdateVisibleCountAndButtons();
        }

        private void RefreshTableView()
        {
            _itemsView.Refresh();
            UpdateVisibleCountAndButtons();
            UpdateEmptyState();
        }

        private void UpdateVisibleCountAndButtons()
        {
            int visible = 0;
            foreach (var obj in _itemsView)
            {
                if (obj != null) visible++;
            }

            if (visible == _items.Count)
            {
                _txtVisibleCount.Text = visible == 1 ? "1 item" : string.Format("{0:N0} items", visible);
            }
            else
            {
                _txtVisibleCount.Text = string.Format("{0:N0} / {1:N0} items", visible, _items.Count);
            }

            bool hasRows = visible > 0;
            _btnCopyIps.IsEnabled = hasRows;
            _btnExportCsv.IsEnabled = hasRows;
        }

        private void UpdateEmptyState()
        {
            int visibleCount = 0;
            foreach (var obj in _itemsView)
            {
                if (obj != null) { visibleCount++; break; }
            }

            if (visibleCount > 0)
            {
                _emptyStatePanel.Visibility = Visibility.Collapsed;
                return;
            }

            _emptyStatePanel.Visibility = Visibility.Visible;

            if (_isScanning)
            {
                _txtEmptyTitle.Text = "Scanning network...";
                _txtEmptySubtitle.Text = "Responding devices will appear in this table in real time.";
            }
            else if (_hasScannedOnce && _items.Count > 0 && !string.IsNullOrWhiteSpace(_txtSearch.Text))
            {
                _txtEmptyTitle.Text = "No matching records";
                _txtEmptySubtitle.Text = "Clear the search filter to show all discovered hosts.";
            }
            else if (_hasScannedOnce)
            {
                _txtEmptyTitle.Text = "No responding devices found";
                _txtEmptySubtitle.Text = "Target hosts may be offline, blocking ICMP echo requests via firewall, or require a longer timeout.";
            }
            else
            {
                _txtEmptyTitle.Text = "No scan run yet";
                _txtEmptySubtitle.Text = "Enter an IP address, range (192.168.1.1-254), or CIDR block (192.168.1.0/24) above and click Start Scan.";
            }
        }

        private void SetScanningUiState(bool scanning)
        {
            _btnStartStop.IsEnabled = true;
            if (scanning)
            {
                _btnStartStop.Style = (Style)_window.FindResource("DangerButtonStyle");
                _txtStartStop.Text = "Stop";
                _iconStartStop.Data = Geometry.Parse("M 0,0 L 10,0 L 10,10 L 0,10 Z");
            }
            else
            {
                _btnStartStop.Style = (Style)_window.FindResource("PrimaryButtonStyle");
                _txtStartStop.Text = "Start Scan";
                _iconStartStop.Data = Geometry.Parse("M 0,0 L 10,6 L 0,12 Z");
            }

            _txtIpInput.IsEnabled = !scanning;
            _btnClear.IsEnabled = !scanning;
            _btnDetectLocal.IsEnabled = !scanning;
            _cmbTimeout.IsEnabled = !scanning;
            _cmbConcurrency.IsEnabled = !scanning;
            _cmbRetries.IsEnabled = !scanning;
            _chkResolveHostname.IsEnabled = !scanning;
            _chkShowOffline.IsEnabled = !scanning;
        }

        private void ShowValidationError(string message)
        {
            _txtErrorMessage.Text = message;
            _bannerError.Visibility = Visibility.Visible;
        }

        private static int GetSelectedTagInt(ComboBox combo, int fallback)
        {
            var item = combo.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag != null)
            {
                int val;
                if (int.TryParse(item.Tag.ToString(), out val))
                {
                    return val;
                }
            }
            return fallback;
        }

        private void BtnCopyIps_Click(object sender, RoutedEventArgs e)
        {
            var ips = new List<string>();
            foreach (var obj in _itemsView)
            {
                var item = obj as PingResultItem;
                if (item != null) ips.Add(item.IpAddress);
            }

            if (ips.Count == 0) return;

            Clipboard.SetText(string.Join(Environment.NewLine, ips));
            _panelProgress.Visibility = Visibility.Visible;
            _txtProgressStatus.Text = string.Format("{0:N0} IP address(es) copied to clipboard.", ips.Count);
        }

        /// <summary>
        /// Exports currently visible (filtered and sorted) table rows as UTF-8 with BOM
        /// so Excel opens the CSV cleanly without encoding corruption.
        /// </summary>
        private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var visibleRows = new List<PingResultItem>();
            foreach (var obj in _itemsView)
            {
                var item = obj as PingResultItem;
                if (item != null) visibleRows.Add(item);
            }

            if (visibleRows.Count == 0) return;

            var dlg = new SaveFileDialog
            {
                Title = "Save Scan Results as CSV",
                Filter = "CSV File (*.csv)|*.csv|Text File (*.txt)|*.txt",
                FileName = string.Format("PingResults_{0:yyyyMMdd_HHmmss}.csv", DateTime.Now),
                DefaultExt = ".csv"
            };

            if (dlg.ShowDialog(_window) != true) return;

            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("Index,IP Address,Status,Latency (ms),TTL,Hostname,MAC Address,Response Time");
                foreach (var r in visibleRows)
                {
                    sb.Append(r.Index).Append(',')
                      .Append(EscapeCsv(r.IpAddress)).Append(',')
                      .Append(EscapeCsv(r.StatusText)).Append(',')
                      .Append(r.IsOnline ? r.LatencyMs.ToString() : "").Append(',')
                      .Append(EscapeCsv(r.TtlDisplay)).Append(',')
                      .Append(EscapeCsv(r.Hostname)).Append(',')
                      .Append(EscapeCsv(r.MacAddress)).Append(',')
                      .Append(EscapeCsv(r.RespondedAt))
                      .AppendLine();
                }

                // Emit UTF-8 BOM so Microsoft Excel detects UTF-8 automatically on Windows.
                File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
                _panelProgress.Visibility = Visibility.Visible;
                _txtProgressStatus.Text = string.Format("Results exported to: {0}", Path.GetFileName(dlg.FileName));
            }
            catch (Exception ex)
            {
                MessageBox.Show(_window, "Could not save file:\n" + ex.Message, "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string EscapeCsv(string val)
        {
            if (string.IsNullOrEmpty(val)) return "";
            if (val.IndexOfAny(new[] { ';', ',', '"', '\r', '\n' }) >= 0)
            {
                return "\"" + val.Replace("\"", "\"\"") + "\"";
            }
            return val;
        }

        private void ResultsGrid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (_resultsGrid.SelectedItem == null)
            {
                e.Handled = true;
            }
        }

        private PingResultItem GetSelectedItem()
        {
            return _resultsGrid.SelectedItem as PingResultItem;
        }

        private void MenuCopyIp_Click(object sender, RoutedEventArgs e)
        {
            var item = GetSelectedItem();
            if (item != null)
            {
                Clipboard.SetText(item.IpAddress);
            }
        }

        private void MenuCopyRow_Click(object sender, RoutedEventArgs e)
        {
            var item = GetSelectedItem();
            if (item != null)
            {
                Clipboard.SetText(string.Format("{0}\t{1}\t{2}\tTTL:{3}\t{4}\t{5}",
                    item.IpAddress, item.StatusText, item.LatencyDisplay, item.TtlDisplay, item.Hostname, item.MacAddress));
            }
        }

        private async void ResultsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var dep = e.OriginalSource as DependencyObject;
            while (dep != null && !(dep is DataGridRow))
            {
                dep = VisualTreeHelper.GetParent(dep);
            }
            if (dep is DataGridRow)
            {
                await RepingSelectedAsync();
            }
        }

        private async void MenuReping_Click(object sender, RoutedEventArgs e)
        {
            await RepingSelectedAsync();
        }

        private async Task RepingSelectedAsync()
        {
            var item = GetSelectedItem();
            if (item == null) return;

            IPAddress ip;
            if (!IpParser.TryParseStrictIpv4(item.IpAddress, out ip)) return;

            int timeoutMs = GetSelectedTagInt(_cmbTimeout, 1000);
            item.StatusText = "Pinging...";

            var outcome = await _scanner.PingSingleAsync(ip, timeoutMs, 1, CancellationToken.None);
            item.IsOnline = outcome.Success;
            item.StatusText = outcome.Success ? "Online" : outcome.StatusDescription;
            item.LatencyMs = outcome.Success ? outcome.RoundtripTime : long.MaxValue;
            item.LatencyDisplay = outcome.Success ? (outcome.RoundtripTime == 0 ? "< 1 ms" : outcome.RoundtripTime + " ms") : "—";
            item.LatencyLevel = GetLatencyLevel(outcome.Success, outcome.RoundtripTime);
            item.TtlDisplay = outcome.Success && outcome.Ttl > 0 ? outcome.Ttl.ToString() : "—";
            item.RespondedAt = DateTime.Now.ToString("HH:mm:ss");

            if (outcome.Success)
            {
                string mac = await Task.Run(delegate { return NetworkScanner.TryGetMacAddress(ip); });
                if (mac != "—") item.MacAddress = mac;

                if (_chkResolveHostname.IsChecked == true && (item.Hostname == "—" || item.Hostname == "Resolving..."))
                {
                    string host = await NetworkScanner.TryResolveHostnameAsync(ip, CancellationToken.None);
                    item.Hostname = host;
                }
            }
        }

        private void MenuOpenHttp_Click(object sender, RoutedEventArgs e)
        {
            OpenSelectedInBrowser("http");
        }

        private void MenuOpenHttps_Click(object sender, RoutedEventArgs e)
        {
            OpenSelectedInBrowser("https");
        }

        private void OpenSelectedInBrowser(string scheme)
        {
            var item = GetSelectedItem();
            if (item == null) return;
            try
            {
                Process.Start(new ProcessStartInfo(string.Format("{0}://{1}", scheme, item.IpAddress))
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(_window, "Could not open browser: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
