/**
 * @name Bus: values of a group
 * Asks for the value of each group address in a group and shows them in a table. It only asks, and changes nothing.
 * @param {string} group - The group, as 2 or 2/1; its name is good too
 */

const rows = project.group(params.group).allAddresses.map(a => ({ address: a.address, name: a.name, type: a.dpt, value: bus.read(a) }));
table(rows);
save("values.csv", csv.stringify(rows));
const silent = rows.filter(r => r.value === null).length;
return `${rows.length - silent} of ${rows.length} have answered.`;
