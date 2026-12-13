using Client.App;
using Client.App.Userquake;
using Client.Peer;

using JsonApi;

using Map.Controller;
using Map.Model;

using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using WpfClient.EPSPDataView;
using WpfClient.Notifications;
using WpfClient.Utils;

using TsunamiCategory = Client.Peer.TsunamiCategory;
using System.Net.Sockets;

namespace WpfClient
{
    public static class Program
    {
        // FIXME: 動作するか試している。あとでリファクタリングする。
        static MediatorContext client;
        static RootViewModel viewModel;
        static Configuration configuration;
        static Notifier notifier;
        static Notifications.Activator activator;
        static Player player;
        static DateTime latestConnected = DateTime.MaxValue;
        static DateTime latestUpdateCheck = DateTime.MinValue;

        private const int HistoryLimit = 100;
        private static bool hasConnectedOnce;
        private static bool lastHistoryFetchSucceeded;

        // 表示リセット中は配信で届いた情報をいったん預かり、履歴の
        // 再取得が終わってから重複を除いて表示へ戻す。リセットの
        // 途中で届いた緊急地震速報・地震感知情報を消さないため。
        private static readonly object displayResetLock = new();
        private static bool isResettingDisplay;
        private static Task<DisplayResetResult> currentDisplayResetTask;
        private static readonly List<EventArgs> pendingLiveEvents = new();

        public sealed record DisplayResetResult(bool Success, int HistoryCount, string Endpoint);
        private static Dictionary<string, string> epspAreas;
        private static string lastPeerAreasKey;

        [STAThread]
        public static void Main(string[] args)
        {
            configuration = ConfigurationManager.Configuration;


            using var mutex = new Mutex(false, "QTDP");
            bool hasHandle = false;
            try
            {
                hasHandle = mutex.WaitOne(0, false);
            }
            catch (AbandonedMutexException)
            {
                hasHandle = true;
            }
            if (!hasHandle)
            {
                // 既に起動しているプロセスをアクティブにする
                using var pipe = new NamedPipeClientStream(".", IPC.Const.Name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                try
                {
                    pipe.Connect(500);
                    using var stream = new StreamWriter(pipe);
                    stream.AutoFlush = true;
                    stream.WriteLine(JsonSerializer.Serialize(new IPC.Message(IPC.Method.Show)));
                }
                catch (TimeoutException)
                {
                    MessageBox.Show("既に起動しています。", "Quake Test Drill Peer");
                }
                return;
            }
            // フォント列挙（FontCache無効環境では数千件の走査で数秒かかる）を
            // UIスレッドで踏まないよう、ウィンドウ生成より先に背景で済ませる
            FontWarmup.Start();

            Task.Run(() => { RunNamedPipe(); });


            // 訓練専用版: 自動更新・クラッシュ送信は行わない
            Task.Run(() => { BootDrillPeer(); });

            App app = new();
            app.InitializeComponent();
            app.SessionEnding += App_SessionEnding;
            app.DispatcherUnhandledException += App_DispatcherUnhandledException;
            app.Run();
        }

        private static void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            // 訓練専用版: 例外を外部へ送信しない
        }

        private static void RunNamedPipe()
        {
            while (true)
            {
                using var pipe = new NamedPipeServerStream(IPC.Const.Name, PipeDirection.In);

                pipe.WaitForConnection();

                using var sr = new StreamReader(pipe);
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    var message = JsonSerializer.Deserialize<IPC.Message>(line);

                    switch (message.Method)
                    {
                        case IPC.Method.Show:
                            App.Current.Dispatcher.Invoke(() =>
                            {
                                var window = App.Current.MainWindow;
                                window.Show();
                                if (window.WindowState == WindowState.Minimized)
                                {
                                    window.WindowState = WindowState.Normal;
                                }
                                window.Activate();
                            });
                            break;
                        case IPC.Method.Exit:
                            Disconnect();
                            HideNotifyIcon();
                            if (App.Current != null)
                            {
                                App.Current.Dispatcher.Invoke(() => App.Current?.Shutdown());
                            } else
                            {
                                Environment.Exit(0);
                            }
                            return;
                        default:
                            Console.Error.WriteLine($"不明なコマンド {message.Method}");
                            return;
                    }
                }
            }
        }

