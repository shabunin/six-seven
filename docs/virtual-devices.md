# Virtual devices

**Virtual devices** is an app that comes with the program. It shows the devices of a project as lamps, blinds, buttons and sensors in their rooms, and they work without hardware. They are on a KNX line that exists only in the program. SixSeven, ETS and everything else that speaks KNXnet/IP can load them, ask them and talk with them, as with real ones. Then a button is pressed, a lamp goes on and a blind goes down, and all of that is on the bus.

![The virtual devices of a house, with the telegrams and the group objects of a lamp](pictures/virtual-devices.png)

## Try it

A fresh installation has the project **Virtual devices** on its start page. Open it, and the app is there too. The parameters and links are in the project, but its 17 devices are as they come out of their box: without an address and without a program. So you do everything yourself, as with real ones:

1. Click **Bus offline** at the top, and select the interface **Virtual devices** at `127.0.0.1:3671`.
2. Select the devices 1.0.1 and 1.0.2, and click **Download**.
3. The program waits for the programming button of 1.0.1 now. This is the product SA.tp (D7). Look for it in the list of the app, and click **Prog**. A moment later the device has its address. The next one is 1.0.2, KX.tp (D4).
4. Press the button **Lamp** of 1.0.2. The lamp of 1.0.1 goes on. A click is a short press. For a long press, hold the button for half a second.

The button **?** of the app opens its instructions, with pictures and drawings. They go through these steps slowly, and then tell the rest: how it all works, what is in the project, what a download does from the first click to the last restart, how to watch it on the bus, which mistakes one can make and how they are put right, what each command is for, and how to set up the devices, with examples that take a minute or two.

The project was made with ETS, with the products of KNX Virtual. What you open is a copy of your own in the folder `projects`, beside the settings of the program. An installation that has a list of projects already does not get it. Click **Open Working Copy…** on the start page there, and take the original from the folder `projects` beside the program.

### What is in this project

It has 17 devices on two lines, and 9 group addresses. Four devices are linked with each other, so there is something to see at once. 1.0.2 is a push button, and its first three channels are for these:

| Button | Group addresses | What it is for |
|---|---|---|
| Lamp | 1/1/1 Lamp switch, 1/1/2 Lamp state | The first lamp of the switch actuator 1.0.1 |
| Dimmer | 1/2/1 Dimmer switch, 1/2/2 Dimmer step, 1/2/3 Dimmer state | The first lamp of the dimming actuator 1.0.4 |
| Blind | 1/3/1 Blind move, 1/3/2 Blind stop, 1/3/3 Blind state | The first blind of the blind actuator 1.0.3 |

The order goes from the button to the actuator, and the state comes back to the light of the button. 1/1/3 Lamp 2 switch is linked with the second lamp of 1.0.1, but no button sends to it yet. Step 6 of the first steps makes that link.

The others have no links: modules for scenes (1.0.10) and logic (1.0.17), a thermostat (1.1.5), controllers for rooms, heating and setpoints (1.1.6 to 1.1.9), a weather station (1.1.11), a binary input (1.1.12), a detector of movement (1.1.13), an alarm module (1.1.14), a valve actuator (1.1.15) and a push button with six channels (1.1.16). They can be loaded and linked as well. The instructions do that with some of them: a second button for the lamp, and a thermostat that opens a valve.

### As in a house

The app is for learning, so it does not help more than a house does. The list shows the devices as they are on the line, and not as the project has them:

- A new device has no address. The app shows its product, and nothing else is known of it.
- Whose button is pressed decides which device gets the address. The program asks only who is in programming mode.
- A device with the same application program can take any place in the project, and works there.
- A device of another product gets the address too, but it refuses the program. Then it says **Load state: Error**, and the download says that the device may be a different product. The address stays with it until it is unloaded, or until its button is pressed again for another address.
- When two devices are in programming mode, the program gives the address to neither of them. It waits until one of them is out of it. If the second one comes when the program has found the first one already, both take the address.
- Each device has a serial number of its own. It is in the tip that comes up when the mouse stands over the device. The project notes it when the device gets its address.

Those who do not want to press the buttons turn on **Automatic programming mode**. Then the app presses the button that a download is waiting for. Let only one program give addresses at a time then: a device in programming mode answers all of them, and each takes it for its own.

### What happens in a download

It is the same as with real devices, only faster:

