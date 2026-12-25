/**
 * @name Bus: devices on a line
 * Looks which devices answer on a line, and compares them with the project.
 * It only asks, and changes nothing. A whole line takes some minutes; only the planned devices are much faster.
 * @param {string} line="1.1" - The line
 * @param {boolean} all=false - Look for unknown devices too, at all 256 addresses
 */

const line = project.line(params.line);
const planned = line.devices.filter(d => d.address);
const found = bus.scan(params.all ? line : planned.map(d => d.address));

const missing = planned.filter(d => !found.some(f => f.address === d.address));
const unknown = found.filter(f => !f.device);
const rows = [
  ...found.map(f => ({ address: f.address, state: f.device ? "there" : "not in the project", device: f.device ? f.device.name || f.device.product : "", mask: f.mask })),
  ...missing.map(d => ({ address: d.address, state: "does not answer", device: d.name || d.product, mask: "" })),
];
table(rows.sort((a, b) => a.address.localeCompare(b.address, "en", { numeric: true })));
for (const d of missing) warn(`${d} does not answer.`);
return `${found.length} devices answer, ${missing.length} do not, ${unknown.length} are not in the project.`;
