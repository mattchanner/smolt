# Classes

[Documentation](../README.md) > Language reference

```js
class Shape {
    // 'init' runs when an instance is made
    init(name) {
        self.name = name
    }

    describe() {
        let area = self.area()
        return "${self.name}: area ${area}"
    }
}

// '<' inherits
class Circle < Shape {
    init(radius) {
        // 'base.init' calls Shape's init
        base.init("Circle")
        self.radius = radius
    }

    area() {
        return Math.PI * self.radius ** 2
    }
}

let c = Circle(2)
print(c.describe())
// a method taken from an instance keeps its
// 'self'
let describe = c.describe
```

Calling a class makes an instance. Fields are created by assigning to them, on `self` or from outside, at any time. A field hides a method with the same name, but not a getter or setter (see below).

A class can also declare its fields in its body, so its shape is written in one place:

```js
class Account {
    owner: string
    balance = 0
    history = []

    init(owner) {
        self.owner = owner
    }

    deposit(n) {
        self.balance += n
        self.history.add(n)
    }
}
```

- Each field is `name = value`, `name: hint = value` or `name: hint` (which starts as `nil`), one
  a line or separated by `;`.
- The values are worked out for each new instance, in order, before `init` runs, so every
  instance gets a list of its own. A value may use `self`, the fields before it and methods.
- A subclass's instances get the superclass's fields first, then its own, so a subclass can give a
  field another starting value; `init` can change any of them.
- A field can't share its name with a method, getter or setter of its class, or be declared
  twice, and there are no static fields: use a static getter for a value that belongs to the
  class.
- The editor uses the declarations for completion, hover, go to definition and the outline, and
  warns when a value doesn't fit its hint. Fields can still be added by assigning them anywhere.

