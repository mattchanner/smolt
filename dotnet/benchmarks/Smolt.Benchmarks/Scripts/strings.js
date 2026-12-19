// Text building and splitting: 50,000 CSV-like lines made with interpolation, joined, split
// back into lines and fields.
function run() {
    const lines = [];
    for (let i = 0; i < 50000; i++) {
        lines.push(`${i},item-${i},${i * 3}`);
    }
    const text = lines.join("\n");
    let total = 0;
    for (const line of text.split("\n")) {
        const fields = line.split(",");
        total += fields[1].length + Number(fields[2]);
    }
    return total;
}
