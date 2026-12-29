# WorkBench

SixSeven is a runtime. It loads a single trusted shell at startup. The default is `WorkBench.etsapp` beside the executable. That package creates the window before a project is open. It owns the menu, project tree, tables, tabs, properties, parameters, product catalog, bus monitor, downloads, sessions UI, help viewer and messages. The same tree stays available while a device app is open.

## Run

```powershell
dotnet run --project src/App/SixSeven
dotnet run --project src/App/SixSeven -- project.knxproj --app device.etsapp
dotnet run --project src/App/SixSeven -- --shell Custom.etsapp project.knxproj
dotnet run --project src/App/SixSeven -- --headless project.knxproj
```

A positional `.etsapp` selects a shell too. Use `--app` for a normal ETS app or DCA. These are separate roles. Choose a shell only from a trusted source. All in-process code has the permissions of the current user. Assembly load contexts isolate dependency resolution and provide no security boundary.

A missing or invalid shell produces an error and a nonzero exit status. There is no built-in editor or `--classic` option. `--headless` initializes the runtime, opens the optional project, prints a brief status and exits. It creates no WPF window and needs no shell package. The existing session server and session list commands also run without a shell.

## Runtime API

`src/App/SixSeven.Host/EngineeringRuntime.cs` defines the public interface used by a shell. The runtime manages the project model, settings, app registrations, app instances, selection, the bus station and session storage. A shell controls layout, commands, confirmation prompts and the way each add-in is displayed. The default shell connects the SDK navigation, product and bus callbacks to the appropriate controls.

A shell implements `IEngineeringShell`. The loader calls `Run(EngineeringRuntime, ShellOptions)` on the UI thread. The shell can call `CreateWindow` to build its window. The DCA runner calls the same factory under a hidden presentation host. It checks the bundled WorkBench and uses its controls to drive the test.

To add a shell to a local package, include an ordinary `AddInManifest.xml`, a managed assembly and this extra file at the root of the archive.

**Shell.xml**

```xml
<Shell Version="1" Assembly="WorkBench.Shell.dll" Type="WorkBench.Shell" />
```

The entry type must be public, concrete and have a public parameterless constructor. The launcher loads the shell from its own cache without rewriting it. WPF resolves its resources in the default assembly context. Loading an app through `--app` uses the ordinary ETS entry point and passes an SDK initialization context. It does not call the shell entry point.

The shell may call `runtime.Open(path)`, `runtime.Load(appPath)`, `runtime.Select(objects)` and `runtime.Start(package)`. The returned `IRunningApp` supplies the panel through `GetUI()` or `GetUI(devices)`. The host runs app startup, project notifications, settings and disposal. A shell must handle unsaved edits before calling `CloseProject()`. The method checks the open apps for a veto. Call `Save(path)` to persist changes.

## Build an independent shell

Build the launcher first. The output directory contains `ShellSdk.targets` and the managed assemblies it references. Copy `samples/MinimalShell` to a separate directory or build it in place. The sample uses the .NET 10 SDK. It has no project references.

```powershell
dotnet build src/App/SixSeven
$runtime = (Resolve-Path artifacts/bin/SixSeven/debug).Path
dotnet build samples/MinimalShell -p:RuntimeDir="$runtime"
$shell = (Resolve-Path artifacts/bin/MinimalShell/debug/MinimalShell.etsapp).Path
dotnet "$runtime/SixSeven.dll" --shell "$shell" sample.knxproj --app sample.etsapp
```

Use a disposable project. The example hosts the first requested app. For a DCA it selects the first matching device. The sample discards edits when its window closes. An independent build outside this repository uses the usual .NET output directory, such as `bin/Debug/net10.0`.

Import `$(RuntimeDir)/ShellSdk.targets` at the end of the project. The target packages the compiled assembly, `Shell.xml` and `AddInManifest.xml` at the root of the archive. Optional `ShellContent` items are copied to the same directory. Use unique file names and embed resources in the assembly where possible. The runtime supplies the SDK and WPF assemblies. Build against the runtime version you plan to use. The descriptor version identifies the loader format only.

A shell can pass the runtime to its own controls as `IShellServices`. The public contracts live in `SixSeven.Host.dll`.

| Service | Operations |
| --- | --- |
| `IProjectService` | Open, attach, save and close a project. Observe open and close events. |
| `ISelectionService` | Inspect the current selection, select project objects and listen for changes. |
| `IApplicationService` | Load packages, match a device, start a panel, activate its app and close it. |
| `IBusService` | Access the runtime bus station. |
| `ISessionService` | Access the session store. |

Set `Owner` for modal dialogs and register optional `IShellCallbacks` before opening a project. The callbacks handle navigation, catalog requests and bus operations. `Attach` transfers ownership of the workspace file to the runtime. `ProjectWorkspace` exposes the SDK project, undoable edits and local project data. The XML helpers are for trusted local shells. Prefer typed SDK operations so the model can track changes.

Call `Start(package, subscribe)` to receive events raised during initialization. The callback runs once for a new instance. Calling `Start` again returns the running instance. Call `Activate(package)` when switching to its tab and `Activate(null)` when returning to the editor. Status, width and selection notifications from background tasks are delivered on the UI dispatcher. `CloseProject(confirm)` checks panel vetoes before asking the shell to save or discard changes. The launcher disposes the runtime on exit.

This is a local extension to SixSeven. The normal ETS add-in entry point receives the KNX SDK context. The Shell SDK does not establish compatibility with official ETS.

## Default shell

The local build includes two entry points in one package. The local shell assembly lives in `src/Apps/WorkBench.Shell`. It reuses the project commands, forms and tables moved from the old host and uses the public Shell SDK. The host and the KNX SDK grant it no friend access. The ordinary SDK panel in `WorkBench.dll` remains available to other hosts. Only the shell is started automatically. It does not open a second copy of the SDK panel.

Select a line in the project tree for its devices. Press **Ctrl+F** to go to the search box at the right end of the tab row. It filters the current table. The cross in the box shows all rows again. Select a device or group address and press **Enter** to inspect its objects. Editable cells and the property panel use the shared project and undo history. Choose **Apps → Add app…** to install an ordinary app. **Settings** → **Apps** → **Install App…** does the same. An installed app is loaded again at each start, unless apps are named on the command line. The shell checks the selected device before displaying a DCA and reuses an existing app tab.

## The window

The arrangement of the window, the names and order of the menus and the keys follow what users of other KNX tools know. This makes moving over easy. All of it comes from watching such tools from outside. The accent colour, the icons and the name are our own.

