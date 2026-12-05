using System;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace GlobalToneFX;

/// <summary>
/// 极简 Chrome DevTools Protocol 客户端。
/// 只实现本项目需要的三件事：列目标、Runtime.evaluate、Input.dispatchMouseEvent。
///
/// 为什么要 CDP：网易云 PC 是 CEF 应用，界面是 orpheus:// 下的网页，
/// 除了 DevTools 协议没有别的办法既读 DOM 又派发真实交互。
///
/// 关于自动重连：实测客户端会在批量交互十几秒后主动掐断 DevTools 连接
/// （报 WebSocket 'Aborted'），所以每次求值失败都会重连一次再重试。
/// </summary>
public sealed class CdpClient : IDisposable
{
    public const int DefaultPort = 9222;

    ClientWebSocket ws;
    int nextId = 1;
    readonly int port;
    int reconnectDepth;
    bool allowReconnect = true;

    public string TargetUrl { get; private set; }

    CdpClient(int port)
    {
        this.port = port;
        ws = new ClientWebSocket();
    }

    // ---------------- 目标发现 ----------------

    /// <summary>列出调试端口上的所有目标。端口未开时抛异常。</summary>
    public static JsonArray ListTargets(int port = DefaultPort, int timeoutMs = 3000)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
        string json = http.GetStringAsync($"http://127.0.0.1:{port}/json/list").GetAwaiter().GetResult();
        return JsonNode.Parse(json) as JsonArray ?? new JsonArray();
    }

    public static bool IsPortOpen(int port = DefaultPort)
    {
        try { ListTargets(port, 1500); return true; }
        catch { return false; }
    }

    /// <summary>连到 orpheus 主页面（app.html），排除面板页 subApp.html。</summary>
    public static CdpClient Connect(int port = DefaultPort, int timeoutMs = 10000)
    {
        JsonArray targets;
        try { targets = ListTargets(port); }
        catch { return null; }

        foreach (var t in targets)
        {
            if (t is not JsonObject o) continue;
            string u = o["url"]?.GetValue<string>() ?? "";
            if (!u.Contains("app.html") || u.Contains("subApp.html")) continue;
            var c = ConnectTo(o, u, port, timeoutMs);
            if (c != null) return c;
        }
        return null;
    }

    /// <summary>
    /// 连到「音效面板」所在的页面。
    ///
    /// 关键：面板不是画在 app.html 里的。打开音效面板时客户端会新开一个
    ///   orpheus://orpheus/pub/subApp.html?route=audioEffect&amp;uuid=...
    /// 页面，面板 DOM（.equalizer-select / .cmd-select / .cmd-portal）全在它里面。
    /// 而且两个页面 URL 都含 "app.html" 子串、/json/list 的返回顺序不固定，
    /// 所以必须逐个连上去用 DOM 探针判断，不能想当然取第一个。
    /// </summary>
    public static CdpClient ConnectForPanel(int port = DefaultPort, int timeoutMs = 8000)
    {
        JsonArray targets;
        try { targets = ListTargets(port); }
        catch { return null; }

        foreach (var pass in new[] { true, false })
        {
            foreach (var t in targets)
            {
                if (t is not JsonObject o) continue;
                string u = o["url"]?.GetValue<string>() ?? "";
                if (!u.Contains("orpheus://")) continue;
                if (u.Contains("subApp.html") != pass) continue;

                var c = ConnectTo(o, u, port, timeoutMs);
                if (c == null) continue;

                c.allowReconnect = false;   // 探针本身不递归重连
                try
                {
                    if (c.EvalString("(!!document.querySelector('.equalizer-select'))") == "true")
                    {
                        c.allowReconnect = true;
                        return c;
                    }
                }
                catch { }
                c.Dispose();
            }
        }
        return null;
    }

    static CdpClient ConnectTo(JsonObject target, string url, int port, int timeoutMs)
    {
        string wsUrl = target["webSocketDebuggerUrl"]?.GetValue<string>();
        if (wsUrl == null) return null;

        var c = new CdpClient(port) { TargetUrl = url };
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            c.ws.ConnectAsync(new Uri(wsUrl), cts.Token).GetAwaiter().GetResult();
        }
        catch { c.Dispose(); return null; }
        return c;
    }

    // ---------------- 收发 ----------------

    void Send(string method, JsonObject parameters)
    {
        var msg = new JsonObject
        {
            ["id"] = nextId++,
            ["method"] = method,
            ["params"] = parameters,
        };
        byte[] bytes = Encoding.UTF8.GetBytes(msg.ToJsonString());
        ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None)
          .GetAwaiter().GetResult();
    }

    JsonObject ReceiveOne(int timeoutMs)
    {
        var buf = new byte[1 << 20];
        var sb = new StringBuilder();
        using var cts = new CancellationTokenSource(timeoutMs);
        do
        {
            var r = ws.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token).GetAwaiter().GetResult();
            if (r.MessageType == WebSocketMessageType.Close) return null;
            sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
            if (r.EndOfMessage) break;
        } while (true);

        try { return JsonNode.Parse(sb.ToString()) as JsonObject; }
        catch { return null; }
    }

    /// <summary>执行 JS 并把结果按 returnByValue 取回。</summary>
    public JsonNode Eval(string expression, int timeoutMs = 20000)
    {
        try
        {
            return EvalOnce(expression, timeoutMs);
        }
        catch (Exception ex) when (ex is WebSocketException || ex is InvalidOperationException
                                   || ex is OperationCanceledException || ex is NullReferenceException)
        {
            if (!allowReconnect || reconnectDepth >= 2) throw;
            reconnectDepth++;
            try
            {
                if (!Reconnect()) throw;
                return EvalOnce(expression, timeoutMs);
            }
            finally { reconnectDepth--; }
        }
    }

    JsonNode EvalOnce(string expression, int timeoutMs)
    {
        int id = nextId;
        Send("Runtime.evaluate", new JsonObject
        {
            ["expression"] = expression,
            ["returnByValue"] = true,
            ["awaitPromise"] = true,
            ["userGesture"] = true,
        });

        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            var resp = ReceiveOne(Math.Max(1000, (int)(deadline - DateTime.UtcNow).TotalMilliseconds));
            if (resp == null) throw new InvalidOperationException("CDP 连接已关闭");
            if (resp["id"]?.GetValue<int>() != id) continue;   // 忽略事件

            if (resp["error"] is JsonObject err)
                throw new InvalidOperationException("CDP 错误: " + err.ToJsonString());

            var result = resp["result"];
            if (result?["exceptionDetails"] is JsonObject ex)
                throw new InvalidOperationException("JS 异常: " + ex.ToJsonString());

            return result?["result"]?["value"];
        }
        throw new TimeoutException("CDP 求值超时");
    }

    /// <summary>
    /// 执行 JS 并统一转成字符串。
    /// 注意：returnByValue 下布尔会还原成 JSON 的 bool，直接 GetValue&lt;string&gt;() 会抛异常，
    /// 所以非字符串一律回退成 JSON 文本（true/false/123/[...]）。
    /// </summary>
    public string EvalString(string expression, int timeoutMs = 20000)
    {
        var n = Eval(expression, timeoutMs);
        if (n == null) return null;
        if (n is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        return n.ToJsonString();
    }

    /// <summary>换一条新连接（目标页面可能已重建）。</summary>
    bool Reconnect()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var fresh = ConnectForPanel(port);
            if (fresh != null)
            {
                var newWs = fresh.ws;
                fresh.ws = null;                       // 防止 fresh.Dispose() 关掉新连接
                try { ws?.Dispose(); } catch { }
                ws = newWs;
                TargetUrl = fresh.TargetUrl;
                fresh.Dispose();
                return true;
            }
            Thread.Sleep(800);
        }
        return false;
    }

    public void Dispose()
    {
        try
        {
            if (ws != null && ws.State == WebSocketState.Open)
                ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None).Wait(800);
        }
        catch { }
        try { ws?.Dispose(); } catch { }
        ws = null;
    }
}
