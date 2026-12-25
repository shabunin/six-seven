/**
 * @name Objects without a group address
 * Lists the group objects that are linked to nothing, device by device.
 * @param {string} [line] - Only this line, as 1.1
 */

const devices = params.line ? project.line(params.line).devices : project.devices;
const rows = devices.flatMap(d => d.objects.filter(o => !o.isLinked).map(o => ({
  device: d.address, name: d.name || d.product, object: o.number, text: o.text, function: o.function, size: o.size,
})));

if (rows.length === 0) log("Every group object has a group address.");
else {
  table(rows);
  save("unlinked objects.csv", csv.stringify(rows));
}
return `${rows.length} of ${devices.flatMap(d => d.objects).length} group objects are linked to nothing.`;
