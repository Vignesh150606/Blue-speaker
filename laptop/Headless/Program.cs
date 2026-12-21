using System.Security.Cryptography;
using BlueSpeaker.Core;

// The laptop program without a window, for testing. Paired phones are forgotten when it closes.
// Usage: Headless <file to write the pairing code to> <seconds to run>
using var server = new SpeakerServer(new(RandomNumberGenerator.GetBytes(16), Environment.MachineName), new LoopbackSource(), []);
server.PhoneChanged += p => Console.WriteLine(p is null ? "phone left" : $"playing on {p.Name}");
server.Start();
File.WriteAllText(args[0], server.PairingCode());
Console.WriteLine($"port {server.Port}, addresses: {string.Join(", ", NetworkAddresses.Find().Select(a => $"{a.Address}/{a.Broadcast} rank {a.Rank}"))}");
Thread.Sleep(TimeSpan.FromSeconds(double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture)));
