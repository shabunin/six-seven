# ETS apps: what is missing and what to do

**What changed.** Our small WPF layer is removed; in its place is the real one from Microsoft, ported so that it needs no Windows: [wpf-port.md](wpf-port.md). The stages below were written before that. What became of them:

| Stage | State |
|---|---|
| 0. Trial run | done: `tools/TryApps` |
| 1. Old .NET Framework | done |
| 2. Small Windows Forms | done; since 2026-12-16 the usual controls with `WindowsFormsHost` are there too. Only MOOVnGroup needs full Windows Forms |
| 3. Names for WPF libraries | closed by the port, the libraries are checked by tests |
| 4. Tables, 5. Drawing, 8. Mouse and states | closed by the port |
| 7. Documents and printing | documents closed by the port, no printing |
| 6. SDK without the bus | done, what is left is in [plan.md](plan.md#what-the-sdk-still-lacks) |
| 9. WCF | done: the client from Microsoft packages, the server our own, see [wcf.md](wcf.md) |
| 10. Not only Windows | on Linux and macOS the program builds and works, direct calls of Windows are replaced, `System.Drawing` draws through Skia ([drawing.md](drawing.md)) |
| 11. Console over the port | works (`--ui console`), tried with eight apps, see [wpf-port.md](wpf-port.md#the-console-over-the-port) |

Which apps really open: [plan.md](plan.md#trying-the-apps).

**Priority:** as many working elements of WPF as possible. Matching the real WPF to the pixel is not a goal.

All the names they need are now there for 22 apps of 23. Not opening or not tried:

- **FunctionTest:** the names are there, but it needs a key for the library Xceed. We will not work around it.
- **MOOVnGroup:** Windows Forms, Remoting, a driver for a key. We do not do it.

Everything below describes the state before the port and is kept for the details on the apps.

State as of 2026-12-16, the SDK as of 2026-12-17. What the apps lack today is in [apps-gaps.md](apps-gaps.md); `tools/AppCheck` writes it. It was written again on 2026-12-25, for the 20 apps that are still at hand.

23 `.etsapp` files were checked. Third-party apps were not started: what was read are the names they take from the SDK, WPF and .NET, the names in their markup, and the calls of system libraries. "Present" here means that there is code behind the name. Only running the app will show that the code does everything right.

## How much of the SDK is done

| | Present | Total | |
|---|---|---|---|
| All members of SDK 6.3 | 2725 | 2738 | 99 % |
| The same without the bus | 2554 | 2563 | 99 % |
| Those that these 23 apps use | all but `DomainAddressScan` | | |

Of those present, 44 always give the same answer, for example "no IoT devices", and 53 only keep what they were given.

The project, topology, group addresses, buildings, parameters, products, reference lists and undo are done almost completely. The rest:

- **Bus** (`Network`, connections and downloads in `Root`): done on 2026-12-17, see [bus.md](bus.md) and [loading.md](loading.md). Four members are left.
- **`LoadControls`** (the steps of a download into a device): done on 2026-12-17.
- **`External`** (a second open project), **`Usage`**: done on 2026-12-17. **`Templates`**: the list is always empty, templates are made by ETS itself.
- **Import of products** (`InternalizeProductData`, `ImportProductData`), project password, adding certificates: done on 2026-12-17.

## What stands in the way of the apps

| Cause | How many apps | What happens when it runs |
|---|---|---|
| A name is missing (type, method, library) | 21 | An exception at the place where the name was needed, sometimes right at opening |
| The name is in .NET 10, but works differently | 21 | For example, `Encoding.GetEncoding(1252)` throws an exception until code pages are turned on |
| The name is in our WPF, but it is a stub | 24 | The app works, but not everything is on screen: no table lines, shadows, drawing, dragging |
| The bus is needed | 12 | The panel opens, work with the device does not |

**A correction to the previous report.** There, eight apps had "all the names they need", but at that time I did not count the libraries that the apps bring with them. With those, only four have the full set: HelloEtsApp, DeviceEditorApp, DeviceReaderApp, FillVisuDummyApp.

## Proven by trying

The main question was whether an app can be given what .NET 10 no longer has, without changing its files. It can. The loader gives the app our assemblies `mscorlib`, `System` and `System.Web`: they pass nearly everything on to the real .NET, and contain what is missing themselves.

On a library built for .NET Framework 4.8, of 10 old calls 2 passed with the Microsoft packages alone, and 7 together with our assemblies:

- **Work:** `CallContext`, `Directory.GetAccessControl`, `Process.Start` with a string, `BinaryFormatter`, `HttpException`, compiling C# on the fly (through Roslyn), `ReflectionPermission`.
- **Do not work:** `BeginInvoke` on delegates, `Thread.Abort`, a second `AppDomain`. `Thread.Abort` is called by MDT, Tapko and MOOVnGroup.

## Stages

The order: first what makes an app crash, then what is seen on screen. Size: S, M, L.

### 0. Trial run with a report (S)
A command that opens each app in a process of its own, takes a picture of the panel and writes the exceptions and missing names into a file. You run it, I fix things from the report.
**Done when** there is a line "opened" or a reason for all 23 files.

### 1. Old .NET Framework (M)
- Add the packages: `System.Security.Permissions`, `System.CodeDom`, `System.Management`, `System.Runtime.Caching`, `System.Runtime.Serialization.Formatters`, `System.Windows.Extensions`, `System.Data.OleDb`, `System.ServiceProcess.ServiceController`, `System.Diagnostics.PerformanceCounter`.
- Turn on code pages.
- Make the go-between assemblies from the experiment, and the names of `System.IO.Packaging` that apps look for in `WindowsBase`.

`BinaryFormatter` is not safe with data from others, so turn it on only for the apps that need it.
**Gives:** terminalApp, JungSecureKeyLoader, a base for KNXPM and the reconstructions.

### 2. Small Windows Forms (S)
Of 10 apps with Windows Forms, seven need only the dialogs for files and folders, `MessageBox` and a couple of small things. We make our own assembly `System.Windows.Forms` on top of the dialogs that we already have. ProjectDiff needs `RichTextBox` only to take the text out of RTF.
**Gives:** AutoBackup, DLC-02, MDT, Tapko, the dialogs of KNXPM.

### 3. Names for ready-made WPF libraries (M)
About 330 names of WPF are missing, nearly all of them needed by libraries: WPFToolkit.Extended (6 apps), Xceed Toolkit, Xaml.Behaviors, GongSolutions DragDrop, AvalonWizard, LiveCharts, plus 13 names of UI Automation.
This can be checked without third-party apps: these libraries are openly on NuGet, and our own test gallery is made from them.
**Gives:** ReorganizeAddresses, ProjectDataExchange, KNXPM.

**After stages 1–3, 13 apps of 23 have the names they need.**

### 4. Tables (M)
Grid lines, styles of cells and headers, the editing template, width, order and dragging of columns, adding and removing rows, row details. In one form or another 19 apps need this.

### 5. Drawing (L)
Shapes from `PathGeometry`, `DrawingBrush`, `VisualBrush`, `LayoutTransform`, pens, shadows, `OnRender`, `RenderTargetBitmap`. 16 apps need this, most of all EiDoc5, FunctionTest, KNXPM and DLC-02.
In the console, pictures will stay an approximation.

### 6. SDK without the bus (L)
**Done on 2026-12-17**, what is left is named in [plan.md](plan.md#what-the-sdk-still-lacks).

1. Small things: group limits, `ValidationResultException.Result`, project password, adding certificates.
2. A store for products and import of `.knxprod`: EiDoc5, EiImport, EiPlan5, ProjectDataExchange, reconstructions.
3. Several open projects and `OtherOpenedProjects`: ProjectDataExchange, reconstructions.
4. `LoadControls` and `ImageSegments`: reconstructions, AutoDevTest. The download format is already worked out in tiny-knx-go.

### 7. Documents and printing (L)
**Done on 2026-12-18**: printing of WPF, `System.Drawing.Printing` and `PrintDialog` from Windows Forms on all systems, see [wpf-port.md](wpf-port.md#printing). The print preview of Windows Forms is missing.
Showing `FlowDocument` and `FixedDocument`, `RichTextBox`, splitting into pages, reading and writing XPS, `PrintDialog`. Printing through PDF: Skia, which already comes with Avalonia, can write it, and from there the printing of the system does the rest.
**Gives names to:** EiDoc5, EiImport, EiPlan5, ProjectDiff, HagerReconstruction, Reconstruction. **19 of 23 in all.**

### 8. Mouse, keyboard, states (M)
Dragging (12 apps), `VisualStateManager` and animation (10), access keys, focus, parts of the templates of scroll bars and sliders.

### 9. WCF (M), done
The client part is taken from Microsoft packages. The server part (`ServiceHost`) is in CoreWCF, but it pulls in ASP.NET, so we wrote our own: [wcf.md](wcf.md).
**Gave names to:** CheckAndImprove, AutoDevTest, FunctionTest. **22 of 23 in all.**

### 10. Not only Windows (M)
- `System.Drawing`: done, see [drawing.md](drawing.md).
- `Thread.SetApartmentState`, `SystemEvents`, file names with `\`: done, see [wpf-port.md](wpf-port.md#changes-to-unpacked-apps).
- Direct calls of Windows: done, see [wpf-port.md](wpf-port.md#outside-windows).
- `WebBrowser`: done, pages are shown by our own means, see [wpf-port.md](wpf-port.md#pages-without-internet-explorer). MDT, Tapko, FunctionTest and KNXPM need it.
- The registry: done, see [wpf-port.md](wpf-port.md#the-registry-outside-windows).
- A window handle for `WindowInteropHelper`: 5 apps.

### Later
- **Bus.** Done on 2026-12-17, except downloads into devices, see [bus.md](bus.md). DeviceEditorApp and DeviceReaderApp read real devices. MDT and Tapko open; to try them, a radio line is needed.
- **MOOVnGroup: I suggest not doing it.** The interface is all Windows Forms (about 1400 names), and it needs .NET Remoting, which was taken out of .NET, and the driver of a hardware key.

## What will work only on Windows

These apps call Windows libraries themselves. On Linux the call does not crash, but most functions answer "no":

- **DLC-02:** access to USB through `hid.dll` and `setupapi.dll`.
- **CheckAndImprove:** spell checking through `Hunspellx64.dll`.
- **KNXPM, FunctionTest, DeviceEditorApp, DeviceReaderApp:** single calls of `user32.dll`. The most needed ones (style, place and size of a window, messages) work with our windows.
- **Reconstruction, HagerReconstruction, FunctionTest, MOOVnGroup:** COM objects.

## By app

"SDK" shows how many of the members that the app needs are present. "Stages" lists what concerns it; in bold are those without which names are missing.

| App | SDK | Stages | What else |
|---|---|---|---|
| HelloEtsApp | 27/27 | 4 | works |
| AutoBackup | 38/38 | **1, 2**, 4, 10 | |
| ReorganizeAddresses | 299/299 | **3**, 4, 8 | |
| FillVisuDummyApp | 342/343 | 4, 6, 8 | |
| terminalApp | 34/36 | **1**, 6 | goes to the network |
| JungSecureKeyLoader | 29/31 | **1**, 4, 6 | certificates |
| ProjectDataExchange | 410/423 | **3**, 4, 5, 6, 10 | |
| KNXPM | 28/28 | **1, 2, 3**, 4, 5, 7, 8, 10 | |
| DLC-02 | 12/18 | **2**, 5, 8 | USB, bus |
| MDT RF | 38/52 | **2**, 4, 10 | bus |
| Tapko RF | 38/51 | **2**, 4, 10 | bus |
| DeviceEditorApp | 20/37 | 4, 10 | bus |
| DeviceReaderApp | 17/31 | 4, 10 | bus |
| EiImport | 141/143 | **7**, 5, 6, 10 | |
| EiPlan5 | 153/156 | **7**, 5, 6 | |
| EiDoc5 | 139/140 | **1, 7**, 5, 6, 10 | |
| ProjectDiff | 358/360 | **1, 2, 7**, 4, 6 | |
| HagerReconstruction | 357/426 | **1, 3, 7**, 4, 6 | bus, COM |
| Reconstruction | 410/486 | **1, 3, 7**, 4, 6 | bus, COM |
| CheckAndImprove | 354/356 | **3, 9**, 4, 6, 7 | |
| AutoDevTest | 73/87 | **9**, 6 | bus |
| FunctionTest | 119/137 | **1, 2, 3, 7, 9**, 5, 8, 10 | bus |
| MOOVnGroup | 208/215 | — | not to be done |
