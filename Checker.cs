using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;

namespace SiteWidget;

public enum Status { Pending, Up, Slow, Down }

public sealed record CheckResult(Status Status, int? Ms, string Detail, string? RemoteIp, int? HttpCode = null);

/// <summary>Выполняет одну проверку: HTTP(S) GET или TCP-подключение.</summary>
public static class Checker
{
    public static async Task<CheckResult> CheckAsync(TargetConfig t, MonitorConfig cfg, CancellationToken appCt)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(appCt);
        cts.CancelAfter(TimeSpan.FromSeconds(cfg.TimeoutSeconds));
        string? remote = null;

        try
        {
            var res = t.IsTcp
                ? await CheckTcpAsync(t, cfg, cts.Token, r => remote = r)
                : await CheckHttpAsync(t, cfg, cts.Token, r => remote = r);
            return res with { RemoteIp = remote };
        }
        catch (OperationCanceledException) when (!appCt.IsCancellationRequested)
        {
            return new CheckResult(Status.Down, null, $"Таймаут ({cfg.TimeoutSeconds} с)", remote);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            return new CheckResult(Status.Down, null, Describe(e), remote);
        }
    }

    private static async Task<CheckResult> CheckHttpAsync(
        TargetConfig t, MonitorConfig cfg, CancellationToken ct, Action<string> setRemote)
    {
        var uri = new Uri(t.Url!);
        IPAddress? pinned = IPAddress.TryParse(t.Ip, out var p) ? p : null;

        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,                       // мониторим напрямую, без системного прокси
            PooledConnectionLifetime = TimeSpan.Zero,
            ConnectCallback = async (ctx, token) =>
            {
                var addrs = pinned != null
                    ? new[] { pinned }
                    : await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, token);
                return await ConnectAnyAsync(addrs, ctx.DnsEndPoint.Port, setRemote, token);
            },
        };
        if (t.IgnoreTls)
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;

        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        req.Headers.UserAgent.ParseAdd("SiteWidget/1.0 (+monitor)");
        req.Headers.Accept.ParseAdd("*/*");

        var sw = Stopwatch.StartNew();
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        sw.Stop();

        int ms = (int)sw.ElapsedMilliseconds;
        int code = (int)resp.StatusCode;

        if (code >= 500)
            return new CheckResult(Status.Down, ms, $"HTTP {code}", null, code);

        return new CheckResult(ms > cfg.SlowMs ? Status.Slow : Status.Up, ms, $"HTTP {code}", null, code);
    }

    private static async Task<CheckResult> CheckTcpAsync(
        TargetConfig t, MonitorConfig cfg, CancellationToken ct, Action<string> setRemote)
    {
        if (t.Port is null) return new CheckResult(Status.Down, null, "Не указан port", null);

        var target = !string.IsNullOrWhiteSpace(t.Ip) ? t.Ip : t.Host;
        if (string.IsNullOrWhiteSpace(target)) return new CheckResult(Status.Down, null, "Не указан ip/host", null);

        var sw = Stopwatch.StartNew();
        var addrs = IPAddress.TryParse(target, out var ip)
            ? new[] { ip }
            : await Dns.GetHostAddressesAsync(target, ct);
        using var stream = await ConnectAnyAsync(addrs, t.Port.Value, setRemote, ct);
        sw.Stop();

        int ms = (int)sw.ElapsedMilliseconds;
        return new CheckResult(ms > cfg.SlowMs ? Status.Slow : Status.Up, ms, $"TCP {t.Port}", null);
    }

    /// <summary>Пробует адреса по очереди (IPv4 первыми), возвращает первое успешное соединение.</summary>
    private static async Task<Stream> ConnectAnyAsync(
        IEnumerable<IPAddress> addrs, int port, Action<string> setRemote, CancellationToken ct)
    {
        Exception? last = null;
        foreach (var a in addrs.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
        {
            var s = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await s.ConnectAsync(new IPEndPoint(a, port), ct);
                setRemote(a.ToString());
                return new NetworkStream(s, ownsSocket: true);
            }
            catch (Exception e)
            {
                s.Dispose();
                if (ct.IsCancellationRequested) throw;
                last = e;
            }
        }
        throw last ?? new SocketException((int)SocketError.HostNotFound);
    }

    private static string Describe(Exception e)
    {
        var root = e;
        while (root.InnerException != null) root = root.InnerException;

        return root switch
        {
            SocketException se => se.SocketErrorCode switch
            {
                SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => "DNS: хост не найден",
                SocketError.ConnectionRefused => "Соединение отклонено",
                SocketError.TimedOut => "Таймаут соединения",
                SocketError.NetworkUnreachable or SocketError.HostUnreachable => "Сеть недоступна",
                SocketError.ConnectionReset => "Соединение сброшено",
                _ => $"Сеть: {se.SocketErrorCode}",
            },
            AuthenticationException => "Ошибка TLS / сертификата",
            IOException => "Соединение разорвано",
            _ => root.Message.Length > 60 ? root.Message[..60] + "…" : root.Message,
        };
    }
}
