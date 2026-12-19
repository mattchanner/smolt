// Arithmetic, local variables and loop control: 3 million passes.
function run() {
    let sum = 0;
    for (let i = 0; i < 2000000; i++) {
        if (i % 3 == 0) continue;
        sum = sum + i * 2 - 1;
    }
    let j = 0;
    while (true) {
        j++;
        if (j >= 1000000) break;
    }
    return sum + j;
}