1. The program looks at the marks of the device in the project: address, application program, parameters and group addresses. What is marked is there already.
2. A new device has no address, so somebody has to press its programming button. The program asks every 3 seconds who is in programming mode. When a device answers, it waits 3 seconds for others, gives the address to the device, and restarts it.
3. It connects to the device by its address, and checks its mask. If the project knows its serial number from before, it checks that too.
4. It unloads the parts that it is going to write, reserves memory for them, writes them, and says that they are complete.
5. It restarts the device, and sets the marks.

A new device takes about ten seconds. The next download needs no button and loads only what has changed, in one or two seconds. The instructions tell for each step what the program and the app say meanwhile. [Loading devices](loading.md) has all commands, and what protects from mistakes.

### With a project of your own

1. Open a project, and then **Panels** → **Apps** → **Virtual devices**. All devices of the project are on the line now, and all of them are new.
2. Connect and load the devices as above. With **Automatic programming mode** a whole line is loaded without anybody.
3. Press the buttons.

The project has one set of marks and one serial number for each device. It cannot have them for a virtual device and for a real one at the same time. So if there are real devices too, work with a copy of the project here: **Open Working Copy…** on the start page.

- In a project that was loaded before, **Download** finds nothing to do, because everything is marked as loaded. Use **Download All** for the virtual devices.
- When the virtual devices were loaded with the original and it was saved, use **Download All** for the real ones too. Where the project has the serial number of a virtual device then, the program asks for the programming button.

### From ETS

The app runs only in SixSeven: ETS starts only apps that have a licence of KNX Association, and this one has none. But its devices are on the network of the computer, so ETS loads them as well.

1. Export the project from ETS, open the file here, and start the app. The project can stay open in ETS.
2. Select the interface **Virtual devices** in ETS, on the same computer. With the setting **Automatic** ETS may take a real one instead.
3. Download, as above.

ETS and the app need the same project, because a device has to know which product it is. When something has changed in ETS, download it from there. The devices take it, and the app says in what they differ from the file that is open here. For the new names and rooms, export the project again and open the new file. The devices keep what is loaded, if the new file has the same password.

**Automatic programming mode** knows the devices by the addresses in the file that is open here. When you have changed an address in ETS, open the new file before you download, or press the buttons yourself.

It does not work the other way round: ETS does not import a project that was saved here. That is also true for the one that comes with the program.

ETS does some things otherwise than SixSeven:

- It asks for the programming button at each **Download All** and each **Unload Application and Address**, also when the device has its address. **Automatic programming mode** presses it for the downloads. For the unload somebody has to click **Prog**, because ETS does not tell the line which device it waits for.
- It does not notice that two new devices are in programming mode, and both take the address. When the two have different addresses, the download fails. **Automatic programming mode** turns off the light that is not meant.
- After a download that was canceled, a partial download sends nothing, and ETS says that it is finished. **Download All** or **Download Application** loads the device.

### The window

| | |
|---|---|
| The list on the left | The devices as they are on the line: the address, if a device has one, the name or the product, the state, and the LED of the programming button. **Prog** presses the button, and presses it again to turn the programming mode off. The list also has the devices that are not simulated, and says why |
| **Automatic programming mode** | Presses the button that a download is waiting for |
| **Rooms** | A tile for each lamp, blind, button and value of the devices that are loaded, in the room where it is |
| **Devices** | The same tiles by device. A project without rooms has only this |
| **Not linked** | Shows the channels without group addresses too |
| **Group telegrams** | What is said to group addresses, with the names and values. A grey line was acknowledged by nobody: no device has a link for it, as with many a status |
| **Group objects** | What the selected device or tile has. The value of a sensor can be typed there |
| **1×**, **10×** | How fast lamps and blinds are. Telegrams and the time of a long press stay as they are |

A tile lights up for a moment when it gets a telegram. Buttons also work with the space bar.

It is the same app in a terminal: `SixSeven project.knxproj --ui console`.

### When the project changes

- New names, rooms and functions are shown at once.
- A new device is there at once, without an address and a program. A deleted one is gone. When it comes back with **Undo**, it is loaded as before.
- An address, a parameter, a link or another version of the program comes into a device only with a download, as with a real one. Until then the list says **Differs from project**, and in what. A parameter that has no place in the memory of the device is not counted, because nothing in the device would change.
- Another product in the place of a device is a new device. As long as nothing is loaded into it, **Undo** brings the former one back as it was.