        private static void BootDrillPeer()
        {
            client = new MediatorContext();

            // ViewModel を取得したりイベントハンドラをくっつけたりする
            while (viewModel == null)
            {
                try
                {
                    App.Current.Dispatcher.Invoke(() =>
                    {
                        if (App.Current?.MainWindow?.DataContext != null)
                        {
                            var window = (MainWindow)App.Current?.MainWindow;
                            viewModel = (RootViewModel)window?.DataContext;

                            // 設定反映
                            viewModel.SettingViewModel.LoadFromConfiguration(ConfigurationManager.Configuration);
                            if (ConfigurationManager.IsFirstBoot) {
                                viewModel.InformationViewModel.TutorialVisibility = Visibility.Visible;
                                ConfigurationManager.Save();
                            }
                            viewModel.SettingViewModel.MediatorContext = client;
                            window.OnExit += Window_OnExit;
                            window.OnUserquake += Window_OnUserquake;
                        }
                    });
                }
                catch
                {
                    // nothing to do
                }

                Thread.Sleep(250);
            };

            client.ConnectionsChanged += Client_ConnectionsChanged;
            client.StateChanged += Client_StateChanged;
            client.OnAreapeers += Client_OnAreapeers;
            client.OnEarthquake += (s,e) => { Task.Run(() => Client_OnEarthquake(s, e)); };
            client.OnTsunami += (s, e) => { Task.Run(() => Client_OnTsunami(s, e)); };
            client.OnEEWTest += (s, e) => { Task.Run(() => Client_OnEEWTest(s, e)); };
            client.OnEEW += (s, e) => { Task.Run(() => Client_OnEEW(s, e)); };
            client.OnNewUserquakeEvaluation += (s, e) => { Task.Run(() => Client_OnNewUserquakeEvaluation(s, e)); };
            client.OnUpdateUserquakeEvaluation += (s, e) => { Task.Run(() => Client_OnUpdateUserquakeEvaluation(s, e)); };

            configuration.OnChangeEPSPConfiguration += (s, e) =>
            {
                ReflectEPSPConfiguration();
            };
            ReflectEPSPConfiguration();

            notifier = new Notifier(configuration, client);
            activator = new Notifications.Activator(configuration, client);
            player = new Player(configuration, client);

            // 訓練専用版: 実P2Pネットワークへは接続せず、
            // 模擬接続先の配信（127.0.0.1）だけを受信する
            DrillFeedClient.ConnectionChanged += (sender2, connected) =>
            {
                App.Current.Dispatcher.Invoke(() => ApplyConnectionStatus(connected));
                // 起動直後の初回接続では BootDrillPeer 側の履歴読み込みと
                // 重なるため、再接続のときだけ読み直す。起動時の読み込みが
                // 失敗していた場合（模擬接続先が後から起動した場合）は
                // 初回接続でも読み直す
                if (connected && (hasConnectedOnce || !lastHistoryFetchSucceeded)) { RefreshInformation(); }
                if (connected) { hasConnectedOnce = true; }
            };
            DrillFeedClient.PeerStatusChanged += (sender2, peers) =>
            {
                // 地図描画はUIスレッドでやらない。10秒ごとのポーリングで
                // 状態画面を見ていなくてもUIが止まるため。分布が同じ間は描き直さない
                epspAreas ??= Resource.epsp_area.Split('\n').Skip(1).Select(e => e.Split(',')).ToDictionary(e => e[0], e => e[4]);
                var areapeerText = String.Join("\n", peers.Areas.Where(e => epspAreas.ContainsKey(e.Key)).OrderBy(e => e.Key).Select((area) => $"{epspAreas[area.Key]}: {area.Value}ピア"));
                BitmapImage bitmapImage = null;
                if (areapeerText != lastPeerAreasKey)
                {
                    lastPeerAreasKey = areapeerText;
                    var mapDrawer = new MapDrawer()
                    {
                        MapType = Map.Model.MapType.JAPAN_1024,
                        Areapeers = peers.Areas.Where(e => epspAreas.ContainsKey(e.Key)).Select(e => new Map.Model.Areapeer(e.Key, e.Value)).ToList(),
                    };
                    using var png = mapDrawer.DrawAsPng();
                    bitmapImage = new BitmapImage();
                    bitmapImage.BeginInit();
                    bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                    bitmapImage.StreamSource = png;
                    bitmapImage.EndInit();
                    bitmapImage.Freeze();
                }
                App.Current.Dispatcher.Invoke(() =>
                {
                    viewModel.NumberOfPeersLabel = $"{peers.Total:N0} ピア";
                    viewModel.StatusViewModel.NumberOfPeers = $"{peers.Total:N0} ピア";
                    viewModel.StatusViewModel.Connections = $"{peers.Connections} / {peers.MaxConnections} ピア";
                    viewModel.StatusViewModel.AreapeerText = areapeerText;
                    if (bitmapImage != null)
                    {
                        viewModel.StatusViewModel.BitmapImage = bitmapImage;
                    }
                });
            };
            DrillFeedClient.IgnoreTrainingNotation = configuration.IgnoreTrainingNotation;
            DrillFeedClient.Start(client, configuration.TrainingHost, configuration.TrainingPort);
            _ = ResetDisplayAsync(resetPeerStatus: false);
        }

