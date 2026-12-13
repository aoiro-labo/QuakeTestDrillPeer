using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace WpfClient
{
    // WPFのフォント列挙を背景スレッドで済ませる。
    //
    // Windows Font Cache サービスが無効な環境では、最初のテキスト描画で
    // システム＋ユーザーフォント全件（この環境では約15,000ファイル／
    // 6,028ファミリー）の走査が走り、実測で5〜14秒かかる。どのフォント名を
    // 指定しても（ファイルURI指定でも）初回に必ず発生し、UIスレッドで踏むと
    // 起動直後のウィンドウがその間張り付く。
    //
    // 列挙結果はプロセス内で共有されるため、背景スレッドで先に
    // SystemFontFamilies と実際に使う書体の整形を済ませておけば、
    // UIスレッド側の初回描画は待ちなしになる。
    //
    // WPF（DirectWrite）とは別に、トレイメニュー（WinForms／GDI+）も
    // SystemFonts.MenuFont の取得で全フォント走査が走る（実測16.7秒）。
    // こちらも背景で済ませ、メニュー生成自体は完了後まで遅らせる。
    // 両者は独立しているので並列に走らせる。
    internal static class FontWarmup
    {
        private static readonly object gate = new object();
        private static Task<DrawingBrush> warmupTask;
        private static Task gdiTask;

        // WPF側の完了でウィンドウ中身を付け、GDI側の完了でトレイメニューを作る。
        // 両方待つと遅い方（GDI、実測16.7秒）に引きずられるため分ける。
        public static Task GdiWarmup
        {
            get { lock (gate) { return gdiTask; } }
        }

        public static Task<DrawingBrush> Start()
        {
            lock (gate)
            {
                if (warmupTask == null)
                {
                    gdiTask = Task.Run(() =>
                    {
                        // WinForms／GDI+ 側の列挙（トレイメニューの既定フォント）
                        _ = System.Drawing.SystemFonts.MenuFont.Name;
                    });
                    warmupTask = Task.Run(WarmUp);
                }
                return warmupTask;
            }
        }

        private static DrawingBrush WarmUp()
        {

            // 列挙そのものを発生させる
            _ = Fonts.SystemFontFamilies.Count;

            // 実際に使う書体・文字種の整形まで済ませる
            // （既定の Segoe UI、日本語フォールバック、アイコン用 MDL2）
            Format("Segoe UI", "Quake Test Drill Peer 緊急地震速報");
            Format("Segoe MDL2 Assets", "\uEC27");

            // ウォーターマークもここで作る（Yu Gothic UI の整形を含む）
            return CreateWatermarkBrush();
        }

        private static void Format(string family, string text)
        {
            var typeface = new Typeface(new FontFamily(family), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var formatted = new FormattedText(
                text,
                CultureInfo.GetCultureInfo("ja-JP"),
                FlowDirection.LeftToRight,
                typeface,
                14,
                Brushes.Black,
                1.0);
            _ = formatted.Width;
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
                FlowDirection.LeftToRight,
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
    }
}
