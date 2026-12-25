using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk.Project;
using SixSeven.Host;

namespace MinimalShell;

/// <summary>A one-panel shell for disposable projects. It never saves the project.</summary>
public sealed class Shell : IEngineeringShell
{
    public Window CreateWindow(EngineeringRuntime runtime)
    {
        IShellServices services = runtime;
        var window = new Window { Title = "Minimal shell", Width = 900, Height = 620 };
        services.Owner = () => window;
        window.Closing += (_, e) => e.Cancel = !services.CloseProject();
        window.Content = new TextBlock { Text = "Pass a project and one app with --app.", Margin = new Thickness(20) };
        return window;
    }

    private static void Open(Window window, IShellServices services, ShellOptions options)
    {
        if (options.Project == null) return;
        services.Open(options.Project);
        var devices = services.Project!.DefaultInstallation.AllDevices.OfType<Device>().ToArray();
        window.Title = $"Minimal shell (devices {devices.Length})";
        if (options.Apps.Count == 0) return;
        var package = services.Load(options.Apps[0]);
        var device = devices.FirstOrDefault(d => services.ForDevice(d).Contains(package));
        if (package.IsForDevices && device == null)
        {
            window.Content = new TextBlock { Text = "No matching device." };
            return;
        }
        if (device != null) services.Select([device]);
        var panel = services.Start(package, app => app.StatusChanged += text => window.Title = text);
        services.Activate(package);
        window.Content = device == null ? panel.GetUI() : panel.GetUI([device]);
    }

    public int Run(EngineeringRuntime runtime, ShellOptions options)
    {
        var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var window = CreateWindow(runtime);
        window.Loaded += (_, _) => Open(window, runtime, options);
        return application.Run(window);
    }
}
