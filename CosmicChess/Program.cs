using System;
using CosmicChess.Network;

string[] launchArgs = Environment.GetCommandLineArgs()[1..];

NetworkMode mode = NetworkMode.Local;
string hostOrPort = null;
int port = 55444;

if (launchArgs.Length > 0)
{
    switch (launchArgs[0].ToLowerInvariant())
    {
        case "host":
            mode = NetworkMode.Host;
            if (launchArgs.Length > 1 && int.TryParse(launchArgs[1], out var hostPort))
                port = hostPort;
            break;

        case "client":
            mode = NetworkMode.Client;
            if (launchArgs.Length < 2)
            {
                Console.WriteLine("Usage: CosmicChess.exe client <ip> [port]");
                return 1;
            }
            hostOrPort = launchArgs[1];
            if (launchArgs.Length > 2 && int.TryParse(launchArgs[2], out var clientPort))
                port = clientPort;
            break;

        default:
            Console.WriteLine($"Unknown mode: {launchArgs[0]}");
            Console.WriteLine("Usage: CosmicChess.exe [local | host [port] | client <ip> [port]]");
            return 1;
    }
}

using var game = new CosmicChess.Game1(mode, hostOrPort, port);
game.Run();
return 0;
