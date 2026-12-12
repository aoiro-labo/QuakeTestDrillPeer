using Client.App;
using Client.App.Userquake;
using Client.Peer;

using JsonApi;

using Map.Model;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using TsunamiCategory = Client.Peer.TsunamiCategory;

namespace WpfClient
{
    /// <summary>
    /// 訓練専用版の受信経路。模擬接続先のP2P地震情報配信
    /// （127.0.0.1 の /p2pquake/v2/ws）だけに接続し、実P2Pネットワーク・
    /// 実サーバーへは接続しない。切断時は数秒おきに再接続する。
    /// </summary>
    public static class DrillFeedClient
    {
        public static event EventHandler<bool> ConnectionChanged = (s, e) => { };
        public static event EventHandler<PeerStatus> PeerStatusChanged = (s, e) => { };

        public sealed record PeerStatus(int Total, int Connections, int MaxConnections,
            IReadOnlyDictionary<string, int> Areas);

        private static string host = "127.0.0.1";
        private static int port = 8765;
        private static ClientWebSocket currentSocket;
        private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(5) };

        // 模擬接続先はループバック／プライベートアドレスのみ。それ以外は127.0.0.1へ寄せる
        public static (string Host, int Port) NormalizeEndpoint(string hostValue, int portValue)
        {
            string h = (hostValue ?? "").Trim();
            bool allowed = h.Equals("localhost", StringComparison.OrdinalIgnoreCase);
            if (!allowed && IPAddress.TryParse(h, out var ip))
            {
                byte[] b = ip.GetAddressBytes();
                allowed = IPAddress.IsLoopback(ip)
                    || (b.Length == 4 && (b[0] == 10
                        || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                        || (b[0] == 192 && b[1] == 168)
                        || (b[0] == 169 && b[1] == 254)));
            }
            if (!allowed) h = "127.0.0.1";
            int p = portValue is >= 1 and <= 65535 ? portValue : 8765;
            return (h, p);
        }

        public static void Configure(string hostValue, int portValue)
        {
            var (h, p) = NormalizeEndpoint(hostValue, portValue);
            if (h == host && p == port) return;
            host = h;
            port = p;
            JsonApi.Client.BaseUrl = $"http://{host}:{port}/p2pquake/v2";
            try { currentSocket?.Abort(); } catch { }
        }

