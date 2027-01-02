using System.Net;
using System.Text.Json;

namespace Module.Tests;

/// <summary>
/// OAuth provider giả lập CHỈ trong test host: công bố metadata /authorize, /token, /userinfo
/// cho handler Google ASP.NET Core thật. Không cài endpoint giả trong production và không dùng
/// Google credential thật; mục đích là kiểm thử luồng challenge/callback/logic ứng dụng tất định.
/// </summary>
internal sealed class GoogleOAuthTestProvider : IDisposable
{
    private readonly HttpListener listener = new();
    private readonly CancellationTokenSource cts = new();
    private readonly Task loop;
    public string Authority => $"http://127.0.0.1:{Port}";
    public int Port { get; }
    public Func<Dictionary<string, string>, (string Subject, string Email, bool Verified, string Name)> Resolve { get; set; }
        = _ => ("google-sub-1", "google@example.test", true, "Bình Google");
    public bool FailToken { get; set; }
    public bool Cancellation { get; set; }

    private string? lastState;

    public GoogleOAuthTestProvider()
    {
        Port = FreePort();
        listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        listener.Start();
        loop = Task.Run(ListenAsync);
    }

    private static int FreePort()
    {
        var socket = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        return port;
    }

    private async Task ListenAsync()
    {
        while (!cts.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch { break; }
            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;
        try
        {
            var path = request.Url!.AbsolutePath;

            if (path == "/authorize")
            {
                var query = ParseQuery(request.Url.Query);
                lastState = query.GetValueOrDefault("state");
                if (Cancellation)
                {
                    var redirect = query.GetValueOrDefault("redirect_uri") + "?error=access_denied&state=" + Uri.EscapeDataString(lastState ?? "");
                    response.Redirect(redirect);
                    return;
                }
                // Giả lập người dùng Google đã đăng nhập và đồng ý: redirect về callback kèm code và state do handler ký.

                var target = query.GetValueOrDefault("redirect_uri") + "?code=fake-auth-code&state=" + Uri.EscapeDataString(lastState ?? "");
                response.Redirect(target);
                return;
            }
            if (path == "/token")
            {
                if (FailToken)
                {
                    response.StatusCode = 400;
                    await WriteAsync(response, "{\"error\":\"invalid_grant\"}");
                    return;
                }
                await WriteAsync(response, "{\"access_token\":\"test-access-token\",\"token_type\":\"Bearer\",\"expires_in\":3600}");
                return;
            }
            if (path == "/userinfo")
            {
                var (subject, email, verified, name) = Resolve(new Dictionary<string, string>());
                await WriteAsync(response, JsonSerializer.Serialize(new
                {
                    sub = subject,
                    email,
                    email_verified = verified,
                    name,
                    picture = (string?)null
                }));
                return;
            }


            response.StatusCode = 404;
        }
        catch { /* Host đang dừng */ }
        finally { response.Close(); }
    }

    private static Dictionary<string, string> ParseQuery(string raw)
    {
        var result = new Dictionary<string, string>();
        foreach (var part in raw.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            result[kv[0]] = kv.Length == 2 ? Uri.UnescapeDataString(kv[1]) : "";
        }
        return result;
    }

    private static async Task WriteAsync(HttpListenerResponse response, string body)
    {
        response.ContentType = "application/json";
        var bytes = System.Text.Encoding.UTF8.GetBytes(body);
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
    }

    public void Dispose()
    {
        cts.Cancel();
        if (listener.IsListening) listener.Stop();
        listener.Close();
    }
}