        // 接続状態の表示を実状態へ合わせ直す（UIスレッドで呼ぶ）
        private static void ApplyConnectionStatus(bool connected)
        {
            viewModel.Status = connected ? "接続済み" : "未接続";
            viewModel.StatusIconGlyph = connected ? "\xEC27" : "\xF384";
            viewModel.PortStatus = "ポート: 未開放";
            viewModel.CanSendUserquake = connected;
            viewModel.StatusViewModel.PortStatus = "未開放";
            viewModel.StatusViewModel.KeyStatus = "有効";
            viewModel.StatusViewModel.StatusTitle = connected
                ? "正常に接続されています。"
                : "ピアと接続されていません。";
            viewModel.StatusViewModel.StatusDescription = connected
                ? "模擬P2Pネットワークに接続しており、最新の情報をリアルタイムに受信できる状態です。表示される情報はすべて訓練用です。"
                : "ピアと接続されていないため、最新の情報が受信できません。自動的にリトライします。";
            if (!connected)
            {
                viewModel.NumberOfPeersLabel = "- ピア";
                viewModel.StatusViewModel.NumberOfPeers = "- ピア";
                viewModel.StatusViewModel.Connections = "- / 4 ピア";
            }
        }

        public static void RefreshInformation()
        {
            _ = ResetDisplayAsync(resetPeerStatus: false);
        }

        /// <summary>
        /// 表示の強制リセット。履歴・緊急地震速報・地震感知情報などの
        /// 表示状態を初期化し、模擬接続先から履歴を再取得して表示し直す。
        /// 設定と接続先は変えず、ウォーターマークにも触れない。
        /// 実行中に再度呼ばれた場合は同じリセットへ合流する。
        /// </summary>
        public static Task<DisplayResetResult> ResetDisplayAsync(bool resetPeerStatus = true)
        {
            if (viewModel == null)
            {
                return Task.FromResult(new DisplayResetResult(false, 0, DrillFeedClient.Endpoint));
            }
            lock (displayResetLock)
            {
                if (currentDisplayResetTask is { IsCompleted: false })
                {
                    return currentDisplayResetTask;
                }
                isResettingDisplay = true;
                currentDisplayResetTask = Task.Run(() => ResetDisplayCoreAsync(resetPeerStatus));
                return currentDisplayResetTask;
            }
        }

