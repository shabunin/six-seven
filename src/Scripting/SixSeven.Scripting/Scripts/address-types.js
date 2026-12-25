/**
 * @name Types for group addresses
 * Gives a datapoint type to each group address that has none, when the linked group objects all have the same.
 * It lists those that a person has to look at.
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
  warn(`${open.length} addresses are left without a type:`);
  table(open);
}
