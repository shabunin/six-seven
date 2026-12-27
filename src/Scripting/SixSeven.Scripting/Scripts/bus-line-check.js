/**
 * @name Bus: line scan
 * Searches for devices on a line and compares them with the project. Read-only.
 * A scan of the whole line takes some minutes. A scan of the planned devices is much faster.
 * @param {string} line="1.1" - Line
 * @param {boolean} all=false - Scan all 256 addresses to find unknown devices
 */

const line = project.line(params.line);
const planned = line.devices.filter(d => d.address);
const found = bus.scan(params.all ? line : planned.map(d => d.address));

const missing = planned.filter(d => !found.some(f => f.address === d.address));
const unknown = found.filter(f => !f.device);
const rows = [
  ...found.map(f => ({ address: f.address, state: f.device ? "found" : "not in the project", device: f.device ? f.device.name || f.device.product : "", mask: f.mask })),
  ...missing.map(d => ({ address: d.address, state: "no response", device: d.name || d.product, mask: "" })),
];
table(rows.sort((a, b) => a.address.localeCompare(b.address, "en", { numeric: true })));
for (const d of missing) warn(`${d} does not respond.`);
return `Responding: ${found.length}, not responding: ${missing.length}, not in the project: ${unknown.length}.`;
