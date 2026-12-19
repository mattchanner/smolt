// Higher-order functions: map, filter and reduce with lambdas over 100,000 items, five times.
function run() {
    const xs = Array.from({ length: 100000 }, (_, i) => i);
    let total = 0;
    for (let round = 0; round < 5; round++) {
        total += xs.map(x => x * 2).filter(x => x % 3 == 0).reduce((a, b) => a + b, 0);
    }
    return total;
}
