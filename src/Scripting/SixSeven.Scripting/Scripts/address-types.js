/**
 * @name Assign data types to group addresses
 * Assigns a data type to each group address without one, if all linked group objects have the same type.
 * Lists the other group addresses without a data type.
 */

const open = [];
for (const address of project.addresses.filter(a => !a.dpt)) {
  const types = [...new Set(address.objects.map(o => o.dpt).filter(Boolean))];
  // "1" stands for any of 1 bit: an exact type says more.
  const exact = types.filter(t => t.includes("."));
  if (exact.length === 1) address.dpt = exact[0];
  else open.push({ address: address.address, name: address.name, size: address.size, types: types.join(", ") });
}

if (open.length > 0) {
  warn(`${open.length} group addresses without a data type:`);
  table(open);
}
