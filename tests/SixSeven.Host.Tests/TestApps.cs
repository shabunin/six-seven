using System.IO.Compression;

namespace SixSeven.Host.Tests;

/// <summary>The app of the tests in the forms that apps come in.</summary>
internal static class TestApps
{
    private static readonly string Dll = Built("TestApp/debug/TestApp.dll");
    private static string Built(string file) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../..", file));

    /// <param name="isSingle">It can be open only once.</param>
    public static string Manifest(string id = "TEST-1", string? program = null, bool isSingle = false) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <Knxapp AppId="{id}" Icon="Images\One.png" AddInAssembly="testapp.DLL">
          <Configuration IsSingleInstanceAddIn="{(isSingle ? "true" : "false")}" HasConfigurationDialog="false" SubscribeToProjectClosingEvent="true" SubscribeToProjectOpenedEvent="true" />
          <DisplayNames><DisplayName LanguageId="en-US" Name="Test app" /><DisplayName LanguageId="de-DE" Name="Probe" /></DisplayNames>
          <AddInToolbarButtons>
            <AddInToolbarButton ButtonId="First"><ButtonNames><ButtonName LanguageId="en-US" Name="First" /><ButtonName LanguageId="de-DE" Name="Erster" /></ButtonNames></AddInToolbarButton>
            <AddInToolbarButton ButtonId="Second"><ButtonNames><ButtonName LanguageId="en-US" Name="Second" /></ButtonNames></AddInToolbarButton>
            <AddInToolbarButton ButtonId="Fail" />
            <AddInToolbarMenuButton>
              <ButtonNames><ButtonName LanguageId="en-US" Name="More" /></ButtonNames>
              <MenuItems><MenuItem MenuItemId="MenuA" /><MenuItem MenuItemId="MenuB" /></MenuItems>
            </AddInToolbarMenuButton>
          </AddInToolbarButtons>
          <HelpFiles><HelpFile LanguageId="en-US" Path="Help" Name="help-en.html" /><HelpFile LanguageId="de-DE" Path="Help\" Name="help-de.html" /></HelpFiles>
          {(program == null ? "" : $"""<DeviceConfiguration><ApplicationProgram Id="{program}" /></DeviceConfiguration>""")}
        </Knxapp>
        """;

    /// <summary>A file as one gets it from the shop of KNX.</summary>
    public static string Pack(string folder, string name, string manifest)
    {
        var path = Path.Combine(folder, name + ".etsapp");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        zip.CreateEntryFromFile(Dll, "TestApp.dll");
        using var w = new StreamWriter(zip.CreateEntry("AddInManifest.xml").Open());
        w.Write(manifest);
        return path;
    }

    /// <summary>An ordinary app, that belongs to no device: a list of the group addresses.</summary>
    public static string PackList(string folder)
    {
        var path = Path.Combine(folder, "list.etsapp");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        zip.CreateEntryFromFile(Built("ListApp/debug/ListApp.dll"), "ListApp.dll");
        using var w = new StreamWriter(zip.CreateEntry("AddInManifest.xml").Open());
        w.Write("""
            <?xml version="1.0" encoding="utf-8"?>
            <Knxapp AppId="TEST-4" AddInAssembly="ListApp.dll">
              <Configuration IsSingleInstanceAddIn="false" HasConfigurationDialog="false" SubscribeToProjectClosingEvent="false" SubscribeToProjectOpenedEvent="false" />
              <DisplayNames><DisplayName LanguageId="en-US" Name="Address list" /></DisplayNames>
              <AddInToolbarButtons>
                <AddInToolbarButton ButtonId="Read"><ButtonNames><ButtonName LanguageId="en-US" Name="Read values" /></ButtonNames></AddInToolbarButton>
                <AddInToolbarMenuButton>
                  <ButtonNames><ButtonName LanguageId="en-US" Name="Switch" /></ButtonNames>
                  <MenuItems>
                    <MenuItem MenuItemId="On"><MenuItemNames><MenuItemName LanguageId="en-US" Name="Switch on" /></MenuItemNames></MenuItem>
                    <MenuItem MenuItemId="Off"><MenuItemNames><MenuItemName LanguageId="en-US" Name="Switch off" /></MenuItemNames></MenuItem>
                  </MenuItems>
                </AddInToolbarMenuButton>
                <AddInToolbarButton ButtonId="Show"><ButtonNames><ButtonName LanguageId="en-US" Name="Show in the project" /></ButtonNames></AddInToolbarButton>
              </AddInToolbarButtons>
            </Knxapp>
            """);
        return path;
    }

    /// <summary>The app for the gateways of <see cref="Sdk.Tests.GatewaySample"/>. It has two libraries.</summary>
    /// <param name="isOther">With another edition of the second library, as an app of another manufacturer may have.</param>
    /// <param name="help">Its help, which one of its windows shows.</param>
    /// <param name="hasHelp">The help has a button over the panel as well.</param>
    public static string PackGateway(string folder, string name = "gateway", string id = "TEST-2", bool isOther = false, byte[]? help = null, bool hasHelp = false)
    {
        var path = Path.Combine(folder, name + ".etsapp");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        zip.CreateEntryFromFile(Built("GatewayApp/debug/GatewayApp.dll"), "GatewayApp.dll");
        zip.CreateEntryFromFile(Built((isOther ? "OtherParts" : "GatewayParts") + "/debug/GatewayParts.dll"), "GatewayParts.dll");
        if (help != null) using (var to = zip.CreateEntry("Help/gateway.chm").Open()) to.Write(help);
        using var w = new StreamWriter(zip.CreateEntry("AddInManifest.xml").Open());
        w.Write($"""
            <?xml version="1.0" encoding="utf-8"?>
            <Knxapp AppId="{id}" AddInAssembly="GatewayApp.dll">
              <Configuration IsSingleInstanceAddIn="false" HasConfigurationDialog="false" SubscribeToProjectClosingEvent="false" SubscribeToProjectOpenedEvent="false" />
              <DisplayNames><DisplayName LanguageId="en-US" Name="{(isOther ? "Other gateway" : "Gateway")}" /></DisplayNames>
              {(hasHelp ? """<HelpFiles><HelpFile LanguageId="en-US" Path="Help" Name="gateway.chm" /></HelpFiles>""" : "")}
              <DeviceConfiguration><ApplicationProgram Id="{Sdk.Tests.GatewaySample.ProgramId}" /></DeviceConfiguration>
            </Knxapp>
            """);
        return path;
    }
}
