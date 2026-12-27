# Bus

The program connects to KNX, shows telegrams, reads and writes values, and reads devices. Downloading the project into devices is described in [loading.md](loading.md).

## How to use it

The menu **Bus** and the panel **Diagnostics**. All is the same in a window and in a terminal.

```
SixSeven project.knxproj --bus 192.0.2.10          connect at once
SixSeven project.knxproj --bus 192.0.2.10:3681     another port
```

| What | How |
|---|---|
| Connect | The button for the bus at the top of the window lists the interfaces that are known, plugged in, or answer in the network. A click on one of them connects, see [Connections](#connections) |
| Only watch, and send nothing | **Listen only**, see [Reading and writing](#reading-and-writing) |
| Watch telegrams | The panel **Diagnostics** (Ctrl+B): names of devices and groups from the project, values by their types. Search, stop, choice of columns, colours, statistics, a record into a folder. See the [Workbench guide](workbench.md#diagnostics-and-group-values) |
| See every frame of the line with its acknowledgement | The page **Bus Monitor** (Ctrl+M). It has the interface for itself until you stop it |
| Read a value | An address in the line above the list, or select addresses or objects in the project and press Ctrl+Shift+R |
| Learn about a device | **Device Info** (Ctrl+I) for the devices that are chosen, or **Device info by address…** in the menu **Bus**: mask, manufacturer, serial number, program, state of the tables. It is done in turn with the downloads, and what a device has told is found in the **History** of the [pending operations](workbench.md#the-sidebar). The page **Device Info** reads the group addresses too |
| Find devices | **Find devices…** opens the page **Line Scan** with the line where you are. It takes a line `1.1`, part of a line `1.1.1 - 1.1.20` or an area `1`, and compares what it finds with the project, see the [Workbench guide](workbench.md#line-scan-and-commissioning) |
| Who is in programming mode | **Devices in programming mode…** opens the page **Programming Mode**, which goes on watching until you stop it |
| Is somebody at an address, and where is it | The page **Address Check**. The programming lamp of the device can flash |
| Send telegrams again | **Replay…** in the monitor, for a file or for what was heard. It asks first |
| Write a value | The address and the value in the line above the list, then **Write** |
| Save telegrams | **Save…** in the monitor, or **Save telegrams…** in the menu **Bus** for the monitor that is open. When none is open, it saves all of the one that was seen last, or else of the first that has telegrams. XML in the format of ETS (not checked in ETS itself) or a CSV table with names and values |

### Connections

The button at the top says how it is with the bus, such as **Bus offline** or **Bus connected**, and opens a list. First come the connections that are known, then the interfaces that have only answered now. The one in use has a tick. A click on another one changes to that one. While a device is loaded, the program asks first. The quick menu has the same list at **Connect…**, and there an address can be typed too.

**Connection settings…** at the end of the list opens the window **Connections**. It is also in the menu **Bus**. In this window you can:

- give a connection a name of your own and keep it with **Save**. It stays in the list until you remove it, also when it does not answer. Of the others, the program knows the last five that were used.
- set up a connection that the search does not find. **New** empties the fields for it: the address, UDP or TCP, or routing with the address of its group.
- type what a secure interface wants: the tunnel user, the password and the authentication code, or the backbone key for secure routing. **Keyring…** takes them out of a `.knxkeys` file.
- see with **Test** whether an interface answers. The program connects for a moment, and no telegram goes out.

**Remember the password on this computer** is on until you turn it off. The system keeps the password then, in the same place as [those of projects](workbench.md#passwords), and a click on the connection is enough. Without it the program asks each time. When you remove a connection, its password goes too.

A USB interface is known by what it calls itself, so it can be plugged in at another port.

Over UDP an interface has to know where to answer. The program tells it the address of this computer, if an answer arrives there. If none does, as from behind a router with NAT, it leaves the address out, and the answers come back the way that the questions went. There is nothing to set for that.

Devices are loaded faster with long telegrams, and Data Secure needs them. When an interface has not told how long telegrams it takes, the program asks its management when it has opened a tunnel. An interface that does not say it gets short ones. A secure interface is not asked, because the password of a tunnel is not one for its management: choose it from those that were found, where it has told it.

The interface has an address of its own, and devices answer to it. It has to be a free address of the line where the interface is connected. With another one it may work for the devices of that line, but couplers lead the answers of all others elsewhere, and these devices seem not to be there. When the address is in no line of the project, the program says so once, with the first operation on a device. The address of a USB interface is set with **Set USB address…** in the menu **Bus**. The addresses of the tunnels are among the settings of the IP interface.

### Reading and writing

A connection reads and writes from the start, for you, for apps and for everyone in a session who [may do more than look](sessions.md#who-may-do-what). So look at which interface you connect to: an app can write as soon as there is a connection.

**Listen only** turns that off. Then telegrams are shown and recorded as always, but the program sends none: no values, no questions to devices, no downloads. Use it where you only want to look, for example in a building that is in use.

- It is in the list below the button for the bus, in the menu **Bus**, in the window **Connections**, and below the list of telegrams. The button then says **Listen only** instead of **Bus connected**.
- It holds for the windows, the apps, the scripts and the agents, because the connection itself refuses to send. Who tries gets an error that says why.
- It holds for all open projects. It stays on when the connection is lost or changed, and at the next start, until you turn it off.
- In a session it holds for everyone, and everyone who may do more than look can turn it on or off. A session of another project is not changed.
- It cannot be turned on while a device is loaded, or the device would be left half loaded.

The program still talks with the interface, to keep the connection. That is not seen on the bus. The interface itself is a device like others and may acknowledge telegrams to its own address. That does not come from this program.

The program itself asks before it replays telegrams, unloads a device, resets it, or downloads into more than one device. For one device it asks when a part of the download [was never tried on real devices](loading.md#what-protects-from-mistakes). The search for devices, **Device Info** and **Compare** only read. The tests check that they send nothing that changes a device.

A device with KNX Data Secure is talked to with its key, which comes from the project or from a keyring. When the project changes, the connection has the new keys at once: when a device gets another address, when a copy is made or something is undone, and when somebody else in the session has done that. The keys of a keyring stay until another project is opened, also when a session begins or ends. If the device has not got its key yet, it answers only without it. Then it is asked and told without the key: by **Device Info**, the programming lamp, **Restart Device**, **Master Reset…**, the line scan, scripts and agents. A device that has no security in the project is loaded and compared so too, when a key is known for its address that it does not have. To find this out takes about 6 seconds, once in each connection. Whoever can send on the line can pretend to be a device that has no key yet. What these commands send is not encrypted then, also a BCU key. A device that has security in the project is never loaded, compared or unloaded without its key. A device that is secured with another key is told nothing without it, and the program says that the key may not match. Apps that talk to a device on their own have to leave out the key themselves.

### In a session

The connection is held by the session process, not by the window. One person connects, everyone sees the telegrams, and whoever comes later gets the last 10 000. The window was closed, the connection stays. Two people do not work with one device at the same time: the second is told who is using it.

Interfaces are looked for on the computer of the session, also when your window is on [another one](sessions.md#from-another-computer). An AI agent has no connection of its own. It uses that of the session, as far as [its level](sessions.md#what-an-agent-may-do) allows it. Usually it asks in the window before it changes the connection or sends anything that changes something. A [draft](sessions.md#drafts) has no connection.

### USB

An interface at USB is found by the usage page of KNX, FFA0, or by "KNX" or "EIB" in its name. Not all of them say FFA0: the Zennio KNX-USB Interface says FF00.

After the Bus Monitor the program starts such an interface again, with the reset of cEMI. That takes half a second. Without it the same Zennio lost the first telegram that came from the line, which can be the answer of a device. An interface that does not know this reset only gets its usual mode back.

On Linux the program opens `/dev/hidraw*`, and by default only root may open it. Without a rule the program finds the interface and says that the system has to allow it. A udev rule lets the user at the desktop open it. `28c2` is the vendor of Zennio; `lsusb` shows that of another interface.

```
# /etc/udev/rules.d/70-knx-usb.rules
SUBSYSTEM=="hidraw", ATTRS{idVendor}=="28c2", TAG+="uaccess"
```

Then `sudo udevadm control --reload` and `sudo udevadm trigger --subsystem-match=hidraw`, or plug the interface in again. Windows and macOS need nothing of this kind.

## What connects to what

| | State | Checked on |
|---|---|---|
| KNXnet/IP tunnel, UDP and TCP | works | a real interface and a line with devices |
| Secure tunnel (KNX IP Secure) | works | a real line through the knxgw gateway with a password, UDP and TCP, 2026-12-18; a virtual bus from tiny-knx-go and examples from the standard. On 2026-12-21 also with the password and the code from a `.knxkeys` file, and with a complete download over TCP. A wrong password, a wrong code and a connection without security are refused |
| Routing | works | a real line through the knxgw gateway, from Linux, 2026-12-18 |
| Secure routing (KNX IP Secure) | works | multicast `SecureWrapper`, `TimerNotify` and a window against replays; tested on loopback multicast only. Whoever comes new asks for the time of the group, and neither sends nor hears anything before it is known. When nobody answers, this takes 3.2 times the latency tolerance (6.5 s with the usual 2000 ms) |
| USB, Windows | works | a real interface, cEMI and the bus monitor; an imitation of an interface, the old and the new protocol |
| USB, Linux | works | a Zennio KNX-USB Interface on Fedora 44, 2026-12-19: connect, telegrams of the lab line, interface info; 2026-12-21: compare and a complete download. Needs a udev rule, see [USB](#usb) |
| USB, macOS | works | the same Zennio on macOS 15, 2026-12-19: found, opened, cEMI. Through IOKit |
| Serial port (FT1.2, TP-UART) | no | |
| Data Secure, `.knxkeys` files | works | `.knxkeys` files, secured group telegrams, secured talk with devices (also for apps). Matches the examples of the specification and recorded downloads of the original tool; not yet tested on hardware. Needs an interface that takes long telegrams |

The program writes no password into a file of its own. The system can keep those of [connections](#connections) and [projects](workbench.md#passwords). Those of keyrings are not kept anywhere.

## Checks on real devices

2026-12-17, lab: one line, five devices that answered, from four manufacturers, masks 0701 and 07B0.

| Check | Result |
|---|---|
| Serial numbers | For all four devices that are in the project, they matched the project. The fifth is not in the project |
| Reading a device with its addresses | 3 to 8 s |
| Search over the whole line | 21 s |
| Write a value and put the old one back | Written, and the device confirmed |
| Turn programming mode on and off | The device showed up in the list, then left it |
| Window and terminal, Windows and Linux | The same telegrams |
| Apps of others, DeviceReaderApp and DeviceEditorApp | Read objects and properties of devices |
| Routing, 2026-12-18 | The search over the line found the same five devices in 66 s, their serial numbers were read; group telegrams of the line are seen |

Routing was checked with the knxgw gateway from tiny-knx-go, which got a routing output for a while. This gateway passes individual telegrams up only for its own address, so our participant spoke in its name: a real KNX IP router does not limit this way. A computer that is in several networks listens to routing in all of them, and sends where the system sends, or into the network of the router that the search found. Routing is not checked from Windows: the firewall did not let incoming packets through to the test program. The test `It_gets_on_with_the_routers_of_a_network` is turned on by the variable `SIXSEVEN_ROUTING`.

## Apps and the bus

In the SDK, the whole `Network` part is done, and all that belongs to it in `Root`: group communication, work with a device, search in the network, the telegram window, the queue of operations. Apps use the same connection as the program.

Not done, an app that calls it gets an error with the name:

- `StartFirmwareUpdate`;
- `DomainAddressScan`: search over radio and over power line.

What the SDK documentation does not have, but was learned from apps: `ReadPropertyDescriptorByIndex` counts from zero, and where the properties end it returns `null`. An exception at this point breaks DeviceReaderApp and DeviceEditorApp.

Of the apps of others, buttons were pressed with a real bus only in these two. The others that need it are not checked with it yet.

## How it is made

| Where | What |
|---|---|
| `src/Core/SixSeven.Bus` | Telegrams, connections, work with a device, search. Does not depend on the project, the SDK or windows |
| `BusStation` in the same place | Holds one connection, restores it, hands out telegrams in order |
| `BusValues`, `DeviceReader` in `SixSeven.Core` | Values by data types and reading a device. What lies where is taken from the KNX data in the project itself, not from code |
| `ProjectKeys` in the same place | Gives the keys of KNX Data Secure to the connections of a project, and changes them there with the project |
| `Sessions/SessionBus.cs` in the same place | The bus of a session, for a window that has connected to it |
| `MainWindow.Bus.cs` and the folder `Bus` in `WorkBench.Shell` | Menu, tab, windows |
| `Dom/Bus.cs` in `Knx.Ets.Sdk` | The same for apps |

The library is built like tiny-knx-go. Tests run on a virtual bus inside the program, they do not need a real one. The variable `SIXSEVEN_BUS` names the address of another virtual bus or interface, on which one more test runs: it looks at the line `SIXSEVEN_BUS_LINE` (1.1 by default) through a tunnel, with the password `SIXSEVEN_BUS_PASSWORD` and the code `SIXSEVEN_BUS_CODE`, over TCP with `SIXSEVEN_BUS_TCP=1`.

## Next

1. Check Data Secure and Secure Routing on real hardware.
2. Try line couplers on real hardware (`0912`, `091A`, `2920`), and the IP settings of a router. Try secure routing with the key that we write into it.
3. Read in the specification how long an interface keeps a secure session that says nothing, and whether something of the session has to be sent for that. While a secure tunnel is silent, we only ask for the state of the connection, every 60 seconds, and send nothing of the session itself. Our gateway and the virtual bus end no session for silence, so it did not show whether a real interface does.