        private static async Task<DisplayResetResult> ResetDisplayCoreAsync(bool resetPeerStatus)
        {
            string endpoint = DrillFeedClient.Endpoint;
            bool success = false;
            // 履歴ロード中は音声を鳴らさない（初期ロード・表示リセット共通）
            if (player != null) { player.SoundEnabled = false; }
            int historyCount = 0;
            try
            {
                // 設定画面で変えた接続先・訓練表記の扱いを、再取得にも反映する
                DrillFeedClient.IgnoreTrainingNotation = configuration.IgnoreTrainingNotation;
                DrillFeedClient.Configure(configuration.TrainingHost, configuration.TrainingPort);
                endpoint = DrillFeedClient.Endpoint;

                App.Current.Dispatcher.Invoke(() =>
                {
                    var information = viewModel.InformationViewModel;
                    information.IsLoading = true;
                    information.Histories.Clear();
                    information.SelectItem = null;
                    information.SelectedIndex = -1;
                    viewModel.ShowUpdateLink = Visibility.Hidden;
                    ApplyConnectionStatus(DrillFeedClient.IsConnected);
                    if (resetPeerStatus)
                    {
                        // ピア数・分布も初期化し、次回ポーリングを待たずに取り直す
                        viewModel.NumberOfPeersLabel = "- ピア";
                        viewModel.StatusViewModel.NumberOfPeers = "- ピア";
                        viewModel.StatusViewModel.Connections = "- / 4 ピア";
                        viewModel.StatusViewModel.AreapeerText = null;
                        viewModel.StatusViewModel.BitmapImage = null;
                        lastPeerAreasKey = null;
                    }
                    viewModel.SettingViewModel.IsResettingDisplay = true;
                    viewModel.SettingViewModel.DisplayResetStatus =
                        $"表示をリセットしています（{endpoint} から履歴を再取得中）。";
                });

                // 上流（P2PQuake）どおり初回取得は100件×5ページ（offset 0..400）。
                // 種別フィルタ・未知種別の除外・感知情報の上書きマージで減る分を
                // 見込んで多めに取り、保持上限HistoryLimit（100件）へ積む。
                var getTasks = Enumerable.Range(0, 5).Select(i => JsonApi.Client.Get(100, i * 100,
                    Code.Earthquake, Code.Tsunami, Code.EEW, Code.UserquakeEvaluation));
                var results = await Task.WhenAll(getTasks);
                var items = results.SelectMany(e => e);
                var converted = items.Reverse().Select(item => DrillFeedClient.Convert(item))
                    .Where(e => e != null).ToList();
                App.Current.Dispatcher.Invoke(() =>
                {
                    foreach (var eventArgs in converted)
                    {
                        if (eventArgs is UserquakeEvaluateEventArgs evaluation)
                        {
                            AddUserquakeHistory(evaluation, fromLive: false);
                        }
                        else
                        {
                            AddHistory(eventArgs, fromLive: false);
                        }
                    }
                });
                success = true;
            }
            catch (Exception)
            {
                // 模擬接続先が未起動・応答なし等。表示は初期化したままにする
                success = false;
            }
            lastHistoryFetchSucceeded = success;

            try
            {
                // リセット中に届いた配信分を、履歴と重ならない分だけ戻す。
                // 戻している間に届いた分も取りこぼさないよう、空になるまで繰り返す
                while (true)
                {
                    List<EventArgs> pending;
                    lock (displayResetLock)
                    {
                        if (pendingLiveEvents.Count == 0)
                        {
                            isResettingDisplay = false;
                            break;
                        }
                        pending = pendingLiveEvents.ToList();
                        pendingLiveEvents.Clear();
                    }
                    App.Current.Dispatcher.Invoke(() =>
                    {
                        var knownKeys = new HashSet<string>(
                            viewModel.InformationViewModel.Histories
                                .Select(HistoryKeyOfView).Where(key => key != null));
                        foreach (var eventArgs in pending)
                        {
                            if (eventArgs is UserquakeEvaluateEventArgs evaluation)
                            {
                                // 開始日時が同じものは上書き更新になるため、そのまま渡す
                                AddUserquakeHistory(evaluation, fromLive: false);
                            }
                            else if (HistoryKey(eventArgs) is string key && knownKeys.Add(key))
                            {
                                AddHistory(eventArgs, fromLive: false);
                            }
                        }
                    });
                }
            }
            finally
            {
                lock (displayResetLock)
                {
                    isResettingDisplay = false;
                }
                // 履歴ロード完了後の新規受信分から音声を有効化する
                if (player != null) { player.SoundEnabled = true; }
                App.Current?.Dispatcher?.Invoke(() =>
                {
                    var information = viewModel.InformationViewModel;
                    historyCount = information.Histories.Count;
                    if (historyCount > 0)
                    {
                        information.SelectedIndex = 0;
                        information.SelectItem = information.Histories[0];
                    }
                    else
                    {
                        information.SelectedIndex = -1;
                        information.SelectItem = null;
                    }
                    information.IsLoading = false;
                    viewModel.SettingViewModel.IsResettingDisplay = false;
                    viewModel.SettingViewModel.DisplayResetStatus = success
                        ? $"表示をリセットしました（履歴 {historyCount} 件、{endpoint}、{DateTime.Now:HH:mm:ss}）。"
                        : $"履歴を再取得できませんでした（{endpoint}）。表示は初期化されています。模擬接続先を確認してください。";
                });
            }

            if (resetPeerStatus && DrillFeedClient.IsConnected)
            {
                _ = DrillFeedClient.RefreshPeerStatusAsync();
            }
            return new DisplayResetResult(success, historyCount, endpoint);
        }

