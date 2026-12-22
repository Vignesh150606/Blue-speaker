using System.Security.Cryptography;
using BlueSpeaker.Core;

// The laptop program without a window, for testing. Paired phones are forgotten when it closes.
// Usage: Headless <file to write the pairing code to> <seconds to run> [two] [the one program to capture]
using var server = new SpeakerServer(new(RandomNumberGenerator.GetBytes(16), Environment.MachineName), new LoopbackSource { Program = args.Skip(2).FirstOrDefault(a => a != "two") }, []) { TwoPhones = args.Contains("two") };
server.PlayingChanged += () => Console.WriteLine($"playing on: {string.Join(", ", server.Playing.Select(p => $"{p.Name} ({p.Part})"))}");
server.PairingCodeChanged += () => File.WriteAllText(args[0], server.PairingCode());
server.Start();
File.WriteAllText(args[0], server.PairingCode());
Console.WriteLine($"port {server.Port}, addresses: {string.Join(", ", NetworkAddresses.Find().Select(a => $"{a.Address}/{a.Broadcast} rank {a.Rank}"))}");
Thread.Sleep(TimeSpan.FromSeconds(double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture)));
