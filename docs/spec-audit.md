# How well the program follows the KNX specifications

State of 2026-12-21, code of commit `80d115c`. Only the management client is looked at: the side that talks to
devices. No hardware was used.

**Since then**, on the same day, these were repaired: [Data Secure](#data-secure-after-the-repair), the
[couplers](#couplers-after-the-repair) and the [connections](#connections-after-the-repair). The other tables of this
report still show the state before that. No real secured device and no real coupler was tried.

**In short, before the repair: no, not fully.** Ordinary traffic on the bus followed the specifications well. Data
Secure did not: it could not talk to a real device. Couplers could not be loaded, and the filter table of an area
coupler was computed wrong.

## How it was checked

| Mark | Meaning |
|---|---|
| run | Our code was run, and the result compared with the specification |
| read | Our code and the specification were read side by side, nothing was run |

Data Secure was run against the four worked examples of the specification (Application Layer, annex C.1.1 to C.1.4).
A small independent version, written from the text only, gives all four results. Ours gives none of them. Our own tests
pass all the same, because there both sides of the talk are our code.

## The most serious findings

| # | Finding | Effect | Checked |
|---|---|---|---|
| 1 | Frames of Data Secure are encrypted and signed in another way | No secured telegram is understood, in either direction | run |
| 2 | The sync of Data Secure has another format | A secured talk cannot begin | run |
| 3 | The tables for secure commissioning have other formats, and the order of the steps differs | A device could not be made secure, even with 1 and 2 repaired | read |
| 4 | Couplers are refused before anything is written | No download for `0912`, `091A`, `2920` | run |
| 5 | The filter table of an area coupler leaves out its own main line | Telegrams are blocked that have to pass, and others pass that need not | run |
| 6 | A connection is given up without telling the interface | A tunnel can stay taken for a while | read |
| 7 | A load state is waited for about 3 s, not 30 s | A slow device can fail with no real error | read |

## Data Secure

Documents: Application Layer v02.01.01, Resources v01.10.01, Configuration Procedures v02.01.01.
Code: `DataSecure.cs`, `BusDevice.cs`, `SecurityCommissioning.cs`, `DeviceJob.cs`.

### Frames and sync

| Topic | Specification | Ours | Checked |
|---|---|---|---|
| First block (5.1.3.2) | the octet of the address type has only the address type and the extended format | `0x10` is added | run |
| Counter block (5.1.3.2) | octets 10 to 13 are zero, octet 14 is 1 | they repeat the first block | run |
| Key stream (annex A, B) | the payload uses what is left of the first key block, then the next ones | the payload begins with the next block | run |
| Sync request (5.3.2) | control field `92h`, serial number, encrypted challenge, 25 octets | `82h`, no serial number, plain challenge, 19 octets | run |
| Sync response (5.3.2) | control field `93h`, challenge mixed with a random number, both numbers encrypted | `83h`, another layout; the right one is not opened | run |
| Room in a frame | 13 octets are added | 11 are counted | run |
| End of the sequence numbers (5.3.1) | sending stops | the number begins again | read |
| Sync and the own number (5.3.1) | a sync does not use up a number | it does | read |
| Own number after a restart | goes on | is in memory only; begins at 1 or with the number of the keyring | read |
| Check for old frames (5.3.1) | one number for each sender | one for each sender, group and target | read |
| Repeated telegram | the same secured telegram again | secured again with a new number | read |

### Commissioning

| Topic | Specification | Ours | Checked |
|---|---|---|---|
| Group keys, property 53 (Resources 6.3) | 18 octets: index of the group address and key, sorted | 16 octets: the key only | read |
| Senders, property 54 | 8 octets: address and last number, sorted | 2 octets: the address only | read |
| Keys between two devices, property 52 | 20 octets: index, key, roles | used as a second place for the tool key | read |
| Security mode, property 51 | a function property | a plain write of a property | read |
| Load state of the security object, property 5 | unload, load, complete; tables count only when loaded | not used | read |
| Flags of the group objects, property 61 | by the number of the object | by the order in the project; old entries stay | read |
| Answer to the new tool key | is already secured with the new key | expected with the old key | read |
| Order (Configuration Procedures 1.5) | sync by serial number, address, connection, security mode, tool key, restart | address, serial number and restart are plain | read |
| Tool key | only with authentication and encryption | the same | read |

### Data Secure after the repair

Findings 1, 2 and 3 are repaired.

| Checked with | Result |
|---|---|
| The four worked examples of the specification | all right, now part of our tests |
| Two recorded secure downloads of the original tool into a simulated device (open project bussard, MIT) | our code opens all 101 secured telegrams, and both syncs of each. The order and the formats of the security tables are the ones we send |
| Virtual device with the rules of the specification | secured from new, loaded, given another address by serial number and by button; one with a foreign key is left alone |
| Devices of another program: vKNX 0.17.5 (Apache-2.0, on Calimero), a secured switch actuator and a secured push button, over a KNXnet/IP tunnel | secured from new, loaded, compared, loaded again in parts, moved to another address by serial number. A press of the button switches the actuator with a secured telegram. A plain telegram does nothing, and with a wrong tool key the device does not answer |
| Real devices | **not tried** |

What to know:

- The load state of the security object is told as a function (Application Layer, 3.4.8.4), as in the recordings. If a device refuses that, it is written as a property.
- A device is secured only when the project has a tool key for it.
- A device that does not answer to its key is asked for its serial number without one. In the master data this property has the access policy `3FF/0CC`: while a device is not secured everybody may read it, and afterwards only those who have a key. So a device that tells it takes the other questions without a key too. The mask does not show this: the data do not say whether a secured device still tells it to everybody.
- Our own sequence number begins with the time since 5 January 2018, so nothing has to be kept between two runs.

Found with vKNX and repaired:

- An acknowledgement was taken for a device. A line coupler acknowledges for all that is behind it, and some interfaces confirm everything. An address could look taken that was free. Now other addresses of the line are tried too: when those are acknowledged as well, it counts for nothing.
- A device says nothing for a second after it has answered a sync. When it is given an address by serial number it was asked only once, and then the keys were blamed. Now it is asked three times.
- Each connection made two syncs, which took a second more. Now it makes one.

Not ours: vKNX sometimes sends a sync answer that lacks one byte, when byte 8 of the telegram is zero (2 of 60 answers). Its signature is wrong then, and we refuse it.

vKNX takes secured group telegrams of ours although we are not in its list of senders. That does not close the first open point below.

Still open:

- Secured telegrams of our own to a group are taken only by devices that list our address as a sender. We are not in that list.
- Comparing a device with the project does not look at its security tables.
- Keys between two devices (property 52) are not written.
- Security is not turned off again from here.

## Couplers

Documents: Resources v01.10.01 (4.5, 5.2, 5.3), Configuration Procedures v02.01.01 (3.10 to 3.12), Coupler Model 2.0.
Code: `DownloadPlan.cs`, `FilterTable.cs`.

| Topic | Specification | Ours | Checked |
|---|---|---|---|
| Steps of `0912` and `091A` | the master data have them: unload, load, properties, clear the table, write it, complete | refused: steps to merge and to clear the table are not known. All 22 such couplers in local project copies are refused | run |
| Steps of `2920` | the procedure for a whole download has another name than in other System B devices | refused: the procedure is not found | run |
| Place of the table, `0912` and `091A` | begins at `0200h` | the plan has address 0. It is not reached today, because the coupler is refused first. It has to be right before 4 is repaired | read |
| Place of the table, `2920` | told by a property; ordinary memory services | the services of the old couplers | read |
| Clearing | the whole table is cleared first | not cleared, and only the first part is written: old entries would stay | read |
| Area coupler, devices on `A.0.x` | belong to its inner side | are counted as outside | run |
| Order of the bits | octet = address / 8, bit = the rest | the same | read |
| Security of routed telegrams (AN192) | properties of their own | missing | read |

Two cases were run for the area coupler `1.0.0`. An address used by `1.0.5` and in area 2 has to pass, and does not.
An address used only by `1.0.5` and `1.3.1` need not pass, and does.

### Couplers after the repair

Findings 4 and 5 are repaired: `0911`, `0912`, `091A` and `2920` are loaded, in the old way and in the new one. `0910` goes the same way, but no test has it.

| Checked with | Result |
|---|---|
| A small house on virtual lines: two areas, five couplers. The virtual couplers pass telegrams on by the rules of the specification | loaded, compared, loaded in parts, unloaded. After that each telegram comes to the lines where it is needed, and to no other. This is part of our tests |
| The same tests with the old mistakes put back | 11 and 15 of the 25 tests fail, so they do notice them |
| Couplers of another program: vKNX 0.17.5 with three lines and two couplers (`0912`, the new way), over a KNXnet/IP tunnel | loaded, compared, loaded in parts, unloaded. Six devices behind them were loaded through them, two of these secured. Telegrams pass, and stop, as the project says |
| Plans for local project copies | all 22 couplers have a plan now (18 `0912`, 4 `091A`); none had before |
| Real couplers | **not tried** |

Found on the way and repaired:

- `Occurrence` in the KNX data counts from 0. We counted from 1. The table of a `2920` would have gone to the wrong side.
- Parameters that fill only some bits of a property were refused.
- When a part of a coupler was to be loaded, and all had to be loaded instead, it got an empty filter table. It would have stopped all telegrams. vKNX has shown this.
- Whoever links a group address on one line may need a coupler to be loaded again. These couplers are marked now.

Still open:

- Couplers of the old way cannot be unloaded: the KNX data have no steps for it.
- The memory of a `2920` above 64 KB is written with the extended memory services. The specification names those for user memory.
- For a `2920` it is not checked whether another program has loaded it in the meantime.
- The IP settings of a router (`091A`) were not loaded. They are now, by clauses 2.7 and 3.11 of Configuration Procedures. This was checked with virtual devices only: vKNX has no routers, and no real one was tried. Two of the four `091A` in the local project copies have such settings; the product data of the other two do not ask for them.
- The key for secure routing is written into routers, by clause 2.3.1 of KNX IP Secure. This was checked with virtual devices only. The passwords for secure tunnelling and secure device management are not written into devices.
- Group addresses that are added to a line by hand count only for the coupler of that line, not for the area couplers above.
- The security of routed telegrams (AN192) is missing.

## KNXnet/IP

Documents: Core v01.06.02, Tunnelling v01.07.01, Routing v01.05.02, KNX IP Secure v01.01.02.
Code: `KnxIp.cs`, `Links.cs`, `IpSecure.cs`. All read, not run. Secure tunnelling worked on real hardware earlier.

| Topic | Specification | Ours |
|---|---|---|
| Search, description, connect, tunnel, routing | - | the same, also the extended search and TCP |
| Heartbeat | every 60 s; repeated three times, also after an error | every 45 s; three tries in all, ends at the first error |
| No or a bad acknowledgement (Tunnelling 2.6) | repeat once, then send a disconnect request | no repeat after an error status, and no disconnect request |
| Busy router | wait the time told, plus a random time, then go on slowly | waits the time told only |
| Lost messages of a router | a notice is sent | ignored |
| Timer of secure routing (IP Secure 2.2.2.3) | time keeper and followers, random waiting, saved timer | simpler: begins at 1, takes the first signed timer, a fixed notice every 10 s |
| Tunnelling features, device management connection, remote configuration, system broadcast | described | missing |

### Connections after the repair

Findings 6 and 7 are repaired, and the first three differences of the table above. All of it is tested with a virtual interface.

- The interface is asked every 60 s whether the connection lives. After an error or no answer it is asked three times more.
- A telegram that the interface refuses is sent once more, as one without an answer is.
- When we give up a connection, we tell the interface. Its tunnel is free again at once.
- After a busy router there is a random time to wait too, and it grows when routers are busy often.
- A load state has 30 s. A device that needs 3.5 s failed before.
- The management of an interface is asked for one thing, right after the tunnel is opened: how long telegrams it takes. The rest of the device management connection is still missing.

## Telegrams and transport

Documents: EMI v01.04.02, Transport Layer v01.02.03 with AN210, Application Layer v02.01.01.
Code: `Telegram.cs`, `BusDevice.cs`. The service numbers were compared by a script, the rest was read.

| Topic | Result |
|---|---|
| Service numbers | all 68 of ours are right |
| Services we do not have | info report of a property, writing single bits of memory, status of a router, links, properties of groups, file stream. Several are old or not for this kind of tool |
| Frames (cEMI) | right, also the choice between standard and extended |
| Connections | right: 3 s, 3 repeats, 6 s, wrong and repeated numbers. A device that has never answered is asked only once. ETS does it so, and nobody waits 12 s for one that is not there |
| System broadcast | never sent. It matters for radio and powerline only |
| Analog value, channels from 8 | the answer is not recognised |

## Management and downloads

Documents: Management Procedures v02.01.02, Resources v01.10.01. Read, not run.

| Topic | Result |
|---|---|
| Address by programming button and by serial number | right |
| Restart and master reset | right |
| Load events and states | right |
| Waiting for a load state (Resources 4.23.2) | at least 30 s are asked for; ours looks 30 times, 100 ms apart |
| Domain address for radio and powerline | only partly there |

## Datapoint types

Document: Datapoint Types v02.02.01. Code: `BusValues.cs`. Run with a full copy of the master data.

The formats come from the master data, not from our code. In the 350 subtypes there, 335 give the same bytes back when a
value of zeros is shown and sent again. Most of the other 15 do not allow zeros, or have texts with commas.

| Topic | Result |
|---|---|
| Common types: 1, 3, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 28, 232 | sample values right |
| Year of a date (11.001) | right: 1990 to 2089 |
| 8.010 with `7FFFh` | means "invalid"; ours shows 327.67 % |
| 64-bit numbers (29.xxx) | not exact above 2^53 when sent |
| Date and time (19.001) | the fault flag is not shown; 24:45:30 is shown, though it is not valid |
| Some types with texts that have commas (229, 241) | are shown, but the same text cannot be sent again |
| Subtypes in the specification | about 120 are not in the master data we used, so they have no format |

## Not checked

- anything on real devices;
- the device side, the physical layers, KNX IoT;
- the keyring file against its description;
- every old mask version, step by step;
- the download of ordinary devices against the procedures of each mask.

## Order of repair

1. Data Secure frames and sync, with the four examples of the specification as tests. Done.
2. Secure commissioning: done. A trial on a real device: open.
3. The area coupler and the procedures of the couplers: done. A trial on a real coupler: open.
4. Disconnect requests, repeats and the 30 s for load states: done.
5. The small things in the datapoint types.
