// JSON: parse 2,000 orders (the host sets `input`), total the larger lines, and write the
// larger orders back out.
function run() {
    const orders = JSON.parse(input);
    let total = 0;
    const large = [];
    for (const order of orders) {
        let sum = 0;
        for (const line of order.lines) {
            if (line.qty > 2) sum += line.price * line.qty;
        }
        if (sum > 500) large.push({ id: order.id, customer: order.customer, sum: sum });
        total += sum;
    }
    return total + JSON.stringify(large).length;
}
