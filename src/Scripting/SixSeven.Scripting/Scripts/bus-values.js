/**
 * @name Bus: read group values
 * Reads the value of each group address in a group and lists the values in a table. Read-only.
 * @param {string} group - Group, for example 2 or 2/1, or its name
 */

const rows = project.group(params.group).allAddresses.map(a => ({ address: a.address, name: a.name, type: a.dpt, value: bus.read(a) }));
table(rows);
save("values.csv", csv.stringify(rows));
const silent = rows.filter(r => r.value === null).length;
return `${rows.length - silent} of ${rows.length} group addresses responded.`;
