using System.Windows;
using System.Windows.Threading;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

public sealed partial class WindowTests
{
    [Fact]
    public void The_program_of_a_device_is_updated_from_the_menu() => With(() =>
    {
        Assert.True(_window.Open(Save("House.knxproj")));
        var m = _window.Model!;
        using (var db = KnxArchive.Open(ProgramUpdateTests.Database(_folder, ("ObjectSize=\"1 Bit\"", "ObjectSize=\"1 Byte\"")))) m.File.Import(db, new ProductDatabase(db).Entries().Single().Id);
        var d = m.Project.DefaultInstallation.AllDevices.Of<Device>().Last();
        var was = d.Hardware2Program.ApplicationProgram.Id;
        Select("1.1.2");
        void Run(bool keep)
        {
            var seen = new List<string>();
            // The report opens only when the first window has closed, so it is waited for beside it.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (_, _) =>
            {
                if (Application.Current.Windows.OfType<FormWindow>().FirstOrDefault() is not { IsLoaded: true } f) return;
                timer.Stop();
                seen.AddRange(f.Form.Lines.Select(l => l.Label));
                CaptureDemo(f, "update-report");
                if (keep) f.Accept(); else f.Close();
            };
            timer.Start();
            Assert.Equal(["Versions:", "*1.1  Switch 2-fold"], StepTo("Update Application Program…"));
            Assert.Contains("current: 1.0", Text);
            CaptureDemo(_frame, "update-program");
            Press(Enter);
            timer.Stop();
            Assert.Contains(seen, l => l.Contains("its links are gone: 0/0/2", StringComparison.Ordinal));
        }
        Run(false);
        Assert.Equal(was, d.Hardware2Program.ApplicationProgram.Id);
        Run(true);
        Assert.Equal(ProgramUpdateTests.New, d.Hardware2Program.ApplicationProgram.Id);
    });
}
