using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;

namespace LolVoice;

internal sealed class BoardServer : IAsyncDisposable
{
    internal const int Port = 8765;
    private readonly WebApplication app;

    internal BoardServer(SettingsStore settings, AudioEngine audio, SoundLibrary? library = null)
    {
        library ??= new SoundLibrary();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.ListenAnyIP(Port, listen => listen.Protocols = HttpProtocols.Http1);
        });
        app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";

            var current = settings.Current;
            if (!PermitsAddress(current.AllowedSubnet, context.Connection.RemoteIpAddress))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = "电脑端限制了可访问的网段。" });
                return;
            }

            if (context.Request.Path.StartsWithSegments("/api"))
            {
                byte[] accessCode = Encoding.UTF8.GetBytes(current.AccessCode);
                string candidate = context.Request.Headers["X-LOL-Voice-Code"].ToString();
                if (candidate.Length != accessCode.Length ||
                    !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(candidate), accessCode))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
            }

            await next(context);
        });

        Serve("/", "index.html", "text/html; charset=utf-8");
        Serve("/app.js", "app.js", "text/javascript; charset=utf-8");
        Serve("/style.css", "style.css", "text/css; charset=utf-8");

        object Snapshot()
        {
            var (playingId, error) = audio.Status;
            var board = library.Get(settings.Current);
            return new
            {
                categories = board.Categories.Select(category => new
                {
                    category.Key, category.Name,
                    buttons = category.Buttons.Select(button => new { button.Id, button.Name })
                }),
                buttons = board.Buttons.Select(button => new { button.Id, button.Name }),
                playingId,
                error = error ?? board.Error
            };
        }

        app.MapGet("/api/board", () => Results.Json(Snapshot()));
        app.MapPost("/api/play/{id:guid}", IResult (Guid id) =>
        {
            var button = library.Get(settings.Current).Buttons.FirstOrDefault(button => button.Id == id);
            if (button is null)
                return Results.Json(new { error = "电脑上的按钮已更新，请刷新后重试。" }, statusCode: 404);
            try
            {
                audio.Play(button);
                return Results.Json(Snapshot());
            }
            catch (Exception e)
            {
                return Results.Json(new { error = e.Message }, statusCode: 422);
            }
        });
        app.MapPost("/api/stop", () =>
        {
            audio.Stop();
            return Results.Json(Snapshot());
        });
    }

    private void Serve(string route, string file, string contentType)
    {
        using var stream = typeof(BoardServer).Assembly.GetManifestResourceStream("Web." + file)
            ?? throw new InvalidOperationException("缺少网页文件 " + file);
        using var content = new MemoryStream();
        stream.CopyTo(content);
        byte[] bytes = content.ToArray();
        app.MapGet(route, () => Results.Bytes(bytes, contentType));
    }

    internal Task StartAsync() => app.StartAsync();

    internal static bool PermitsAddress(string? subnet, IPAddress? address)
    {
        if (subnet is null)
            return true;
        if (address is null)
            return false;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address))
            return true;
        return IPNetwork.TryParse(subnet, out var range) && range.Contains(address);
    }

    public async ValueTask DisposeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await app.StopAsync(timeout.Token); }
        finally { await app.DisposeAsync(); }
    }
}
