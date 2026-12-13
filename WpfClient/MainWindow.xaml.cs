using ModernWpf.Controls;

using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Navigation;

namespace WpfClient
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        public event EventHandler OnExit = (s, e) => { };
        public event EventHandler OnUserquake = (s, e) => { };
        private Configuration configuration;
        private NotifyIcon icon;
        private ContextMenuStrip menu;

        private readonly UIElement deferredContent;
        private bool contentAttached;

        public MainWindow()
        {
            InitializeComponent();

            // フォント列挙が終わるまで中身を付けない。付けたまま表示すると
            // 最初のレイアウトでUIスレッドが列挙を待って数秒張り付くため、
            // 先に空のウィンドウ（とトレイアイコン）を出し、完了後に中身を付ける。
            deferredContent = (UIElement)Content;
            Content = null;

            // ModernWpfのタイトルバーはTextBlockを持つため、Show時の
            // Measureでフォント列挙を待ってしまう。完了までは標準の
            // ウィンドウ枠で出し、完了後にModernスタイルへ戻す。
            ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(this, false);

            InitializeNotifyIcon();

            configuration = ConfigurationManager.Configuration;

            _ = AttachContentWhenFontsReadyAsync();
        }

        private async Task AttachContentWhenFontsReadyAsync()
        {
            System.Windows.Media.DrawingBrush watermark = null;
            try
            {
                watermark = await FontWarmup.Start();
            }
            catch
            {
                // ウォームアップに失敗しても中身は付ける（従来どおり表示時に列挙される）
            }

            await Dispatcher.InvokeAsync(() =>
            {
                if (contentAttached) { return; }
                contentAttached = true;
                ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(this, true);
                if (watermark != null)
                {
                    WatermarkOverlay.Background = watermark;
                }
                Content = deferredContent;

                // 中身を外している間に進んだ初期ナビゲーション（Statusページ）を
                // 選択中の項目に合わせ直す。付け直し直後は選択・遷移の順序が
                // 定まらないため、Loaded後に明示的に遷移させる。
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    // 中身を外していた間はNavigationViewの選択が確定せず
                    // SelectionChangedも来ないため、選択状態から項目を決める
                    var viewModel = (RootViewModel)DataContext;
                    var selected = RootNavigation.SelectedItem as NavigationViewItem
                        ?? RootNavigation.MenuItems.OfType<NavigationViewItem>()
                            .FirstOrDefault(item => (string)item.Tag == (viewModel.InformationIsSelected ? "Information" : "Status"))
                        ?? RootNavigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault();
                    if (selected != null)
                    {
                        RootNavigation.SelectedItem = selected;
                        ApplyNavigation(selected);
                    }
                    // Navigate()でSourceバインディングを切らないよう、
                    // バインディング経由で遷移させる
                    var sourceBinding = System.Windows.Data.BindingOperations.GetBindingExpression(
                        RootFrame, System.Windows.Controls.Frame.SourceProperty);
                    if (sourceBinding != null)
                    {
                        sourceBinding.UpdateTarget();
                    }
                    else
                    {
                        RootFrame.Navigate(new Uri(viewModel.PageFileName, UriKind.Relative));
                    }
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            });

            // トレイメニューはGDI側の列挙完了後に作る
            try
            {
                if (FontWarmup.GdiWarmup != null)
                {
                    await FontWarmup.GdiWarmup;
                }
            }
            catch
            {
                // 失敗してもメニューは作る
            }
            await Dispatcher.InvokeAsync(InitializeNotifyMenu);
        }

        private void ShowWindow()
        {
            Show();
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            Activate();
        }

        private void SendUserquake()
        {
            // FIXME: 送信時のフィードバックをどうするか考えてない
            OnUserquake(this, EventArgs.Empty);
        }

        // ---------------------------------------------------------------------
        // ウィンドウ上の処理
        // ---------------------------------------------------------------------
        private void NavigationView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            ApplyNavigation((NavigationViewItem)args.SelectedItem);
        }

        private void ApplyNavigation(NavigationViewItem item)
        {
            var viewModel = (RootViewModel)DataContext;

            viewModel.BindingDataContext = item.Tag switch
            {
                "Information" => viewModel.InformationViewModel,
                "Setting" => viewModel.SettingViewModel,
                "Status" => viewModel.StatusViewModel,
                _ => throw new NotImplementedException(),
            };
            viewModel.PageFileName = $"Pages/{item.Tag}.xaml";
        }

        private void Frame_Navigated(object sender, NavigationEventArgs e)
        {
            var frame = (System.Windows.Controls.Frame)sender;
            while (frame.CanGoBack)
            {
                frame.RemoveBackEntry();
            }
            ((FrameworkElement)e.Content).DataContext = ((RootViewModel)DataContext).BindingDataContext;
        }

        private void UpdateHyperlink_Click(object sender, RoutedEventArgs e)
        {
            // 訓練専用版: 自動更新は無効
        }

        private void ShakeButton_Click(object sender, RoutedEventArgs e)
        {
            SendUserquake();
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = true;
            Hide();
        }

        // ---------------------------------------------------------------------
        // トレイアイコンの処理
        // ---------------------------------------------------------------------
        public void HideNotifyIcon()
        {
            if (icon != null)
            {
                icon.Visible = false;
            }
        }

        private void InitializeNotifyIcon()
        {
            icon = new NotifyIcon()
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath),
                Text = "Quake Test Drill Peer",
                Visible = true,
            };
            icon.MouseDoubleClick += NotifyIcon_MouseDoubleClick;

            // ContextMenuStrip の生成は既定フォント取得で全フォント走査を
            // 踏むため、FontWarmup 完了後（InitializeNotifyMenu）まで遅らせる
        }

        private void InitializeNotifyMenu()
        {
            menu = new ContextMenuStrip();
            menu.Items.Add("表示", null, MenuShowItem_Click);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("揺れた！", null, MenuShakeItem_Click);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("終了", null, MenuExitItem_Click);

            icon.ContextMenuStrip = menu;
        }

        private void MenuExitItem_Click(object sender, EventArgs e)
        {
            OnExit(this, EventArgs.Empty);
        }

        private void MenuShakeItem_Click(object sender, EventArgs e)
        {
            SendUserquake();
        }

        private void MenuShowItem_Click(object sender, EventArgs e)
        {
            ShowWindow();
        }

        private void NotifyIcon_MouseDoubleClick(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            /* Note: MouseButtons
             *  Left は Primary, Right は Secondary の意味
             *  （主副を入れ替えると Left は左ではなくなる）
             */
            if (e.Button == MouseButtons.Left)
            {
                ShowWindow();
            }
            if (e.Button == MouseButtons.Right && configuration.SendIfRightDoubleClick)
            {
                SendUserquake();
            }
            if (e.Button == MouseButtons.Middle && configuration.SendIfMiddleDoubleClick)
            {
                SendUserquake();
            }
        }

        private void Frame_Navigating(object sender, NavigatingCancelEventArgs e)
        {
            if (e.NavigationMode != NavigationMode.New) { e.Cancel = true; }
        }
    }
}
