# What the apps lack

Written by `tools/AppCheck --markdown`. Only names are compared: a name that is not listed has code behind it, which does not say that the code does all that it should.

Behind each name: `-` it is not there, `!` it throws, `0` the method does nothing, `~` the property is kept and nobody looks at it, `?` nobody raises the event.

## By app

What the app itself uses, and after the + what the libraries need that it brings along.

| App | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 | 15 | 16 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| AutoDevTest |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| CheckAndImprove |  | 2 |  | 3 |  |  |  |  |  |  |  |  |  |  |  |  |
| DeviceEditorApp |  | 1 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| DeviceReaderApp |  | 1 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| DLC |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| EiDoc5 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| EiImport |  |  |  |  |  |  |  |  | 2 |  |  |  |  |  |  |  |
| EiPlan5 |  | 1 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| FillVisuDummyApp |  | 1 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| FunctionTest |  |  |  | 3 |  |  |  |  |  |  |  |  |  |  |  |  |
| HagerReconstruction |  | 5 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| JungSecureKeyLoader |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| KNXPM |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| mdt-rf |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| ProjectDataExchange |  | 3 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| ProjectDiff |  | 2 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| Reconstruction | 1 | 5 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| ReorganizeAddresses |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| Tapko |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |
| terminalApp |  | 2 |  |  |  |  |  |  |  |  |  |  |  |  |  |  |

1. SDK: bus
2. SDK: the rest
3. Windows Forms
4. WCF
5. Packages of .NET
6. Documents and printing
7. Automation
8. Stand-ins for .NET Framework
9. WPF: makes no difference
10. WPF: tables
11. WPF: drag and drop
12. WPF: drawing
13. WPF: states and animation
14. WPF: keyboard, mouse and windows
15. WPF: parts of templates
16. WPF: the rest

## By work

The number of apps, then the names.

### SDK: bus: 1

- **1** `Network.DeviceDescriptor.BigAssociationTableFormat`~

### SDK: the rest: 10

- **5** `Exceptions.ValueOutOfRangeException.MaxValue`~
- **3** `Exceptions.ValidationResultException.Result`~, `External.ExternalManufacturer.KnxManufacturerId`~, `External.ExternalManufacturer.Name`~
- **2** `Exceptions.IpConstraintViolationException.Reason`~, `InterfaceObjectPropertyIds.PID_OBJECT_TYPE`0, `Product.ParameterTypeDate.Encoding`0
- **1** `Project.GroupRange.MaxMainGroups`0, `Project.GroupRange.MaxMiddleGroupsInMainGroup`0, `UnifiedCatalog.UnifiedCatalogItem.ReImportRequired`0

### WCF: 1

- **2** `System.ServiceModel.ClientBase`1.ctor`-

### WPF: makes no difference: 2

- **1** `System.AddIn.AddInAttribute.Publisher`~, `System.AddIn.AddInAttribute.Version`~

## Changed in .NET

The name is there, but it does not do what it did in .NET Framework.

- code pages must be registered, and the default is UTF-8: CheckAndImprove, DLC, EiDoc5, EiImport, FillVisuDummyApp, FunctionTest, HagerReconstruction, JungSecureKeyLoader, KNXPM, ProjectDataExchange, Reconstruction, ReorganizeAddresses, terminalApp
- settings of an app go to a file of our program: CheckAndImprove, DLC, HagerReconstruction, KNXPM, mdt-rf, ProjectDataExchange, Reconstruction, ReorganizeAddresses, Tapko
- Assembly.CodeBase: CheckAndImprove, HagerReconstruction, JungSecureKeyLoader, KNXPM
- handle of a window: DeviceEditorApp, DeviceReaderApp, FunctionTest, KNXPM
- COM is there on Windows only: FunctionTest, HagerReconstruction, Reconstruction
- the registry is there on Windows only: FunctionTest, HagerReconstruction, Reconstruction
- another program is the entry: DLC, FunctionTest
- BinaryFormatter throws: FunctionTest, KNXPM
- CodeDom does not compile: HagerReconstruction, Reconstruction
- a thread cannot be stopped: mdt-rf, Tapko
- UseShellExecute is off unless it is set: FunctionTest
- rights of Windows: KNXPM

## Libraries of the system

- CheckAndImprove: kernel32.dll (4)
- DeviceEditorApp: user32.dll (3)
- DeviceReaderApp: user32.dll (3)
- DLC: hid.dll (8), setupapi.dll (4), kernel32.dll (4), user32.dll (2)
- FunctionTest: user32.dll (7), user32 (1)
- KNXPM: user32.dll (12), dwmapi.dll (3), uxtheme.dll (1), kernel32 (1), dl (1), e_sqlite3 (132), shell32.dll (4), kernel32.dll (1), gdi32.dll (1)

## Names of the SDK

All of them, whether an app of these uses them or not.

| | there | throws | the same always | kept only | never raised |
|---|---|---|---|---|---|
| Knx.Ets.Common.Types | 155 | 0 | 4 | 2 | 0 |
| Knx.Ets.Common.Types.Exceptions | 169 | 0 | 0 | 12 | 0 |
| Knx.Ets.Sdk | 103 | 4 | 2 | 0 | 0 |
| Knx.Ets.Sdk.AddIns.AddInViews | 1 | 0 | 0 | 4 | 0 |
| Knx.Ets.Sdk.Dialogs | 3 | 0 | 0 | 0 | 0 |
| Knx.Ets.Sdk.External | 30 | 0 | 0 | 2 | 0 |
| Knx.Ets.Sdk.LoadControls | 243 | 0 | 0 | 0 | 0 |
| Knx.Ets.Sdk.MasterData | 194 | 0 | 2 | 0 | 0 |
| Knx.Ets.Sdk.Network | 169 | 1 | 6 | 4 | 0 |
| Knx.Ets.Sdk.PlugIn | 16 | 1 | 1 | 0 | 0 |
| Knx.Ets.Sdk.Product | 577 | 1 | 1 | 0 | 0 |
| Knx.Ets.Sdk.Project | 898 | 14 | 27 | 0 | 0 |
| Knx.Ets.Sdk.Properties | 3 | 0 | 0 | 0 | 0 |
| Knx.Ets.Sdk.Reconstruction | 5 | 0 | 0 | 0 | 0 |
| Knx.Ets.Sdk.Templates | 2 | 0 | 1 | 29 | 0 |
| Knx.Ets.Sdk.UndoRedo | 20 | 1 | 2 | 0 | 0 |
| Knx.Ets.Sdk.UnifiedCatalog | 32 | 0 | 2 | 0 | 0 |
| Knx.Ets.Sdk.Usage | 39 | 0 | 0 | 0 | 0 |
