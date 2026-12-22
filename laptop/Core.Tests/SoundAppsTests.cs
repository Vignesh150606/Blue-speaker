using System.Diagnostics;
using Xunit;

namespace BlueSpeaker.Core.Tests;

public class SoundAppsTests
{
    [Fact]
    public void AppIsItsFirstProcess()
    {
        // One command prompt inside another, like a browser and the helper that plays its sound.
        using Process outer = Process.Start(new ProcessStartInfo("cmd.exe", "/c cmd.exe /c ping -n 6 127.0.0.1") { RedirectStandardOutput = true })!;
        try
        {
            int[] prompts = [];
            for (int i = 0; i < 50; i++, Thread.Sleep(50))
            {
                prompts = [.. Process.GetProcessesByName("cmd").Select(p => p.Id).Where(id => id != outer.Id && SoundApps.Root(id) == outer.Id)];
                if (prompts.Length > 0) break;
            }
            Assert.Single(prompts);
            Assert.Equal(outer.Id, SoundApps.Root(outer.Id));
            Assert.Equal(outer.Id, SoundApps.Find("cmd", outer.Id));
        }
        finally
        {
            outer.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public void ClosedAppIsNotFound() => Assert.Null(SoundApps.Find("no such program", null));
}