### What is kept

When the app is open and the project is closed, the app comes back with the project the next time, see [What comes back at the next start](workbench.md#what-comes-back-at-the-next-start).

What is loaded stays when the app is closed. The next time the devices work at once. Each project has a folder for it, by its number, in `SixSeven/virtual-devices` where the system keeps settings, or in `virtual-devices` in the folder of `--data`. Values are not kept: after a start the lamps are off and the blinds are up.

When the project has a password, these files are encrypted with it. When it gets another one, or none, they follow as soon as somebody saves the project. The app has to be open for that, so open it before you change the password. Otherwise it cannot read the files any more. It says so then, and takes the copy that the project has. The files stay, and with the former password the devices are back. Only a first password can come at any time.

The project has two things of the app, where the SDK has the data of all apps (`Project.AddinData`, under `LOCAL-VirtualDevices`):

- `Settings`: rooms or devices, whether channels that are not linked are shown, the speed, and automatic programming mode. A change there is a change of the project, so it has to be saved. It is no step that can be undone.
- `Devices`: a copy of what is loaded. It is written when a project with changes is saved. So the devices of the project work on another computer too.

When both the folder and the project know a device, the newer state counts. To have a device new again, unload it.

The devices of a project are in one window at a time. **Open here** takes them away from another window of the program. Another program has to close them first.

### Without a window

`tools/TryDevices` is a small program for the same devices. Tests and scripts can use it, for it needs nothing but a console:

```
dotnet run --project tools/TryDevices -- project.knxproj
```

| | |
|---|---|
| `list` | The devices with their numbers, and what can be seen of them. A number stays the same, whatever address a device gets |
| `prog 2` | Presses the programming button of device 2 |
| `press 2 1 up` | Presses a button of device 2 for a moment: the first one, on the side for on. `down` is the other side, and a number behind it says for how many seconds: `press 2 1 up 2.5` |
| `set 2 7 01` | Gives a group object of the device a value, as if it was measured |
| `pace 10` | Makes lamps and blinds ten times faster |
| `quit` | Ends it. Nothing is kept: the next time the devices are new |

It prints every telegram, and everything that changes.

### The interface

It is a KNXnet/IP interface with four tunnels, and only this computer can come in. Bus monitors can come in beside the tunnels. They see every frame of the line with its acknowledgement. One that nobody acknowledges is sent four times, and they see it each time. So one program can load a device, while another one shows all of it. With `--open` the interface of `tools/TryDevices` is open for the network too. Nobody is asked there who they are.

If another program has the port 3671, such as another simulator, a free one is taken, and the app says which. Search does not find it then: type the address. Start the other program first, because one that starts later may hear nothing. Programs of the same user that share this port for KNXnet/IP Routing are not in the way.

## How a device knows what it is

Nobody has to describe products here, so those of every manufacturer work, if they are of the mask 07B0. A device takes from the bus what every device takes: the tables with its group objects, links and group addresses, and the memory with its parameters. A project tells what the numbers mean: the names and types of the group objects, and where a parameter is.

Each channel of a device is one thing. Its first group object with a type for switching, moving, dimming, brightness or scenes decides which:

| The channel | is |
|---|---|
| sends up and down (1.008), dimming (3.007), on and off (1.001) or a scene (17.001, 18.001) | a button. A short press switches, a long one dims. For blinds a long one moves and a short one stops. For scenes a short one calls it, and a long one stores it |
| takes up and down (1.008) | a blind. With an object for steps (1.007) it has slats too, and they turn before the blind moves |
| takes on and off, or dimming | a lamp. With an object for dimming or for a percentage it can be dimmed. When a parameter with "stair" in its name says a time, such as "3 seconds", the light goes out by itself |
| has anything else | values, each with a tile of its own. Those that the device sends can be set by hand, as a sensor would do it |

An object that can be read and takes nothing tells how something is. So a detector or a contact is no button, and its value can be set. What takes scenes and sends orders is a module for scenes. It has only its values here.

A device that is loaded with something else than the project has still works. It only has no names then.

Newer products also tell in their data what a channel is for. That would be more exact than the types, and is not used yet.

### Names and rooms

A lamp is somewhere else than its actuator, and the project does not say where. So the app looks how it is linked:

| | Where it is |
|---|---|
| A lamp or a blind | In the room that has a function with its group address, or else in the room of the button that sends to it, or else where its device is |
| A button or a value | Where its device is. If that is a cabinet, then in the room that has a function with its group address |

It is called what somebody has called the channel in the project, or else like the function, or else by what the names of its group addresses begin with: "Ceiling, on/off" and "Ceiling, status" are "Ceiling". Without all that it has the text of the manufacturer.

## How it is made

### The line

`src/Virtual/SixSeven.Virtual` needs nothing of the rest of SixSeven, and is built for .NET 10 and for .NET Framework 4.8.

| | |
|---|---|
| `Frame.cs` | A telegram, and the form in which interfaces pass it on (cEMI) |
| `Clock.cs` | The time of a line. One thing is done after another, so no device has to lock anything. Tests turn it by hand |
| `VirtualLine.cs` | The line. What one says all others hear, and who sends is told whether somebody has taken it |
| `VirtualDevice.cs` | A device of System B (mask 07B0): its address, its programming button, its program, what of it is kept, and in what it differs from the project |
| `VirtualDevice.Management.cs` | What loads and asks it: connections, properties, memory, load states, keys, restart and reset |
| `DeviceProgram.cs` | What the memory of a device makes of it: its group objects, their links and what people see of them |
| `GroupObject.cs`, `DataType.cs` | A group object with its flags, its group addresses and its value, and what its value means |
| `Thing.cs`, `Lamp.cs`, `Blind.cs`, `Button.cs` | What people see of a device |
| `DeviceInfo.cs` | What a project tells of a device |
| `AutomaticButton.cs` | Presses a programming button when somebody waits for it |
| `IpInterface.cs` | The way in over the network: KNXnet/IP over UDP, with an address for each who comes |

The behaviour comes from the standard, and from watching the bus while ETS has loaded devices. No other program was looked into.

The question for devices in programming mode does not say which device is meant. A person knows it from the program, and **Automatic programming mode** has to find it out. SixSeven tells the app which device it waits for, and also when it waits no more. The app and the download can be in different windows of the program. With ETS the app goes by what was on the line just before the question:

- Before a download ETS looks for the address that it is going to give. The device that the project has at this address is meant then. It does not matter whether nobody has the address yet, this device has it already, or a wrong one does.
- With **Overwrite Individual Address** ETS turns on the light of a device over the line, and that one is meant. When it has turned on several lights, because several new devices are at the same address, it is the device that the project has at the new address.
- When several addresses were tried, and only one of them is free, it is that one. When several are free, as in a line scan, nobody knows which one is meant, and nothing is pressed.
- When ETS takes the address out of a device, it looks for nobody before it asks. So nothing is pressed then either.

ETS asks again about every 3 seconds, and that is still for the same device. The next download of its queue begins with a new look for an address, but an unload with the address does not. So there is one thing that the app cannot tell apart: a download has failed because the address was in use, or somebody has canceled it, and the next in the queue takes the address out of another device. Then the light of the first device is still on, and this one answers. ETS ends the unload with an error. Do it once more.

A button is pressed once for each time that a program waits. What a person does with it after that counts, and the app does not press it again. A light that the app has switched on goes off again when the program waits no more or hangs up, or when nobody has asked for 10 seconds.

A device that is loaded becomes the device of the project that has this address, if it has the same application program. The one that was there before takes its part. So the project tells what the numbers of its group objects mean, wherever it was in the list before.

### The app

`src/Apps/VirtualDevices` is packed into `apps/VirtualDevices.etsapp` beside the program, with the library in it. It uses the SDK as every app does, and [our elements](extended.md). It asks the program itself only for what the SDK does not have: to notice changes of a project, and to hear which programming button is wanted and when none is wanted any more.

| | |
|---|---|
| `ProjectDevices.cs`, `ProjectNames.cs` | Read from a project what the devices have to know, and the names and rooms. They use only the SDK of ETS |
| `ProjectWatch.cs` | Follows the project. A large one is read a few devices at a time, so the window can be used meanwhile |
| `Simulation.cs`, `Pictures.cs` | The line with all its devices. It hands out pictures of them, and takes what a person does |
| `DeviceStore.cs` | Keeps what is loaded, in the folder and as a copy for the project |
| `ProjectData.cs` | What the app has in the project: its settings, and that copy |
| `Places.cs` | Finds a name and a room for each lamp |
| `DevicesView.xaml`, `Tiles.cs`, `Drawings.cs` | The window |
| `help` | The instructions, with their pictures and drawings. They are in the package, and the button **?** opens them |
| `projects` | The project that comes with the program. `projects.json` tells how many devices it has, and with which panels it opens the first time |

The program itself puts the project on the start page, see `BuiltInProjects.cs` in `src/Apps/WorkBench.Shell`.

There are two threads. The devices have the one of their clock, and the window has the one of the project. `Simulation` stands between them: nothing that one of them changes is seen by the other. The window gets at most 25 pictures in a second, and the next one only when it has shown the one before.

## What it lacks

- What the program of the manufacturer does. Times, logic and scenes in parameters are not known, apart from the time of a staircase light.
- Data Secure, and secure connections of KNXnet/IP. Connections over TCP, the extended search and routing.
- Couplers: all devices of a project are on one line, and only those of its first installation.
- Other masks than 07B0.
- Properties of the application, and functions of properties. Products that keep their parameters there cannot be loaded.
- The time that telegrams need on a line. A telegram is over at once, so the line is never busy, and nothing collides or gets lost. In a bus monitor the bus load says nothing.
- A way to put the project into all devices at once, without a download.
- When somebody else loads devices with SixSeven, such as an agent or another person in a [session](sessions.md), the app is not told which programming button is meant. Then **Automatic programming mode** presses nothing as a rule, and somebody has to click **Prog**. It is the same with **Unload Application and Address** of ETS.
- A device that was added and loaded, but not saved with the project, is still known here by its number. The program gives this number again. The next new device with it is new only if the app is open when it is added.
- Some channels have the text of their group objects for a name, because our SDK does not tell the names of the channels in modules.
- Rooms in the project that comes with the program. Its devices are only shown by device.

It does some things otherwise than some devices:

- After it was unloaded it says so when it is asked. There are devices that still say "loaded".
- 15.15.255 takes its address away by the programming button as well as by the serial number. There are devices that know only one of the two ways.
- By the standard a telegram for dimming has a step, and a lamp stops after that. Here it goes on until it is told to stop, because some buttons send only one telegram while they are held. `Lamp.GoesOn` changes that.

## Tests

| | |
|---|---|
| `tests/SixSeven.Virtual.Tests` | The library. It turns the clock by hand and needs no patience. One class loads a device over the network with the loader of SixSeven, as in [loading.md](loading.md) |
| `tests/SixSeven.VirtualDevices.Tests` | The app, with the project of a small house and with the one that comes with the program. The tables of the instructions are compared with that project |
| `tests/SixSeven.Host.Tests`, `tests/SixSeven.Terminal.Tests` | The app within the program: in a window, where its devices are loaded from the menu, and in a terminal. Four tests do what the instructions tell, and look for every word that these have from the window: `The_first_steps_are_as_the_help_of_the_app_tells_them`, `Downloads_and_setup_are_as_the_help_of_the_app_tells_them`, `Mistakes_are_put_right_as_the_help_of_the_app_tells_it` and `A_download_is_watched_as_the_help_of_the_app_tells_it`. With a folder in the variable `SIXSEVEN_WORKBENCH_SHOTS` they write the pictures there, with twice as many dots as the window has |

On 27 December 2026 the 17 devices of a project with the products of KNX Virtual were loaded into the app, once by SixSeven and once by ETS 6.3. ETS compared them after that and found no differences. Buttons, lamps, blinds and a staircase light worked, and the group monitor of ETS saw what they said.

Later the devices got serial numbers of their own, began without an address, and refused the program of another product. On 29 December 2026 ETS 6.3 did all of it again with the released version 0.0.3: each kind of download and unload, comparisons, both monitors, the line scan and the diagnostics, and also wrong buttons, two lights and canceled downloads. The devices answered as they should. **Automatic programming mode** had two faults with ETS. It did not press the button of a device that has its address already, and with **Overwrite Individual Address** it pressed that of another device. Both are repaired. That was checked with the telegrams that were recorded on that day, and then in ETS once more: with new devices, with one and with two devices that had their addresses already, with **Overwrite Individual Address** for each of two devices, and with a download that was begun right after another one was canceled.
