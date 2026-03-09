using StackExchange.Redis;
using System;
using System.Threading;
using System.Threading.Tasks;

// ============================================================
// CHANGE THIS ONE LINE TO SWITCH DEMO MODE:
// ============================================================
public static class ReconnectStrategy
{
    public static IReconnectStrategy Current = new WithoutForceReconnect();
    // public static IReconnectStrategy Current = new WithForceReconnect();
}
// ============================================================

public interface IReconnectStrategy
{
    string Name { get; }
    void Register(
        IConnectionMultiplexer multiplexer,
        ConfigurationOptions options,
        Action<IConnectionMultiplexer> updateMultiplexer);
}

// ────────────────────────────────────────────────────────────
// MODE 1 — Without ForceReconnect
// Shows the raw SYN storm — ConnectionFailed fires twice then
// SE.Redis retries silently every ~1 second indefinitely.
// Watch netstat: SYN_SENT every ~1 second = the storm.
// ────────────────────────────────────────────────────────────
public class WithoutForceReconnect : IReconnectStrategy
{
    public string Name => "❌ WITHOUT ForceReconnect — SYN storm demo";

    public void Register(
        IConnectionMultiplexer multiplexer,
        ConfigurationOptions options,
        Action<IConnectionMultiplexer> updateMultiplexer)
    {
        multiplexer.ConnectionFailed += (_, e) =>
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine(
                $"[{DateTime.UtcNow:HH:mm:ss.fff}] ❌ ConnectionFailed" +
                $" | {e.FailureType} | {e.EndPoint}");
            Console.WriteLine(
                $"                   ⚡ SE.Redis retrying every ~1s in background");
            Console.WriteLine(
                $"                   👉 Watch netstat — SYN_SENT firing endlessly");
            Console.ResetColor();
        };

        multiplexer.ConnectionRestored += (_, e) =>
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine(
                $"[{DateTime.UtcNow:HH:mm:ss.fff}] ✅ ConnectionRestored | {e.EndPoint}");
            Console.ResetColor();
        };
    }
}

// ────────────────────────────────────────────────────────────
// MODE 2 — With ForceReconnect
// Stops the SYN storm after ReconnectMinInterval (30s for demo,
// use 60s in production). Handles:
//   - RedisConnectionException  → always reconnect
//   - RedisSocketException      → always reconnect
//   - RedisTimeoutException     → reconnect ONLY with generous
//                                  interval (risk of cascade if
//                                  server already overloaded)
// ────────────────────────────────────────────────────────────
public class WithForceReconnect : IReconnectStrategy
{
    public string Name => "✅ WITH ForceReconnect — storm controlled";

    // Tune these values:
    private static readonly TimeSpan ReconnectMinInterval  = TimeSpan.FromSeconds(30); // 30s for demo, use 60s in prod
    private static readonly TimeSpan ReconnectErrorThreshold = TimeSpan.FromSeconds(30); // how long before giving up

    private DateTime? _firstFailureTime;
    private bool      _isReconnecting;
    private ConfigurationOptions _options;
    private Action<IConnectionMultiplexer> _updateMultiplexer;

    public void Register(
        IConnectionMultiplexer multiplexer,
        ConfigurationOptions options,
        Action<IConnectionMultiplexer> updateMultiplexer)
    {
        _options           = options;
        _updateMultiplexer = updateMultiplexer;

        RegisterHandlers(multiplexer);
    }

    private void RegisterHandlers(IConnectionMultiplexer mux)
    {
        mux.ConnectionFailed += async (_, e) =>
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine(
                $"[{DateTime.UtcNow:HH:mm:ss.fff}] ❌ ConnectionFailed" +
                $" | {e.FailureType} | {e.EndPoint}");
            Console.ResetColor();

            await HandleFailureAsync();
        };

        // ⚠️  RedisTimeoutException — handle with caution
        // Only trigger ForceReconnect on timeout if server is NOT overloaded.
        // If server is overloaded, adding reconnection attempts makes it WORSE.
        // Microsoft docs: "only if you're using generous ReconnectMinInterval
        // and ReconnectErrorThreshold"
        mux.ErrorMessage += (_, e) =>
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine(
                $"[{DateTime.UtcNow:HH:mm:ss.fff}] ⚠️  ErrorMessage | {e.Message}");
            Console.ResetColor();
        };

        mux.ConnectionRestored += (_, e) =>
        {
            _firstFailureTime = null;
            _isReconnecting   = false;

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine(
                $"[{DateTime.UtcNow:HH:mm:ss.fff}] ✅ ConnectionRestored | {e.EndPoint}");
            Console.WriteLine(
                $"                   👉 SYN_SENT stopped — check netstat");
            Console.ResetColor();
        };
    }

    private async Task HandleFailureAsync()
    {
        if (_isReconnecting) return;

        _firstFailureTime ??= DateTime.UtcNow;

        var elapsed   = DateTime.UtcNow - _firstFailureTime.Value;
        var remaining = ReconnectMinInterval - elapsed;

        if (remaining > TimeSpan.Zero)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine(
                $"[{DateTime.UtcNow:HH:mm:ss.fff}] ⏳ Storm running..." +
                $" ForceReconnect in {remaining.TotalSeconds:F0}s");
            Console.WriteLine(
                $"                   👉 netstat shows SYN_SENT every ~1s");
            Console.ResetColor();

            _ = Task.Run(async () =>
            {
                await Task.Delay(remaining);
                await ForceReconnectAsync();
            });
        }
        else
        {
            await ForceReconnectAsync();
        }
    }

    private async Task ForceReconnectAsync()
    {
        if (_isReconnecting) return;
        _isReconnecting = true;

        Console.ForegroundColor = ConsoleColor.Magenta;
        Console.WriteLine();
        Console.WriteLine($"[{DateTime.UtcNow:HH:mm:ss.fff}] 🔄 FORCE RECONNECT");
        Console.WriteLine($"                   Disposing old multiplexer...");
        Console.WriteLine($"                   👉 SYN storm STOPS in netstat NOW");
        Console.ResetColor();

        try
        {
            // Dispose old multiplexer — kills the internal SYN storm loop
            _updateMultiplexer(null);
            await Task.Delay(500);

            Console.ForegroundColor = ConsoleColor.Magenta;
            Console.WriteLine(
                $"[{DateTime.UtcNow:HH:mm:ss.fff}] 🔌 Creating new multiplexer...");
            Console.WriteLine(
                $"                   👉 Single clean SYN_SENT in netstat");
            Console.ResetColor();

            var newMux = await ConnectionMultiplexer.ConnectAsync(_options);
            _updateMultiplexer(newMux);
            RegisterHandlers(newMux);

            _firstFailureTime = null;
            _isReconnecting   = false;

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine(
                $"[{DateTime.UtcNow:HH:mm:ss.fff}] ✅ New multiplexer created");
            Console.ResetColor();
        }
        catch (Exception ex)
        {
            // Redis still down — reset for next cycle
            _isReconnecting   = false;
            _firstFailureTime = DateTime.UtcNow;

            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine(
                $"[{DateTime.UtcNow:HH:mm:ss.fff}] ❌ ForceReconnect failed: {ex.Message}");
            Console.WriteLine(
                $"                   Next attempt in {ReconnectMinInterval.TotalSeconds}s");
            Console.ResetColor();
        }
    }
}