        public static void Start(MediatorContext client, string hostValue, int portValue)
        {
            Configure(hostValue, portValue);
            JsonApi.Client.BaseUrl = $"http://{host}:{port}/p2pquake/v2";
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    try
                    {
                        using var ws = new ClientWebSocket();
                        currentSocket = ws;
                        await ws.ConnectAsync(new Uri($"ws://{host}:{port}/p2pquake/v2/ws"), CancellationToken.None);
                        ConnectionChanged(null, true);
                        _ = PollPeersAsync(ws);
                        var buffer = new byte[1024 * 1024];
                        var sb = new StringBuilder();
                        while (ws.State == WebSocketState.Open)
                        {
                            var result = await ws.ReceiveAsync(buffer, CancellationToken.None);
                            if (result.MessageType == WebSocketMessageType.Close) break;
                            sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                            if (!result.EndOfMessage) continue;
                            string json = sb.ToString();
                            sb.Clear();
                            Dispatch(client, json);
                        }
                    }
                    catch
                    {
                        // 模擬接続先が未起動・再起動中など。再接続を続ける
                    }
                    ConnectionChanged(null, false);
                    await Task.Delay(3000);
                }
            });
        }

        // ピア数・地域別分布を模擬接続先から取得する
        private static async Task PollPeersAsync(ClientWebSocket ws)
        {
            while (ws.State == WebSocketState.Open)
            {
                try
                {
                    string json = await http.GetStringAsync($"http://{host}:{port}/p2pquake/v2/peers");
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    var areas = new Dictionary<string, int>();
                    if (root.TryGetProperty("areas", out var areasElement))
                        foreach (var property in areasElement.EnumerateObject())
                            areas[property.Name] = property.Value.GetInt32();
                    PeerStatusChanged(null, new PeerStatus(
                        root.GetProperty("total").GetInt32(),
                        root.GetProperty("connections").GetInt32(),
                        root.GetProperty("maxConnections").GetInt32(),
                        areas));
                }
                catch
                {
                    // 取得できない間は表示を維持する
                }
                await Task.Delay(10000);
            }
        }

        /// <summary>「揺れた！」を模擬接続先へ送る。実ネットワークへは出さない。</summary>
        public static async Task<bool> SendUserquakeAsync(int areaCode)
        {
            try
            {
                using var content = new StringContent(
                    JsonSerializer.Serialize(new { areaCode }), Encoding.UTF8, "application/json");
                using var response = await http.PostAsync(
                    $"http://{host}:{port}/p2pquake/v2/userquake", content);
                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        private static void Dispatch(MediatorContext client, string json)
        {
            BasicData item;
            try
            {
                item = JsonSerializer.Deserialize<BasicData>(json, new JsonSerializerOptions()
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                });
            }
            catch
            {
                return;
            }
            switch (Convert(item))
            {
                case EPSPQuakeEventArgs quake:
                    client.InjectEarthquake(quake);
                    break;
                case EPSPTsunamiEventArgs tsunami:
                    client.InjectTsunami(tsunami);
                    break;
                case EPSPEEWEventArgs eew:
                    client.InjectEEW(eew);
                    break;
                case EPSPEEWTestEventArgs eewTest:
                    client.InjectEEWTest(eewTest);
                    break;
                case UserquakeEvaluateEventArgs evaluation:
                    client.InjectUserquakeEvaluation(evaluation);
                    break;
            }
        }

        /// <summary>模擬配信のJSON（本家形式）を表示・通知用のイベント引数へ変換する。</summary>
        public static EventArgs Convert(BasicData item)
        {
            if (item is JMAQuake quake)
            {
                var eventArgs = new EPSPQuakeEventArgs()
                {
                    InformationType = quake.Issue.Type switch
                    {
                        "ScalePrompt" => QuakeInformationType.ScalePrompt,
                        "Destination" => QuakeInformationType.Destination,
                        "ScaleAndDestination" => QuakeInformationType.ScaleAndDestination,
                        "DetailScale" => QuakeInformationType.Detail,
                        "Foreign" => QuakeInformationType.Foreign,
                        _ => QuakeInformationType.Unknown,
                    },
                    TsunamiType = quake.Earthquake.DomesticTsunami switch
                    {
                        "None" => DomesticTsunamiType.None,
                        "Checking" => DomesticTsunamiType.Checking,
                        "NonEffective" => DomesticTsunamiType.None,
                        "Watch" => DomesticTsunamiType.Effective,
                        "Warning" => DomesticTsunamiType.Effective,
                        _ => DomesticTsunamiType.Unknown,
                    },
                    Depth = quake.Earthquake.Hypocenter.Depth == 0 ? "ごく浅い" : quake.Earthquake.Hypocenter.Depth == -1 ? "不明" : $"{quake.Earthquake.Hypocenter.Depth}km",
                    Destination = quake.Earthquake.Hypocenter.Name,
                    Magnitude = $"{quake.Earthquake.Hypocenter.Magnitude.ToString(NumberFormatInfo.InvariantInfo)}",
                    OccuredTime = DateTime.Parse(quake.Earthquake.Time).ToString("d日HH時mm分"),
                    Scale = ConvertScale(quake.Earthquake.MaxScale),
                    Latitude = quake.Earthquake.Hypocenter.Latitude <= -200 ? "" : $"{(quake.Earthquake.Hypocenter.Latitude > 0 ? 'N' : 'S')}{Math.Abs(quake.Earthquake.Hypocenter.Latitude).ToString(NumberFormatInfo.InvariantInfo)}",
                    Longitude = quake.Earthquake.Hypocenter.Longitude <= -200 ? "" : $"{(quake.Earthquake.Hypocenter.Longitude > 0 ? 'E' : 'W')}{Math.Abs(quake.Earthquake.Hypocenter.Longitude).ToString(NumberFormatInfo.InvariantInfo)}",
                    PointList = quake.Points.Select(e =>
                        new QuakeObservationPoint() { Prefecture = e.Pref, Name = e.Addr, Scale = ConvertScale(e.Scale) }
                    ).ToList(),
                    FreeCommentList = (quake.Comments?.FreeFormComment != null && quake.Comments.FreeFormComment != "") ?
                       new List<string>() { quake.Comments.FreeFormComment } : new List<string>()
                };
                if (eventArgs.InformationType == QuakeInformationType.ScalePrompt)
                {
                    eventArgs.Depth = "";
                    eventArgs.Magnitude = "";
                }
                if (eventArgs.InformationType == QuakeInformationType.Destination)
                {
                    eventArgs.Scale = "3以上";
                }
                if (eventArgs.InformationType == QuakeInformationType.Unknown) { return null; }
                return eventArgs;
            }

            if (item is JMATsunami tsunami)
            {
                return new EPSPTsunamiEventArgs()
                {
                    IsCancelled = tsunami.Cancelled,
                    ReceivedAt = DateTime.Parse(tsunami.Time),
                    RegionList = tsunami.Areas.Select(e => new TsunamiForecastRegion()
                    {
                        IsImmediately = e.Immediate,
                        Category = e.Grade switch
                        {
                            "MajorWarning" => TsunamiCategory.MajorWarning,
                            "Warning" => TsunamiCategory.Warning,
                            "Watch" => TsunamiCategory.Advisory,
                            _ => TsunamiCategory.Unknown,
                        },
                        Region = e.Name
                    }).ToList(),
                };
            }

            if (item is EEWDetection eewDetection)
            {
                var eventArgs = new EPSPEEWTestEventArgs()
                {
                    IsTest = !(eewDetection.Type == "Full"),
                    ReceivedAt = DateTime.Parse(eewDetection.Time),
                };
                if (eventArgs.IsTest) { return null; }
                return eventArgs;
            }

            if (item is EEW eew)
            {
                var serial = 1;
                int.TryParse(eew.Issue.Serial, out serial);
                return new EPSPEEWEventArgs()
                {
                    IsTest = false,
                    IsCancelled = eew.Cancelled,
                    IsFollowUp = serial > 1,
                    ReceivedAt = DateTime.Parse(eew.Time),
                    Hypocenter = EEWConverter.GetHypocenterCode(eew.Earthquake?.Hypocenter?.ReduceName),
                    Areas = (eew.Areas ?? Array.Empty<EEWArea>()).Select(e => e.Pref).Distinct().Select(e => EEWConverter.GetAreaCode(e.Replace("奄美(群島)", "奄美").Replace("奄美群島", "奄美").Replace("奄美", "奄美群島"))).ToArray(),
                };
            }

            if (item is UserquakeEvaluation evaluation)
            {
                if (evaluation.Confidence <= 0) { return null; }
                return new UserquakeEvaluateEventArgs()
                {
                    StartedAt = DateTime.Parse(evaluation.StartedAt),
                    UpdatedAt = DateTime.Parse(evaluation.UpdatedAt),
                    Count = evaluation.Count,
                    Confidence = evaluation.Confidence,
                    AreaConfidences = evaluation.AreaConfidences.Where(e => e.Value.Confidence >= 0).ToDictionary(e => e.Key.PadLeft(3, '0'), e => new UserquakeEvaluationArea() { AreaCode = e.Key.PadLeft(3, '0'), Confidence = e.Value.Confidence, Count = e.Value.Count } as IUserquakeEvaluationArea)
                };
            }

            return null;
        }

        public static string ConvertScale(int scale)
        {
            return scale switch
            {
                10 => "1",
                20 => "2",
                30 => "3",
                40 => "4",
                45 => "5弱",
                50 => "5強",
                55 => "6弱",
                60 => "6強",
                70 => "7",
                46 => "5弱以上（推定）",
                _ => "不明",
            };
        }
    }
}
