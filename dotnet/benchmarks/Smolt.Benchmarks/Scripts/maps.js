// Keyed lookups: 100,000 string keys set, then read back. (A plain object: Jint is faster
// with one here than with a Map.)
function run() {
    const m = {};
    for (let i = 0; i < 100000; i++) {
        m["k" + i] = i;
    }
    let total = 0;
    for (let i = 0; i < 100000; i++) {
        total += m["k" + i];
    }
    return total;
}
