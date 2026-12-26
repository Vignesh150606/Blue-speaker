using System.Security.Cryptography;
using BlueSpeaker.Core;

// The laptop program without a window, for testing. Paired phones are forgotten when it closes.
// Usage: Headless <file to write the pairing code to> <seconds to run> [two or room] [song=<jpeg>, a new song every second] [the one program to capture]
using var server = new SpeakerServer(new(RandomNumberGenerator.GetBytes(16), Environment.MachineName), new LoopbackSource { Program = args.Skip(2).FirstOrDefault(a => a != "two" && a != "room" && !a.StartsWith("song=")) }, []) { Sharing = args.Contains("room") ? Sharing.Room : args.Contains("two") ? Sharing.Sides : Sharing.One };
server.PlayingChanged += () => Console.WriteLine($"playing on: {string.Join(", ", server.Playing.Select(p => $"{p.Name} ({p.Part})"))}");
server.PairingCodeChanged += () => File.WriteAllText(args[0], server.PairingCode());
server.Start();
File.WriteAllText(args[0], server.PairingCode());
Console.WriteLine($"port {server.Port}, addresses: {string.Join(", ", NetworkAddresses.Find().Select(a => $"{a.Address}/{a.Broadcast} rank {a.Rank}"))}");
// A pretend player, three minutes long. Jumps are only written down, and reach nothing real.
if (args.Any(a => a.StartsWith("song="))) server.Follow(new PlayerReading(true, 1, 10_000, 180_000, 1, 0));
server.JumpAsked += to => Console.WriteLine($"jump to {to} ms");
using var songs = args.FirstOrDefault(a => a.StartsWith("song=")) is { } file ? new Timer(_ => server.Song = new Song($"Test song {Environment.TickCount64 / 1000}", "Nobody", File.ReadAllBytes(file[5..])), null, 0, 1000) : null;
Thread.Sleep(TimeSpan.FromSeconds(double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture)));
