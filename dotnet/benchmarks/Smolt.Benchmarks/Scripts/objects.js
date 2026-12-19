// Classes: 300,000 instances made, with field reads and method calls.
class Vec {
    constructor(x, y) {
        this.x = x;
        this.y = y;
    }

    add(other) {
        return new Vec(this.x + other.x, this.y + other.y);
    }

    lengthSquared() {
        return this.x * this.x + this.y * this.y;
    }
}

function run() {
    let v = new Vec(0, 0);
    const step = new Vec(1, 2);
    for (let i = 0; i < 300000; i++) {
        v = v.add(step);
    }
    return v.lengthSquared();
}