        private static bool TryBufferLiveEvent(EventArgs eventArgs)
        {
            lock (displayResetLock)
            {
                if (!isResettingDisplay) { return false; }
                pendingLiveEvents.Add(eventArgs);
                return true;
            }
        }

        // 履歴と配信分の重複判定に使うキー。表示に使う値だけで組み立てる
        private static string HistoryKey(EventArgs eventArgs) => eventArgs switch
        {
            EPSPQuakeEventArgs quake =>
                $"551|{quake.OccuredTime}|{quake.InformationType}|{quake.Destination}|{quake.Scale}|{quake.Magnitude}|{quake.Depth}|{quake.Latitude}|{quake.Longitude}",
            EPSPTsunamiEventArgs tsunami =>
                $"552|{tsunami.ReceivedAt:O}|{tsunami.IsCancelled}|{string.Join(",", (tsunami.RegionList ?? new List<TsunamiForecastRegion>()).Select(region => $"{region.Region}:{region.Category}:{region.IsImmediately}"))}",
            EPSPEEWEventArgs eew =>
                $"556|{eew.ReceivedAt:O}|{eew.IsCancelled}|{eew.IsFollowUp}|{eew.Hypocenter}|{string.Join(",", eew.Areas ?? Array.Empty<int>())}",
            EPSPEEWTestEventArgs eewTest =>
                $"554|{eewTest.ReceivedAt:O}|{eewTest.IsTest}",
            UserquakeEvaluateEventArgs evaluation =>
                $"9611|{evaluation.StartedAt:O}",
            _ => null,
        };

        private static string HistoryKeyOfView(object view) => view switch
        {
            EPSPQuakeView quake => HistoryKey(quake.EventArgs),
            EPSPTsunamiView tsunami => HistoryKey(tsunami.EventArgs),
            EPSPEEWView eew => HistoryKey(eew.EventArgs),
            EPSPEEWTestView eewTest => HistoryKey(eewTest.EventArgs),
            EPSPUserquakeView evaluation => HistoryKey(evaluation.EventArgs),
            _ => null,
        };

        private static void ReflectEPSPConfiguration()
        {
            // 訓練専用版: ポート開放・UPnPは行わない
            client.IsPortOpen = false;
            client.Port = configuration.Port;
            client.MaxConnections = 0;
            client.UseUPnP = false;
            client.AreaCode = configuration.AreaCode;
        }

        private static void App_SessionEnding(object sender, System.Windows.SessionEndingCancelEventArgs e)
        {
            Disconnect();
            HideNotifyIcon();
        }

        private static void Window_OnExit(object sender, EventArgs e)
        {
            Disconnect();
            HideNotifyIcon();
            App.Current.Shutdown();
        }

