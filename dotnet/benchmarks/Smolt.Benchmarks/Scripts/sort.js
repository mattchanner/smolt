// Sorting records: 50,000 objects sorted by a field (both sorts are stable), then a checksum of
// the order.
function run() {
    const records = [];
    let x = 1;
    for (let i = 0; i < 50000; i++) {
        x = (x * 75 + 74) % 65537;
        records.push({ id: i, score: x % 1000 });
    }
    records.sort((a, b) => a.score - b.score);
    let check = 0;
    for (let i = 0; i < 1000; i++) {
        check = (check * 31 + records[i * 50].id) % 1000000007;
    }
    return check;
}
