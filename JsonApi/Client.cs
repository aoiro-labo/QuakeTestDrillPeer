using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace JsonApi
{
    public enum Code
    {
        Earthquake = 551,
        Tsunami = 552,
        [Obsolete("代わりに EEW を使用してください。")]
        EEWTest = 554,
        EEW = 556,
        UserquakeEvaluation = 9611,
    }

    public class Client
    {
        static readonly HttpClientHandler handler = new HttpClientHandler()
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
        };
        static readonly HttpClient client = new(handler);

        // 訓練専用: 接続先は模擬接続先の配信（127.0.0.1）に固定する。実APIへは接続しない。
        public static string BaseUrl { get; set; } = "http://127.0.0.1:8765/p2pquake/v2";

        public async static Task<BasicData[]> Get(int limit = 100, int offset = 0, params Code[] codes)
        {
            var url = $"{BaseUrl}/history?limit={limit}&offset={offset}{(codes.Length > 0 ? "&" : "")}{string.Join('&', codes.Select(e => $"codes={(int)e}"))}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url)
            {
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            };
            // 応答しない模擬接続先で履歴取得（表示リセット含む）が
            // 長時間止まらないよう、10秒で打ち切る
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var response = await client.SendAsync(request, timeout.Token);
            response.EnsureSuccessStatusCode();
            string body = await response.Content.ReadAsStringAsync();

            var deserializeOptions = new JsonSerializerOptions()
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            };
            var items = JsonSerializer.Deserialize<BasicData[]>(body, deserializeOptions);

            return items;
        }
    }
}
