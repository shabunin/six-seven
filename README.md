# SixSeven

> [!WARNING]
> **This is a prototype. Do not use it for a real installation.** It is only meant for trying out two things: editing KNX projects and running `.etsapp` files.
>
> **There is no way back to ETS.** The program does not sign `.knxproj` files, so a project that was changed and saved here cannot be opened in ETS again. Work on a copy, and keep the original.

An open implementation of the programming interface of ETS (the engineering tool for KNX), on .NET 10, for Windows, Linux and macOS. The aim: an app written for the ETS SDK runs here as it is, the compiled file included.

It is not a product of KNX Association, and contains none of its code or documentation: the names and signatures of the SDK come from [its public description](https://support.knx.org/hc/en-us/articles/7588568212626-Documentation-Demos), the rest is written anew. How it was made: [LEGAL.md](LEGAL.md).

![The group objects of a device, with their group addresses](docs/pictures/objects.png)

| | |
|---|---|
| ![The parameters of a device](docs/pictures/parameters.png) | ![The script editor after a try, with the changes that a script would make](docs/pictures/scripts.png) |
| The parameters of a device | The script editor: a try shows each change before it is made |
| ![The same project in a terminal](docs/pictures/terminal.png) | ![The same project in the theme Classic Grey](docs/pictures/classic.png) |
| The same program in a terminal | One of the other themes: Classic Grey |
| ![The same project in the theme Droplet](docs/pictures/droplet.png) | ![The same project in the theme Crystal, dark](docs/pictures/crystal.png) |
| Droplet | Crystal, dark |

The house and its devices in the pictures are made up.

## State

| | |
|---|---|
| Projects | Opens, makes and saves `.knxproj`, with a password or without. Everything the program does not know stays in the file as it was. Undo and redo. |
| Workplace | Topology, group addresses and buildings; devices from a catalog of `.knxprod` files; their parameters as the manufacturer laid them out, with the manufacturer's help for them; links between group objects and addresses; many copies at once; device templates; replacing a device by another product. A project can be split for somebody else and merged again. The project on paper or as PDF. |
| Sessions | A project goes on without a window, like a session of tmux. Several people and AI agents can work in it at once, in windows, in terminals and from other computers. You see who does what, can take back any step, and can try things in a draft first. An agent belongs to the person who has invited it. That person says how much it may do: from proposals that wait for a yes to full access with the bus. See [docs/sessions.md](docs/sessions.md). |
| Scripts | JavaScript for projects: an editor with scripts of the project and your own for all projects, a try that shows each change before it is made, a debugger and a console. The same scripts run from the command line, and AI agents in a session can write and run them (Model Context Protocol). When you allow it, an agent can also connect to the bus and load devices; that was tested on virtual devices only. See [docs/scripting.md](docs/scripting.md). |
| SDK | All documented types and members of SDK 6.3 are there by name, and nearly all of them work. The others tell their name when an app asks for them. None of the 90 apps that we have tried did. |
| Apps | Loads `.etsapp` files: toolbar, panel, sidebar, settings, project events, and apps that set up devices (DCA). Their help (`.chm`) opens on every system. An AI agent can work in the panel of an app too, as a person does, while you look on. See [docs/agent-apps.md](docs/agent-apps.md). |
| User interface | The real WPF of Microsoft, ported so that it needs no Windows: in windows, drawn through Avalonia, or in a terminal. Tried on Windows 11, Fedora 44 and macOS 15. |
| Printing | WPF, System.Drawing and Windows Forms print on every system: into PDF files, to printers of CUPS and to those of Windows. |
| Bus | Tunnels of KNXnet/IP, secure ones too, plain and secure routing, USB interfaces, `.knxkeys` keyrings, and KNX Data Secure (group and device management). A monitor, group values, device info and the search for devices, for apps as well. See [docs/bus.md](docs/bus.md). |
| Downloads | Individual addresses, parameters, group addresses and whole programs go into devices of System B and BIM M112, and out of them again; a device can be compared with the project. For apps as well. Tried on three real devices. See [docs/loading.md](docs/loading.md). |
| Virtual devices | The devices of a project without hardware, as lamps, blinds, buttons and sensors in their rooms. They are on a virtual KNX line, and are loaded over the network like real ones, from here or from ETS. An app that comes with the program, with a project to try it. See [docs/virtual-devices.md](docs/virtual-devices.md). |

Not done: signing projects (see the warning above), the print preview of Windows Forms, and its rarer half for apps.

## Download

The [releases](https://github.com/shabunin/six-seven/releases) have packages for Windows (x64), Linux (x64) and macOS (`osx-arm64` for Apple silicon, `osx-x64` for Intel). Unpack one and start `SixSeven` in it. .NET is inside, so nothing has to be installed. On a fresh installation, the start page has a project to begin with. Its [devices are virtual](docs/virtual-devices.md), so you need no hardware. The button **?** beside them opens the first steps.

The packages are not signed, so the system may stop the first start:

- **Windows** shows "Windows protected your PC". Choose **More info**, then **Run anyway**.
- **macOS** says that it cannot check the program. In a terminal, `xattr -dr com.apple.quarantine <the unpacked folder>` allows it.

### Update

Unpack the new version into a folder of its own, not over the older one. On Windows the files of a program that still runs cannot be replaced, and a mix of both versions does not start. Settings, scripts, sessions and the list of projects are in another place, so they stay. Before the update:

- Close the windows of the older version. On Windows, [stop its sessions](docs/sessions.md#stop-a-background-server-on-windows) too: they go on without a window.
- Close the programs for AI agents that use `SixSeven.Scripts`. Their settings have the path of the older folder, so change them, and your shortcuts too.
- If you may want to go back, copy the folder with the settings: `%APPDATA%\SixSeven` on Windows, `~/.config/SixSeven` on Linux, `~/Library/Application Support/SixSeven` on macOS. An older version may not know what a newer one has written there, and writes over it.

An update from a version before 0.0.3 does not put the project with virtual devices on the start page. Click **Open Working Copy…** there, take `projects/Virtual devices.knxproj` from the folder of the program, and open **Panels** → **Apps** → **Virtual devices**.

## Start from the sources

The sources of WPF are not in this repository. Get them once, before the first build. It is the commit that our changes are made for, the one in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt):

```
git init upstream/wpf
git -C upstream/wpf fetch --depth 1 https://github.com/dotnet/wpf 29242afaffae5e8eb8a6ac936617222f0446bb8c
git -C upstream/wpf checkout FETCH_HEAD
```

The same lines bring a clone of another commit there.

Then build everything once, and start:

```
dotnet build
dotnet run --project src/App/SixSeven -- project.knxproj
dotnet run --project src/App/SixSeven -- project.knxproj --app some.etsapp
dotnet run --project src/App/SixSeven -- project.knxproj --app some.etsapp --ui console
```

| `--ui` | |
|---|---|
| `wpf` | The port of the real WPF. Taken if there is a desktop and nothing else is said |
| `console` | The same port in a terminal: its windows, menus and tables, drawn in cells. Taken if there is no desktop |

The variable `SIXSEVEN_UI` says the same. `--data folder` puts the settings of the program and the apps, your scripts, what is loaded into virtual devices, and your copy of the project that comes with the program, somewhere else.

A project in a session goes on when its window or terminal is closed, and others can come in:

```
dotnet run --project src/App/SixSeven -- project.knxproj --session house
dotnet run --project src/App/SixSeven -- --attach house --ui console
dotnet run --project src/App/SixSeven -- --attach house@computer
dotnet run --project src/App/SixSeven -- --sessions
```

The third line goes to a session on another computer, over `ssh`.

To the bus, through the interface at an address; without it there is the menu Bus:

```
dotnet run --project src/App/SixSeven -- project.knxproj --bus 192.0.2.10
```

Scripts without a window, in a project file or in a session:

```
dotnet run --project src/App/SixSeven.Scripts -- list
dotnet run --project src/App/SixSeven.Scripts -- run project-report project.knxproj
```

An app is a program and may do whatever you may do. Only open apps that you trust.

[WorkBench](docs/workbench.md) is the default shell in a single `WorkBench.etsapp` package. It creates the whole window and hosts device apps. Use `--shell other.etsapp` to choose another trusted shell. Use `--headless` to check the runtime and optionally open a project without loading any GUI. The [Shell SDK](docs/workbench.md#build-an-independent-shell) and [minimal shell](samples/MinimalShell) show how to build a shell against the runtime DLLs.

Use the [WorkBench guide](docs/workbench.md#work-with-a-knx-project) to open a working copy and search the project. Press **Ctrl+T** to add another [view of the same project](docs/workbench.md#project-tabs). Drag [panels](docs/workbench.md#arrange-panels) to the center for tabs or to an edge to split a view. A normal launch brings back [what was open last](docs/workbench.md#what-comes-back-at-the-next-start). The [engineering tabs](docs/workbench.md#engineering-tabs) let you link group objects, check a line against the project and watch live group values.

The [156-package survey](docs/app-survey.md) compares SDK references with the panels and errors observed in our host.

## What is where

| Folder | |
|---|---|
| `src/App` | The runtime, SDK bridge and app loader, and the program for scripts on the command line and for AI agents |
| `src/Apps` | The default WorkBench shell and portable ETS panel, the script editor, and the app with virtual devices |
| `src/Extended` | The elements that WorkBench is made of, as a library that apps can use too. See [docs/extended.md](docs/extended.md) |
| `src/Core` | The project file, the history for undo and redo, the rules for parameters and group objects, product databases, sessions, and the bus |
| `src/Scripting` | The script engine: the objects that scripts work with, the library of scripts, and the debugger |
| `src/Sdk` | `Knx.Ets.Sdk` and the other assemblies that apps refer to. `Generated` comes from `tools/SdkGen`, `Dom` is written by hand, `xml-map.txt` says where a property is in the file |
| `src/Presentation` | The port of WPF: what stands in for Windows, and our changes to the sources. A project with markup imports `Wpf.targets` from here. See [docs/wpf-port.md](docs/wpf-port.md) |
| `src/Compat` | What .NET Framework had and .NET does not, for older apps: `mscorlib`, `System`, `System.Web`, the usual controls of `System.Windows.Forms`, made of elements of WPF, and `WindowsFormsIntegration` |
| `src/Tui` | A terminal library for `--ui console` |
| `src/Virtual` | A KNX line whose devices exist only in a program. ETS and SixSeven load them as real ones. See [docs/virtual-devices.md](docs/virtual-devices.md) |
| `tools/AppCheck` | Says which names an app uses that are missing here, or that only pretend, without running it |
| `tools/TryApps` | Opens apps in separate processes and writes a report with pictures. [Match DCAs to product catalogs](docs/app-survey.md#test-with-product-catalogs) with `--products`. Add `--list-matches` to scan without running apps or `--benchmark` to [verify saved edits in a fresh process](docs/app-survey.md#vendor-panel-benchmark). Add `--cycles` to [test two edits and a restore in three processes](docs/app-survey.md#two-edits-and-a-restore). See the [Windows, Linux and macOS results](docs/app-survey.md#three-process-results). |
| `tools/TryDevices` | Puts the devices of a project on such a line, to try them in a terminal |
| `tools/ConsoleProbe` | Runs the program in a terminal without a screen, does what a script says and takes pictures |
| `tools/WpfSources` | Makes the sources of WPF ready for the compiler |
| `tools/DrawingPatch` | Leads the calls of Windows in System.Drawing to `src/Compat/Drawing`, which draws with Skia. See [docs/drawing.md](docs/drawing.md) |
| `tools/WpfProbe`, `tools/WpfProbe.Real` | The same documents, lines and scenes on the port and on the WPF of Windows, to compare them |
| `samples/Gallery` | A window with all sorts of controls, for both user interfaces |
| `docs` | The plan, what the apps lack, and how sessions, the bus and the port are made |

## Build and test

```
dotnet build
dotnet test
```

`.github/workflows/tests.yml` does the same on GitHub, on Linux and Windows. It runs only when it is started by hand. `.github/workflows/packages.yml` makes the packages of a release, when a tag like `v0.0.1` is pushed or by hand. The number of the version is in `Directory.Build.props`.

Some tests take real projects, which are not part of this repository: the variable `SIXSEVEN_PROJECTS` names a folder with them. They only read the files. The tests of sessions let several people work at random. `SIXSEVEN_SEEDS=1000-1999` makes a thousand such runs of each.

`tests/SixSeven.Presentation.Tests` works with windows of the port as a user would, and compares documents with numbers taken from the real WPF. `tests/SixSeven.Toolkits.Tests` does so with libraries for WPF that are on NuGet, as they are.

`samples/EtsApp` and `samples/DcaApp` build the demo apps of KNX Association from their own sources. Those are not part of this repository: unpack them into `artifacts/demos/EtsApp` and `artifacts/demos/DcaApp`.

## Licence

[MIT](LICENSE). The program uses libraries under licences of their own: see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
