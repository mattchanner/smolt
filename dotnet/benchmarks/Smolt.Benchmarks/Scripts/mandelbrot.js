// Fractional arithmetic: points of a 100 x 100 grid in the Mandelbrot set, up to 50 steps each.
function run() {
    const size = 100;
    let inside = 0;
    for (let py = 0; py < size; py++) {
        const ci = py * 2.0 / size - 1.0;
        for (let px = 0; px < size; px++) {
            const cr = px * 3.0 / size - 2.0;
            let zr = 0.0;
            let zi = 0.0;
            let i = 0;
            while (i < 50 && zr * zr + zi * zi <= 4.0) {
                const t = zr * zr - zi * zi + cr;
                zi = 2.0 * zr * zi + ci;
                zr = t;
                i++;
            }
            if (i == 50) inside++;
        }
    }
    return inside;
}
