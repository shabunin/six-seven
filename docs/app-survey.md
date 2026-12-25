# ETS App survey, 19 December 2026

This covers 156 packages tested on Windows with SixSeven at `4f7d328`. Files count separately, including different versions of the same app. The manifest identifies 105 device configuration apps and 51 other apps. The SDK versions referenced were 4.1 (2), 5.0 (1), 5.7 (134), 6.1 (1), 6.3 (3) and 6.4 (15). The local SDK targets 6.3.

## Method

AppCheck compared assembly, type and member references with the TryApps build. It looked for possible stubs only in our implementation. The scan skipped markup. Six packages had invalid enclosing type references. AppCheck now flags incomplete results and continues with the remaining references. No third-party method bodies were examined.

TryApps opened each package in its own process with a 45-second limit, separate output and profile paths and a synthetic project. For a DCA the fixture uses the first program ID from the manifest where possible. Its parameters are synthetic. Each process visited panels and tabs without a bus connection, toolbar commands or a button tour. No process reached the timeout. The runner recorded 264 pictures.

## Results

| SDK reference scan | No reported events, UI returned | Caught events only, UI returned | Other flags, UI returned | No UI returned | Total |
|---|---:|---:|---:|---:|---:|
| No gap detected | 26 | 39 | 9 | 28 | 102 |
| Possible stub or throw, all referenced names found | 5 | 1 | 12 | 2 | 20 |
| Missing SDK type or member | 8 | 1 | 13 | 12 | 34 |
| Total | 39 | 41 | 34 | 42 | 156 |

The runner counted 69 of 105 DCAs and 45 of 51 other apps as open. Its check is that an app returns a WPF element without an immediate panel error. One known false positive is Alba Gateway DCA. WebView2 failed to create a child window and the picture shows only the host's Messages tab. A returned element can also contain an error message. The caught category records first-chance exceptions. The other flags include missing APIs, platform exceptions and log errors. These checks do not prove that the app completes its work.

The scanner found 38 distinct missing member signatures on known SDK types and seven missing types. In 19 packages the same group of references includes `Root.BackupDatabase`, `Device.IsSecurityUsed`, the setter of `Installation.CurrentLine` and `DeviceDescriptor.Has4ByteAssociationTableEntries`. An assembly can carry unused references. Of the 34 packages with missing references, 22 still returned a panel. Only one package references the throwing `ExportSemanticDataAsync` method. No SDK gap notification was logged during the run.

## Investigate next

The table gives one diagnostic lead per failed package. It groups observed symptoms. Several problems can occur in the same process.

| Packages | Observation | Next check |
|---:|---|---|
| 11 | Nine DALI gateway DCAs reported missing or invalid parameter data. Two BAOS importers could not find a parameter type. | Use synthetic projects populated from the matching product catalogs. |
| 10 | Null reference after package loading | Compare the expected device and context with the fixture before changing the SDK. |
| 6 | Missing libraries or types | Four load failures mention `System.Web.Extensions`. Two ABB AC/S versions report Autofac or composition errors. The newer one also requested `UiParameterPluginBase`. |
| 6 | No package title and incomplete metadata, with duplicate keys or null references | Improve the host's package error messages. Preserve unsupported packages unchanged. |
| 5 | Access denied to configuration or update folders | Check write locations in a disposable test environment. Two reported an outer invocation exception. |
| 3 | Invalid index or range | Check collection sizes against the required product data. |
| 1 | Missing scene key | Check the device's scene parameters. |

## Test with product catalogs

The first follow-up used 2,028 local `.knxprod` files. The original check required identical ID strings and found four of the 105 DCAs. All six cases below opened a panel. The next run corrected the matching rule and expanded the catalog.

| App | Products | Cases | Observation |
|---|---|---:|---|
| BAOS CSV Importer and its ETS5 version | KNX IP BAOS 777 and 774.1 secure | 4 | Both versions opened on both devices. Each run logged two caught formatting exceptions. |
| Ekinex KNX/DALI-2 Smart Gateway | EK-BI1-TP-D1 | 1 | The device panel and tabs appeared. The app caught log access errors and a null reference during channel selection. |
| KNX Modbus TCP Gateway ConfigTool | Gateway 716 | 1 | The JSON configuration panel appeared. No exceptions were recorded. |

### Expand coverage

The ETS SDK help on the DCA manifest says that the fingerprint may change. The host and the test runner now match the manufacturer, application number and version. If the manifest specifies an OEM, the catalog must also match that OEM. A literal ID match takes precedence. The program and product IDs in the source files stay intact. The runner also verifies the actual program after importing the device.