`is` tests whether a value is an instance of a class or of a class that inherits from it: with `class Circle < Shape`, `Circle(1) is Shape` is true, and `3 is Shape` is false. It works the same for a .NET type the host has added with `AddType` (see [Embedding](../embedding.md#types-scripts-can-create)). The right side may also name a built-in kind of value, as a [type hint](functions.md) does: `x is number`, `string`, `boolean`, `list`, `set`, `map`, `function`, `generator`, `any` or `nil`. These names always mean the type there, even where a variable has the same name, and only `nil` is `nil` (`nil is number` is false). To test that a value is *not* of a class, write `!(x is Shape)`.

Two instances are `==` only when they are the same instance, unless the class has an
`equals(other)` method, which `==`, `!=`, `in`, `indexOf` and comparing lists then use. A class
with `equals` needs `hash()` too, returning a number that is the same for equal instances, before
its instances can be set items or map keys ("Point has equals() but no hash(), so it can't be a
set item or map key.").

```js
class Point {
    init(x, y) {
        self.x = x
        self.y = y
    }

    equals(other) {
        return other is Point
            and self.x == other.x
            and self.y == other.y
    }

    hash() {
        return self.x * 31 + self.y
    }
}
print(Point(1, 2) == Point(1, 2))  // true
let points = [Point(1, 2), Point(1, 2)]
print(Set(points).count)           // 1
```

### Ordering

Instances can't be compared with `<` unless their class has a `compare(other)` method, returning
a negative number when `self` comes first, `0` when neither does and a positive number when
`other` does. Then `<`, `<=`, `>` and `>=` use it, and so do a list's `sort()`, `min()` and
`max()`. It is found on either side, so `5 < Money(7)` calls `Money(7).compare(5)` and turns
the answer round. `==` still uses `equals`.

```js
class Version {
    init(major, minor) {
        self.major = major
        self.minor = minor
    }

    compare(other) {
        return self.major != other.major
            ? self.major - other.major
            : self.minor - other.minor
    }

    toString() {
        return "${self.major}.${self.minor}"
    }
}
// true
print(Version(1, 10) > Version(1, 9))
let old = Version(1, 9)
let versions = [Version(2, 0), old]
// [1.9, 2.0]
print(versions.sort())
```

A field, method, getter, setter or static method whose name starts with `_` (other than `_`
itself) is private: only code written inside the class, or a class that inherits from it, may
use it, on any instance of that class. Anywhere else it is an error ("'_balance' is private to
Account."), which the editor shows as you type when it knows the class, and completion, `dir` and
`help` leave such members out. So a setter can guard a field that nothing else can write:

```js
class Account {
    init() {
        self._balance = 0
    }

    balance {
        return self._balance
    }

    set balance(n) {
        if (n < 0) throw "No overdrafts"
        self._balance = n
    }
}
let a = Account()
a.balance = 10   // runs the setter
// an error: private to Account
a._balance = -5
```

An instance prints as `Point instance` unless its class (or one it inherits from) has a
`toString()` method, whose result `print`, `str`, `"${p}"`, `+` with a string and the printed
form of lists, sets and maps then use. It must return a string. The debugger's Variables panel
still shows the class's name and fields, as it can't run script code while the script is paused.

```js
class Point {
    init(x, y) {
        self.x = x
        self.y = y
    }

    toString() {
        return "(${self.x}, ${self.y})"
    }
}
// [(1, 2), (3, 4)]
print([Point(1, 2), Point(3, 4)])
```

A method marked `static` belongs to the class rather than its instances, and a method written without parentheses is a getter, which runs when its property is read:

```js
class Temperature {
    init(celsius) {
        self.celsius = celsius
    }

    // in a static method, self is the class
    static freezing() {
        return self(0)
    }

    // a getter: read as t.fahrenheit
    fahrenheit {
        return self.celsius * 9 / 5 + 32
    }
}

let t = Temperature.freezing()
print(t.fahrenheit)  // 32
```

A setter, `set name(value) { ... }`, runs when its property is assigned, so a class can check or
convert a value, or keep a related field up to date, behind ordinary property syntax. It pairs
with a getter of the same name, which gives the value back:

```js
class Account {
    init(owner) {
        self.owner = owner
        self._balance = 0
    }

    balance {
        return self._balance
    }

    set balance(amount) {
        if (amount < 0)
            throw "can't go below 0"
        self._balance = amount
    }
}

let a = Account("Ada")
a.balance = 50   // runs the setter
a.balance += 25  // getter, then setter
print(a.balance) // 75
```

- A setter takes exactly one parameter, with no default and not `...rest`. Whatever it returns
  is ignored: `a.balance = 50` gives 50, as any assignment does.
- Assignment, compound assignment (`+=` and the rest) and `++`/`--` all run the setter, and
  `base.balance = v` runs the superclass's. Setters are inherited and overridden like methods.
- Inside the setter, `self.balance = v` would run the setter again, so it keeps its value in a
  field of another name, by convention one starting with `_`.
- A getter without a setter is read-only: assigning it is an error, "'fahrenheit' has a getter
  but no setter." A setter without a getter is write-only, and reading it is an error.
- `static set name(value)` is a static setter, assigned on the class: `Config.level = "debug"`.
- `set` means a setter only before a name and `(` in a class body. Elsewhere it is an ordinary
  name, so a method called `set(key, value)` still works.

A class with an `iterate()` method can be looped over: `for (let item in basket)` runs over the list, set, map, string or [generator](functions.md#generators) that `basket.iterate()` returns, so an `iterate()` that yields hands out its items one at a time.

```js
class Basket {
    init() {
        self.items = []
    }

    add(item) {
        self.items.add(item)
        return self
    }

    iterate() {
        return self.items
    }
}

let basket = Basket()
basket.add("apple").add("pear")
for (let item in basket) print(item)
```

Static methods are inherited, so a subclass can call them too, with `self` meaning the subclass.

## Data classes

A data class is a class for a value made of a few fields. Its fields go in brackets after its name, written as parameters are, with hints and defaults:

```js
data class Line(
    product: string,
    qty: number,
    price: number = 0
) {
    total {
        return self.qty * self.price
    }
}

let tea = Line("tea", 2, 1.5)
// Line(product: "tea", qty: 2, price: 1.5)
print(tea)
// true
print(tea == Line("tea", 2, 1.5))
// a changed copy
let more = tea.with({ qty: 5 })
```

- The class gets an `init` taking its fields in order, which checks the arguments and their
  hints as any function does. The body, which may be left out (`data class Point(x, y)`), adds
  methods, getters and statics, but not its own `init`, setters or fields.
- Its instances can't be changed: assigning a field is an error, "Line is a data class, so its
  fields can't change; make a changed copy with .with({ qty: value })."
- Two instances are equal when they are of the same data class and their fields are equal, so
  they can be set items and map keys. They print as `Line(product: "tea", qty: 2, price: 1.5)`.
  A data class may still define its own `equals`, `hash` and `toString`.
- `with(changes)` makes a copy with the fields a map names changed, through `init`, so hints are
  checked again. A key that isn't a field is an error.
- A `match` arm can take one apart by its fields: `Line(p, q, _)`, and `let Point(x, y) = p` or
  `for (let Point(x, y) in points)` do the same. The pattern must give every field.
- A data class can't inherit from another class, and no class can inherit from it.
- `data` means a data class only before `class`; elsewhere it is an ordinary name.

## Traits

A trait gives methods to classes that aren't related by inheritance. A method with no body is
required, and a method with a body is a default. Give a required method hints, as
`compare(other): number` has, so the contract says what each class must take and give back:

```js
trait Comparable {
    compare(other): number

    between(low, high) {
        return low <= self and self <= high
    }
}

data class Money(pence) with Comparable {
    compare(other) {
        return self.pence - other.pence
    }
}

// true
print(Money(6).between(Money(5), Money(7)))
```

- A class takes traits after `with`, following its superclass if it has one:
  `class Child < Base with Comparable, Named`. Its own methods win over a trait's defaults, and
  a subclass inherits both.
- A class must have each required method, its own or inherited: "Bad doesn't have
  compare(other), which Comparable needs." The editor reports this as you type and offers to
  add the method.
- When two traits give a class defaults of the same name, the class must have its own: "A and B
  both give D a 'f', so it must have its own."
- `x is Comparable`, a hint `x: Comparable` and a match arm `Comparable c` accept an instance of
  any class taking the trait, or a subclass of one. The editor completes a trait's methods on a
  value hinted with it.
- A trait has methods and getters. It can't have fields, setters, static methods or `init`, and
  it can't be called: a class makes the instances.
- Inside a default, `self` is the instance, but private (`_name`) members of its class aren't
  reachable, as the trait isn't inside the class.
- `trait` starts a trait only before a name and `{`, and `with` means traits only in a class
  header; elsewhere both are ordinary names.
