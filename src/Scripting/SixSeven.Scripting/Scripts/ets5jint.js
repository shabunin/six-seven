// The functions of the app Ets5jint of 2021, written with the objects of today. Scripts for it go on working.
// In strict mode something that is missing stops the script; otherwise it is made, or null comes back.
"use strict";

var __strict = true;
function setStrictMode(value) { __strict = Boolean(value); }
function __missing(message) { if (__strict) throw new Error(message); return null; }

function clear() {}
function alert(message, title) { log(title === undefined ? message : `${title}: ${message}`); }
function writeln(value) { log(value); }

const __range = g => ({ id: g.id, name: g.name, address: String(g.number), description: g.description });
const __address = a => ({
  id: a.id, address_ushort: a.number, address_string: a.address, address_str: a.address, name: a.name, description: a.description, datapoint_type: a.dpt,
});
const __device = d => ({
  id: d.id, address_ushort: d.address === null ? null : d.address.split(".").reduce((all, part, i) => all | part << [12, 8, 0][i], 0), address_string: d.address,
  name: d.name || d.product, description: d.description, building: d.space ? d.space.name : null,
});

function getMainGroups() { return project.groups.map(__range); }
function getMiddleGroups(main) { const g = project.findGroup(String(main)); return g ? g.groups.map(__range) : __missing("Main group doesn't exist"); }
function getGroupAddresses(middle) { const g = project.findGroup(String(middle)); return g ? g.addresses.map(__address) : __missing("Middle group doesn't exist"); }
function getAllGroupAddresses() { return project.addresses.map(__address); }
function getGroupAddressInfo(address) { const a = project.findAddress(String(address)); return a ? __address(a) : __missing("Group address doesn't exist"); }

function __createGroup(address, name, what) {
  const known = project.findGroup(String(address));
  if (known) { if (__strict) throw new Error(`${what} already exists`); known.name = name; return __range(known); }
  const main = String(address).split("/");
  if (__strict && main.length > 1 && !project.findGroup(main[0])) throw new Error("Main group doesn't exist");
  return __range(project.ensureGroup(String(address), name));
}
function createMainGroup(address, name) { return __createGroup(address, name, "Main group"); }
function createMiddleGroup(address, name) { return __createGroup(address, name, "Middle group"); }
function createGroupAddress(address, name) {
  const known = project.findAddress(String(address));
  if (known) { if (__strict) throw new Error("Group address already exists"); known.name = name; return __address(known); }
  if (__strict && !project.findGroup(String(address).split("/").slice(0, -1).join("/"))) throw new Error("Middle group doesn't exist");
  return __address(project.addAddress(String(address), name));
}
function removeMainGroup(address) { const g = project.findGroup(String(address)); if (g) g.remove(); else __missing("Main group doesn't exist"); }
function removeMiddleGroup(address) { const g = project.findGroup(String(address)); if (g) g.remove(); else __missing("Middle group doesn't exist"); }
function removeGroupAddress(address) { const a = project.findAddress(String(address)); if (a) a.remove(); else __missing("Group address doesn't exist"); }

function getAreas() { return project.areas.map(a => ({ id: a.id, name: a.name, address: a.address, description: a.description })); }
function getLines(area) { const a = project.findArea(String(area)); return a ? a.lines.map(l => ({ id: l.id, name: l.name, address: l.address, description: l.description })) : __missing("Area doesn't exist"); }
function getDevices(line) { const l = project.findLine(String(line)); return l ? l.devices.map(__device) : __missing("Line doesn't exist"); }
function getAllDevices() { return project.devices.map(__device); }
function getDeviceInfo(address) {
  const d = project.findDevice(String(address));
  if (!d) return __missing("Device doesn't exist");
  return {
    id: d.id, name: d.name || d.product, description: d.description, address: d.address,
    communication_objects: d.objects.map(o => ({
      id: o.id, name: o.name, number: o.number, text: o.text, description: o.description, communication: o.communication, read: o.read, write: o.write,
      transmit: o.transmit, update: o.update, read_on_init: o.readOnInit, links: o.links.map(a => a.address),
    })),
  };
}
function getDeviceParameters(address) {
  const d = project.findDevice(String(address));
  return d ? d.allParameters.map(p => ({ active: p.isActive, id: p.id, name: p.name, value_type: p.kind, value: p.value })) : __missing("Device doesn't exist");
}
function setDeviceParameter(address, id, value) {
  const d = project.findDevice(String(address));
  if (!d) return __missing("Device doesn't exist");
  const p = d.allParameters.find(p => p.id === id || p.name === id || p.internalName === id);
  if (!p) return __missing("Parameter doesn't exist");
  p.value = value;
}
function __ends(device, number, address) {
  const d = project.findDevice(String(device));
  if (!d) return __missing("Device doesn't exist");
  const o = d.findObject(number);
  if (!o) return __missing("Communication object doesn't exist");
  const a = project.findAddress(String(address));
  return a ? [o, a] : __missing("Group address doesn't exist");
}
function link(device, number, address) { const ends = __ends(device, number, address); if (ends) ends[0].link(ends[1]); }
function unlink(device, number, address) { const ends = __ends(device, number, address); if (ends) ends[0].unlink(ends[1]); }