        private static void Disconnect()
        {
            if (client == null) { return; }

            if (!client.CanDisconnect)
            {
                return;
            }

            var sw = new Stopwatch();
            sw.Start();
            client.Disconnect();

            while (sw.ElapsedMilliseconds <= 4000 && !client.CanConnect)
            {
                Thread.Sleep(250);
            }
        }

        private static void HideNotifyIcon()
        {
            App.Current?.Dispatcher?.Invoke(() =>
            {
                var window = (MainWindow)App.Current?.MainWindow;
                window.HideNotifyIcon();
            });
        }

        private static void Client_OnEarthquake(object sender, EPSPQuakeEventArgs e)
        {
            AddHistory(e);
        }

        private static void Client_OnTsunami(object sender, EPSPTsunamiEventArgs e)
        {
            AddHistory(e);
        }

        private static void Client_OnEEWTest(object sender, EPSPEEWTestEventArgs e)
        {
            // Deprecated: 緊急地震速報（警報）に置き換えます
            //AddHistory(e);
        }

        private static void Client_OnEEW(object sender, EPSPEEWEventArgs e)
        {
            AddHistory(e);
        }

        private static void Client_OnNewUserquakeEvaluation(object sender, UserquakeEvaluateEventArgs e)
        {
            AddUserquakeHistory(e);
        }

        private static void Client_OnUpdateUserquakeEvaluation(object sender, UserquakeEvaluateEventArgs e)
        {
            AddUserquakeHistory(e);
        }
        
        private static void AddHistory(EventArgs e, bool fromLive = true)
        {
            if (fromLive && TryBufferLiveEvent(e)) { return; }
            var obj = Factory.WrapEventArgs(e, client.CalcNowProtocolTime, viewModel.InformationViewModel);
            App.Current.Dispatcher.Invoke(() =>
            {
                viewModel.InformationViewModel.Histories.Insert(0, obj);
                if (viewModel.InformationViewModel.Histories.Count > HistoryLimit)
                {
                    viewModel.InformationViewModel.Histories.RemoveAt(HistoryLimit);
                }
            });
        }

        private static void AddUserquakeHistory(UserquakeEvaluateEventArgs eventArgs, bool fromLive = true)
        {
            if (fromLive && TryBufferLiveEvent(eventArgs)) { return; }
            App.Current.Dispatcher.Invoke(() =>
            {
                // 開始日時が同じものが存在する場合は上書き更新する
                var histories = viewModel.InformationViewModel.Histories;
                var existItem = histories.FirstOrDefault(e => (e is EPSPUserquakeView view) && (view.EventArgs.StartedAt == eventArgs.StartedAt));

                if (existItem == null)
                {
                    var obj = Factory.WrapEventArgs(eventArgs, client.CalcNowProtocolTime, viewModel.InformationViewModel);
                    histories.Insert(0, obj);
                    if (histories.Count > HistoryLimit)
                    {
                        histories.RemoveAt(HistoryLimit);
                    }
                }
                else if (existItem is EPSPUserquakeView view && view.EventArgs.UpdatedAt < eventArgs.UpdatedAt)
                {
                    view.EventArgs = eventArgs;
                }
            });
        }

        private static string ConvertScale(int scale) => DrillFeedClient.ConvertScale(scale);

        private static async void Window_OnUserquake(object sender, EventArgs e)
        {
            // 模擬接続先へだけ送る。実ネットワークへは出さない
            bool sent = await DrillFeedClient.SendUserquakeAsync(configuration.AreaCode);
            MessageBox.Show(sent
                ? "地震感知情報を発信しました。"
                : "地震感知情報を発信できませんでした。模擬接続先を確認してください。",
                "Quake Test Drill Peer", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static void Client_ConnectionsChanged(object sender, EventArgs e)
        {
            // 訓練専用版: 接続表示は DrillFeedClient 側で行う
        }

        private static void Client_OnAreapeers(object sender, EventArgs e)
        {
            // 訓練専用版: ピア分布は模擬接続先から取得する
        }

        private static void Client_StateChanged(object sender, EventArgs e)
        {
            // 訓練専用版: 状態表示は DrillFeedClient.ConnectionChanged で行う。
            // 自動更新の確認は行わない。
        }

    }
}
