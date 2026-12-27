using System.Reflection;
using System.Runtime.Loader;

namespace SixSeven.Host.Tests;

internal static class Beginning
{
    // The program does this first. A test that has nothing to do with apps may be the first one here, and .NET would look at the switch then.
#pragma warning disable CA2255
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Begin() => OldFramework.AllowResources();
#pragma warning restore CA2255
}

/// <summary>Code that was compiled for .NET Framework finds here what .NET has dropped.</summary>
public sealed class OldFrameworkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("six-old-").FullName;
    private readonly Type _old;

    public OldFrameworkTests()
    {
        File.WriteAllText(Path.Combine(_folder, "AddInManifest.xml"), """<Knxapp AppId="OLD-1" AddInAssembly="OldApp.dll" />""");
        File.Copy(OldApp, Path.Combine(_folder, "OldApp.dll"));
        // As with the copy that the program unpacks.
        Retarget.All(_folder);
        var package = AppPackage.Open(_folder);
        OldFramework.Prepare(package);
        _old = new AppLoadContext(package).LoadFromAssemblyPath(package.Assembly).GetType("OldApp.Old", true)!;
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private object? Call(string name, params object[] args) => Call(_old, name, args);

    [Fact]
    public void The_app_reads_its_own_defaults_and_keeps_each_profile_separate()
    {
        var package = AppPackage.Open(_folder);
        File.WriteAllText(package.Assembly + ".config", """
            <configuration><userSettings><OldApp.PanelSettings>
              <setting name="Language" serializeAs="String"><value>de-DE</value></setting>
            </OldApp.PanelSettings></userSettings></configuration>
            """);
        object? Run(string folder, string? value)
        {
            var app = new AppLoadContext(package, Path.Combine(_folder, folder)).LoadFromAssemblyPath(package.Assembly);
            return Call(app.GetType("OldApp.PanelSettings", true)!, "RoundTrip", value!);
        }
        Assert.Equal("de-DE", Run("first", null));
        Assert.Equal("en-US", Run("first", "en-US"));
        Assert.Equal("en-US", Run("first", null));
        Assert.Equal("de-DE", Run("second", null));
    }

    [Fact]
    public void Legacy_user_data_paths_are_private_and_leave_other_paths_alone()
    {
        var root = WindowsPaths.Here(@"C:\User\Appdata")!;
        Assert.True(Path.IsPathFullyQualified(root));
        Assert.Equal(Path.Combine(root, "IR", "cache"), WindowsPaths.Here("c:/user/AppData/IR/cache"));
        Assert.Throws<IOException>(() => WindowsPaths.Here(@"C:\User\AppData\..\elsewhere"));
        Assert.Equal(_folder, WindowsPaths.Here(_folder));
        if (OperatingSystem.IsWindows())
            Assert.Equal(@"C:\User\AppdataElse", WindowsPaths.Here(@"C:\User\AppdataElse"));
    }

    [Fact]
    public void Only_fonts_sent_to_the_fonts_folder_are_loaded_privately()
    {
        var shell = _old.Assembly.GetType("Shell32.Folder", true)!;
        var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var bad = Path.Combine(_folder, "bad.ttf");
        File.WriteAllBytes(bad, [0, 1, 2]);
        Assert.Equal(bad, Call(shell, "Copy", _folder, bad));
        Assert.Equal("readme.txt", Call(shell, "Copy", fonts, "readme.txt"));
        Assert.Throws<InvalidDataException>(() => Call(shell, "Copy", fonts, bad));
    }

    private static object? Call(Type type, string name, params object[] args)
    {
        try { return type.GetMethod(name)!.Invoke(null, args); }
        catch (TargetInvocationException e) { throw e.InnerException!; }
    }

    [Theory]
    [InlineData("Calls", "5 here True")]
    [InlineData("Processes", "1 True True")]
    [InlineData("Binary", "a 2")]
    [InlineData("Web", "404 not there a+b")]
    [InlineData("Compile", "False made CS0103 2")]
    [InlineData("Permission", "granted")]
    [InlineData("Codepage", "128 164")]
    [InlineData("Cache", "7")]
    [InlineData("Loads", "True True")]
    [InlineData("Events", "silent")]
    [InlineData("Settings", ".config none")]
    [InlineData("Operators", "none b")]
    [InlineData("Decrypted", "100000 100000")]
    [InlineData("Algorithms", "a9993e36 effcdf6a effcdf6a RijndaelManaged 256 128 RSACryptoServiceProvider")]
    [InlineData("Information", "True 10 1 True True True")]
    public void Has_what_the_old_one_had(string what, string expected) => Assert.Equal(expected, Call(what));

    /// <summary>The answers are those of .NET Framework 4.8.</summary>
    [Theory]
    [InlineData("Delegates", "state False True True|16 8 5|InvalidOperation|7 True 7|InvalidOperation|InvalidOperation|Argument|9 9")]
    [InlineData("Threads", "caught|finally|True|over|True|over|True|over|True|b stays|True|all|True|self|True|ThreadState")]
    public void Calls_on_other_threads_as_of_old(string what, string expected) => Assert.Equal(expected, Call(_old.Assembly.GetType("OldApp.Later", true)!, what));

    [Fact]
    public void Says_who_may_use_a_folder()
    {
        if (OperatingSystem.IsWindows()) Assert.Equal("True True True", Call("Rights"));
        else Assert.Throws<PlatformNotSupportedException>(() => Call("Rights"));
    }

    /// <summary>Where a library is in memory, and that it can be written there once that is allowed. Elsewhere .NET lays out most libraries as the files are, and then there is no such image.</summary>
    [Fact]
    public void Says_where_the_image_of_a_library_is() => Assert.Contains(Call("Image"), OperatingSystem.IsWindows() ? ["MZ True True"] : new object[] { "MZ True True", "none" });

    /// <summary>Outside Windows the folders of all users are where drive C: is, not in the system where nobody may write.</summary>
    [Fact]
    public void Has_folders_of_all_users() => Assert.Equal(
        (OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) : WindowsPaths.Here(@"C:\ProgramData")) + " True True", Call("Folders"));

    /// <summary>Rights of access are of Windows alone: elsewhere an app learns it as it would from the rights themselves, and goes on without them.</summary>
    [Fact]
    public void Has_named_mutexes_with_rights()
    {
        if (OperatingSystem.IsWindows()) Assert.Equal("True True", Call("Shared"));
        else Assert.Throws<PlatformNotSupportedException>(() => Call("Shared"));
    }

    [Fact]
    public void Starts_programs_and_reads_what_they_say() => Assert.Equal("0 True", Call("Program", Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet"));

    /// <summary>While an agent works in an app, nothing is opened on the screen of the user.</summary>
    [Fact]
    public void Opens_nothing_for_an_agent()
    {
        const string page = "https://example.com/manual";
        var told = new List<string>();
        var its = new Portable.StageThread("Play", 600, 400);
        try
        {
            its.Stage.KeptBack += told.Add;
            its.Dispatcher.Invoke(() =>
            {
                Assert.Equal("nothing", Call("Show", page));
                // The same for an app that was made for .NET.
                Assert.Null(Instead.Start(new System.Diagnostics.ProcessStartInfo(page) { UseShellExecute = true }));
                Assert.False(Instead.Start(new System.Diagnostics.Process { StartInfo = new(page) { UseShellExecute = true } }));
                // A program that only works for the app is no window.
                Assert.Equal("0 True", Call("Program", Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet"));
            });
        }
        finally { its.End(); }
        Assert.Equal([$"open {page}", $"open {page}", $"open {page}"], told);
    }

    [Fact]
    public void Finds_files_by_the_names_that_Windows_has_for_them() => Assert.Equal("none ca b.txt 1 /B pages", Call("Files", Path.Combine(_folder, "files")));

    [Fact]
    public void Tables_and_packed_files_are_found_by_these_names_too() =>
        Assert.Equal("2 in\\words.csv Again.csv All.zip Loaded.csv Out.csv Words.csv OldApp", Call("Helpers", Path.Combine(_folder, "files")));

    [Fact]
    public void Finds_a_file_beside_the_library_of_an_app()
    {
        File.WriteAllText(Path.Combine(_folder, "Lamp.txt"), "lamp");
        Assert.Equal("lamp", Call("Beside", "lamp.TXT"));
    }

    [Fact]
    public void Begins_dialogs_in_the_folder_that_an_app_names()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "Lamps")).FullName;
        // On macOS a file is found in any case, so the name can stay as the app has given it.
        Assert.Equal(OperatingSystem.IsWindows() ? $@"{_folder}\lamps|{_folder}\LAMPS\all.xml|{folder}|{_folder}\lamps" : $"{folder}|{folder}/all.xml|{folder}|{folder}", (string?)Call("Dialogs", _folder), ignoreCase: OperatingSystem.IsMacOS());
    }

    /// <summary>Windows has one, and says what is expected here. Elsewhere it is a file of ours.</summary>
    [Fact]
    public void Keeps_things_in_the_registry()
    {
        var file = Path.Combine(_folder, "registry.json");
        AppContext.SetData("SixSeven.Registry", file);
        Assert.Equal("True HKEY_CURRENT_USER True 8 :String=plain,bytes:Binary=2,long:String=5,many:MultiString=b+c,number:DWord=5,path:ExpandString=word,text:String=a,wide:QWord=5 %SIXSEVEN_TEST_WORD% otherwise 5 True One 1 "
            + "UnauthorizedAccess UnauthorizedAccess InvalidOperation Argument - True Argument Argument Argument IO IO ObjectDisposed True Argument Argument", Call("Registry", "Software\\NetTest-" + Guid.NewGuid()));
        if (!OperatingSystem.IsWindows()) Assert.Contains("HKEY_CURRENT_USER", File.ReadAllText(file), StringComparison.Ordinal);
    }

    /// <summary>
    /// The file of ours keeps what an app writes for the whole computer and for the kinds of files, as it keeps what is
    /// for the user: an app finds it again when the program starts the next time. Windows asks for rights there, so here
    /// the stand-in is asked itself, as a program that has just started finds it.
    /// </summary>
    [Fact]
    public void The_registry_of_ours_keeps_what_is_for_the_whole_computer()
    {
        var (file, before) = (Path.Combine(_folder, "machine.json"), AppContext.GetData("SixSeven.Registry"));
        static Assembly Started() => new AssemblyLoadContext("registry", true).LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "compat", "Microsoft.Win32.Registry.dll"));
        static dynamic Hive(Assembly registry, string name) => registry.GetType("Microsoft.Win32.Registry", true)!.GetField(name)!.GetValue(null)!;
        AppContext.SetData("SixSeven.Registry", file);
        try
        {
            var first = Started();
            Hive(first, "LocalMachine").CreateSubKey("SOFTWARE\\NetTest\\Settings").SetValue("level", 5);
            Hive(first, "ClassesRoot").CreateSubKey(".nettest").SetValue("", "NetTest.File");
            Hive(first, "CurrentUser").CreateSubKey("Software\\NetTest").SetValue("name", "mine");
            // Gone with the program, as the app wants it.
            dynamic passing = Enum.Parse(first.GetType("Microsoft.Win32.RegistryOptions", true)!, "Volatile");
            Hive(first, "LocalMachine").CreateSubKey("SOFTWARE\\NetTest\\Now", true, passing).SetValue("run", 1);
            Assert.Equal(1, (int)Hive(first, "LocalMachine").OpenSubKey("SOFTWARE\\NetTest\\Now").GetValue("run"));

            var second = Started();
            Assert.Equal(5, (int?)Hive(second, "LocalMachine").OpenSubKey("SOFTWARE\\NetTest\\Settings")?.GetValue("level"));
            Assert.Equal("NetTest.File", (string?)Hive(second, "ClassesRoot").OpenSubKey(".nettest")?.GetValue(""));
            Assert.Equal("NetTest.File", (string?)Hive(second, "LocalMachine").OpenSubKey("SOFTWARE\\Classes\\.nettest")?.GetValue(""));
            Assert.Equal("mine", (string?)Hive(second, "CurrentUser").OpenSubKey("Software\\NetTest")?.GetValue("name"));
            Assert.Null((object?)Hive(second, "LocalMachine").OpenSubKey("SOFTWARE\\NetTest\\Now"));
            // What the program itself tells of .NET Framework is there each time, and is not written down.
            Assert.Equal(528040, (int)Hive(second, "LocalMachine").OpenSubKey("SOFTWARE\\Microsoft\\NET Framework Setup\\NDP\\v4\\Full").GetValue("Release"));
            Assert.DoesNotContain("Release", File.ReadAllText(file), StringComparison.Ordinal);
        }
        finally { AppContext.SetData("SixSeven.Registry", before); }
    }

    [Fact]
    public void A_directly_loaded_app_has_no_deployment_manifest() => Assert.Equal("local", Call("Deployment"));

    [Fact]
    public void A_file_that_is_no_program_stays_as_it_is()
    {
        // Windows locks the OldApp.dll that the fixture has already loaded.
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "invalid")).FullName;
        var file = Path.Combine(folder, "native.dll");
        File.WriteAllText(file, "no library");
        Retarget.All(folder);
        Assert.Equal("no library", File.ReadAllText(file));
    }

    private static string OldApp => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../OldApp/debug/OldApp.dll"));

    /// <summary>A virus scanner looks at every library that was just written, and Windows lets nobody else have it meanwhile.</summary>
    [Fact]
    public async Task A_library_that_somebody_has_for_a_moment_is_changed_after_that()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "scanned")).FullName;
        var file = Path.Combine(folder, "Scanned.dll");
        File.Copy(OldApp, file);
        var has = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var letting = Task.Run(async () => { await Task.Delay(200); await has.DisposeAsync(); }, TestContext.Current.CancellationToken);
        Retarget.All(folder);
        await letting;
        Assert.NotEqual(File.ReadAllBytes(OldApp), File.ReadAllBytes(file));
    }

    /// <summary>What is unpacked stays for good, so an app must not be kept with a library that was left out.</summary>
    [Fact]
    public void A_library_that_cannot_be_read_now_is_not_left_as_it_is()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "held")).FullName;
        var file = Path.Combine(folder, "Held.dll");
        File.Copy(OldApp, file);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.ThrowsAny<IOException>(() => Retarget.All(folder));
        Retarget.All(folder);
        Assert.NotEqual(File.ReadAllBytes(OldApp), File.ReadAllBytes(file));
    }

    /// <summary>A library made with C++ holds machine code beside its IL: Cecil cannot read it all, and could not write it.</summary>
    [Fact]
    public void A_library_with_machine_code_stays_as_it_is()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "mixed")).FullName;
        var file = Path.Combine(folder, "Mixed.dll");
        var bytes = File.ReadAllBytes(OldApp);
        using (var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(bytes))) bytes[pe.PEHeaders.CorHeaderStartOffset + 16] &= 0xFE;
        File.WriteAllBytes(file, bytes);
        Retarget.All(folder);
        Assert.Equal(bytes, File.ReadAllBytes(file));
    }

    /// <summary>What has moved is the same type for everybody: an app could not talk to us otherwise.</summary>
    [Fact]
    public void Types_are_those_of_NET()
    {
        foreach (var name in new[] { "mscorlib", "System", "System.Web" })
        {
            var ours = AssemblyLoadContext.GetLoadContext(_old.Assembly)!.LoadFromAssemblyName(new AssemblyName(name));
            Assert.Contains("compat", ours.Location, StringComparison.Ordinal);
            var all = ours.GetForwardedTypes();
            Assert.True(all.Length > (name == "System.Web" ? 0 : 500), $"{name} passes on {all.Length} types only.");
            Assert.All(all, t => Assert.NotEqual(ours, t.Assembly));
        }
    }
}
