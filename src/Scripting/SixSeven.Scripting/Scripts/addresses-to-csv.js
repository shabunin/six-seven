/**
 * @name Export group addresses (CSV)
 * Writes all group addresses with their groups, data types and devices to a CSV file.
 * @param {";"|","} separator=";" - Column separator
 */

const rows = project.addresses.map(a => ({
  address: a.address, name: a.name, type: a.dpt, group: a.group.path, description: a.description, comment: a.comment,
  devices: a.devices.map(d => d.address).join(" "),
}));
save(`${project.name} addresses.csv`, csv.stringify(rows, null, params.separator));
return `${rows.length} group addresses`;