- **Top bar.** The button with the name opens the overview of projects. **Quick** opens the [quick menu](#the-quick-menu). The button with the sliders opens the [settings](#settings). The last button shows or hides the menu bar, and Alt shows it too. Its menus are File, Edit, Add, View, Bus, Download, Session, Apps and Help. **Help** → **About…** shows the versions of the program and of the system, and copies them for a message. The tabs of the open projects and their views are here, with the plus sign. The bar is also the title of the window. Take it by an empty place to move the window, also to the edges of the screen. A double click there makes the window as large as the screen and back. A right click shows the menu of the window. The buttons at the right end are for the smallest size, the largest size and closing; on macOS they are the usual three at the left. When there is little room, the state of the project and the name of the program give way to the tabs. In a terminal the bar is only a bar.
- **Toolbar.** The installation, **Add**, **Delete**, **Download**, **Check**, **Save**, Undo, Redo, **Diagnostics**, **Panels** and the project search.
- **Sidebar.** **Groups**, **Find and Replace**, **Workspaces**, **Todo Items**, **Pending Operations** and **Undo History**. See [The sidebar](#the-sidebar).
- **Project tree, tab row and table.** See [The project tree](#the-project-tree) and [Engineering tabs](#engineering-tabs).
- **Properties.** **Settings**, **Comments** and **Info** of what is selected. **F4** shows or hides it. A device in an IP network has its IP address and the addresses of its tunnels there. The routing address is at the project (at **Topology** when there are several installations), and at each line in an IP network. See [IP settings](loading.md#ip-settings).

**Add** on the toolbar (Ctrl+Shift+A) adds what is usual for the chosen place. The button names it.

| Chosen place | The button adds |
| --- | --- |
| Topology | Areas |
| An area | Lines |
| A line, a segment or a device | Devices, from the catalog |
| Group Addresses | Main groups, or group ranges with free addresses |
| A main group | Middle groups |
| A middle group or a group address | Group addresses |
| Buildings | Buildings |
| A building, a building part or a floor | Building parts |
| A room or a cabinet | Devices, from the catalog |
| A function | Functions |
| Trades or a trade | Trades |
| A group object | Links |

The arrow beside the button (Ctrl+Alt+A) and the **Add** menu list all that can be added there.

### The quick menu

Press **Ctrl+Space**, or the button **Quick**. One field goes anywhere and does anything: commands, devices, group addresses, lines, rooms, group objects, the parameters of the chosen device, panels, apps, settings, other projects and the products of the catalog.

- **Type a few letters**, in any order. `kit sw` finds "Switch kitchen", `1.1 blind` the blinds on line 1.1, and `ga` the group addresses. When nothing fits, small mistakes and the wrong keyboard layout are forgiven.
- **Type an address**, such as `1.1.5` or `1/2/3`, and it comes first. When nobody has it yet, the menu offers to make it.
- **With an empty field** you see what can be done with what is chosen, and below it what you used last.
- **The sign at the end of a line** leads further, and so does the key Right: from a device to its commands and its group objects, from there to their group addresses, and on to the other devices there.
- **A pale line** cannot be done now, and says why.

| Keys | What they do |
| --- | --- |
| Up, Down, Page Up, Page Down | The next line, or the next group of lines. |
| Enter | Does what the line says. The keys at the bottom tell what that is. |
| Ctrl+Enter | Does it, and the menu stays open: add one device after the other. |
| Right at the end of the text, or Tab | What else can be done with this line. |
| Left or Backspace in an empty field, or Shift+Tab | One step back. |
| Esc | One step back. In the first step it closes the menu. |

**Several things at once.** A command is listed when it fits everything that is chosen. Two devices and three group addresses have **Copy**, **Cut** and **Delete** in common. **Only the 2 devices** leads to what can be done with these. **Add device…** is there for a line, a segment, a room or a trade, and not for a device. A command that fits only a part of the choice is still found when you type it, and its line tells which part.

**A command may ask one more thing.** Its question comes in the same field, and its name stands before the text. The commands below do so from the context menu and with their keys too.

| Command | What you type |
| --- | --- |
| Add device… | A product. The keys at the bottom tell the address that the device gets. `3x` before the text adds three. |
| Add areas, lines, groups, group addresses, rooms, functions, trades | A name, with `3x` for three of them. A group address can have its number before the name. **All options…** opens the window with all fields. |
| Link with… | A group address, or the name of a new one. Those that fit by their names and by their size come first. From a group address it asks for the group objects. |
| Put into Room…, Move to… | A place. A room can also be a new one. |
| Replace Device…, Update Application Program… | A product, or a version. See [below](#replace-a-device). |
| Write Value… | The value, as the data type has it. |
| Connect… | An interface, or its address in the network. |
| Theme, Colour Mode, Accent Colour, Text Size | Go through the list to see them. Esc brings back what was there. |

Some commands are only here. **Copy Address** puts the addresses of what is chosen on the clipboard as text, one below the other.

What you use often comes earlier. This is kept with the settings on this computer, and for the things of a project beside its view. It is never written into the project file.

### Context menu

Right-click a tree item or a row of the table. The menu has the same order everywhere. A command that does not fit the selection is greyed out, and tells the reason under the mouse. The **Edit** menu holds the same commands.

| Command | Keys |
| --- | --- |
| Open | Ctrl+G |
| Download, Unload, Info, Restart Device, Compare Device | |
| Preview Filter Table… | |
| Print Labels… | |
| Edit Parameters | Ctrl+Shift+P |
| Link with… | Ctrl+L |
| Link in Order | Ctrl+Alt+L |
| Unlink | |
| Put into Room… | |
| Move to… | |
| Park | |
| Update Application Program… | |
| Replace Device… | |
| Add to Device Templates… | |
| Split Project… | |
| Read Value | Ctrl+Shift+R |
| Write Value… | |
| Add, with the list of the **Add** menu | |
| Delete | Del |
| Cut, Copy, Paste | Ctrl+X, Ctrl+C, Ctrl+V |
| Paste Special… | Ctrl+Alt+V |
| Paste Extended… | Ctrl+Shift+V |
| Properties | Alt+Enter |

These keys work while the tree or the table of the panel **Project** has the focus. **Edit Parameters** and **Properties** work in the other panels of the main window too.

- **Link in Order** links the chosen objects with the groups that are chosen in the sidebar or were copied: the first with the first, the second with the second.
- **Park** takes devices out of their line and keeps them in the project. The search folder **Not assigned to a line** has them.
- **Preview Filter Table…** shows which groups a line coupler will let through. It is there for couplers only.
- **Print Labels…** makes a sheet with a label for each chosen device: address, name, place and product.
- **Paste Extended…** makes many copies at once, see [Extended copy](extended-copy.md).
- **Split Project…** is there for lines, rooms and trades, see [Split and merge a project](#split-and-merge-a-project).

### The project tree

**Search Folders** at the top of the tree find things by themselves and tell how many there are: cabinets, devices that need a download, devices without a room or without a line, addresses with comments, addresses without links and addresses in use. They follow each change of the project. The folders cannot be edited, and you cannot make your own.

Click more lines with Ctrl, or a range of lines with Shift, to see them together. Several devices give one table of all their objects, under the names of the devices. Commands then work on all of the chosen lines. Esc goes back to one line.

### Link with the mouse

Drag group addresses onto group objects, or objects onto addresses. Text beside the mouse tells what letting go would do. Several things can be dragged at once.

- Usually all of them are linked with the one line under the mouse.
- With Alt they are linked in order, from the line under the mouse on.
- Devices, lines, middle groups, addresses, rooms, functions and trades can be dragged to another place. With Ctrl they are copied. An address that is dropped on a function is put into it.

A closed line of the tree opens when the mouse rests on it. One Undo takes back the whole drop.

### Several addresses at one object

In the table of group objects each linked address is a small box. The first one is the address that the object sends to, and it is marked.

- Point at a box and click its cross to unlink only this address. Del does the same for the box that has the focus.
- Drag a box to the left or to the right to change the order. Esc cancels the drag. Dragged to the first place, an address becomes the one that the object sends to.
- Right-click a box for **Unlink**, **Set as sending address**, **Move left**, **Move right** and **Go to**. A double click goes to the address too.
- If there is no room for all of them, the box **+2** shows how many are hidden. A click on it, or Alt+Down, lists all of them.
- F2 still edits all addresses as text.

Each of these is one step for Undo.

### The sidebar

- **Groups** lists the addresses by their numbers, by the functions of the rooms, or those that were linked last. Drag from here onto the table of any device. A double click or Enter goes to the address.
- **Todo Items** is a list of what is still to be done. It is kept in the project file.
- **Pending Operations** shows what is done with devices: downloads, resets and device infos. **Active** has what waits or runs, and **Cancel All** stops it. The cross of a card stops only this one, and the others go on. Drag a card that waits to another place to change the order in which things are done. **Move to Top**, **Move Up**, **Move Down** and **Move to Bottom** in its context menu do the same. When a download waits for the programming button and the project knows the serial number, **Use Serial Number** goes on without the button. This part opens by itself when something begins. It changes to **History** when all is over, so you see how it ended. The arrow of a card shows more: through which interface it went, when it began and ended, and what a device has told of itself. The button at the right of a device info opens a report of it, to print, copy or save. **Dock Panel** opens the same list as a panel with a table. The list is kept until the project is closed.

## Work with a KNX project

With no project open, the start page shows **Local Projects**: a card for each recent project with its name, the number of devices, the time of its last change, its folder and its tags. The list can be ordered by last use, name or change, and shown as cards or as rows. Open a project from its card. Type in the search box to find cards by name, folder or tag. **New Project…**, **Open Project…** and **Open Working Copy…** are above the cards. A working copy starts in memory. Save asks for a destination and WorkBench refuses the original path while that copy is open.

A fresh installation has one card there: **Virtual devices**, a project with [devices that need no hardware](virtual-devices.md). The file is a copy of your own, in the folder `projects` beside the local settings folder. Without a list of recent projects the program puts it there at the start. So it does not come back when you have taken the card off the list.

Right-click a card or use its **More actions** button for **Open**, **Open a working copy**, **Details…**, **Export…**, **Show in folder**, **Copy path**, **Edit tags…** and **Remove from the list**. Export writes a copy of the file and leaves the project as it is. A card whose file is gone says **File not found**.

The list keeps up to sixty file paths in `recent-projects.json` in the local settings folder. The first twelve are shown at once. Tags are kept by path in `project-tags.json`, also while the project is not in the list. **Clear List** removes the cards and leaves the projects on disk.

**New Project…** (Ctrl+N) asks for the name, the medium of the backbone (IP or twisted pair), the medium of line 1.1 (twisted pair, IP, radio, or no line) and the style of the group addresses (three levels, two levels or free).

While a project is open, the button with the name in the top bar shows the same cards as an overview, with the open projects above them. **Return to Project** or Esc goes back.

### Archive and restore points

There are two kinds of copies of a project file. Both are only on this computer.

- **Restore points** are made by themselves. Before a save writes over the file, the old file is copied to `restore-points` in the local settings folder. The last eight are kept for each project.
- **The archive** gets a copy when you choose **File** → **Back up to archive…**. The copy can have a comment. A project that is in the archive gets a new copy when it is closed and its file has changed. The last ten are kept for each project. Copies with a comment stay and are not counted.

Of both kinds some older copies are kept too, for a mistake may be seen only days later:

- the last copy of each of the last 7 days,
- the last copy of each of the last 4 weeks before these days. A week begins on Monday.

Days and weeks without a copy are not counted. So a project that was left alone for months does not lose its old states when the work goes on. The two numbers of the last copies can be changed in the settings.

**Details…** of a card shows the file and all its copies. **Open as Working Copy** looks at an old state and leaves the file alone. **Restore…** writes the old state over the file, after a question, and makes a restore point of what was there. **Archived Projects** on the start page lists the projects in the archive, also those whose file is gone.

A copy is the project file as it was. A project with a password stays protected there. The folder of the archive can be changed in the settings, for example to a network drive.

### Unsaved changes

While a project has changes that are not saved, a copy of it is kept every two minutes. The copies are in `recovery` in the local settings folder. The project file is not touched: only **Save** writes to it.

The copy goes away when you save the project, or close it without saving. When the program ends in another way, the copy stays, and the next start asks about it:

- **Yes** opens the changes in the place of the project. They are still to be saved.
- **No** deletes the copy.
- **Cancel** keeps it and asks again at the next start.

When somebody has changed the project file in the meantime, WorkBench does not save over it. Use Save As then. The copy of a project with a password is protected by the same password. Up to two minutes of work can be lost, or more when you choose so in the settings. A shared session keeps a log of its own and has no such copies.

Text that you are still typing in a field or in a cell counts too. **Save**, every command of the menus and closing the project take it first. When it is not a possible value, the program says so and stays with it. When somebody else changes the project meanwhile, what you are typing stays.

### ETS signature

ETS signs the projects that it exports. The signature is not true any more when the project has changed, so a changed project is saved without it. We do not sign projects: that would need a part of ETS. ETS may refuse to import a file without a signature.

WorkBench asks before the first save that takes the signature away. To keep the signed file, choose **Cancel** and then **Save As**: the new file has no signature, and the signed one stays as it is. The question can be turned off in the settings. A project that is saved without changes keeps its signature.

### Settings

**File** → **Settings…** or the button with the sliders. What you change counts at once. It is kept in `workbench.json` in the local settings folder.

| Page | What is there |
| --- | --- |
| Presentation | What to open at the start, the order of the projects, the question before deleting, how linked addresses are shown, the usual columns |
| Appearance | The theme, light or dark, the accent colour, the size of the text, the fonts, and apps in light mode, see [Themes](#themes) |
| Downloads | Find a device by its serial number before asking for the programming button |
| Data Storage | The copy of changes that are not saved, the question about the signature of ETS, restore points, the archive and its folder, the folders of the catalog |
| Passwords | The projects whose password is remembered, see [Passwords](#passwords) |
| Diagnostics | How the monitor shows the time, the question before clearing |
| Apps | The apps that are loaded at the start |
| Shortcuts | All keys, with a search. They cannot be changed |
| About | The versions of the program and of the system |

### Themes

**Settings** → **Appearance**. A choice counts at once for all windows, panels and apps. Nothing is closed, and what is typed, chosen or running stays. The choice belongs to you and not to the project.

| Theme | What it looks like |
| --- | --- |
| WorkBench | Flat, with a bar at the top in the accent colour |
| Smooth | Round corners and soft greys |
| Pearl | Calm surfaces, round buttons, thin scroll bars |
| Crystal | Panels as sheets of glass over a soft light |
| Droplet | Grey bars, plain lists, buttons that shine softly |
| Ridge | Deep bevels on blue-grey |
| Classic Grey | Grey bevels and a navy bar |
| Harbour | Round tabs and bright buttons |
| Lagoon | Glossy blue-grey |
| Glass | Shiny buttons and a pale blue bar |

Every theme is light and dark, and every theme takes an accent colour of your choice.

- **Colour mode:** light, dark, or the one of the system.
- **Accent colour:** the own colour of the theme stands first, then come eleven others, or your own as `#RRGGBB`. All that belongs to the accent goes with it: in Harbour these are the bar at the top, the heads of the panels, the scroll bars and more. Text on it is black or white, whichever is easier to read. Where the colour is used for text, it is made darker or brighter until it can be read.
- **Harbour** was three themes before: Blue, Olive and Silver. Now it is blue by itself, and the accents Olive and Silver give the other two. Who had one of them has the same look now.
- **Size:** small, normal or large. Rows, headings, icons and columns grow with it.
- **Font** and **Font for code, telegrams and hex:** any font of the system. Letters that it lacks come from the usual fonts. Without a choice, the first of these that is installed is taken, for Windows, macOS and Linux: Segoe UI, Helvetica Neue, Open Sans, Noto Sans and others, and for code Cascadia Code, JetBrains Mono, Consolas, Menlo and others. The program brings no fonts.
- **Digits** are equally wide in all tables. When a font has others for text and for tables, those for tables are taken.
- **Apps in light mode:** an app gets the theme for its usual controls, but colours that it sets itself stay. If it cannot be read in dark, tick it here.
- **Buttons of the window:** each theme has its own, as far as the program draws the bar at the top itself. In Pearl, Crystal and Droplet they are three round ones on the left.
- In a terminal only the colours count. Shapes, fonts and sizes stay as they are.

Apps get the theme for all usual elements of WPF. An app can also use the elements that WorkBench itself is made of, see [Elements for apps](extended.md).

All text has a contrast of at least 4.5 to 1 on its ground, in every theme, light and dark, and with every ready accent. For icons it is 3 to 1. Tests check this. The colours that you give to telegrams in the monitor are moved towards the page until the text on them can be read. Errors and warnings always have words or a sign too, and not only a colour.

A broken `workbench.json` gives the usual look.

### Passwords

When a project with a password is opened, **Remember the password on this computer** keeps it, and nobody asks for it the next time. It is off unless you choose it. The same choice is in **File** → **Password…**; the new password is remembered when the project is saved.

The program does not write a password into a file of its own. The system keeps it for the user who is logged in, on this computer only:

| System | Place |
| --- | --- |
| Windows | Credential Manager |
| macOS | Keychain |
| Linux | The keyring of the desktop. The program `secret-tool` has to be there |

When the place is locked or does not answer, the program asks for the password and says why. It stays remembered. Over `ssh` Windows does not give out passwords at all.

Whoever can use your account can open these projects. **Settings** → **Passwords** lists them. **Forget** takes a password away and does not change the project. A copy of a project is opened with the password of the original if it fits. Passwords of interfaces to the bus are kept in the same place, and are taken away in the window [Connections](bus.md#connections). Those of keyrings are not remembered.

Tried on Windows, and on Linux with the keyring of GNOME. The code for macOS has not been run yet.

### Catalog

**Panels** → **Catalog** (Ctrl+K) opens the catalog beside the project, so you see the products and the tree at the same time. The button at the bottom names the place where a new device goes, for example **Add to 1.1 Living**. This is what you chose in the tree that you used last: the one in the panel **Project**, or the one in a panel such as **Buildings**. You can also drag a product onto a line, a segment, a room, a function or a trade. **Count** holds for both ways. With no project open the catalog has the window for itself.

The tree on the left of the catalog holds **All Products**, **In this Project**, **Used Before**, **Device Templates** and **Manufacturers** with their sections. The table shows the manufacturer, name, order number, medium, application, version and a shield for products with Data Secure. The search looks inside the chosen branch.

A product file (`.knxprod`) can have many devices, also of several manufacturers. Each is a row of its own. Only the device that you add comes into the project, with its hardware, its application and its pictures and help. The next one from the same file joins it there.

The texts are shown in the language of the system. When a product does not have it, the order is: the same language of another country, English, and then the language that the manufacturer wrote first. This is decided for each product, because one file can have products from several sources. A project takes the texts in the languages that it has already, in your language and in English. Other languages stay in the product file. The language of products cannot be chosen apart from the language of the system.

For an ordinary local project, WorkBench checks the file size and last write time before saving to the same path. If the file changed or disappeared, use Save As (Ctrl+Shift+S) to keep both versions. This check can miss changes that preserve both values. It does not lock the file. Shared sessions use their own save procedure.

Use Ctrl+F to filter the current table. Use Ctrl+Shift+F to search devices and group addresses across installations. Combine words such as a room and an order number. Press Enter or double-click a result to select the object in the project. **Needs review** finds missing or duplicate device addresses, missing applications and group addresses without links. **Pending download** uses the project's load flags. It cannot tell whether a device has been changed on site.

## Check devices before a download

1. Select devices, a room or a line. On the topology root, filter the table to narrow the selection. In the panel **Project Search** the check, the menu **Download** and the apps for devices use the highlighted device.
2. Open **Check** on the toolbar or **Download** → **Check Devices…**. Review the addresses, expected masks and download plans offline. A partial download can require a full load. Use **Copy report** to copy tab-separated results.
3. Connect to the intended interface. Reopen the check after changing connections. **Check on bus** reads device descriptors. A matching mask alone cannot identify a device. **Compare** reads the device data for comparison with the project.
4. The **Download changes** button requires valid plans and matching masks for the whole selection. Check the target devices and confirm the write. **Pending Operations** in the sidebar shows progress and errors. **View** → **Pending Operations** opens a panel with the whole list. While that is open, progress is shown there.

The other commands of the menu **Download** do not require this review. They are for what is chosen in the panel that you used last: the panel **Project**, a separate panel with a tree, such as **Topology**, or **Project Search**. When you go from the panel **Project** to the catalog, the pending operations, the messages or the session beside it, they are still for the panel **Project**. In other panels they are off. A queued job fails if its target address, project or connection changes before it starts.

**Download** on the toolbar (Ctrl+D) gives each selected device what it needs. A device that never got its address gets the address and all the rest. The others get what has changed. The arrow beside the button and the **Download** menu hold the full list.

| Command | Keys |
| --- | --- |
| Download | Ctrl+D |
| Download All | Ctrl+Shift+L |
| Download Partial | Ctrl+Shift+D |
| Download Individual Address | Ctrl+Shift+I |
| Individual Address by Serial Number | |
| Overwrite Individual Address… | Ctrl+Shift+Alt+I |
| Download Application | Ctrl+Shift+Alt+D |
| Download Parameters | |
| Download Group Addresses | |
| Unload Application… | |
| Unload Application and Address… | Ctrl+U |
| Master Reset… | |
| Restart Device | Ctrl+R |
| Compare Device | |
| Check Devices… | |

These keys work in the tree and the table of the panel **Project**. For what is chosen in another panel there are the toolbar and the menu.

The dashboard tests use generated projects and a virtual bus. Set `SIXSEVEN_PROJECTS` to a directory of local, unprotected test archives to also check search coverage against each project. Keep archives outside version control.

## Project tabs

Open a file with **Ctrl+O**. On the start page and in the overview the plus sign opens a file too. Each project has its own SDK runtime, apps, undo stack and bus connection. Opening the same file again selects it. Use **Open a working copy** for a separate in-memory copy. Save As refuses a path in use by another project.

Click the plus sign, press **Ctrl+T** or choose **Panels** → **Open as New Tab** to add a working tab for the current project. For example, keep topology and addresses in one view and diagnostics in another. The views share edits, Undo, apps and the bus. Each keeps its own panels, selection, filters and table position. A number after the project name identifies each view. An asterisk marks unsaved edits. The second line of a tab names the panels that are open in that view, such as **Catalog, Project**. When there is no room for all of them, the tooltip has the whole list.

Switching tabs hides the old view's floating windows and leaves its bus operations running. Use the cross on a tab or the middle mouse button to close that view. Closing the last view closes the project with the usual save prompt and app checks.

### Move tabs

Tabs are moved as in a browser.

- Drag a tab along the bar to change the order. The tabs of a project need not stand side by side.
- Drag it out of the bar and let go: it gets a window of its own there. A small picture follows the mouse meanwhile.
- Drag it onto the bar of another window to put it in there. A window closes when its last tab has left.
- Esc cancels the drag.
- Right-click a tab for the same as commands, and for **Close the others**.

If the project has only this one view, the project itself moves: with its apps, its panels and what is being loaded. If it has more views, the project is then open in two windows at once. Both show the same data, share Undo, the bus connection and **Pending Operations**, and see each change. Apps of devices run in each window for themselves. Any other app stays in the window where it was started. The program asks about unsaved changes when the last window with the project closes.

Closing a window closes its tabs. The program ends with its last window. **File** → **Exit** closes all windows. The next start opens them again: each at its place, with its tabs.

Tabs can be moved along the bar in a terminal too. More windows need a desktop.

## Work together

Several people and AI agents can work in one project at the same time. The menu **Session** puts the project into a session, and lets others in. [sessions.md](sessions.md) tells all of it. In the window you see this:

![A session with a person and an agent](pictures/session.png)

- **The panel Session** has the people, the agents with their owners, the drafts and proposals, and all that was done. A step of anybody can be taken back there. It is in the menu **Session** as **Members and history**, and the marks at the bottom of the window open it too.
- **A mark in the colour of a person** stands at the thing that this person has chosen, in the project tree and in the tables.
- **Notices** come up at the bottom of the window. They tell when somebody has changed the same as you, when your agent proposes a change or wants to work with real devices, or when the session cannot be reached. **F6** goes to them.
- **A draft** is a copy of the project in a tab of its own, with a bar above that says so. What you want of it goes into the project as one step.
- **An AI agent** comes in with **Invite an AI agent…**. It is yours, and you say [how much it may do](sessions.md#what-an-agent-may-do). At first each change is a proposal that waits for your yes.
- **An app that your agent works in** has a panel of its own, with the name of the agent on it. You see each step there. **Take Over** gives the panel to you, and **Stop** ends it. See [agent-apps.md](agent-apps.md).
- **At the start** the program offers a session in which an agent has worked without you, when something in it waits for your answer or is not saved.
- **Fields that you may not change** can be read, and say why.
- **At the next start** a project that was in a session goes back into it. See [What comes back at the next start](#what-comes-back-at-the-next-start).

## Arrange panels

Every panel can be moved, closed, put into a window of its own or replaced by another one. This also holds for the panel **Project**, which has the project tree and the pages beside it. Drag a panel by its heading. A blue preview shows where the panel will go.

- Drop on the center mark to put both panels in one tab group. Click a tab to show its panel.
- Drop at an edge to split the area. Drag a panel to the edge of its own group to separate it again. Drag a divider to resize both sides.
- Drop on a tab in the header to move the panel to that view. Hold the panel over the tab for a moment and the view opens. Then you can drop it at an exact place there.
- Drop on the free part of the header to give the panel a view of its own.
- Drop outside the main window to put the panel into [a window of its own](#panels-in-windows-of-their-own). Two clicks on the heading do the same.
- Press Esc to cancel the drag. The view that you began in comes back.

**Panels** on the toolbar opens a panel: **Project**, **Topology**, **Catalog**, **Buildings**, **Group Addresses** or **Diagnostics**. **Apps** starts an app or goes to it when it is open. **All Panels** holds the rest: **Trades**, **Group Editor**, **Line Scan**, **Group Values**, **Project Search**, **Pending Operations**, **Project Tracing**, **Session**, **Messages** and **Add as Tab**.

A new panel gets half of the panel that you use. With **Split Panels Horizontally** it goes above that one. With **Split Panels Vertically** (Ctrl+Shift+F12) it goes beside it. When the halves would be too small, it goes to the other side or takes half of the largest panel. When there is no room anywhere, it becomes a tab beside the panel that you use. **Catalog**, **Project Search**, **Pending Operations**, **Project Tracing**, **Session** and **Messages** open once: after that the menus go to the open one. **Open as New Window** opens a panel in a window of its own. **Workspaces** holds the ready layouts, **Save workspace** and **Restore workspace**.

The menu in a panel's heading changes what the panel shows. An app from its **Apps** takes the place of the panel too. An app that is open already stays where it is, and the program goes to it. An app for devices is a tab in the panel **Project**, as always. Its **All Panels** → **Split Panel** puts a new panel at a side of this one or adds it as a tab. Below are **Open as New Tab**, **Open as New Window** (or **Dock in Project**), **Move to View**, **Move Up**, **Move Down** and **Close Panel**. **Move Panel to Another View** in the quick menu does the same as **Move to View**.

The panel **Project** is special in a few things:

- Each view has one of it. When you choose **Project** in the menu of another panel, it comes from where it is now.
- In its own menu **Buildings**, **Group Addresses**, **Topology** and **Trades** keep its tree to that section. The other kinds take its place.
- Closed, it keeps what is selected. It comes back when you choose **Panels** → **Project**, and when a command shows something in it: an object that you searched for, the parameters or an app for devices.
- While it is closed, commands such as **Add** and **Download** are off, unless you use a separate panel with a tree. **Delete** and **Download** work from **Project Search** too, for the highlighted line.

With no panel open the window shows buttons for the usual panels and **Apps…** for the apps.

Apps come in two kinds:

- An app for devices (DCA) follows what is selected. It is a page in the panel **Project**, beside **Parameters**.
- Any other app, such as Scripts, works with the whole project. It is a panel with the name and the icon of the app. Its toolbar, its settings and its help are inside.

The panel of an app opens where new panels open, and can be moved, split, grouped, floated and replaced as the others. The app keeps what it is doing meanwhile. There is one of each app in a project: start it again, and the program goes to it, also in another view. The app ends when its panel, its view or the project is closed, and it may ask first. It does not end with the panel **Project**. A saved workspace holds the apps that come with the program, such as **Scripts** and **Virtual devices**, and starts them again. It holds no other apps: start those yourself. When you restore a workspace, the apps that are open stay open.

The same app can be open in two projects at once, and in two windows for two devices of one project. Each copy has its own values, data and parts. The settings of the app are the same for all copies: a copy saves them when it ends, and only when it has changed them. When two copies have changed them, those of the one that ends last stay.

While you work in the panel of an app, the app gets the keys first. In Scripts Ctrl+S saves the script, and Ctrl+N makes a new one. The program gets the keys that the app does not use. The keys of Scripts are listed in [scripting.md](scripting.md#keys).

In the quick menu, type the name of a panel. Enter goes to the panel when it is open, and opens it when it is not.

Press **Ctrl+Alt+G** to place Group Addresses above Topology. Select a device below and drag an address from the upper table onto one of its objects. Undo reverses the link in both views. **Ctrl+Alt+D** adds Diagnostics above the two tables. Both layouts keep the selected device in view. **All Panels** → **All sections** in the heading of the panel **Project**, or Ctrl+F11, brings the other sections back. **Project only** closes all extra panels and brings the panel **Project** back.

| Keys | Action |
| --- | --- |
| Ctrl+Space | Open the [quick menu](#the-quick-menu). Ctrl+Shift+P opens it too while no device is chosen. |
| Ctrl+N, Ctrl+O | Make a project or open one. |
| Ctrl+S, Ctrl+Shift+S | Save the project, or save it to another file. |
| Ctrl+P or Ctrl+F9 | Print the project. |
| Ctrl+Z, Ctrl+Y | Undo and redo. In a text box these keys belong to the text. |
| Alt+Left, Alt+Right | Go back or forward through the places you have been to. |
| Ctrl+T | Add a view of the current project. |
| Ctrl+Tab or Ctrl+Shift+Tab | Switch working tabs forward or backward. |
| Ctrl+1 through Ctrl+9 | Select a working tab by number across all projects. |
| Ctrl+Shift+PgUp, Ctrl+Shift+PgDn | Move the working tab to the left or to the right. |
| Ctrl+W | Close the active extra panel, also that of an app. In the panel **Project** this closes the current view. |
| Ctrl+Shift+F4, Ctrl+F4, Shift+F4 | Close the active panel, the current view or the project. |
| F6 or Shift+F6 | Cycle through panels in either direction. |
| Ctrl+F | Go to the search box of the table. In an extra panel, to the search box of that panel. |
| Ctrl+Shift+F | Find a device or address across the project. |
| Ctrl+Shift+Enter | Move the active panel into a window or dock it again. |
| F4 or F8 | Show or hide Properties in the main window. |
| Alt+Enter | Show the properties of the selection. |
| Ctrl+Shift+P | Edit the parameters of the chosen device. |
| Ctrl+Shift+A, Ctrl+Alt+A | Add what is usual here, or list all that can be added. |
| Ctrl+K, Ctrl+B | Open the catalog or the bus. |
| Ctrl+M, Ctrl+Shift+M | Open the bus monitor or the group monitor. |
| Ctrl+F7, Ctrl+F8 or Ctrl+F12, Ctrl+F10 | Show Buildings, Topology or Group Addresses in the panel in use, or else in the tree. |
| Ctrl+F11 | Show all sections there. |
| Ctrl+Shift+F7, Ctrl+Shift+F5 | Open **Pending Operations** or **Workspaces** in the sidebar. |
| Ctrl+Up, Ctrl+Down, Del | In **Pending Operations**: move what waits to the front or to the back of the queue, or take it out. |
| Ctrl+Alt+G, Ctrl+Alt+D | Arrange the two ready layouts. |
| Ctrl+Shift+W | Close all panels but **Project**. |
| Ctrl+Shift+F12 | Put new panels beside the others. |

The keys of the context menu and of the downloads are in the tables above.

Each project panel has its own tree selection and filter. Moving a panel into a window keeps both. Closing the project also closes its panels.

### Panels in windows of their own

The window of a panel has no title of the system. The heading of the panel is its title: it goes over the whole width, and has the colour of the bar at the top of the main window.

- Drag the heading to move the window, also to another screen. You can take it by the name too. The edges change the size of the window.
- Go to a tab in the header of the main window and let go there: the panel moves to that view. Hold it over the tab for a moment and the view opens. The free part of the header gives the panel a view of its own.
- Over the panels of the main window five marks come up. The one in the middle puts both panels in one tab group, and the others split the area. A blue preview shows the place. Anywhere else the window stays where you let go.
- Press Esc while you drag, and the window goes back to where it was.
- Two clicks on the heading, its button with the arrow or Ctrl+Shift+Enter put the panel back into the main window. So does Alt+F4. The cross closes the panel.
- Right-click the heading for its menu. In a window it also has **Minimize** and **Maximize**. Drag a maximized window by its heading, and it gets its size back.

Some desktops, such as GNOME, keep such a window on the screen: it stops at the edge while the mouse goes on.

The toolbar and the menus of the main window are for the panel that you used last, also when that one has a window of its own. The path at the left end of the toolbar tells which one it is. After a look at a monitor or an app in a window of its own they are for the panel that you used before that. When you go to the main window without a click on a button or a menu, with Alt+Tab for example, they are for the panel that has the keyboard there.

**Properties** shows what is chosen in the tree that you used last. In a monitor it shows the telegram that is chosen there. An app for devices is opened with the devices that are chosen in the panel that you use, and the panel **Project** goes to them. From a panel where nothing can be chosen, such as the messages, it gets those that are chosen in the panel **Project**.

A button or a menu at the top gives the keyboard back to the panel in the main window that had it before. The path can still tell a panel in another window then. In this case the first press of a key that changes, loads or closes something, such as Del or Ctrl+W, only goes to the panel that has the keyboard, and the path tells it. The next press does what the key does in this panel. Undo and redo work at once.

A panel can also go to another main window that shows the same project. An app cannot: it runs in the window where it was started. It goes on with what it does when it gets to another view there.

## What comes back at the next start

On a normal exit, the shell saves the open local project paths and the active project in `desktop-session.json` in the local settings folder. The next normal launch reopens them, unless this is turned off in **Settings** → **Presentation**. Missing files are skipped. Protected files still need their passwords. Explicit project, app, bus, terminal and shared session launches leave this list alone.

A project that was in a [session](sessions.md) goes back into it, for the file may be older. When the session has ended since, the file is opened. A session on another computer is only offered, with **Attach** in a notice, because that computer may be off and nobody wants to wait for it. A draft does not come back by itself. It is still in the panel **Session**.

With several windows, **Exit** also saves where each window was and which tabs it had. A project that was in two windows is in two windows again. If the windows are closed one by one, the list holds the projects of the last one.

The main window keeps its bounds and maximized state in `window.json`. Closing a saved local project saves all its views under `workspaces/`, keyed by the full project path, also when the project was in a session. The file holds the active view, splits, panel tabs, floating window positions, selected objects, search text, filters and tree and table scroll positions. Moving a project gives it a new layout.

Choose **Panels** → **Workspaces** → **Save workspace** to save just the current view and window bounds in `workspace.json`. **Restore workspace** applies it to the active view. Older single layouts still open. Use manual layouts for unsaved copies and drafts. The choice between **Split Panels Horizontally** and **Vertically** is not saved.

**Scripts** and **Virtual devices** come back with the view that they were in. In a view that is not shown, they start when you go to it. Other apps are not started again.

These settings do not save project edits, passwords or bus connections. Save changes to the project file before closing. For what happens to them after a crash, see [Unsaved changes](#unsaved-changes). On restart, connect to the bus and start the other apps that you need.

## Engineering tabs

The row of tabs above the table holds only what belongs to the chosen thing. There is one tab for each kind of thing in it, with the number of rows. The tooltip of the tab names the place in the project. The program remembers for each kind of place which table you looked at last. Device apps can still add their own tabs.

| Chosen place | Tabs |
| --- | --- |
| Topology | Areas, Lines, Devices |
| An area | Lines, Devices |
| A line | Devices, and Segments when there are several |
| Group Addresses | Main Groups, Group Addresses |
| A main group | Middle Groups, Group Addresses |
| A middle group | Group Addresses |
| A group address | Associations |
| Buildings, a building or a room | Devices, Functions, Building Parts |
| Trades or a trade | Devices, Trades |
| A device | Group Objects, Parameters |

Right-click the head of a table to choose its columns, or use **View** → **Table Columns**. Each table has its own choice. Some columns are hidden at first, such as the serial number or the last download of a device. **Default columns** brings back the first choice.

The **Download** column of devices has a chip for each part that is loaded: address (ADR), application program (PRG), parameters (PAR), group addresses (GRP) and medium configuration (CFG). Green means loaded, grey means not loaded. A click on the head of the column sorts by how much is loaded.

What is for the whole project or for the program is not in this row. It does not follow what is selected, so it has [panels](#arrange-panels) of its own: the catalog, the project search, the pending operations, the messages, the [diagnostics](#diagnostics-and-group-values) and the other tools. The window is split for them.

The row never wraps to a second line. With many tabs it scrolls: use the mouse wheel or the arrows at its ends.

The search box for the rows of the table is at the right end of the tab row. It is there with the table only. In a narrow panel it gives way to the tabs. With no project there are no panels and the start page has no tabs. The catalog, the bus and the messages have the window for themselves then, and an **Overview** tab is the way back.

A separate **Topology** panel has the same two device tabs, including in its own window. Each tree can select a different device. Parameter changes and Undo apply to the shared project. The layout remembers which panel was showing parameters. A panel has a search box of its own.

Choose **Group Editor**, **Line Scan** or **Group Values** from **View**. The group editor has a panel, the other two are pages of the panel **Diagnostics**. When a tool is open already, the program goes to it. **Panels** opens more of them, side by side if you like. For a project with several installations, choose the installation on the toolbar while you use one of these panels. This scopes the tools. It cannot change the network to which the interface is connected.

### Group editor

Choose a device in **Show objects of**. Turn on **Only addresses linked to this device** to inspect its links. Select an address and use **Linked only** for the opposite view. Double-click a row to find the object in the project.

Drag an address onto an object or drag the object onto the address. For more than one object, select rows with Ctrl or Shift and use **Link** or **Unlink**. The editor checks the installation, object size and declared datapoint types. Objects without a declared type can only be checked for size. Existing links remain in place when a link is added.

Set the first address, name, count and optional datapoint type. The preview skips occupied numbers and can cross group boundaries. A pattern such as `Office {n}` numbers the names. **Command + status** makes two addresses per number. Choose the actual objects for each address after creation. One Undo reverses the batch. **Copy room** opens the extended copy dialog. You can give copies their own addresses while retaining central links.

### Update the application program

**Update Application Program…** in the menu of a device gives it another version of its program. It works for several devices at once when all have the same program. The quick menu lists the other versions that are in the project or in the catalog, the newest first, and says whether the product is another one and whether the maker names the present version as one that the new one replaces. An older version can be chosen too.

What the device has is taken over:

- **Parameters.** They are found by their identifier, and it must have the same name or text. If the maker has given other numbers, the name alone is used when it is unique. A choice keeps its text, also when its number is another one. A parameter whose default is another one in the new version keeps the old value.
- **Group objects** with their links, flags and descriptions. The size must be the same.
- The address, the serial number, the rooms and the keys.

When something did not find a place, or the new version has parameters of its own, a window tells each of them. **Keep** ends it. **Cancel** puts everything back. When all was taken over there is no window. One Undo takes the update back later.

A device that uses Data Secure does not get a program that cannot. After an update the device needs a complete download; any download of a part becomes a complete one.

### Replace a device

**Replace Device…** in the menu of a device puts another product in its place. The address, the name, the rooms and the links stay. It works for several devices at once when all have the same program.

1. **Choose the product** in the quick menu. It comes from this project, from the catalog or from the [device templates](#device-templates). Another device of this project can be taken too, with its parameters.
2. **Assign the objects.** A window opens for this when the new device has another program. The left side has the group objects with links, the right side those of the new device. The program proposes what fits: it is sure when the number, the name and the function are the same, and says when it only guesses. Choose two objects and press **Assign**, or double-click the new one. The size must always be the same.

The flags and the description of an object go along with its links. An object without a place loses its links, and the window counts these before you finish. **Save…** keeps the assignment as a file, and **Load…** takes it for the next device of the same kind. One Undo takes everything back.

When the new product has another version of the same program, the settings are taken over as in [Update the application program](#update-the-application-program). The new device needs a complete download, and its serial number is not known yet. A device that uses Data Secure is not replaced by one that cannot.

### Device templates

**Add to Device Templates…** keeps a device with its parameters, texts and flags under a name. **Device Templates** in the catalog has them, for all projects. Drag one onto a line or a room, or add it like a product. The menu there renames and deletes.

A template has no address, no links, no serial number and no keys. Each one is a small project file in the folder `templates` of the local settings folder.

### Split and merge a project

Somebody else can work on a part of a project, without a shared session. In a session, a [draft](sessions.md#drafts) does the same without files.

1. Choose lines, rooms or trades and **Split Project…**. This writes a second project, by the name of the first one and a number. The project itself stays as it is.
2. The other person works in the second project. It has everything in it, so it can be loaded into devices like any other. Only the chosen part should be changed.
3. In the first project **File** → **Merge split project…** brings the work back.

The second project also keeps the state that both had in common. So the merge knows who has changed what:

- What only one side has changed is taken over without a question.
- When both have changed the same detail, the window shows a conflict with both values, in red. In the chosen part the split project wins unless you decide otherwise, and outside of it this project.
- Something new on both sides stays two things, also when both files gave it the same identifier. When its address is in use here, it gets the next free one, and a message says so. The tunnels of a device have addresses in its line too, and each of them is looked at in the same way. A new group address with a taken address can also be put together with the one that is here.
- The same new group address on both sides, with the same number and name, is one thing.
- A device whose program was changed on one side and whose settings were changed on the other is taken as a whole or not at all.
- The marks of what is loaded come from the side that loaded the device last. If the result is not what this side loaded, the device asks for a download again.

Each line of the list can be left out. **Merge** is one step for Undo. The same split project can be merged again later.

Only a project that is not split itself can be split. The log, the to-do items and the files of the split project are not taken over. A copy of the project that was not made with **Split Project…** can be merged too. It does not say what both had in common, so nothing is taken unless you choose it.

This is our own way. Split projects of other KNX tools were not tried: we had none to look at.

### The log of a project

The panel **Project Tracing** writes down what is done to a project: each edit, each Undo and Redo, and each operation on a device, with the time and the user. **Log** turns it on. With details it also tells the new values, such as parameters and links. It never tells passwords and keys, nor what is made of them: the key that a device was made with (FDSK) and the hashes of passwords.

The search box filters the entries, **Export…** writes them as a table, and **Clear…** empties the log. The log is in the project file itself and cannot be undone. In a shared session all write into the same one. What was done in the session itself is also in the panel [Session](sessions.md#the-panel-session), without turning anything on.

Other KNX tools have a log at the same place in the file. Some write their entries so that nobody else can read them. We show such an entry with its time and user only, and do not try to read it. Our entries are plain text. A password for the log is missing.

### Import and export group addresses

**File** → **Export group addresses…** writes all group addresses of the installation with their groups, names, descriptions, data types and marks.

- **XML** keeps the groups of every address style. It is the form that other KNX tools exchange (`GroupAddress-Export`).
- **CSV** is a table with semicolons: name, address, central, unfiltered, description, data type and security. A main group has the address `1/-/-`, a middle group `1/2/-`. A project with free addresses has no groups in the table.

**File** → **Import group addresses…** reads both. A table may have commas, semicolons or tabs, and one or three columns for the names and for the addresses. Before anything happens, a window shows each address: new, changed, unchanged, or skipped with the reason.

- Nothing is deleted. Addresses that are not in the file stay as they are.
- **Also change existing addresses and groups** can be turned off. Then only new ones are added.
- An empty name, description or type in the file leaves what the project has. Links stay.
- A data type that does not fit the size of linked objects is left out.
- One Undo takes back the whole import.

The forms were made from open descriptions and are tested with our own files. They have not been tried with ETS itself yet.

### Line scan and commissioning

Connect to the intended interface. Choose a line of the project, or write one such as `1.1`, a part of it such as `1.1.1 - 1.1.20`, or an area such as `1`. **Scan** asks at each address except that of the interface itself. A device is in the table as soon as it has answered. At the end each of them is asked for its manufacturer, its serial number and its program. **Stop** keeps what was found.

- A tick is a device that has answered. A cross is a device of the project that has not, and this is only known after the whole range is done. A silent device may still exist. Addresses outside the range remain unchecked.
- **Bus check** compares with the project. The serial number tells for sure whether it is the same device. When the project does not know it, only the mask version can be compared.
- **Hops** is 6 for a device in the line of the interface, and one less for each coupler between them.
- A KNX Data Secure device that has not got the key of the project yet is asked without the key, see [Reading and writing](bus.md#reading-and-writing).
- Some couplers and interfaces acknowledge every address, also where there is no device. Then each address has to be waited for, eight at the same time, and a line takes about a minute.

Without a project the page shows the addresses and the mask versions.

The results stay until the next scan, also when the connection is closed. When you change the project, they are compared with it as it is now. Another interface begins with an empty list.

Select one or more rows and use **Read device info** for more, such as the order number and the firmware. Read errors appear below the table. **Print…** and **Export report…** (tab-separated text) can contain project names and serial numbers. **Review selected** opens the separate device check described above. A scan writes nothing to the devices.

### Diagnostics and group values

**Diagnostics** on the toolbar (Ctrl+B) leads to one panel with a list of pages on the left. The button for the bus in the header is for the [connection](bus.md#connections). It opens where new panels open, and can be moved, put beside others or into a window of its own. What came in before it was opened is there too. A saved workspace remembers its page. To connect to the bus opens no panel. **Listen only** at the bottom keeps the program from sending anything, see [bus.md](bus.md#reading-and-writing).

| Page | What it does |
| --- | --- |
| Group Monitor (Ctrl+Shift+M) | Records all telegrams that the interface passes on, and all that the program sends. **Group Functions** reads and writes one address, also after a delay or again and again |
| Bus Monitor (Ctrl+M) | Records every frame as it is on the line, with the acknowledgements. It needs the interface for itself |
| Bus Activity | Shows the state of the interface, how much it sent and received, and records what this program itself says on the bus |
| Group Values | Shows the last values and the watchlist |
| Device Info | Asks a device what it is, by its address and also with its group addresses. What it tells gets an entry of its own below, to read, print, copy or save. It is kept until the project is closed |
| Programming Mode | Watches for devices in programming mode until you stop it: in the whole installation, only in the line of the interface, or no further than a line of the project. **Hops** is 6 for a device in the line of the interface, and one less for each coupler between them |
| Address Check | Asks whether there is a device at an address. Its programming lamp can flash or be switched, so that you can find it in the house |
| Line Scan | See above |

The three monitors are separate, and each has a list of its own. A small triangle in the list of pages marks those that record now. A round arrow marks a page that is still at work.

- The **Group Monitor** and **Bus Activity** record as long as there is a connection. After **Stop** nothing more is recorded until **Start**.
- The **Bus Monitor** records when you start it. **Start** connects again in the bus monitor mode of the interface. Nothing can be sent or read in that time, and the Group Monitor stands still. **Stop** gives the interface back. While something works with the interface, such as a download, the Bus Monitor does not start. Some interfaces have no bus monitor, and routers never have one.
- Without a connection **Start** connects through the interface that was used last. The button at the bottom has the same list of interfaces as the button for the bus in the header.
- Rows in grey tell when a recording has begun and ended, and why.
- In the Bus Monitor the column **Ack** has what the devices have answered on the line: Ack, Nack, Busy, or none. A frame that nobody has acknowledged gets a colour. **Bus load** at the bottom is the part of the last 10 seconds in which the line was taken.
- The column **Info** has the value of a telegram to a group address. With a telegram to a device it is what it is about: the property or the place in the memory, and the data. Keys are not shown. A telegram that was secured is shown open when the project or a keyring has the key for it. When it brings keys to a device, it stays closed. In a [session](sessions.md) all of them stay closed.
- **Details** shows the selected telegram below the table: its fields as a tree, from the cEMI frame or the frame of the line down to the application layer, and its bytes beside them. A click on a field marks its bytes. A click on a byte finds its field, and there the arrow keys go from field to field. What is open stays open for the next telegram. Keys are hidden here too. A right click copies the field, the bytes or all of it. The details are there by themselves when the panel is high enough. After you have used the button, your choice is kept.
- **Follow** in the menu of a telegram opens a window with all telegrams that belong to it. With a telegram of a connection these are the telegrams of both devices from T_Connect to T_Disconnect. An arrow shows the direction, and **Seq** is the sequence number. At the bottom stands who has closed the connection, and how long it was open. With a group telegram these are all telegrams to its group address. Connectionless telegrams of two devices, and broadcasts, can be followed too. The window goes on with the recording, and keeps its telegrams when the monitor is cleared. It is also there for the telegrams of a file.
- All windows of a project show the same recordings. They go on when you close the panel. In a [session](sessions.md) everyone has recordings of their own, but the interface is the same for all: when one of them starts the Bus Monitor, it is there for the others too.

The pages of the monitors have these tools:

- The search box keeps the telegrams that have all of its words. A right click on the head of the table chooses the columns.
- **Save…** and **Open…** write and read files with telegrams, in the form of ETS. Each frame is there as the interface has passed it on, with one exception: a secured telegram that was opened with a key is there in plain, as in the table. A frame of the Bus Monitor stays as it was on the line. A CSV table has what the monitor shows: there the values of opened telegrams are in plain, also those of the Bus Monitor. When several telegrams are chosen, it asks whether to save only these. The file also has the places where the recording began and ended. An opened file gets a window of its own, and the bus goes on beside it.
- **Clear** asks first when there are telegrams in no file. When you close the project, what the monitors have recorded is deleted. The program asks before that too, but only for the Bus Monitor, as the others record all the time. **Options…** turns both questions off.
- **Print…** prints the chosen telegrams, or all that are shown.
- **Statistics…** counts what is shown: who sends most, how often each address comes, which telegrams were repeated, and what the project has but nobody has heard of.
- **Replay…** sends the group telegrams again with the same time between them. It asks first.
- **Options…** sets the time, the colours of telegrams (errors, refused, not confirmed, repeated, unknown source or destination, secure) and a folder. When a folder is set, all that is heard is written into a file there while it comes, in the same form.

The **Last Value** column and **Group Values** show the latest observed group value. Choose **Watch live** in Group Editor to add an address to the watchlist. Watching adds no polling traffic. Changing the connection clears observations. A command on a group does not prove that the output changed.

**Read value** sends one read request. For a write, select an address with a compatible type and a known data format, enter the value and confirm the exact destination. Apps can write as soon as there is a connection. The watchlist is held in memory.

## Speed in large projects

A choice in the project tree took longer the larger the project was, up to about two seconds. It takes about 0.2 s now, and no line in our largest project takes longer than a second. The causes were:

- The table threw away its rows and cells and made new ones for each choice. The tree and the table also made a page of rows before and after those in sight. Now a table with the same columns keeps its rows and fills them anew, and only the rows in sight are made.
- To find a line far down in the tree, each step on the way filled the whole height of the tree. Now the tree is low while it looks.
- Each frame drew the whole window again. Now the parts that do not change are kept as pictures.
- The type of a group object was looked up by a walk through the whole project, once for each cell. Now only the list of installations is searched.
- WPF was built without optimization in a debug build. Now it is always optimized (see [wpf-port.md](wpf-port.md)). The program also does not watch its own code to optimize it later (`TieredPGO`): most of what a click needs runs only once or twice.

With the themes this was measured again, in three real projects with up to 1160 rows and 1500 lines, against the state before them. A table is shown about 10 to 25% faster, scrolling a tree takes the same time, and a project opens about 20% faster. Two things matter for this:

- The rows of the tree and all icons do not ask WPF for the names of the theme (`Kept` and `Glyph` in `WorkBench.Extended`). It would look them up again each time when a row comes or goes. They are told when the theme changes.
- .NET waited with the faster code until nothing new had run for a while, and during the opening of a project that never came. The program tells it not to wait (`TieredCompilation.CallCountingDelayMs`).

Another theme takes 0.2 to 0.4 s in these projects, for the whole window.

The program also got slower the longer it ran, because closed projects stayed in memory. The parameter page kept the last project after it was closed. The cards of the open projects in the overview kept their views. A list inside the `Grid` of WPF kept a closed window. The tests only hid their windows, so each of them went on working for every line of the log. Now a closed project, its view and its window are let go. The test `What_is_closed_is_let_go` checks this.

## Not there yet

These things are known from other KNX tools and are missing here:

- A wizard for new projects.
- The windows and the download of old manufacturer plug-ins. They run only inside ETS. The settings made there stay in the project, and a copy of the device gets them too, but some or all of them cannot be shown or changed here. The parameter page says so.
- A mark for devices that ETS has noted as broken in the file.
- A password for the log of a project.
- A device has no **Channels** tab.
- Search folders with conditions of your own.
- In the monitor: filters with conditions, start and stop by a telegram, and a free choice of how many couplers a question goes through.
- **Transfer Parameters and Flags** has no command of its own. **Paste Special…** does this.
- A project file cannot be locked for other people. In a shared session you can set that somebody may only look.
- The catalog has no mark for devices with functional safety. We do not know how other tools find this out.
- To-do items keep no link to an object. We do not know the format of this link, so it is written empty.
- The keys cannot be changed.
- F1, F3 and Ctrl+F5 do nothing.
- **Move Up** and **Move Down** in the menu of the project tree are always greyed out.
- The choice of the split direction is not saved with the workspace.

The contents of the **Add** list are our own arrangement.

## Verify the boundary

```powershell
dotnet build src/App/SixSeven
dotnet build samples/MinimalShell
$env:SIXSEVEN_TEST_SHELL = (Resolve-Path artifacts/bin/MinimalShell/debug/MinimalShell.etsapp).Path
dotnet test tests/SixSeven.Host.Tests --filter "FullyQualifiedName~WorkBench|FullyQualifiedName~Shell|FullyQualifiedName~Runtime_opens"
```

The tests cover package contents, headless project round trips, selection, filtering, undo, reopening projects and switching to a device panel. The runtime executable does not reference the shell assembly. A normal build and publish put the package next to the executable.

## Separate SDK panel build

The .NET Framework 4.8 build targets the public ETS 6 SDK references and contains the ordinary panel only. The panel is made of our [elements for apps](extended.md), so the package holds `WorkBench.Extended.dll` beside it, signed with the same key. It cannot be passed to `--shell`. The default reference folder is the local ETS6 installation under Program Files (x86). Set `EtsSdkDir` for another location and keep those DLLs outside the repository.

```powershell
dotnet run --project tools/PackWorkbench
$env:SIXSEVEN_WORKBENCH = (Resolve-Path artifacts/apps/WorkBench.etsapp).Path
dotnet build src/App/SixSeven
dotnet build samples/MinimalShell
$env:SIXSEVEN_TEST_SHELL = (Resolve-Path artifacts/bin/MinimalShell/debug/MinimalShell.etsapp).Path
dotnet test tests/SixSeven.Host.Tests --filter "FullyQualifiedName~WorkBench"
```

Compiling against public references does not establish that official ETS accepts a package. Registration, validation, licensing and running in ETS remain separate steps. The private development key stays under ignored `artifacts/keys`.

## Historical GUI audit

The baseline is `4f7d328`. The main editor scope is `src/App/SixSeven.Host/Work/`, `MainWindow.Work.cs`, `ProjectTree.cs` and `Tables.cs`. A Roslyn pass bound names, constructors and indexers in the C# source to our build. It compared SDK declaration IDs with the public metadata of the four installed ETS SDK assemblies. This counts distinct symbols per file. A declaration on a different base class may also account for a difference. The pass excludes generated code, XAML bindings, indirect dependencies, runtime behavior and implicit calls. It does not run source generators. The nine generator-backed partial methods in the host have declarations only in that pass. The normal host build succeeded.

Across these 15 files, 274 distinct SDK declarations matched. Another 38 had no direct public match. There were 100 distinct references to symbols in our core, bus or platform assemblies. Counts overlap across files. The last column also covers dependencies on helpers in the host itself.

| File | SDK matches | Check or replace | Other direct dependencies | What to do |
|---|---:|---:|---:|---|
| ProjectTree.cs | 84 | 1 | 0 | Enumerate typed collections. Supply icons through the app or SDK resources. Keep session presence in the shell. |
| Tables.cs | 52 | 2 | 0 | Replace collection helpers `Of<T>` and `List`. Move row validation out of host controls. |
| MainWindow.Work.cs | 37 | 9 | 13 | Move selection and edit commands into the panel. Keep app startup, the archive and the bus in the host. |
| Work/Workbench.cs | 140 | 21 | 13 | Replace `Model.Find`, `LinksTo`, `ByAddress`, XML edits and local transaction helpers. Use typed collections and undo markers. |
| Work/Fields.cs | 116 | 12 | 5 | Replace private model lookups, raw attribute access and display helpers. Omit local file paths. |
| Work/Forms.cs | 62 | 9 | 9 | Pass the SDK project into each form. Remove schema and file assumptions. |
| Work/FormWindow.cs | 1 | 0 | 4 | Isolate validation errors and local form helpers. |
| Work/Lines.cs | 1 | 0 | 10 | Replace local exceptions and host resource paths. |
| Work/ExtendedCopy.cs | 40 | 12 | 2 | Rebuild traversal and relinking using public collections. Keep raw XML copy in the host. |
| Work/PasteOnto.cs | 14 | 13 | 4 | Replace XML ancestry, direct attribute writes and private device edit scopes. |
| Work/ParameterView.xaml.cs | 2 | 4 | 55 | Layout and scripts currently depend on `Configuration(device.Xml)` and core page objects. Check SDK parity before moving this view. |
| Work/CatalogView.xaml.cs | 0 | 0 | 8 | Replace local catalog entries with SDK catalog objects where available. |
| Work/ProductLibrary.cs | 0 | 0 | 11 | Leave local product folders, cache and master data in the host. |
| Work/Report.cs | 54 | 5 | 20 | Separate SDK project data from parameter pages and the print engine. |
| Work/ReportWindow.cs | 2 | 2 | 8 | Keep print setup in the host or offer an SDK-only report view. |
