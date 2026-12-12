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

        [STAThread]
        public static void Main(string[] args)
        {
            configuration = ConfigurationManager.Configuration;


            using var mutex = new Mutex(false, "YuresouTrainingPeer");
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
                    MessageBox.Show("既に起動しています。", "揺想訓練ピア（訓練専用）");
                }
                return;
            }
            Task.Run(() => { RunNamedPipe(); });

            // 訓練専用版: 自動更新・クラッシュ送信は行わない
            Task.Run(() => { BootTrainingPeer(); });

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

        private static void BootTrainingPeer()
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
            // 揺想 Yuresou の模擬配信（127.0.0.1）だけを受信する
            TrainingFeedClient.ConnectionChanged += (sender2, connected) =>
            {
                App.Current.Dispatcher.Invoke(() =>
                {
                    viewModel.Status = connected ? "訓練配信に接続中" : "訓練配信に未接続";
                    viewModel.StatusIconGlyph = connected ? "\xEC27" : "\xF384";
                    viewModel.PortStatus = $"接続先: 127.0.0.1:{configuration.TrainingPort}";
                    viewModel.NumberOfPeersLabel = "訓練専用";
                    viewModel.CanSendUserquake = false;
                    viewModel.StatusViewModel.NumberOfPeers = $"127.0.0.1:{configuration.TrainingPort}（模擬配信）";
                    viewModel.StatusViewModel.Connections = connected ? "受信中" : "未接続（Yuresouの訓練報APIを確認）";
                    viewModel.StatusViewModel.PortStatus = "開放しません";
                    viewModel.StatusViewModel.KeyStatus = "発信しません";
                    viewModel.StatusViewModel.StatusTitle = connected
                        ? "訓練配信に接続されています。"
                        : "訓練配信に接続されていません。";
                    viewModel.StatusViewModel.StatusDescription =
                        "実P2Pネットワーク・実サーバーへは接続しません。揺想 Yuresou の模擬配信だけを受信します。表示される情報はすべて訓練用です。";
                });
                if (connected) { RefreshInformation(); }
            };
            TrainingFeedClient.Start(client, configuration.TrainingPort);
            ReadHistories();
        }

        public static void RefreshInformation()
        {
            App.Current?.Dispatcher?.Invoke(() =>
            {
                viewModel.InformationViewModel.Histories.Clear();
            });
            ReadHistories();
        }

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
        
        private static void AddHistory(EventArgs e)
        {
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

        private static void AddUserquakeHistory(UserquakeEvaluateEventArgs eventArgs)
        {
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

        private async static void ReadHistories()
        {
            try
            {
                await ReadAndAddHistories();
            } catch (Exception)
            {
                // Yuresou 未起動時は履歴なしで続行する
            } finally
            {
                viewModel.InformationViewModel.IsLoading = false;
            }
        }

        private async static Task ReadAndAddHistories() {
            var items = await JsonApi.Client.Get(100, 0, Code.Earthquake, Code.Tsunami, Code.EEW, Code.UserquakeEvaluation);
            foreach (var item in items.Reverse())
            {
                var eventArgs = TrainingFeedClient.Convert(item);
                if (eventArgs is UserquakeEvaluateEventArgs evaluation)
                {
                    AddUserquakeHistory(evaluation);
                }
                else if (eventArgs != null)
                {
                    AddHistory(eventArgs);
                }
            }
            viewModel.InformationViewModel.SelectedIndex = 0;
        }

        private static string ConvertScale(int scale) => TrainingFeedClient.ConvertScale(scale);

        private static void Window_OnUserquake(object sender, EventArgs e)
        {
            MessageBox.Show("訓練専用版では地震感知情報を発信しません。", "揺想訓練ピア（訓練専用）", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static void Client_ConnectionsChanged(object sender, EventArgs e)
        {
            App.Current.Dispatcher.Invoke(() =>
            {
                viewModel.StatusViewModel.Connections = "訓練配信のみ";
            });
        }

        private static void Client_OnAreapeers(object sender, EventArgs e)
        {
            App.Current.Dispatcher.Invoke(() =>
            {
                viewModel.NumberOfPeersLabel = "訓練専用";
                viewModel.StatusViewModel.NumberOfPeers = $"127.0.0.1:{configuration.TrainingPort}（模擬配信）";

                var epspAreas = Resource.epsp_area.Split('\n').Skip(1).Select(e => e.Split(',')).ToDictionary(e => e[0], e => e[4]);

                viewModel.StatusViewModel.AreapeerText = String.Join("\n", client.AreaPeerDictionary.Where(e => epspAreas.ContainsKey(e.Key)).OrderBy(e => e.Key).Select((area) => $"{epspAreas[area.Key]}: {area.Value}ピア"));

                var mapDrawer = new MapDrawer()
                {
                    MapType = Map.Model.MapType.JAPAN_1024,
                    Areapeers = client.AreaPeerDictionary.Where(e => epspAreas.ContainsKey(e.Key)).Select(e => new Map.Model.Areapeer(e.Key, e.Value)).ToList(),
                };
                var png = mapDrawer.DrawAsPng();

                var bitmapImage = new BitmapImage();
                bitmapImage.BeginInit();
                bitmapImage.StreamSource = png;
                bitmapImage.EndInit();
                viewModel.StatusViewModel.BitmapImage = bitmapImage;
            });
        }

        private static void Client_StateChanged(object sender, EventArgs e)
        {
            // 訓練専用版: 状態表示は TrainingFeedClient.ConnectionChanged で行う。
            // 自動更新の確認は行わない。
        }

    }
}