On the original files this found 28 DCAs. Another 110 validated products brought the scan to 2,138 catalogs, 90 of 105 DCAs and 173 app and program pairs. The other 15 DCAs listed 27 program IDs. The 51 ordinary apps were skipped in product mode. The runs used the KNX online catalog, with additional catalog IDs found via [KNX Database](https://knxdatabase.com/), the [Zennio application repository](https://www.zennio.com/application-program-repository/) and the [IPAS DALIControl e64 download](https://www.ipas-products.com/en/products/produkt/knx-dalicontrol/dalicontrol-e64/4101-145-01).

The runner checks that the app tab is selected, the panel belongs to the window and it has visible bounds. In product mode, it waits up to five more steps for text to appear. If the panel still has no text, the runner counts it as unverified. Check the pictures for apps that only draw graphics. This check caught a WebView2 failure in Alba and four Griesser JAX cases that stayed on the splash screen.

### Baseline with matching products

Of the 90 matched DCAs, 66 opened a panel for at least one program and 64 opened a panel for every program tested. The table counts the last baseline run of each pair. The runner visited panels and tabs without a bus. It did not test imports, downloads or physical devices.

| Result | App and program pairs |
|---|---:|
| Opened with no events recorded | 24 |
| Opened with caught exceptions only | 91 |
| Opened with other warnings or errors | 17 |
| Failed to open or could not verify the panel | 31 |
| Timed out | 10 |
| Total | 173 |

Both Feller panel apps and the Modbus 716 and 886.1 tools opened with no recorded exceptions. Failures included missing scene parameters in Zennio DALI Tool, configuration errors in ABB AC/S and null references in several MDT and eelectron cases. Some apps could not write to their settings or log folders. A failure in a restricted test environment does not establish an SDK defect.

All ten timeouts were in ABB and Busch-Jaeger cases. Three ABB panels opened on the first attempt but timed out on a repeat run. Two other ABB cases timed out even with a 210 second limit in isolation. Keep screenshots and traces when repeating these tests.

### Startup and parameter fixes

Managed thread stacks from ABB FTS and Busch-Jaeger IP Touch showed that the main thread was waiting in the icon font installer. Windows could open its own modal installer outside the in-memory window. A longer timeout did not help. When a packaged app uses the embedded Windows shell folder interface to copy a font to the Fonts folder, the host now makes it available to its own font engine for the life of the process. The host leaves other copy requests to the shell. The log records private font loads.

SmartTouch requested the same device objects on several threads. The SDK now builds collections and device references under one lock per model. The lock protects the read caches. It does not allow simultaneous edits of the project.

The module definition supplies the names, types and allocation sizes of arguments. The SDK returns numbers as 64-bit integers and keeps text as text. Each module instance exposes its own inactive and active parameter references. The device's active parameter collection contains the global references. This lets a DCA read a hidden setting without displaying it in the parameter page. A parameter also counts as active when nobody sees it but the program has given it a value with the conditions as they are. The Modbus device manager of Intesis looks for such parameters when it exports a template.

The SDK maps raw parameters to byte arrays. The project stores base64. The configuration checks the decoded length against the product limit before writing. The device image preserves all four bytes of the length. The tests cover bad input, undo, redo and a 65,536-byte payload.

If the compatibility writer cannot serialize a library, the host keeps the original library and logs a warning. A package can then reach its own startup code. Errors reported at this stage can differ from an earlier failure during unpacking.

### Results after the fixes

The rerun used the same 173 app and program pairs, catalog entries and defaults as the baseline. Four workers ran with a limit of 125 seconds per case. The runner saw 154 panels, up from 132. All 132 that opened before opened again. Of 90 matched DCAs, 79 opened with every program tested. A panel can show a setup prompt or report errors. These checks cover startup and tab rendering without a bus.

| Result | Baseline | Rerun |
|---|---:|---:|
| Opened with no events recorded | 24 | 45 |
| Opened with caught exceptions only | 91 | 82 |
| Opened with other warnings or errors | 17 | 27 |
| Failed to open or could not verify the panel | 31 | 19 |
| Timed out | 10 | 0 |

All 15 ABB and Busch-Jaeger display cases opened. Ten logged a private font load. The display apps still reported missing libraries or XAML errors. Four separate ABB AC/S cases failed while loading configuration.

The host now waits for layout to finish before it starts a DCA automatically. This lets Touch show its orientation dialog. After this last change, we repeated all 41 cases that had failed or timed out in the baseline and five more display cases. All 46 kept the same result category as in the full rerun.

Both eelectron Sensor Calibration cases showed a setup prompt at the catalog defaults. In two separate runs we selected DCA calibration through the device configuration. Both showed the calibration tabs and asked for group object links. Those extra runs are outside the table.

### Settings, translation and group address fixtures

The host leaves the first configuration empty when an app starts. After initialization a DCA can supply its own first configuration document if none was saved. The panel can then read its language from the initialization context. An instance made only for a project event no longer writes uninitialized defaults over saved settings.

Legacy .NET settings classes that create their default instance with `SettingsBase.Synchronized` can read defaults from the library's `.dll.config`. User values go into a private folder for each app, separate from the host configuration. The runner gives each product case its own profile. The host also maps the old literal `C:\User\AppData` path to writable storage. These redirects cover calls made through the compatibility layer. They do not provide a sandbox.

The host now supplies fallback WPF styles, the legacy device and logger context for parameter windows, and libraries needed by the ABB AC/S configuration panels. A local IANA time zone can be presented to legacy code by its Windows ID. On systems without the Windows font installer, the host registers packaged fonts in the process before startup. Windows ZIP attributes no longer decide read permissions on extracted Linux files.

If a rich text control passes an unresolved translation key to the XAML reader, the host shows it as plain text and logs a warning. Malformed markup still fails. A visible host message that an app has no panel is excluded from successful starts. A panel with no text gets up to 15 seconds to finish loading, within the per-process timeout.

### Windows and Linux startup checks

The comparison uses the same 173 app and program pairs from 90 DCA packages. The Linux run used copies of the 90 matched packages and 165 product files. We compared the file hashes, then checked the program, catalog item, product and medium for each pair. The runner used fresh projects and no bus. Each host ran the set twice, once at catalog defaults and once with automatic group addresses. Each run has its own profiles.

The target for 95% is 165 visible panels out of 173. An open panel can still ask for setup or a licence. The test stops short of accepting terms, connecting to external services or sending data to hardware.

| Host and fixture | No events | Caught only | Other flags | Blocked | Total open | Packages open |
|---|---:|---:|---:|---:|---:|---:|
| Previous Windows | 45 | 82 | 27 | 19 | 154 (89.0%) | 79/90 |
| Windows defaults | 51 | 84 | 31 | 7 | 166 (96.0%) | 87/90 |
| Windows with groups | 53 | 83 | 30 | 7 | 166 (96.0%) | 87/90 |
| Linux defaults | 51 | 79 | 30 | 13 | 160 (92.5%) | 84/90 |
| Linux with groups | 51 | 79 | 30 | 13 | 160 (92.5%) | 84/90 |

No case timed out. All 154 earlier Windows successes opened again. The sets of open panels were identical with and without links on each platform. Each linked run created 23,388 addresses across 143 fixtures. The counts agreed for every device. The other 30 fixtures had no eligible objects at their defaults.

After the Windows runs started, the host gained a check for missing controls and a fix to protect settings when disposing of an event instance. The final Windows build repeated 29 cases, including all 19 previous failures. Each kept the same result category. The Linux totals use the updated build. A host placeholder for a missing control does not count as an app panel.

Four ABB AC/S cases reached the licence screen. Each logged a user configuration error on its first start. In a separate Windows test, all four started without that error using only the settings files that they had saved. The licence screen remained. Counting those screens as blocked would give 162 of 173 on Windows and 156 on Linux. The other gains on Windows were four DALI gateway cases, three IR transmitter cases and one MDT Operation Unit Smart case.

Griesser JAX stayed at its splash screen in four cases. The translation fallback prevented a XAML error but did not make the panel usable. The four Linux cases also failed with a simulated bus. Alba Gateway could not create the WebView2 child window. Two eelectron Modbus cases reported a null reference in `GetDcaUi` on Windows and failed during module startup on Linux.

Six more cases failed on Linux. One DALI gateway could not read font data through GDI. Three MDT GTS cases failed during module startup after OpenSSL errors. Two eelectron Sensor Calibration cases requested Windows library functions that were unavailable. The test leaves the apps' integrity checks in place.

Separate tests enabled DCA calibration on both eelectron sensors in Windows. Each received nine group addresses. The panels showed the links without the earlier missing-link prompt. Enabling Salto integration on a separate device showed the setup panel with 12 addresses on each host. These checks used different parameters and are outside the 173 cases.

### Device storage, module XML and drawing on Linux

The absence of device binary data differs from an empty file. A new entry has no data until something writes to it. An explicit write of zero bytes produces an empty array after reopening. Previously Griesser JAX tried to read XML from a stream that the host had created for an uninitialized entry. The failure occurred on a background task and left the splash screen in place. The compatibility layer now also lets controls check for a ClickOnce activation identity. This host loads apps directly and has no such identity.

The SDK returns an independent XML document for the dynamic part of an application or module. Its elements have local names, so apps can select parameter blocks without the catalog namespace. Editing a returned document leaves the catalog unchanged. This fixed the two eelectron Modbus startups on Windows.

On Linux, direct GDI calls now use the same device contexts and selected fonts as System.Drawing. The host can return a font file or a named table, including an offset and a limited buffer. This allowed the DALI gateway to open. Its log still reports missing resources and unsupported drawing operations. The loader can also resolve implemented Windows exports by name. It does not provide the Windows CLR just-in-time compiler requested by the eelectron apps. MDT GTS still fails during module initialization. The apps' checks remain in place.

### Save and reopen a device

Run this separately from startup. It checks the host editor without loading third-party panels. The command creates temporary projects with one device each. It deletes each project after a successful check unless you pass `--keep-files`. If a check fails after saving, the console shows the path to the saved project. The results are in `configuration.json` and `report.md` in the output folder.

```powershell
artifacts/bin/TryApps/debug/TryApps.exe --products=input/products --check-config --link-groups --jobs=2 --out=artifacts/check-config input/bunch-of-apps
```

The runner applies any requested `--set` values before looking for a change. It tries alternatives for an active, writable choice, number, time or text parameter. The normal editor validates each change. The runner links group objects in the selected mode if requested. It writes a separate test payload to the device, saves the project and disposes of it. A new model must return the same device, program, stored values, edited value, binary payload, group links and sending flags.

**Data only** means the test found no suitable parameter change. This counts separately from a verified edit. A test DCA in the host suite also edits a device through a button on its panel. The test reopens the project, selects the same device and checks the panel, active objects and saved bytes. Another test changes the reopened configuration and saves it a second time.

On Windows and Linux, 170 of 173 fixtures retained a changed parameter. One Jung panel and two WAGO cases had data checks only. All 173 retained the test payload. The two hosts agreed on the parameter, original and restored values and the number of addresses for every case. The runner verified 23,156 addresses in 148 fixtures on each host. These counts differ from the earlier group tests because the runner changes a parameter before linking.

### Panel startup after the storage, XML and font fixes

We repeated the same 173 matches with fresh profiles and no bus. The same 90 of 105 DCA packages had catalog matches. A package counts as open if at least one of its matched panels opened.

| Host at catalog defaults | Before | Now | Packages open | No events | Caught only | Other flags | Blocked |
|---|---:|---:|---:|---:|---:|---:|---:|
| Windows | 166 | 172 (99.4%) | 89/90 | 54 | 84 | 34 | 1 |
| Linux | 160 | 165 (95.4%) | 86/90 | 51 | 79 | 35 | 8 |

All previous successes opened again. The four Griesser JAX panels showed motor settings on both hosts. Windows also gained two eelectron Modbus cases. Linux gained one B.E.G. DALI gateway case. No case timed out. Alba Gateway still needs a WebView2 child window on both systems. On Linux three MDT GTS cases and four eelectron cases (two Modbus and two Sensor Calibration) failed before the panel opened.

With automatic group addresses at catalog defaults, the same panels opened on each host as in its unlinked run. Both hosts created 23,388 addresses across 143 fixtures. The counts agreed for each device. The Windows linked run used two batches from separate catalog folders. Their 110 and 63 cases covered all 173 matches without overlap.

This measures startup. The four ABB AC/S licence pages still count as open. We did not accept terms. Excluding those pages from the successes leaves 168 of 173 on Windows (97.1%) and 161 of 173 on Linux (93.1%). An open panel can still have missing resources or errors. The save tests above exercise the host and a test DCA. They do not prove that each vendor's editor saves its own settings.

### Vendor panel benchmark

Use `--benchmark` with `--products` and a new output directory. It only uses disposable devices. It cannot run with a real project, a bus, a button tour or the separate host edit check.

```powershell
artifacts/bin/TryApps/debug/TryApps.exe --products=input/products --benchmark --link-groups --jobs=4 --seconds=420 --out=artifacts/panels input/bunch-of-apps
```

The runner writes a JSON result in each case folder and a combined `benchmark.json` and `report.md`. The process returns a nonzero exit code if any case lacks proof of all five stages. Unknown actions are common. Only use trusted packages in a disposable environment. A test profile is not a security boundary.

| Stage | Required evidence |
|---|---|
| Open | The host attached the vendor's own panel to the selected tab. |
| Render | The panel is visible, has text or a captured browser frame, and the screenshot contains detail inside the panel. Setup and licence pages can pass. |
| Edit | The runner changed a supported field and verified its new value in the control. After closing the panel, the device must also show a change in stored parameters, binary data or a tracked device attribute. |
| Save | The edited project was written to a nonempty file. |
| Reopen | Both the original process and a separate reader must reopen the project, verify the archive, select the device and show the edited value in a new vendor panel. |

The five totals are cumulative. The detailed table also reports independent checks. For example, a device can survive saving and reopening even when its DCA fails to start. An exception in a different control does not erase the evidence for the tested field. Check the diagnostics before judging the whole panel.

The writer first closes the panel, saves `device.knxproj`, closes the project and reopens it in the same process. A DCA now keeps its assembly context for the life of that package and profile. Each new panel gets a new app instance. Reusing the assemblies keeps the WPF types consistent when a control or template is cached.

After the writer exits, the parent starts another process in the case's `fresh` directory. It supplies a copy of the saved project, the package and fixture identity, the page and the field location. It never supplies the expected value. The reader gets its own unpacked app, host settings, redirected folders and browser profile. These redirects cannot isolate every native call. The reader compares the project by taking a second snapshot before starting the panel. The parent compares fingerprints and values. The timeout applies to each process separately.

The case JSON records the writer and reader process IDs, the two readings, changed settings and errors. The reader also writes its own JSON and screenshots under `fresh`. Inspect `SameProcess` for the first check and `Complete` for both. The host tests include a panel that stores text only in a static field while writing an unrelated change to the project. Its first check passes and the reader rejects it.

The test looks for a limited set of offline fields. It can select a settings tab. It exercises general panel settings on ABB and Busch-Jaeger devices, the Apply button on B.E.G. detectors and sensors, and fields such as motor aliases. For BAOS it starts with one configured parameter, edits the number in the grid, transfers the preview to the project, then reads the project back into a new preview. Some versions group rows under a collapsed header. The runner expands it before checking the number. It does not import an external CSV. Results distinguish an unsupported edit, a rejected change and a change that only affected the UI. Combo box values in the report are zero-based selection indices.

Before writing the project, the runner takes a snapshot of the entry names and contents, device identity, stored values, binary data and group connectors including their sending flags. It compares all archive entries after the file is opened again. The two project XML files allow attribute order and the expected LastModified change. Other entries, including manufacturer data, must match byte for byte. The benchmark also checks for catalog changes since the device was created. The independent `--check-config` run uses the same archive comparison after its own edit. Neither test sends data to hardware.

The runner also performs these offline actions when the corresponding controls are available.

- Edit a DALI channel name or ECG description in a grid. Some panels commit when focus leaves the cell. The runner checks the displayed value after leaving the row.
- Wait for a DALI gateway to finish loading its catalog. Use the configured group's context menu to rename it. No device search, assignment or bus operation is required.
- Add a motor to the ETS motor list and edit its alias. On Griesser JAX, change the slat turning time and confirm the instance selection if requested.
- Add a named By-me communication object through the app's dialog. On touch panels with an overwrite option, track the corresponding device completion status only for that checkbox.
- Import a synthetic 320 by 240 screensaver and check the same sixteen pixel samples in the rendered previews after both reloads. The reader does not get the input bitmap.

### Two edits and a restore

Add `--cycles` to the benchmark to check two edits to the same field and a restore. Use an empty output folder.

```powershell
artifacts/bin/TryApps/debug/TryApps.exe --products=input/products --benchmark --cycles --link-groups --jobs=4 --seconds=480 --out=artifacts/cycles input/bunch-of-apps
```

1. The writer changes the field to A and saves `device.knxproj`. It reopens A in a new panel and exits.
2. The second process reads A in a clean profile. It edits the same field to B and saves `fresh/revision.knxproj`. B must differ from A. For a switch, B can be the starting value.
3. The third process reads B, closes the panel and project, and copies the first archive back over its working file. It opens a new project and panel and reads A again. The restore point is the first saved edit.

Only successful edits advance to the next edit. The parent compares the readings against the expected values and compares the archive fingerprints. It gives the child processes the field and page to find. They must read the values themselves. Each process has its own profile. The third process checks both B and the restore in that profile so a cached B fails the test.

`Check.Complete` records the first verified edit. `Check.CycleComplete` also requires the second edit, three distinct process IDs and the restored value. See `Check.Cycle` for the expected second value, the two readings and errors. The unmerged reader results are in `fresh` and `restore`. With `--cycles`, the command returns a failure code if any case lacks the full proof. The test app can lose just the first or just the second edit while saving an unrelated property. The regression tests check that neither counts as a full pass. They also reject a stale panel that still shows B after the third process has restored A byte for byte.

The BAOS fixture sets a valid first parameter byte and a description before opening the panel. The test transfers the project into the preview, changes the number, and transfers the preview back. For DALIBOX and Zennio the fixture enables the first ECG in the product configuration. For Modbus the test exports the app's settings, changes the heartbeat, loads the file through the app and imports it into the project. Each reload reads a new export. The file picker only handles the generated file.

WAGO saves the changed module index or telegram delay to the device's binary data when the panel exports its configuration. The test runs Export after each edit. It does not import the resulting XML. The other processes receive only the project and must read the value from a new panel.

A parameter with `BaseValue` gets its number from an argument of its module. This lets the By-me panel find an existing object by number after reopening. The repeat test opens that object and edits its name again. How the number is made is told in [loading.md](loading.md#the-numbers-of-modules).

### Browser panels on Windows

For device panels using WebView2 1.0.2903.40, a small adapter implements the control and environment methods used by Alba Gateway. Windows must have the Edge WebView2 runtime. It runs the official controller on the UI thread following the [WebView2 threading model](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/threading-model). The desktop uses a native child window. In the test host, a separate native window gives the controller a handle and the test captures the rendered browser frame. The adapter does not implement the complete WebView2 WPF API.

Alba shows the manufacturer's device download prerequisite on Windows. The test stops there. The additional CoAP API signatures let the panel check its prerequisites, but calls requiring CoAP transport are unsupported. No connected gateway was tested.

### Browser preview on Linux

The hidden test host can render the mapped local site with WebKitGTK. It uses `xvfb-run`, Xvfb, Python 3, PyGObject, Cairo, GTK 3 and WebKit2 4.1. The helper loads the mapped directory in a temporary browser context and exchanges JSON messages and captured frames with the host. Run trusted packages in a disposable environment. The Linux benchmark also isolates the network with bubblewrap.

This preview covers the browser calls observed in the Alba panel. It does not provide a desktop WebView2 control or a connected device. The host checks a real browser frame. A prerequisite page can pass the render test only.

### First vendor panel results

Both hosts ran the same 173 cases from 90 packages with automatic group addresses. Each host linked 23,388 addresses. The first run verified 15 edits from start to finish on each host. We then added support for the BAOS parameter grid and repeated its 12 cases on each host. The last two rows replace those cases with their repeats. Each row still covers 173 distinct app and product pairs.

| Run | Open | Render | Edit | Save edit | Reopen with edit |
|---|---:|---:|---:|---:|---:|
| Windows, first run | 173 | 173 | 22 | 22 | 15 |
| Linux, first run | 166 | 165 | 22 | 22 | 15 |
| Windows, with BAOS repeats | 173 | 173 | 34 | 34 | 27 |
| Linux, with BAOS repeats | 166 | 165 | 34 | 34 | 27 |

On Linux the Alba panel attached without visible browser content. Three MDT GTS cases and four eelectron cases did not open. The render totals include four ABB licence pages on both hosts and the Alba prerequisite on Windows. The Windows test used the browser capture in the test host. It did not check interaction in a visible desktop window.

On each host, the runner changed a visible control in 44 cases. In ten of those it saw no change to the tracked device data. In 34 it found a stored change and saved it. Of those, 27 showed the edited value on a new panel. The seven others were ABB and Busch-Jaeger panels that failed to render again. Four Griesser JAX panels also failed on the second load. Their input changes had no matching change in stored settings. On the first load the runner found no supported edit in 125 rendered cases on Windows and 117 on Linux.

The same six packages account for all 27 verified cases on both hosts. Eighteen of the 27 still logged errors. Twelve BAOS cases logged a format error with an empty value and six touch panels logged XAML errors. Verification covers only the tested field. It does not certify the whole editor.

All 173 project comparisons passed on each host, including the cases where no editor opened. The separate host check again retained 170 parameter changes and all 173 test payloads. These fixtures used no live hardware.

### Fresh process results

We ran the same 173 app and product pairs on Windows and Linux with automatic group addresses. Each case used a separate writer and reader. All 255 input files matched across hosts. The first pass verified 91 workflows on each host. Follow-up tests covered 15 DALI gateways that needed time to load, four Griesser motors and one Zennio screensaver. One Windows worker also needed a retry after a file lock during a build.

We then ran all 173 cases again in empty output folders on both machines. The table shows only these final runs. Each stage requires a pass at every preceding stage.

| Host | Open | Render | Edit | Save edit | Reopen in writer | Reopen in reader |
|---|---:|---:|---:|---:|---:|---:|
| Windows | 173 | 173 | 111 | 111 | 111 | 111 |
| Linux | 166 | 165 | 111 | 111 | 111 | 111 |

Both hosts verified the same 111 fields across 51 packages. All 27 earlier successes passed the new test. Seven ABB and Busch-Jaeger panels and four Griesser panels that failed on their second launch now showed the saved value in both processes. Each host retained 23,388 group addresses. All 173 project copies matched their originals, with 3,504 archive entries checked per host.

Of the ten controls that previously appeared to change only on screen, five overwrite checkboxes changed the device completion status. Removing that change from a disposable DIVUS project restored the old checkbox value. The other five controls reverted on reload. These were two WAGO module indices, a WAGO telegram delay selection and two DALI2 cyclic status checkboxes.

The runner found no supported edit on 57 rendered panels on Windows and 49 on Linux. These include four ABB licence screens. Linux still could not open three MDT GTS and four eelectron panels. The Alba browser content did not render on Linux.

Of the 111 verified workflows, 89 had no error events on either host. Twelve BAOS cases logged format errors, eight ABB and Busch-Jaeger cases logged XAML errors and two DALI2 cases logged scheduler errors. A pass covers the field tested on a disposable device. It gives no result for other fields, downloads to hardware or operation in official ETS.

### Three-process results

We tested 173 app and product pairs from 90 packages and 165 catalogs. We used disposable projects, no bus and no physical devices. A complete workflow means the panel displayed A in the first two processes, displayed B in the third and displayed A again after restoring the first archive. The test checks the project data as well as the displayed field.

The first run gave 114 complete workflows on Windows, 115 on Linux and 108 on macOS. We repeated affected cases after the following changes.

- The BAOS preview can still be busy with its button enabled. The test waits for queued dispatcher work before closing the panel. A new export must still show the right number.
- Some ABB and Busch-Jaeger templates depend on the copy of System.Windows.Interactivity in the app package. Loading that dependency in the app's own context fixed the XAML errors in the affected touch panels.
- Giving project selection its own UI step lets Warema bind to the restored motor list. Project data alone had matched even when the list was blank.
- The By-me test now reads the correct module number. Modbus, DALIBOX, Zennio and WAGO each use a field that the new panel can read back.
- On macOS, three panels could not load files with older names in the ZIP directory. The host now tries strict UTF-8 first and supports legacy ZIP names on failure. Those three panels now open, but the test has no offline edit for them.

Windows and Linux each ran all 173 cases in a fresh folder after all fixes. The table shows those two final runs. On macOS we used the full 173-case run and four batches of 49, 3, 28 and 3 repeats. For repeated pairs it uses the last attempt, including failures.

| Host | Open | Render | First edit read back | Second edit read back | Restore | Restore without error events |
|---|---:|---:|---:|---:|---:|---:|
| Windows | 173 | 173 | 125 | 125 | 125 | 122 |
| Linux | 166 | 166 | 125 | 125 | 125 | 122 |
| macOS | 169 | 168 | 125 | 125 | 125 | 122 |

The same 125 pairs passed on all three hosts. They cover 57 packages and include all 111 pairs from the previous two-process test. The 14 new passes were five DALIBOX cases, three Zennio DALI cases, three Modbus cases and three WAGO cases. Each host linked 23,388 group addresses. The first archive matched in all 173 fresh readers, even for panels with no supported edit. On Windows and Linux we also checked the 173 first archives and 125 second archives for ZIP errors and compared the restored copies byte for byte with the first archives. Matching project data alone never counts as a verified panel edit.

Two DALI2 panels still tried to set a scheduler field to zero. The catalog does not list zero as a valid value. A Modbus panel logged errors while displaying messages. The test keeps these events in the report. The last column excludes cases with error events. It still allows caught exceptions and reports of missing SDK calls.

Of the 48 incomplete cases on Windows, 35 had no supported offline field, seven rejected the edit and six changed only the UI. The unsupported group includes four ABB licence screens. In seven DALI gateways a successful import message did not lead to a saved ECG name. The six UI changes were four group descriptions and two cyclic status options.

On Linux three MDT GTS cases failed to start with an invalid digest error and four eelectron cases failed during module loading. On macOS the same four eelectron cases failed and the Alba browser content did not render. These tests do not establish device commissioning or official ETS compatibility.

### Public Shell SDK run on Windows and Linux

We repeated all 173 cases with automatic links and three fresh processes. Each run created 23,390 group addresses. On both machines all 173 first saves matched their independent readers. We checked the ZIP entries, process IDs, fingerprints, revised archives and the restored copies of the original saves. The same 126 cases from 58 packages passed on both systems.

| System | Native GUI | Additional GUI in Wine | Verified three-process edits | Verified without error events in the full run |
| --- | ---: | ---: | ---: | ---: |
| Windows | 173 | — | 126 | 123 |
| Linux | 166 | 7 | 126 | 123 |

- The UGW fixture enables the first communication object. The panel saves its label in `ComObjectInstanceRef.Text`. The test now compares this field across processes. The panel displayed the first edit, the second edit and the restored label.
- Seven Linux cases needed Windows .NET under Wine. Three MDT GTS cases had startup issues on native Linux. Two eelectron Modbus cases and two eelectron calibration cases expected Windows runtime components. Each retry rendered a panel. None passed the edit cycle. MDT GTS also showed a color conversion message. The native counts above exclude the retry.
- The full runs logged errors in three verified cases. The host now dispatches background status notifications to the UI thread. The Modbus importer also leaves its export button enabled during writes. After the full runs we changed the test to wait for the import completion message in that app version. A separate three-process retest on each system passed without error events. Combining these retests with the unchanged cases gives 124 verified pairs without error events. Caught exceptions remain possible.
- Both DALI2 V03 cases saved and restored the chosen field. The panel also requested zero for scheduler outputs whose catalog restrictions do not offer zero, and reported a failed device connection. These remain errors in the test. The fixtures had no physical bus.
- Of the remaining 47 Windows pairs, 34 had no supported offline edit, seven rejected the edit and six did not persist a UI change. Seven of the 34 had no native Linux panel. A host-side edit or a matching archive alone cannot pass the workflow.

### Retry Linux panels with Wine

This check runs Windows .NET and the Windows build of TryApps under Wine on a Linux test machine. Only use trusted packages. It creates a new Wine prefix in a disposable bubblewrap namespace with no external network. The helper is for the benchmark. The interactive launcher does not redirect apps to Wine.

Use a native `--benchmark --cycles --link-groups` report from the same source revision, with product paths under `/run/input` inside the test environment. Keep the corresponding input directory on the Linux host. The helper expects apps in `bunch-of-apps` below that directory unless you set `--apps`. It checks app name, program, catalog item and product file name across runs. Verify input hashes separately when copying between machines.

On the test machine we used Wine 11, `xvfb-run`, bubblewrap, Python 3 and a merged `/usr` layout. Wine fonts were under `/usr/share/wine/fonts`. Supply a Windows x64 .NET 10 runtime directory with `dotnet.exe`, `host` and `shared`, plus the complete output of a Windows build of `tools/TryApps`. Keep both outside version control.

```sh
python3 tools/TryApps/wine_panels.py \
  --native artifacts/native/benchmark.json --inputs input \
  --runtime artifacts/windows-dotnet --runner artifacts/windows-tryapps \
  --out artifacts/wine-retry
```

The output directory must be new. `coverage.json` keeps native and Wine render results separate. A null Wine value means the native panel rendered and needed no retry. Inspect `wine.log`, the retry report, dialogs and screenshots as well. A GUI pass requires visible panel content and can include a message about a missing prerequisite. It does not imply a usable editor or a saved configuration.

### Run the tests

TryApps keeps the reports and screenshots for each case. Once all its processes finish successfully, it removes the unpacked apps, temporary profiles, test projects and exchange files. A normal run must finish the panel visit without an unhandled error. A benchmark must also verify the edit in a fresh process. With `--cycles`, the second edit and restore must both pass.

Failures, timeouts and incomplete checks keep their working files for debugging. Benchmarks keep them in the case folder, including `fresh` and `restore` when used. Other app runs print the path of the private `work-*` folder they keep. A failed `--check-config` keeps any project it wrote. Add `--keep-files` to keep successful cases too, for example to compare the saved archives by hand.

Build `tools/TryApps` and substitute your own catalog folder below. The first command reads manifests and catalogs only. The second runs trusted apps. Use a fresh output folder to avoid reusing saved app settings.

```powershell
artifacts/bin/TryApps/debug/TryApps.exe --products=input/products --list-matches --out=artifacts/plan input/bunch-of-apps
artifacts/bin/TryApps/debug/TryApps.exe --products=input/products --out=artifacts/matched input/bunch-of-apps
```

Repeat `--products` for more folders or individual files. Folders are searched recursively. Do not combine this option with `--project`. The plan in `matches.json` includes the requested IDs and chosen items. `missing-products.md` lists the declared IDs for apps with no match. A match needs a program file, master data and a catalog item linked to a product and the matching application program through the hardware data. If several items match the same program, the runner takes the first by file path and item ID.

For each app and matched program the runner creates a new project in a child process. It uses the catalog's master data, sets the line medium, imports one device through the host and checks its program before opening the DCA. Unmatched apps are skipped. The default has no bus. The optional `--bus` uses the in-process simulation.

Some DCAs need a specific mode. For a separate run of one product, add `--set=P-1_R-1=2` with that product's parameter reference and catalog value. Repeat the option for different references in the order that enables them. For example, a mode change can make the next parameter editable. The runner uses the normal configuration checks and records the requested values in the plan and results. An unknown, inactive or read-only reference fails the case. Each new device starts from the original catalog. Keep these runs separate from results with defaults.

Use `--link-groups` with `--products` for a second run with group addresses. The runner applies parameter changes first. It then takes the active objects with communication enabled in object number and ID order. Objects that already have links are left alone. New addresses start at `0/0/1` and skip used addresses. The workbench creates links and selects a datapoint type where one is available. Objects that transmit and also accept writes or updates get a second address for feedback. The first is the sending address. The result records the address count before startup. The addresses are synthetic and are never added to an existing project.

```powershell
artifacts/bin/TryApps/debug/TryApps.exe --products=input/products --link-groups --jobs=4 --seconds=125 --out=artifacts/linked input/bunch-of-apps
```

On Linux, use the same arguments with `artifacts/bin/TryApps/debug/TryApps`. When comparing two machines, check the package and product file hashes and compare the program, catalog item and medium for each case. The parent folders can differ.

The default is one case at a time. Use `--jobs=2` through `--jobs=8` to test different packages in parallel. Cases of the same package run in sequence. Some apps write to shared settings or log folders. Use a disposable environment for third-party code and retry timeouts in isolation.

For a comparison, use the same catalog folders, packages and paths. Compare the two `matches.json` files before counting gains. A match needs the same app, program, product file and catalog item. A case number alone can change when an app or product is added. Keep follow-up runs in a separate folder so they do not overwrite the full run.

See `report.md` for the summary, exceptions and pictures. Each `case-NNNN` folder has its own JSON result, screenshots and app files. Product runs return a failure code if the scan reports errors, there are no cases, a panel fails to open or a process exits abnormally. Caught exceptions appear in the report even when a panel opens.

## Missing names, 25 December 2026

The 90 apps for devices of which we have a product were scanned again, together with the libraries that they bring along. 237 names were missing. Now no name of the SDK and none of Windows Forms is missing.

- 84 apps have everything that they name.
- Four can be read only in part, because they are protected. We leave their protection alone.
- Two name libraries that are not in the package and that are not ours: `Griesser.CA.*` and `Microsoft.ApplicationInsights`.

Some of these names have nothing behind them, because we do not know what they should do. They throw an exception that tells their name. No app has called one of them in our runs.

| Where | Names |
|---|---|
| `Device` | `IsSecurityUsed`, `LoadedDeviceAuthenticationCode`, `LoadedDeviceManagementPassword`, `RoleAddress`, `RoleRefId` |
| `Root` | `BackupDatabase` |
| `Installation` | `CurrentLine` can be read, but not set |
| `UndoManager` | `Enabled` is always on and cannot be turned off |
| `Baggage` | `GroupAddress16BitEnabled` |
| `DeviceDescriptor` | `Has4ByteAssociationTableEntries` |
| `DownloadPluginBase` | `CreateStandardImage` |

What the names of Windows Forms can do and what not is told in [wpf-port.md](wpf-port.md#windows-forms-inside-wpf).

## Repeat the checks

Build TryApps and AppCheck first. These examples use the default Windows debug build.

```powershell
dotnet build tools/TryApps
dotnet build tools/AppCheck
artifacts/bin/AppCheck/debug/AppCheck.exe --references-only --host=artifacts/bin/TryApps/debug --json=artifacts/uses.json --markdown=artifacts/gaps.md --list input/bunch-of-apps
```

AppCheck returns 1 for reported gaps. TryApps executes third-party programs. Use trusted inputs in a disposable environment. A child process alone does not restrict permissions. For a single package, use the following command and substitute its filename.

```powershell
artifacts/bin/TryApps/debug/TryApps.exe --seconds=45 --out=artifacts/try-one input/bunch-of-apps/example.etsapp
```

Keep downloaded apps, reports, screenshots, settings and projects outside version control.
