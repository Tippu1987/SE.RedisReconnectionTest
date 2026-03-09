using Polly;
using Polly.CircuitBreaker;
using StackExchange.Redis;

Console.WriteLine("=== The Retry Storm & Circuit Breaker Fix Demo ===");
Console.WriteLine("Connecting to local Redis...");

var options = new ConfigurationOptions
{
    AbortOnConnectFail = false,
    ReconnectRetryPolicy = new MyPolicy()
};
options.EndPoints.Add("localhost:6380");

ConnectionMultiplexer? multiplexer = null;

// 1. Define the Circuit Breaker
var circuitBreaker = Policy
    .Handle<Exception>() // Catch any Redis, Socket, or Timeout exception
    .CircuitBreakerAsync(
        exceptionsAllowedBeforeBreaking: 3, // Trip after 3 failures
        durationOfBreak: TimeSpan.FromSeconds(15),

        // THE FIX: Destroy the object when the circuit trips
        onBreak: (ex, span) =>
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"\n\n[CIRCUIT TRIPPED] App traffic failed 3 times!");
            Console.WriteLine("[THE FIX] Violently disposing ConnectionMultiplexer to kill background spam...\n");
            Console.ResetColor();

            var oldMux = multiplexer;
            multiplexer = null; // Drop access for the application
            oldMux?.Dispose();  // THIS BRINGS THE CALM
        },
        onReset: () =>
        {
            Console.ForegroundColor = ConsoleColor.DarkGreen;
            Console.WriteLine("\n[CIRCUIT CLOSED] Autorecovery successful. Resuming normal traffic.");
            Console.ResetColor();
        },
        onHalfOpen: () =>
        {
            Console.ForegroundColor = ConsoleColor.DarkYellow;
            Console.WriteLine("\n[CIRCUIT HALF-OPEN] Cooldown ended. Sending a test probe...");
            Console.ResetColor();
        }
    );

// Initial Connection
multiplexer = await ConnectionMultiplexer.ConnectAsync(options, Console.Out);
AttachEvents(multiplexer);

Console.WriteLine("Connected! Stop Memurai now and watch the screen...");
Console.WriteLine(new string('-', 60));

// 2. Application Traffic Simulation (Requires an active loop to trigger the breaker)
while (true)
{
    try
    {
        await circuitBreaker.ExecuteAsync(async () =>
        {
            // If we are recovering (Half-Open), rebuild the connection safely
            if (multiplexer == null)
            {
                Console.WriteLine("\n[App] Rebuilding ConnectionMultiplexer for probe...");
                multiplexer = await ConnectionMultiplexer.ConnectAsync(options, Console.Out);
                AttachEvents(multiplexer);
            }

            var db = multiplexer.GetDatabase();
            await db.PingAsync();

            // Print a green 'O' to show a successful app request
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Write("O ");
            Console.ResetColor();
        });
    }
    catch (BrokenCircuitException)
    {
        // Circuit is OPEN. App traffic is safely bypassed. 
        // Print a gray '.' to show the app is still running, but the network is completely silent.
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.Write(". ");
        Console.ResetColor();
    }
    catch (Exception)
    {
        // App error BEFORE the breaker trips
        Console.ForegroundColor = ConsoleColor.Red;
        Console.Write("X ");
        Console.ResetColor();
    }

    await Task.Delay(500); // Simulate an app request every 500ms
}

// Helper method to attach events so we don't duplicate code
void AttachEvents(ConnectionMultiplexer mux)
{
    mux.ConnectionFailed += (_, e) =>
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"\n[SE.Redis Event] ConnectionFailed | Type: {e.FailureType}");
        Console.ResetColor();
    };
    mux.ConnectionRestored += (_, e) =>
    {
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"\n[SE.Redis Event] ConnectionRestored");
        Console.ResetColor();
    };
}

// 3. The Custom Reconnect Policy
public class MyPolicy : IReconnectRetryPolicy
{
    public bool ShouldRetry(long currentRetryCount, int timeElapsedMillisecondsSinceLastRetry)
    {
        // Adding a highly visible log to prove SE.Redis is executing this code
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"\n[MyPolicy] SE.Redis internal thread requested retry! Count: {currentRetryCount}, TimeElapsed: {timeElapsedMillisecondsSinceLastRetry}ms. Returning FALSE.");
        Console.ResetColor();

        return false;
    }
}