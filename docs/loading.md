# Downloading into devices

The program writes the project into devices: the address, parameters, group addresses, the program of the manufacturer itself. It can also unload a device and compare it with the project.

## How to use it

Connect to the bus ([bus.md](bus.md)), select a device, a line, a room or several devices, the menu **Download**. The same menu is on the right mouse button. In a terminal all is the same.

| Command | What it does |
|---|---|
| Download (Ctrl+D) | What the device needs. One that never got its address gets it, and then everything. The others get what has changed |
| Download All (Ctrl+Shift+L) | Finds the device by its serial number and gives it an address if needed. If the number is not in the project, asks to press the programming button. Then downloads everything |
| Download Partial (Ctrl+Shift+D) | Only what was changed after the last download: the parameters, the group addresses, or both. When nothing was changed, nothing is sent to the device. It gives no address, **Download** does that. When the address is new in the project, the device must have it already, and gets both parts |
| Download Individual Address (Ctrl+Shift+I) | The address by the programming button. When the project knows the serial number, **Use Serial Number** in the sidebar goes on without the button. **Settings** → **Downloads** makes this the usual way |
| Individual Address by Serial Number | The address without the button, if the number is in the project |
| Overwrite Individual Address… (Ctrl+Shift+Alt+I) | The address without the button, if the present one is known |
| Download Application (Ctrl+Shift+Alt+D), Download Parameters, Download Group Addresses | The selected part. If one part is not enough (the device has another program), everything is downloaded |
| Compare Device | Reads the device and shows the differences: the name of the parameter, the value in the project, the value in the device. Writes nothing to the device. See [Compare](#compare) |
| Restart Device (Ctrl+R), Master Reset… | Restart, or a master reset after confirmation. Before that it is checked [who the device is](#what-protects-from-mistakes). The reset sends the erase code 2, "Factory Reset" in the KNX specification (Management Procedures, table 4). The device loses its address. What else it loses is up to the device, so the project counts nothing in it as loaded any more, and the next download is a whole one |
| Unload Application…, Unload Application and Address… (Ctrl+U) | Removes the program, and in the second case the address too: the device gets 15.15.255. The address goes by the serial number, or in programming mode when the device does not know that way. Nobody has to press its button. Afterwards the device is not in programming mode. With the address the project forgets the serial number, as ETS does: the device is free for any place, and the next **Download All** asks for its button |

What is being done and how it ended is seen under **Pending Operations**: in the sidebar, or in a panel with the whole list (**View** → **Pending Operations**). Devices are downloaded one by one, the queue is shared with apps and with **Device Info**. In a session only one works with devices at a time, also when it is an AI agent; the others are told who it is. What waits can be put into another order: drag it to another place, or move it with Ctrl+Up, Ctrl+Down or its context menu. What is done now stays the first. Any line can be stopped alone, and the others go on. In the meantime you can go on working with the project. A device that starts again gets 3 seconds for it, as in ETS, before something else is sent to it. The others do not wait for that.

An address takes about 6 seconds from the press of the button: 3 to wait for others that may be in programming mode too, and 3 until the device has started again. While others are waited for, it is looked whether the address is free.

An AI agent can load devices too, when [its level](sessions.md#what-an-agent-may-do) allows it. It looks first what would be done, and the window asks you before it begins, unless you have given it full access. See [scripting.md](scripting.md#downloads).

### Compare

**Compare Device** works for one device or for many, also for whole lines and rooms. The window has all of them in one list and fills it while the devices are read. The buttons at the top hide or show:

| Button | Devices |
|---|---|
| Differences | They have something else than the project |
| Warnings | Only parameters are different, and the manufacturer does not say that these can be compared. Some devices change their parameters themselves |
| Errors | They were not found, or could not be read. A device that is on the bus and does not answer is told apart from one that is not there |
| Success | They have what the project has |

A device that was not compared because you have stopped it is in none of these.

Under the list are the differences of the chosen device: the object or the parameter, the value in the project and the value in the device. The list can be printed.

A device of System B also tells of each part whether it is loaded. A part that is not does not work, even if all of its memory is right: a download may have stopped just before its end. So that is a difference too, and the rest of this part is not compared then.

**Program State** shows where the marks in the project are wrong: `+Par` for a part that the device has and the project does not know of, `-Grp` for a part that is loaded by the mark only. **Update Programming State** puts these marks right. This writes nothing to the device, and cannot be undone, like all marks of what is loaded. The keys and the senders of a secured device are not compared, so its group addresses can lose their mark there, but not get it. If a device was loaded or changed in the project since then, its result is too old, and it has to be compared again.

### What protects from mistakes

- The program asks before it downloads into more than one device, unloads or resets. A download into one device starts at once, unless a part of it was never tried on real devices or another device of the project has its address. Downloads that an app starts begin without a question.
- What was never tried on real devices stands in the question before the download. The program knows it from the project, so nothing is sent before the answer. It is what the table below calls "not checked on hardware", and also loading over routing. An [agent](scripting.md#an-agent-on-the-bus) is told the same.
- Before the first write, the mask and the serial number are checked. If the project has another number, the device is not touched: so you cannot spoil someone else's installation that has the same address.
- Before a master reset the devices are asked who they are. If one has another mask or another serial number than in the project, the program names it and asks once more, in one question for all of them, before the first one is reset. So you can still reset a device of another building when you want just that. If a device does not tell its serial number, or the project does not have it, only the mask is compared. An [agent](scripting.md#what-is-known) resets a device only when both are those of the project.
- An address is not given if someone already answers at it.
- **Overwrite Individual Address…** with 15.15.255 as the present address is for one new device. With more than one it gives no address, because all of them would take it.
- A device may be closed with a key, the BCU key. The one of the project is tried first. When the device does not take it, the program asks for the key and goes on, as ETS does. The key is tried with the other devices too, as long as the project is open, and it is not stored. Comparing goes on without a key, because many devices let everybody read. The program writes no key into a device.
- If a download broke off, the marks for what did not arrive are taken off in the project, and **Download Partial** downloads it again.
- Download marks cannot be undone: they tell what is in the device, not in the project.
- The device keeps what it was loaded with when you undo or redo a step. If it was loaded since that step, the marks go off for all that the step has changed in it, and **Download Partial** downloads it again. A download that broke off counts too, and so does one of somebody else in the session.
- A serial number belongs to one device of the project. When a device is taken off and gets the address of another place, the place where it was before forgets the number. So a download there asks for the button of the next device, and does not take this one away from its new place. ETS does the same.
- When a device gets the address of another one that was replaced, nothing counts as loaded in it, and **Download** gives it everything. The program tells the two apart by their serial numbers.
- If two devices of the project have the same address, the question before a download or an unload says so. Without a serial number in the project, nothing tells which of the two answers there. Loading one of them takes the marks off the other. An agent does not load such a device.
- The parameters tell which group objects a device has. When other parameters bring other ones, the mark of the group addresses goes off too, and **Download Partial** downloads both. Otherwise it leaves the group addresses alone.
- A device that is secured with KNX Data Secure takes secured telegrams only from the devices in its list of senders. When another device is linked with one of its secured group addresses, unlinked, removed or given another address, the mark of its group addresses goes off, and **Download Partial** writes the list again. The same happens when the group address gets another key. Undo puts the mark back, unless the device was loaded in the meantime.
- A new number for an area, a line or a group of addresses changes all addresses below it. The marks go off in all devices that have one of them, so they are loaded again. The same happens when a group address goes into another group.

## Which devices

| System | Masks | State |
|---|---|---|
| System B | 07B0 and other masks of this system | full download, parameters, groups, unload |
| System 7 (BIM M112) | 0701, 0705 and others | always a full download; 0705 not checked on hardware |
| BCU 1 | 0012 | always a full download: memory is written by the steps of the mask from the master data, the program stands still while it is written; unload. Not checked on hardware |
| BCU 2 | 0025 | always a full download by the steps of the program, like System 7. Not checked on hardware |
| Line and area couplers | 0910, 0911, 0912, 091A, 2920 | full download with the filter table, comparison. Parameters, groups and unload where the KNX data have steps for them: not for the older programs. Apps can write the table with `WriteMemory`. Checked with the virtual couplers of vKNX, not on hardware. See [Couplers](#couplers) |
| Routers and other devices in an IP network | those whose product data say so | the IP settings, with the program or the parameters, and comparison. Not checked on hardware. See [IP settings](#ip-settings) |
| Data Secure | | Security Object 17 commissioning (FDSK -> `ToolKey`, group keys, sender addresses, security flags, `SecurityMode`), plus secure device management. Not checked on hardware |

For what the program cannot do, it says so before the download starts.

Most programs for System B add their own steps to those of the mask version. These are known:

- Steps that go with a parameter (`choose`), also one in another.
- Steps for a part of the download: `full`, `par`, `grp` and `all`.
- Programs that bring all the steps themselves (`ProductProcedure`). A partial download falls back to a full one when the program has no steps for the part, or when the memory of the device has moved.
- Calling a function of the device, and waiting until a property changes.
- A reset in the middle of the steps (`LdCtrlMasterReset`). The device starts again for it, and the download goes on with a new connection. The device may lose its program with the reset, so a full download writes the code too then, even if the version is the same.
- Objects that are named by their kind instead of their place.
- A parameter in a property, also one that is spread over several elements.
- More bytes than the property has. Some programs have ten for the eight of `PID_MCB_TABLE`, which tells who may write the memory. The rest is left out, as ETS does it: a device takes nothing at all otherwise.
- The messages of the manufacturer for a wrong device and for something missing.

Some programs write to an impossible place when the project has an error, to break the download off. Here this is found before the start: the message of the manufacturer is shown, and the device is not touched.

KNX IoT devices (mask 6800) cannot be loaded.

A text of a parameter is written the way that the program names (`TextParameterEncoding`), and as UTF-8 when it names none. Its length is counted in the same way when it is set. A way that is not known here stops the download before it starts. `TextParameterEncodingSelector` and `TextParameterZeroTerminate` are not looked at: we do not know yet what a device expects with them.

An IP address of a parameter has four numbers, and so four bytes. A parameter for an address of IPv6 can be set, but a device with one that is in use is not loaded: we do not know how a device keeps such an address. A colour has three bytes, as RGB or as HSV. A text that is no address or no colour stops the download before it starts.

## Checks

### Memory image against what ETS wrote

In some projects ETS keeps the image that it downloaded. On 2026-12-17, such images of 153 devices from six real projects were compared byte by byte with ours. 139 matched fully. The other 14 have the same parameters, addresses and links, but in the object table the communication flags differ: it looks like the project was changed after the download.

On 2026-12-22 this was done again with 136 images from 19 project files, some of them versions of the same project. 112 are of System 7, 24 of System B.

- **Parameters.** In the 128 devices that are marked as loaded, all parameter bytes that both sides know are the same. In five programs ETS also has a 0 for some hidden parameters, where we leave what is in the device.
- **Object table.** In places that no active object uses, ETS often writes other flags than we do. Communication is almost always off there on both sides, so it does not matter. In one program ETS left it on for 14 such places, without a link.
- **Objects in use, System 7.** Of 1112 objects with a group address 1079 are the same. In 32 of the others the project was changed after the download. One is not explained. All 458 objects without an address are the same.
- **Objects in use, System B.** The differences are in devices that were changed after the download, and in one where links seem to have moved to other objects later.

**The image does not have everything that ETS writes.** It has only blocks whose load step has the segment flag 128. The tables of addresses and links are never in it. Neither are blocks with the flag 0: 17 programs have one with parameters, mostly a mark that tells the device of a new download, and it is missing in all 106 devices. So a block that is missing in the image may still have been written.

### Blocks that no load step explains

The images were also searched for what we refuse to load (27 devices):

- **Old analogue actuators, 25 devices.** Two parameters are in a block of 8 bytes that no load step names. None of the devices has an image. The parameters have no label, and all devices have the value that the program gives them.
- **A touch panel, 2 devices.** A block has 14 bytes, and its load step covers 4. The parameters of one alarm are behind them. Another parameter is at address 0, which no step names. Both devices have an image, and all parameters in it are the same as ours. These two blocks are not in it, but the step has the flag 0, so this proves nothing.

The download of both stays refused. A recording of the bus while ETS loads such a device would show what is written.

### BCU 1 and BCU 2

Real projects have BCU 1 and BCU 2 devices, but they have no saved images, and there are none in the lab. On 2026-12-18, for all of them in two projects (24 devices, two programs), the plans for download and unload are built without errors. The tests `OldDeviceTests` download made-up programs into virtual devices, compare and unload them. Tables of both: a count, a one-byte pointer to the flags and three bytes per object, addresses and links like in System 7.

### Real devices

Lab, 2026-12-17. After each download the device was read and compared with the project, zero differences.

| Device | What was done | Time |
|---|---|---|
| Binary input, 07B0 | parameters | 36 s |
| | groups | 27 s |
| | everything | 58 s |
| | unload with the address, search by serial number, everything again | 15 s and 62 s |
| | break in the middle of a download, then everything again from the window of the program | about 70 s |
| Inputs and sensors, 07B0, code 39 KB | everything but the code: the version is the same. The code was read separately, it is intact | 80 s |
| | parameters | 60 s |
| IP interface with objects, 0701 | everything; unload and everything again | 55 s |
| All three | another address and back, without the button | 12–15 s |

On 2026-12-21 a push button (07B0) got another version of its program from **Update Application Program…**. The version was made for the test: the same data with another version number. Before the download only the version was different, and a partial download became a complete one by itself (58 s). Then the original program was loaded again through a secure tunnel over TCP (56 s), and once more from Linux through a Zennio USB interface (26 s, as it takes long frames). Each time the device was compared afterwards, with no differences.

The steps of other manufacturers were tried on the same push button on 2026-12-21. Its program got other loading steps for the test, with the same data: all the steps in the program, a check of the device, a choice by a parameter and waiting for a property. A full download, the parameters alone and the group addresses alone went through, and comparing found no differences. Calling a function, objects of a manufacturer's own kind and parameters in properties were tried on virtual devices only.

On 2026-12-26 the same line was loaded beside ETS 6.3, to see where the two differ. This took out what had made our downloads slower: see [How memory is written](#how-memory-is-written). The times are after that. The USB interface passes on long telegrams, the tunnel only those with 15 bytes.

| Device | What was done | Time |
|---|---|---|
| Binary input, 07B0 | the program with parameters and group addresses, USB | 12 s |
| Push button, 07B0 | the same, USB | 21 s |
| | the same, tunnel over TCP | 41 s, ETS 38 s |
| | the address for a device in programming mode, then all the rest | works |
| | unload with the address | 3 s |
| Inputs and sensors, 07B0, code 39 KB | the same without the code, for the device has this version, USB | 10 s |
| | the same, tunnel over TCP | 50 s, ETS 47 s |
| | a changed link; a changed parameter that changes objects, USB | 4 s; 10 s |
| | unload, then everything with the code, USB | 1 s and 90 s |
| | stopped in the middle of the code, and once more in the middle of the parameters. Each time **Download Partial** loaded all of it | 90 s |
| | another address and back, by the serial number | 3 s each |

All that can be read of the three devices was the same afterwards as before, byte by byte, with the code. ETS compared the last of them too, and found no difference. The programming mode was turned on from afar. On the bus that is the same as the button.

With `SIXSEVEN_PRODUCTS` set to a folder with product databases, the test `DownloadSweep` plans the download of every program there. On 2026-12-21, 107 of 110 real programs could be planned, 79 before these steps were known. The others are two for KNX IoT and one that is for no device.

To compare: tiny-knx-go downloads the first of them in 124 s. The gain is that the device itself confirms what was written, and it does not have to be read a second time.

Not checked on hardware yet: routing, a master reset, and what the table above says so of.

## How it is made

| Where | What |
|---|---|
| `DeviceImage` in `SixSeven.Core` | The memory of a device: parameters, tables of addresses, links and objects |
| `DownloadPlan` in the same place | Steps. The order is taken from the KNX data in the project and from the program of the manufacturer, not from code |
| `DeviceJob` in the same place | The whole job: find, give an address, download, mark in the project |
| `LoadedMarks` in the same place | Takes the marks off that an undo or a redo would bring back and that may not be true any more |
| `Loading.cs` and `BusNetwork.cs` in `SixSeven.Bus` | Run the steps, compare, give an address. Does not depend on the project |
| `MainWindow.Load.cs`, `JobsView` in `WorkBench.Shell` | Menu and tab |
| `Root.StartDownload`, `StartUnload`, `StartOverwritingIndividualAddress` in the SDK | The same for apps |

### How memory is written

- Nothing is read a second time when the device confirms what it got. With the services for extended memory it always does. The others are asked to tell after each write what they have then, as far as they can do that.
- Many programs have the device fill their memory with one value before it is written. What has this value is not sent then, as in ETS. In some programs that is two thirds of the memory. Up to 40 such bytes between others go along with them, because one more telegram takes longer.

### Couplers

A coupler lets through the group addresses that are used on both sides of it. For a line coupler (`1.1.0`) one side is its line. For an area coupler (`1.0.0`) it is the whole area, its main line too. The program works that out from the project and writes it as the filter table.

- The table is cleared first. Then only the parts are written that have something in them.
- A coupler with another number at the end (`1.1.7`) is a repeater. It gets no table.
- When something is linked, moved or removed, the couplers whose table is not right any more are marked for a download. Undo takes the mark back, unless the coupler was loaded in the meantime.
- An unloaded coupler may stop everything. Load the couplers first, beginning with the one that is nearest to the interface.
- A router gets its [IP settings](#ip-settings) too.

### IP settings

Some settings of a device in an IP network belong to the project, not to its program. They are written with a complete download and with the parameters:

| Setting | From |
|---|---|
| Project installation ID | the ID of the project |
| Routing multicast address and TTL | the line in the IP network, or else the installation |
| Friendly name | the name of the device, or else of the product; 30 characters at most |
| IP assignment method, IP address, subnet mask, gateway | the device, when its address is static. Otherwise the device gets them from the network in every way it can |
| Additional individual addresses (tunnels) | the device |

- Each setting is read first and written only when it is different. The device restarts when it has to.
- They come last, because the device may have another IP address afterwards.
- Settings that cannot work are refused before the download starts: a missing or wrong subnet mask, a gateway outside the network, a routing address that is none.
- A setting that the project asks for and the device does not take is told at the end. The device stays marked for a download then.
- A change of one of them marks the device for a download.
- The product data tell which devices have them (`IsIPEnabled`). With `IPConfig="Custom"` the steps of the manufacturer do it, and the program keeps out.

#### Secure routing

All routers of an installation share one key. When the project has it, a router with a tool key also gets the backbone key, the latency tolerance and the order to secure its routing.

- They go over the connection that is secured with the tool key. Without a tool key nothing of this is written.
- **Routing security** in the properties of the project tells when: **Automatic** (when every router in the project has its tool key), **On** or **Off**. With **On** a router without a tool key is refused, because it would hear none of the others.
- Nobody can read the key from a device. So it is written each time, and comparing shows only whether routing is secured.
- If the device does not take the key, its routing is not secured, and you are told.
- One key belongs to one routing address. Another address for the installation makes a new key. On a line with a routing address of its own routing stays open.
- When a change makes all routers talk in another way, all of them are marked for a download. Until all are loaded they may not hear each other.
- The program does not make tool keys or the first key. They come from the project.
- The passwords for secure tunnelling and secure device management are not written into devices.

### What the documentation does not have

Learned from the images of ETS and the answers of devices:

- If parameters lie on top of each other, the one with the higher reference number wins (`_R-12` is stronger than `_R-3`).
- What happens to hidden parameters depends on the program: `DownloadInvisibleParameters` and `MinEtsVersion`. Either they get their usual values, or what the manufacturer put there stays.
- A parameter in the memory is only written when a `ParameterRef` refers to it, or when it has `LegacyPatchAlways`. Otherwise what the manufacturer put there stays, or what the device has when the program tells nothing. We write a parameter in a property also when nothing refers to it.
- An object without a group address loses its communication flag.
- In System 7, ETS does not touch the device's own address and all that lies after the last entry of the tables.
- `TypeRawData` has its length before the data, 4 bytes. In a property it has none.
- A step may wait for a property (`TimeOut`). The unit of the time is not told. We wait 30 seconds at least.
- The object table of a program with all the steps may be larger than the program says: some count only the objects outside their modules. We ask the device for the room that is needed.
- The meaning of the code that a called function returns belongs to the function. We do not judge it. Only a missing function is an error.

### The numbers of modules

A program can use one part of itself several times, for example for each group and each lamp of a DALI gateway. Such a part is a module. Each use of it gets numbers of its own, the arguments: which one it is, where its group objects begin, where its memory begins.

- Free numbers belong to the allocator, not to the argument. The groups and the lamps of a gateway can be the same module and still count for themselves, both from 1. A module keeps its number when others come or go.
- A parameter with `BaseValue` shows such a number. The device often learns from it which channel a part of its memory is for. The documentation of the SDK only says that the argument moves the value.
- We looked at the 19 programs that we have with such parameters, 495 parameters in all. In each of them the value in the catalog is the least one that the type allows, and the conditions of the program count from the argument itself. So the value is the argument when the catalog has the least value, and one more for each step above it.
- No program is known where the catalog has more than the least value. If such a parameter would be written into the memory of a device, the download is refused and says why.
- If the project does not tell the number of a module, the download is refused too. Open the parameters of the device once, then the project has it.
