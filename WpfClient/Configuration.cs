using Microsoft.Win32;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WpfClient
{
    public class ConfigurationManager
    {
        public static bool IsFirstBoot { get; set; } = false;

        private static Configuration configuration;
        public static Configuration Configuration
        {
            get
            {
                if (configuration == null)
                {
                    configuration = Load();
                    Configuration.ReflectBootAtStartup(configuration.BootAtStartup);
                }

                return configuration;
            }
        }

        public static bool Save()
        {
            try
            {
                string json = JsonSerializer.Serialize(Configuration);
                File.WriteAllText(Filename(), json);
                return true;
            }
            catch (Exception)
            {
                // FIXME: エラーハンドリングする
                return false;
            }
        }

        private static Configuration Load()
        {
            if (!File.Exists(Filename()))
            {
                IsFirstBoot = true;
                return new Configuration();
            }

            try
            {
                string json = File.ReadAllText(Filename());
                return JsonSerializer.Deserialize<Configuration>(json);
            }
            catch (Exception)
            {
                // FIXME: エラーハンドリングする
                return new Configuration();
            }
        }

        private static string Filename()
        {
            return Path.ChangeExtension(Application.ExecutablePath, ".json");
        }
    }

    public class Notification
    {
        public bool Enabled { get; set; }
        public bool Show { get; set; }
        public bool Notice { get; set; }
        public bool Sound { get; set; }
        // XXX: EEW のみ
        public bool VoiceGuidance { get; set; }
    }

    public class EarthquakeNotification : Notification
    {
        public int MinScale { get; set; } = 10;
        public bool Foreign { get; set; }
    }

    public class Configuration
    {
        public event EventHandler OnChangeEPSPConfiguration = (s, e) => { };

        // 起動
        private bool bootAtStartup = false;
        public bool BootAtStartup
        {
            get => bootAtStartup;
            set
            {
                bootAtStartup = value;
                ReflectBootAtStartup(value);
            }
        }

        public bool MinimizeAtBoot { get; set; } = false;
        public bool AutoUpdate { get; set; } = false; // 訓練専用版: 自動更新は無効
        // 模擬接続先（ループバック／プライベートアドレスのみ有効）
        public string TrainingHost { get; set; } = "127.0.0.1";
        public int TrainingPort { get; set; } = 8765;
        // 電文内の訓練表記（【訓練】等）を無視して実際と同じ表示にする。既定は無効。
        // ウォーターマーク「実際の情報ではありません」はこの設定でも消えない
        public bool IgnoreTrainingNotation { get; set; } = false;

        // 接続
        private bool portOpen = false; // 訓練専用版: ポート開放はしない
        public bool PortOpen
        {
            get => portOpen;
            set
            {
                portOpen = value;
                OnChangeEPSPConfiguration(this, EventArgs.Empty);
            }
        }

        private bool useUPnP = false;
        public bool UseUPnP
        {
            get => useUPnP;
            set {
                useUPnP = value;
                OnChangeEPSPConfiguration(this, EventArgs.Empty);
            }
        }

        private int port = 6911;
        public int Port
        {
            get => port;
            set
            {
                port = value;
                OnChangeEPSPConfiguration(this, EventArgs.Empty);
            }
        }

        private bool disconnectionComplement = true;
        public bool DisconnectionComplement
        {
            get => disconnectionComplement;
            set
            {
                disconnectionComplement = value;
                OnChangeEPSPConfiguration(this, EventArgs.Empty);
            }
        }

        // 「揺れた！」
        private int areaCode = 900;
        public int AreaCode
        {
            get => areaCode;
            set
            {
                areaCode = value;
                OnChangeEPSPConfiguration(this, EventArgs.Empty);
            }
        }

        public bool SendIfMiddleDoubleClick { get; set; } = false;
        public bool SendIfRightDoubleClick { get; set; } = false;

        // 表示・通知
        public EarthquakeNotification EarthquakeNotification { get; set; } = new EarthquakeNotification() { Enabled = true, Notice = false, Show = true, Sound = true, Foreign = false };
        public Notification UserquakeNotification { get; set; } = new Notification() { Enabled = true, Notice = false, Show = true, Sound = true };
        public Notification TsunamiNotification { get; set; } = new Notification() { Enabled = true, Notice = false, Show = true, Sound = true };
        public Notification EEWTestNotification { get; set; } = new Notification() { Enabled = true, Notice = false, Show = true, Sound = true, VoiceGuidance = true };

        // XXX: このメソッドはここにあるべきなのか？
        public static void ReflectBootAtStartup(bool bootAtStartup)
        {
            var regKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (bootAtStartup)
            {
                regKey.SetValue(Application.ProductName, Application.ExecutablePath);
                return;
            }
            if (regKey.GetValue(Application.ProductName) != null)
            {
                regKey.DeleteValue(Application.ProductName);
            }
        }
    }
}
