using ModernWpf.Controls;

using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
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

        public MainWindow()
        {
            InitializeComponent();
            WatermarkOverlay.Background = CreateWatermarkBrush();
            InitializeNotifyIcon();

            configuration = ConfigurationManager.Configuration;
        }

        // QTDVと同じ斜めウォーターマーク「実際の情報ではありません」。
        // 文字を一度だけジオメトリ化してタイルブラシにし、凍結して使い回す。
        private static DrawingBrush CreateWatermarkBrush()
        {
            const double tileWidth = 460;
            const double tileHeight = 200;
            var typeface = new Typeface(new FontFamily("Yu Gothic UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var text = new FormattedText(
                "実際の情報ではありません",
                CultureInfo.GetCultureInfo("ja-JP"),
                System.Windows.FlowDirection.LeftToRight,
                typeface,
                30,
                Brushes.White,
                1.0);
            var geometry = text.BuildGeometry(new Point(0, 0));
            var group = new DrawingGroup();
            // 影と本体を同じタイルに描く
            var shadow = new GeometryDrawing(
                new SolidColorBrush(Color.FromArgb(26, 0, 0, 0)), null, geometry.Clone());
            shadow.Geometry.Transform = new TranslateTransform(1.5, 1.5);
            var body = new GeometryDrawing(
                new SolidColorBrush(Color.FromArgb(33, 255, 255, 255)), null, geometry);
            var tile = new DrawingGroup();
            tile.Children.Add(shadow);
            tile.Children.Add(body);
            tile.Transform = new TransformGroup
            {
                Children = new TransformCollection
                {
                    new RotateTransform(-24),
                    new TranslateTransform(40, 110),
                },
            };
            group.Children.Add(tile);
            var brush = new DrawingBrush(group)
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, tileWidth, tileHeight),
                ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, tileWidth, tileHeight),
                ViewboxUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.None,
            };
            brush.Freeze();
            return brush;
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
            var viewModel = (RootViewModel)DataContext;
            var item = (NavigationViewItem)args.SelectedItem;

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
            icon.Visible = false;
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

            menu = new ContextMenuStrip();
            menu.Items.Add("表示", null, MenuShowItem_Click);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("訓練専用（発信しません）", null, MenuShakeItem_Click);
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
