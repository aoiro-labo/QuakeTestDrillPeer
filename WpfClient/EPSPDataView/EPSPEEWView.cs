using Client.Peer;

using Map.Controller;
using Map.Model;

using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace WpfClient.EPSPDataView
{
    public class EPSPEEWView : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        public EPSPEEWEventArgs EventArgs { get; init; }
        public IFrameModel FrameModel { get; init; }

        public string Time => EventArgs.ReceivedAt.ToString("dd日HH時mm分");
        public string DetailTime => EventArgs?.ReceivedAt.ToString("dd日HH時mm分ss秒fff");
        public Visibility TestLabelVisibility => (!DrillFeedClient.IgnoreTrainingNotation && (EventArgs?.Areas.Contains(-1) ?? false)) ? Visibility.Visible : Visibility.Collapsed;

        // 地図は詳細が表示されたときに初めて生成する。履歴100件分の
        // EEW地図（JAPAN_4096）を起動時に全件描くとCPUとメモリを圧迫するため。
        private readonly object imageLock = new object();
        private byte[] pngImage = Resource.loading;
        private BitmapImage bitmapImage;
        private bool imageRequested;

        private byte[] PngImage
        {
            set
            {
                lock (imageLock)
                {
                    pngImage = value;
                    bitmapImage = null;
                }
                OnPropertyChanged("BitmapImage");
            }
        }

        public BitmapImage BitmapImage
        {
            get
            {
                lock (imageLock)
                {
                    if (!imageRequested)
                    {
                        imageRequested = true;
                        StartDrawMap();
                    }
                    if (bitmapImage == null)
                    {
                        if (pngImage == null) { return null; }
                        bitmapImage = new BitmapImage();
                        bitmapImage.BeginInit();
                        bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                        // 表示幅に対して過大な解像度でデコードして保持しない
                        // （地震詳細地図と同じ上限）
                        bitmapImage.DecodePixelWidth = 2048;
                        bitmapImage.StreamSource = new MemoryStream(pngImage);
                        bitmapImage.EndInit();
                        bitmapImage.Freeze();
                        // デコード済みなのでPNGバイト列は保持しない。
                        // 次の更新では PngImage セッターが新しい列を入れる。
                        pngImage = null;
                    }
                    return bitmapImage;
                }
            }
        }

        private void StartDrawMap()
        {
            // 画像生成スレッド
            _ = Task.Run(() =>
            {
                if (EventArgs == null) { return; }
                if (EventArgs.IsCancelled) { return; }

                var mapDrawer = new MapDrawer()
                {
                    MapType = Map.Model.MapType.JAPAN_4096,
                    Trim = true,
                    EEWPoints = EventArgs.Areas.Select(i => new Map.Model.EEWPoint(i.ToString())).ToArray(),
                    HideNote = true,
                    PreferedAspectRatio = (FrameModel.FrameWidth / 2) / (FrameModel.FrameHeight - 40),
                };
                var png = mapDrawer.DrawAsPng();

                using (var ms = new MemoryStream())
                {
                    png.CopyTo(ms);
                    PngImage = ms.ToArray();
                }
            });
        }

        public string Hypocenter
        {
            get
            {
                if (EventArgs?.Hypocenter != null && EEWConverter.GetHypocenter(EventArgs.Hypocenter) != null)
                {
                    return $"{EEWConverter.GetHypocenter(EventArgs.Hypocenter)} で地震";
                }
                return "";
            }
        }

        public string Areas
        {
            get
            {
                if (EventArgs?.Areas == null)
                {
                    return "（不明）";
                }

                var areaNames =
                    EventArgs.Areas.Where(area => !(DrillFeedClient.IgnoreTrainingNotation && area == -1))
                    .Select(area =>
                    {
                        return EEWConverter.GetArea(area) ?? "（不明）";
                    });

                return string.Join('　', areaNames);
            }
        }

        public string Caption
        {
            get
            {
                if (EventArgs.IsCancelled)
                {
                    return "緊急地震速報（警報） 取消";
                }

                if (EventArgs.IsFollowUp)
                {
                    return "緊急地震速報（警報） 続報";
                }

                return "緊急地震速報（警報）";
            }
        }

        public EPSPEEWView()
        {

        }

        public EPSPEEWView(EPSPEEWEventArgs eventArgs, IFrameModel frameModel)
        {
            EventArgs = eventArgs;
            FrameModel = frameModel;
        }




        // See: https://docs.microsoft.com/ja-jp/dotnet/desktop/wpf/data/how-to-implement-property-change-notification
        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
