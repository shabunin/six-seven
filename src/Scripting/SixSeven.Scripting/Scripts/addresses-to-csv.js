/**
 * @name Group addresses to a table
 * Writes all group addresses into a CSV file, with their groups, types and devices.
 * @param {";"|","} separator=";" - What is between the columns
 */

const rows = project.addresses.map(a => ({
  address: a.address, name: a.name, type: a.dpt, group: a.group.path, description: a.description, comment: a.comment,
  devices: a.devices.map(d => d.address).join(" "),
}));
save(`${project.name} addresses.csv`, csv.stringify(rows, null, params.separator));
return `${rows.length} group addresses`;
