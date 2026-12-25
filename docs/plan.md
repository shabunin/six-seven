# Plan: what comes next

A draft for discussion, updated 2026-12-25, when agents became members of sessions. Details: apps in [apps-plan.md](apps-plan.md), the WPF port in [wpf-port.md](wpf-port.md), working together in [sessions.md](sessions.md), the bus in [bus.md](bus.md), downloads in [loading.md](loading.md), drawing in [drawing.md](drawing.md), extended copy in [extended-copy.md](extended-copy.md).

## Where we are now

- **Done:** the SDK for apps (all bus and DOM members that our 23 older apps use, including `NetworkManagement.DomainAddressScan`, see [apps-gaps.md](apps-gaps.md)), the WPF port on Windows and Linux, and the same in a terminal.
- **Done:** the workplace. A project can be made and changed by hand: topology, group addresses, buildings, devices from the catalog, parameters, links. See [below](#workplace).
- **Done:** sessions. A project lives without a window. Several people and AI agents work in it at once, from windows, from terminals and from other computers. Each has rights, and can try things in a draft. The tasks were in [together.task.md](together.task.md). An agent has no other way into a project: it belongs to a person, who says how much it may do, see [sessions.md](sessions.md#ai-agents).
- **Done:** the bus. Monitor, reading and writing values, search for devices and reading them, all of this for apps as well. Tried on a real line. See [bus.md](bus.md).
- **Done:** downloads. Address, parameters, groups, program, unload and comparison for System B and BIM M112 (BCU 1 and BCU 2 too, but only on virtual devices), from a window and from apps. Tried on three real devices. See [loading.md](loading.md).
- **Done:** printing, in apps and in the workplace. See [wpf-port.md](wpf-port.md#printing).
- **Done:** scripts. JavaScript for projects and the bus, in an editor with a debugger, on the command line, and for AI agents. See [scripting.md](scripting.md).
- **Done, on virtual devices only:** a whole job for an AI agent, from an empty folder to a loaded device: catalog, new projects, connections, downloads that are looked at first, unloading, reset, monitoring and a journal. See [scripting.md](scripting.md#an-agent-on-the-bus). Next: the runs on real devices, [agent-hardware-check.md](agent-hardware-check.md).
- **Done:** AI agents in apps. An agent reads the panel of an app as text and works in it with mouse and keys, on a small desktop of its own, while the user looks on. Tried with 90 apps, see [agent-apps.md](agent-apps.md).
- **Third-party apps:** 21 started, 19 open on Windows and on Linux, everything in them that can be pressed was pressed. See [below](#trying-the-apps).
- **In tiny-knx-go:** editing projects, import of `.knxprod`, dynamic parameters, downloads into System B devices and, as an experiment, BIM M112, tunnel, USB, Secure.

## Stages

Size: S, M, L.

| | Stage | Size | What it gives |
|---|---|---|---|
| 1 | Housekeeping: license, build and tests on three systems. Git and a private repository on GitHub are there, the old WPF layer is removed, macOS 15 verified (all 7 test suites pass) | done | Verified on Windows, Linux and macOS. The tests run on GitHub too, on Linux and Windows, when they are started by hand |
| 2 | Trying third-party apps | done | What crashed through our fault is fixed. Buttons pressed in all that open, what was found on our side is fixed |
| 3 | Workplace: properties, parameters, group objects, linking addresses, buildings, catalog from `.knxprod`, extended copy, sessions | done | A project can be made with the program without ETS. What is missing: [below](#what-the-workplace-still-lacks) |
| 4 | The rest of the SDK without the bus: project password, certificates, several projects, `LoadControls` | done | Functions inside EiDoc5, EiImport, EiPlan5, ProjectDataExchange and both reconstructions. What is left: [below](#what-the-sdk-still-lacks) |
| 5 | `System.Drawing` on top of Skia | done | EiImport on Linux, pictures in the others. See [drawing.md](drawing.md) |
| 6 | Bus: tunnel, routing, USB, monitor, reading devices, the bus for apps | done | You can see what happens on the line and what is in the devices. DeviceReaderApp and DeviceEditorApp read real devices |
| 6a | Downloads: addresses, parameters, tables, unload, comparison | done | A simple project can be made and downloaded without ETS |
| 6b | Data Secure and `.knxkeys`, Secure Routing, BCU 1 and 2, couplers with filter tables, raw USB Bus Monitor | done (IP Secure & USB verified on hardware) | KNX IP Secure tunnelling and USB cEMI + raw TP1 Bus Monitor verified on real hardware; Data Secure (AN158 + Object 17 commissioning), `.knxkeys`, Secure Routing, BCU 1/2, PL/RF domain scan, and couplers with filter tables (`0910` to `091A`, `2920`) tested on virtual devices. Data Secure and couplers were also tried with the virtual devices of vKNX |
| 7 | WCF for old apps | done | AutoDevTest opened, CheckAndImprove can call its service. See [wcf.md](wcf.md) |
| 7a | Printing | done | Apps print, the workplace prints the project. See [wpf-port.md](wpf-port.md#printing) |
| 7b | IME and spell checking | M, spell checking done | Typing Chinese and Japanese characters. Mistakes in fields are underlined on Windows and Linux, see [wpf-port.md](wpf-port.md#spell-checking) |
| 8 | [Themes](#themes): whole styles for the program, and not only other colours | done | Everyone can have the look they like: today's, dark, and others near to classic Windows, Windows XP, macOS and Motif |
| 9 | A whole job for an agent over MCP, as a member of a session: catalog, new projects, connections, downloads, monitoring. See [scripting.md](scripting.md#ai-agents) | L, done on virtual devices | An agent can go from an empty folder to loaded devices |

The workplace is built on our own SDK, like an ordinary app. So the SDK is tried every day, and in the terminal the workplace comes from the same code.

## Workplace

| Part | What is there |
|---|---|
| Tree | Topology, group addresses, buildings, trades. Add, cut, copy, paste, delete, undo |
| Properties | Everything about what is selected, for several at once; a wrong value is refused with an explanation |
| Parameters | The pages of the device as the manufacturer laid them out: visibility, tables, computed values, modules |
| Group objects | Shown are those that the parameters turn on. Link to an address, to a new address, unlink, flags |
| Help | The manufacturer's text for the page and for the parameter, below them, if it is in the `.knxprod` |
| Printing | File → Print…: devices by lines, buildings, group addresses, group objects and parameters of the selected devices. To a printer or into PDF, in a window and in a terminal |
| Catalog | Folders with `.knxprod` and projects, as a tree of manufacturers. What has been read is remembered |
| Copies | What a project file was before it was saved, and an archive with comments. See the [WorkBench guide](workbench.md#archive-and-restore-points) |
| Sheets | Labels for devices, the filter table of a coupler, statistics of telegrams |
| New project | The KNX data is taken from any project or `.knxprod` that was opened before: it may not be handed out with the program |

Manufacturers write the calculations in parameters in JavaScript or VBScript. The first is run by the library Jint, the second is translated into JavaScript.

### Checks on real projects

2026-12-17, 15 projects, from a lab with three devices to a site with 3169 group addresses. All on copies; the projects themselves are not part of the repository.

| Check | Result |
|---|---|
| 200 random edits, then undo them all | The project is the same as it was; the order of attributes in XML is not compared |
| Save and open | The same |
| Two people make 200 edits mixed together in one session | Both of them, and a third who came later, have the same |
| Four people work at random in one session, with undo, broken lines and a process that is killed | In the last 9,944 runs all had the same at the end, and nothing twice (2026-12-24, made-up project) |
| Move everything from one device to another with the same program, 363 pairs | Parameters, objects and links matched, undo brought back what was before |
| Join a session | Up to 0.14 s |
| Somebody was away and comes back with 1000 steps, while the others have done 1000 too | About 0.4 s (2026-12-24, made-up project) |
| Open in a window | Up to 0.2 s |
| Go to another row of the tree in the largest project | About 0.2 s (2026-12-22) |
| Catalog of 2003 files | Read in less than 25 s, after that at once |
| Report with all parameters of all devices | The largest project: 647 pages, about 75 s |

To repeat this, name the folder with the projects in the variable `SIXSEVEN_PROJECTS`.

### Is a changed file still like one of ETS

We have no schema for project files. So `EtsHabits` in the tests learns from the projects in `SIXSEVEN_PROJECTS` that ETS has written: which attributes an element has, which are always there, what the values look like, and the order of the elements. Then it looks at our files and tells what ETS would not write. It also looks for what does not hold together: references to nothing, identifiers, numbers or addresses that are there twice, group addresses outside of their range.

2026-12-22, 18 projects: 15 of ETS 4, 5 and 6, and 3 of our own tools. Three times 200 random edits in each, products taken over from the other projects, Extended Copy of the largest things, split and merge, devices replaced. Nothing was loose, and nothing is left that ETS would not write. What was found and repaired:

- A sign that XML cannot hold, like the line break inside a cell of a table, made a project impossible to save. Such signs are left out now.
- Projects of ETS 4 got numbers and notes that ETS 4 does not know.
- ETS 6 keeps the name of the project and whether it has a password in `P-xxxx.info`. This file was not kept up to date.
- Line ends inside the text of an element changed with saving.
- A segment of a project of ETS 5 could be copied into its own line. The window never offered this.

2026-12-22, 14 more projects, from ETS 4, 5.0, 5.5, 5.6 and 5.7. The versions 5.0, 5.5 and 5.6 had not been tried before. What was found and repaired:

- Some old plug-ins name their data with a GUID and not after the device. A copy of such a device shared the data with the first one, and deleting the copy deleted the data of both. In another project the copy had no data at all.
- Before ETS 5.7 each group object says itself whether the parameters bring it up. We left out this note, and the mark that goes with it on a new device.
- New devices stood after the access to the bus of a line, and new areas after the devices without a line. ETS has them the other way round.
- The channels of a copied device had names that ETS would not give them.
- In a large project the tree could go to another device than the one asked for.

The group objects that ETS noted are the same as ours in all devices but one of about 730. There we show one more.

This shows that our files look like those of ETS. It does not show that ETS takes them. `FormatTests.Files_to_try_in_ETS` writes a set of files to try there.

A device of ETS 6 with a new kind of mask cannot come into a project of ETS 5. The program says so.

### What the workplace still lacks

- Signing. If new products were added to a project, ETS may refuse it.

### Project password

A project with a password opens and is saved; the password is set and removed in the menu File → Password…. ETS 6 uses AES-256, ETS 4 and 5 the old ZIP cipher. The format was checked against another program in both directions: it opens an archive that we wrote, and we open one that it wrote. Such a project has not yet been opened in ETS itself. The password is not written down anywhere. Whoever joins a session with such a project also enters the password.

## Themes

Done. **Settings** → **Appearance** has ten themes, each light and dark and with an accent colour of your choice, fonts and three sizes of text. How to use it: [workbench.md](workbench.md#themes). How it is made: [wpf-port.md](wpf-port.md#other-looks). The elements that WorkBench is made of are in a library that apps can use too: [extended.md](extended.md).

| Themes | Where they come from |
|---|---|
| WorkBench | The usual look. Drawn by us, and light is near to `Aero2` of WPF |
| Smooth, Pearl, Crystal, Droplet, Ridge | Drawn by us. Pearl is near to macOS, Crystal to its look of glass, Droplet to its older look of the time of Mavericks, and Ridge to Motif |
| Classic Grey | Drawn by us, near to `Classic` of WPF |
| Harbour | Drawn by us, near to `Luna` of WPF. The accents Olive and Silver give its two other colours |
| Lagoon | Drawn by us, near to `Royale` of WPF |
| Glass | Drawn by us, near to `Aero` of WPF |

Each colour of a theme is mixed by hand once for light and once for dark, beside the own accent of the theme. With another accent, what is near the old one on the circle of colours is turned to the new one and keeps its brightness. Beige, orange lines and red buttons stay.

Three themes that the port builds are not offered:

- **Fluent.** Its styles count on a window that Windows draws. In ours the ground stayed white in dark, combo boxes lost their frames and their text lay over the arrow. Two names that its own styles ask for do not exist. Smooth looks much like it and is drawn by us.
- **Aero2.** The light WorkBench looks like this theme already.
- **AeroLite.** It is Aero2 with fainter frames. Beside WorkBench nobody would tell them apart.

What is left:

- Colours that an app sets by itself stay. An app that cannot be read in dark can be kept light, but we do not find this out by ourselves.
- The library has not been tried in ETS yet.
- A font without digits for tables cannot get them. Its columns of numbers are less straight.

## What the SDK still lacks

| What | Why |
|---|---|
| `Root.ExportSemanticDataAsync` | Export for KNX IoT into Turtle and JSON-LD. None of our apps needs it |
| `IoTOscoreInformation` | Keys of KNX IoT devices; our projects have none |
| Manufacturer plugins for reconstruction | These are programs for ETS itself |
| Manufacturer plug-ins for settings and download | Some old devices are set up and loaded by a program of the manufacturer inside ETS. We cannot run it, and do not know its data. The parameter page says so. A device with a plug-in for the download gets only its address from us. One with a plug-in for the settings alone is loaded with the parameters that the project has; this was not tried on a real device. If a plug-in keeps addresses in its data, a copy still has the old ones |
| Parameters in memory that no load step names | Some old analogue actuators and a touch panel have them. How they get into the device is not known, so the download is refused. The images that ETS saved do not tell it either, see [loading.md](loading.md#blocks-that-no-load-step-explains) |
| The load step `LdCtrlWriteMem` | An old IP interface has it. The download is refused |
| Checking the code on a device certificate | The code is accepted, but the four check bits are not compared: how they are computed was not found in open sources |

Reconstruction gives the app a memory image for System B, BIM M112, BCU 1 and BCU 2. Other models report that they are not supported.

## Trying the apps

2026-12-18, a project with six devices, 21 apps. "Yes" means that the panel showed up without an error.

| App | Windows | Linux |
|---|---|---|
| ets5jint, FillVisuDummyApp, ReorganizeAddresses, ProjectDiff, EiPlan5, EiDoc5, terminalApp, ProjectDataExchange, EiImport, KNXPM, CheckAndImprove, Reconstruction, HagerReconstruction, DeviceEditorApp, DeviceReaderApp, JungSecureKeyLoader, AutoDevTest, mdt-rf, Tapko | yes | yes |
| DLC-02 | no: an index error in the app itself, we do not have its device | no: the same |
| FunctionTest | no: the key for the library Xceed seems to come from ETS itself. We will not work around it | no: the same |

Inside all 19, everything was pressed: `tools/TryApps --tour` presses buttons, opens menus and tabs, fills in fields, answers windows and writes a report with pictures. This was done only on Linux: without a network, with a separate home folder and with a bus that answers by itself (`--bus`), and printing went only into PDF. What was found on our side and fixed:

- the app got our version of a library instead of its own;
- old apps call `BeginInvoke` on delegates and stop their threads, and .NET can no longer do that;
- the keyboard for touch screens, spell checking and the accent color asked WinRT;
- there was no printing;
- group objects and device parameters had no `Id` of their own, so ProjectDataExchange put them under one empty key.

Left in the apps themselves: cancelling a scan leaves a task with an exception, HagerReconstruction looks for a picture in the program and not in itself, Reconstruction asks for keys only for a project with a password, EiImport did not get to the end in 4 minutes.

Not started: AutoBackup (no window, writes copies) and MOOVnGroup (driver for a key).

In the console, ets5jint, KNXPM, CheckAndImprove, ReorganizeAddresses, EiPlan5, terminalApp, ProjectDiff and DeviceReaderApp were tried on Windows, and all 19 on Linux: the panel of each one shows without errors (2026-12-18, a terminal in memory of 160×48, `tools/ConsoleProbe`).

EiPlan5, EiDoc5 and EiImport make the folder `C:\ETSprojekte` by themselves when they start.

## Extended copy

Extended Copy / Paste in ETS 6 is not an app but part of ETS itself: it has no `.etsapp` of its own, there is nothing to take out. We made our own; the list of functions is in [extended-copy.md](extended-copy.md).

## Decided

| Question | Decision |
|---|---|
| The engine from Go | Rewritten in C#. The models were the answers of the Go code and what ETS itself wrote into projects |
| Working together | Sessions, as in tmux: a separate process, no network ports, from another computer through `ssh`. Rights are there against mistakes: all in a session are the same user of the computer |
| The main console | `--ui console` |
| The old WPF layer (`--ui tui`, `--ui avalonia`) | Removed on 2026-12-16. 9 apps of 21 opened on it, 18 on the port |
| Repository | Git since 2026-12-17, private on GitHub |
| License | MIT, since 2026-12-23. Version 0.0.1 is a prototype, not for real installations |

## To decide together

| Question | Proposal |
|---|---|
| Open the repository to everyone | The license is chosen. What is left: the name, and a look at what the history and the documentation tell |
| What next | 6b (Data Secure, couplers), IME, or a package of reference assemblies of the SDK for authors of apps |
