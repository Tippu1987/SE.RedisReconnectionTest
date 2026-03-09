using StackExchange.Redis;
using System;
using System.Threading;
using System.Threading.Tasks;

// ============================================================
// Redis ForceReconnect Demo
//
// SWITCH DEMO MODE — change ONE LINE in ReconnectStrategy.cs:
//   new WithoutForceReconnect()  →  shows raw SYN storm
//   new WithForceReconnect()     →  shows the fix
//
// SETUP:
//   Terminal 1: dotnet run
//   Terminal 2: netstat SYN_SENT loop (paste below)
//   Terminal 3: net stop Memurai / net start Memurai
//
// NETSTAT LOOP — paste in Terminal 2:
//   while ($true) {
//     $c = netstat -ano | Select-String "SYN_SENT" | Select-String "6379"
//     if ($c) { Write-Host "$(Get-Date -f 'HH:mm:ss.fff') SYN_SENT!" -ForegroundColor Cyan }
//     Start-Sleep -Milliseconds 500
//   }
// ============================================================

Console.WriteLine("╔══════════════════════════════════════════════════════════╗");
Console.WriteLine("║         Redis Reconnect Demo                             ║");
Console.WriteLine("╚══════════════════════════════════════════════════════════╝");

// ── LOAD STRATEGY (change this in ReconnectStrategy.cs) ─────
var strategy = ReconnectStrategy.Current;
Console.WriteLine($"Mode: {strategy.Name}");
Console.WriteLine();
// ────────────────────────────────────────────────────────────

var options = new ConfigurationOptions { AbortOnConnectFail = false };
options.EndPoints.Add("localhost:6379");

Console.WriteLine("Connecting to Memurai on localhost:6379...");
IConnectionMultiplexer multiplexer = await ConnectionMultiplexer.ConnectAsync(options);
Console.WriteLine("✅ Connected.");
Console.WriteLine();
Console.WriteLine("Instructions:");
Console.WriteLine("  1. Terminal 2: watch for SYN_SENT (netstat loop above)");
Console.WriteLine("  2. Terminal 3: net stop Memurai   → outage starts");
Console.WriteLine("  3. Terminal 3: net start Memurai  → recovery");
Console.WriteLine(new string('─', 60));

strategy.Register(multiplexer, options, m => multiplexer = m);

await Task.Delay(Timeout.Infinite);
