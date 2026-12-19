using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TokenLens;

internal sealed record LiveQuota(long At, double Used, long Reset, long? Expires, int? Count);

// The official local client handles sign-in. Only initialize and read-only quota RPCs
// are issued on the private stdio connection. No account identifiers are retained.
internal sealed class QuotaReader : IDisposable
{
    private readonly object gate = new();
    private Process? server;
    private int busy, sequence;
    private bool disposed;
    private long detailsAt;
    private int? cachedCount;
    private long? cachedExpiry;
    private volatile Pending? pending;
    private sealed record Pending(int Id, TaskCompletionSource<JsonElement> Reply);

    public Task<LiveQuota?> ReadAsync() => Task.Run(Poll);

    private async Task<LiveQuota?> Poll()
    {
        if (Interlocked.Exchange(ref busy, 1) != 0) return null;
        try
        {
            Process child;
            bool start;
            lock (gate)
            {
                if (disposed) return null;
                if (server is { HasExited: true }) Stop();
                start = server == null;
                if (start) Start();
                child = server!;
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var token = timeout.Token;
            if (start)
            {
                await Request(child, "initialize", new {
                    clientInfo = new { name = "token_lens", title = "Token Lens", version = "1.0.0" },
                    capabilities = new { experimentalApi = true }
                }, token);
                await child.StandardInput.WriteLineAsync("{\"method\":\"initialized\"}").WaitAsync(token);
            }
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            bool brief = !start && now - detailsAt is >= 0 and < 300000 &&
                         (cachedExpiry == null || cachedExpiry > now);
            var reply = await Request(child, "account/rateLimits/read",
                new { excludeResetCreditDetails = brief }, token);
            var value = Parse(reply, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            if (value == null) return null;
            if (brief && cachedCount == value.Count && value.Expires == null)
                return value with { Expires = cachedExpiry };
            detailsAt = brief ? 0 : now;
            cachedCount = value.Count;
            cachedExpiry = value.Expires;
            return value;
        }
        catch (Exception)
        {
            lock (gate) Stop();
            return null;
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    private void Start()
    {
        string exe = FindExe() ?? throw new FileNotFoundException();
        var psi = new ProcessStartInfo(exe, "app-server --listen stdio://") {
            CreateNoWindow = true, UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        psi.Environment.Remove("CODEX_THREAD_ID");
        server = new Process { StartInfo = psi };
        server.OutputDataReceived += OnLine;
        server.Start();
        server.StandardInput.AutoFlush = true;
        server.BeginOutputReadLine();
        server.BeginErrorReadLine(); // drain stderr without storing or displaying it
    }

    private async Task<JsonElement> Request(Process child, string method, object args, CancellationToken ct)
    {
        var request = new Pending(++sequence, new(TaskCreationOptions.RunContinuationsAsynchronously));
        pending = request;
        try
        {
            string json = JsonSerializer.Serialize(new { id = request.Id, method, @params = args });
            await child.StandardInput.WriteLineAsync(json).WaitAsync(ct);
            return await request.Reply.Task.WaitAsync(ct);
        }
        finally { pending = null; }
    }

    private void OnLine(object sender, DataReceivedEventArgs e)
    {
        if (sender != server || pending is not { } request) return;
        if (e.Data == null) { request.Reply.TrySetCanceled(); return; }
        try
        {
            using var doc = JsonDocument.Parse(e.Data);
            var root = doc.RootElement;
            if (Field(root, "method").ValueKind != JsonValueKind.Undefined || Number(root,"id") != request.Id) return;
            var result = Field(root, "result");
            if (result.ValueKind == JsonValueKind.Object) request.Reply.TrySetResult(result.Clone());
            else request.Reply.TrySetCanceled();
        }
        catch (JsonException) { }
    }

    private static JsonElement Field(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var field) ? field : default;
    private static long? Number(JsonElement obj, string name) =>
        Field(obj, name) is { ValueKind: JsonValueKind.Number } n && n.TryGetInt64(out long x) ? x : null;
    private static string? Text(JsonElement obj, string name) =>
        Field(obj, name) is { ValueKind: JsonValueKind.String } s ? s.GetString() : null;
    private static long? Millis(JsonElement obj, string name) =>
        Number(obj, name) is long sec and > 0 and <= 253402300799 ? sec * 1000 : null;

    internal static LiveQuota? Parse(JsonElement result, long now)
    {
        var bucket = Field(Field(result, "rateLimitsByLimitId"), "codex");
        if (bucket.ValueKind != JsonValueKind.Object) bucket = Field(result, "rateLimits");
        if (Text(bucket, "limitId") is string id && id != "codex") return null;
        var primary = Field(bucket, "primary");
        var secondary = Field(bucket, "secondary");
        var week = Number(primary,"windowDurationMins") == 10080 ? primary : secondary;
        if (Number(week,"windowDurationMins") != 10080) return null;
        double used;
        if (Text(bucket,"rateLimitReachedType") == "rate_limit_reached" &&
                 (primary.ValueKind != JsonValueKind.Object || secondary.ValueKind != JsonValueKind.Object)) used = 100;
        else if (Field(week,"usedPercent") is { ValueKind: JsonValueKind.Number } percent &&
            percent.TryGetDouble(out double p) && double.IsFinite(p) && p >= 0) used = Math.Min(p, 100);
        else return null;
        long reset = Millis(week, "resetsAt") ?? 0;
        if (reset == 0 && used is > 0 and < 100) return null;
        var summary = Field(result, "rateLimitResetCredits");
        int? count = Number(summary, "availableCount") is long n and >= 0 and <= int.MaxValue ? (int)n : null;
        long? expires = null;
        if (count != 0 && Field(summary,"credits") is { ValueKind: JsonValueKind.Array } list)
            foreach (var row in list.EnumerateArray())
                if (Text(row,"status") == "available" && Text(row,"resetType") == "codexRateLimits" &&
                    Millis(row,"expiresAt") is long t && t > now && (expires == null || t < expires)) expires = t;
        return new LiveQuota(now, used, reset, expires, count);
    }

    private void Stop()
    {
        if (server is not { } p) return;
        server = null;
        pending?.Reply.TrySetCanceled();
        p.OutputDataReceived -= OnLine;
        try { p.StandardInput.Close(); } catch { }
        try { if (!p.WaitForExit(250)) p.Kill(); } catch { }
        p.Dispose();
    }

    public void Dispose() { lock (gate) { disposed = true; Stop(); } }

    // Resolve the installed Microsoft Store package by its publisher-qualified family.
    // Never run the current directory's codex.exe or a PATH shell wrapper.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern unsafe int GetPackagesByPackageFamily(
        string family, ref uint count, char** names, ref uint chars, char* buffer);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern unsafe int GetPackagePathByFullName(string name, ref uint chars, char* path);

    internal static unsafe string? FindExe()
    {
        const string family = "OpenAI.Codex_2p2nqsd0c76g0";
        uint count = 0, length = 0;
        if (GetPackagesByPackageFamily(family, ref count, null, ref length, null) == 122 &&
            count is > 0 and <= 128 && length is > 0 and <= 65536)
        {
            var names = stackalloc char*[(int)count];
            fixed (char* memory = new char[length])
            {
                if (GetPackagesByPackageFamily(family, ref count, names, ref length, memory) == 0)
                    for (int i = 0; i < count; i++)
                    {
                        string name = new(names[i]);
                        uint size = 0;
                        if (GetPackagePathByFullName(name, ref size, null) != 122 || size is 0 or > 32768) continue;
                        fixed (char* path = new char[size])
                        {
                            if (GetPackagePathByFullName(name, ref size, path) != 0) continue;
                            string exe = Path.Combine(new string(path), @"app\resources\codex.exe");
                            if (Path.IsPathFullyQualified(exe) && File.Exists(exe)) return exe;
                        }
                    }
            }
        }
        string npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"npm\node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc");
        foreach (string sub in new[] { "bin", "codex" })
        {
            string exe = Path.Combine(npm, sub, "codex.exe");
            if (Path.IsPathFullyQualified(exe) && File.Exists(exe)) return exe;
        }
        return null;
    }
}
