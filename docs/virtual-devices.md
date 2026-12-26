# Virtual devices

`src/Virtual/SixSeven.Virtual` is a KNX line whose devices exist only in a program. ETS, SixSeven and everything else that speaks KNXnet/IP can load them, ask them and talk with them, as with real ones. Then a button is pressed, a lamp goes on and a blind goes down, and all of that is on the bus.

This is a beginning. The devices work, and there is a tool to try them in a terminal. The window in which people see the lamps and press the buttons is still to be made, as an app of its own.

## Try it

```
dotnet run --project tools/TryDevices -- project.knxproj
```

1. Make a project in ETS, with devices from the catalog, group addresses and links. Export it, and leave it open in ETS.
2. Start the tool with the exported file. All devices of the project are on one line now, as they come out of their box: without an address and without a program.
3. Choose the connection **Virtual devices** in ETS. It is found by itself, at `127.0.0.1:3671`.
4. **Download All**. When ETS asks for the programming button of a device, type `prog 1.1.2` in the tool.

SixSeven does the same with the same connection. The file can also be one that was made here.

| | |
|---|---|
| `list` | The devices, and what can be seen of them |
| `prog 1.1.2` | Presses the programming button of the device that has this address in the project |
| `press 1.1.2 1 up` | Presses a button of the device for a moment: the first one, on the side for on. `down` is the other side, and a number behind it says for how many seconds: `press 1.1.2 1 up 2.5` |
| `set 1.1.2 7 01` | Gives a group object of the device a value, as if it was measured |
| `pace 10` | Makes lamps and blinds ten times faster. Telegrams keep their time |
| `quit` | Ends it. Nothing is kept: the next time the devices are new |

It prints every telegram, and everything that changes.

If another program has the port 3671, such as another simulator, it takes a free one and says which. Programs do not find it then: type the address. Only this computer can come in. With `--open` others in the network can too, and nobody asks them who they are.

## How it is made

It needs nothing of the rest of SixSeven, and is built for .NET 10 and for .NET Framework 4.8.

| | |
|---|---|
| `Frame.cs` | A telegram, and the form in which interfaces pass it on (cEMI) |
| `Clock.cs` | The time of a line. One thing is done after another, so no device has to lock anything. Tests turn it by hand |
| `VirtualLine.cs` | The line. What one says all others hear, and who sends is told whether somebody has taken it |
| `VirtualDevice.cs` | A device of System B (mask 07B0): its address, its programming button, and its program with the group objects |
| `VirtualDevice.Management.cs` | What loads and asks it: connections, properties, memory, load states, keys, restart and reset |
| `GroupObject.cs` | A group object with its flags, its group addresses and its value |
| `Thing.cs`, `Lamp.cs`, `Blind.cs`, `Button.cs` | What people see of a device |
| `DeviceInfo.cs` | What a project tells of a device |
| `IpInterface.cs` | The way in over the network: KNXnet/IP over UDP, with an address for each who comes |

`tools/TryDevices/ProjectDevices.cs` reads `DeviceInfo` from a project. It uses only the SDK of ETS.

The behaviour comes from the standard, and from watching the bus while ETS has loaded devices. No other program was looked into.

### How a device knows what it is

Nobody has to describe products here, so those of every manufacturer work, if they are of the mask 07B0. A device takes from the bus what every device takes: the tables with its group objects, links and group addresses, and the memory with its parameters. A project tells what the numbers mean: the names and types of the group objects, and where a parameter is.

Each channel of a device is one thing, and its first group object decides which:

| The channel | is |
|---|---|
| sends something for switching, moving, dimming or scenes | a button. A short press switches, a long one dims. For blinds a long one moves and a short one stops |
| takes up and down (1.008) | a blind. With an object for steps (1.007) it has slats too, and they turn before the blind moves |
| takes on and off, or dimming | a lamp. With an object for dimming or for a percentage it can be dimmed. When a parameter with "stair" in its name says a time, such as "3 seconds", the light goes out by itself |
| has anything else | a list of values that can be set by hand |

A device that is loaded with something else than the project has still works. It only has no names then.

Newer products also tell in their data what a channel is for. That would be more exact than the types, and is not used yet.

### What it lacks

- Data Secure, and secure connections of KNXnet/IP. Connections over TCP, the extended search and routing.
- Couplers: all devices of a project are on one line.
- Other masks than 07B0, and memory above 64 KB.
- A bus monitor. The line has no signals that it could show.
- Properties of the application, and functions of properties.
- The state is not kept when the program ends.
- Some channels have the text of their group objects for a name, because our SDK does not tell the names of the channels in modules.

### What it does otherwise than some devices

- After it was unloaded it says so when it is asked. There are devices that go on to say "loaded".
- 15.15.255 takes its address away by the programming button as well as by the serial number. There are devices that know only one of the two ways.
- By the standard a telegram for dimming has a step, and a lamp stops after that. Here it goes on until it is told to stop, because some buttons send only one telegram while they are held. `Lamp.GoesOn` changes that.

## Tests

`tests/SixSeven.Virtual.Tests` turns the clock by hand and needs no patience. One of its classes loads a device over the network with the loader of SixSeven, as in [loading.md](loading.md).

ETS 6.3 has loaded 15 different devices this way. It has done Download All, Download Application, a partial download after a changed parameter, Compare Device, Device Info, Restart Device and both ways to unload, and found no differences.

## On the way to an app

- ETS runs apps on .NET Framework 4.8, and takes only assemblies that are signed with the key of their author. With `WorkbenchKey` set the build signs this one too.
- Compile `ProjectDevices.cs` in the app, against the SDK of ETS. The project that is open in ETS is enough then: nobody has to export it.
- A window shows the `Things` of each device, and draws them again when they say `Changed`. That comes from the thread of the line, so go to the window with its dispatcher, and to the devices with `Clock.Post`.
- What a person would want next: load all devices at once without a download, keep their state in a file, faster time with one click, and devices without a project that are only a serial number and a button.
