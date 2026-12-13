# Classes

[Documentation](../README.md) > Language reference

```js
class Shape {
  init(name) { self.name = name }                // 'init' runs when an instance is made
  describe() { return self.name + " with area " + self.area() }
}

class Circle < Shape {                           // '<' inherits
  init(radius) {
    base.init("Circle")                          // 'base' calls the superclass's version
    self.radius = radius
  }

  area() { return Math.PI * self.radius ^ 2 }
}

let c = Circle(2)
print(c.describe())
let describe = c.describe                        // a method taken from an instance keeps its 'self'
```

Calling a class makes an instance. Fields are created by assigning to them, on `self` or from outside, at any time. A field hides a method with the same name.

`is` tests whether a value is an instance of a class or of a class that inherits from it: with `class Circle < Shape`, `Circle(1) is Shape` is true, and `3 is Shape` is false. It works the same for a .NET type the host has added with `AddType` (see [Embedding](../embedding.md#types-scripts-can-create)). The right side must be a class; for the built-in kinds of value use `type(x) == "number"`. To test that a value is *not* of a class, write `!(x is Shape)`.

A method marked `static` belongs to the class rather than its instances, and a method written without parentheses is a getter, which runs when its property is read:

```js
class Temperature {
  init(celsius) { self.celsius = celsius }

  static freezing() { return self(0) }           // 'self' in a static method is the class
  fahrenheit { return self.celsius * 9 / 5 + 32 } // a getter: read as t.fahrenheit
}

print(Temperature.freezing().fahrenheit)          // 32
```

A class with an `iterate()` method can be looped over: `for (let item in basket)` runs over the list, set, map or string that `basket.iterate()` returns.

```js
class Basket {
  init() { self.items = [] }
  add(item) { self.items.add(item); return self }
  iterate() { return self.items }
}

for (let item in Basket().add("apple").add("pear")) print(item)
```

Static methods are inherited, so a subclass can call them too, with `self` meaning the subclass.
