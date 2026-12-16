namespace Smolt.Tooling;

/// <summary>Short descriptions of keywords, for hover and completion.</summary>
public static class KeywordDocs
{
    private static readonly Dictionary<string, string> Docs = new()
    {
        ["and"] = "Logical and: evaluates the right side only if the left is truthy.",
        ["or"] = "Logical or: evaluates the right side only if the left is falsy.",
        ["class"] = "Declares a class: class Name < Base { method() { ... } }",
        ["static"] =
            "Marks a method that belongs to the class rather than its instances: static origin() { ... }, called as Point.origin(). Inside it, self is the class.",
        ["set"] =
            "Declares a setter in a class body: set area(value) { ... } runs when c.area is assigned, alongside the getter area { return ... } that runs when it is read. A getter with no setter is read-only.",
        ["enum"] =
            "Declares an enum, a set of named values: enum Status { Pending, Shipped, Delivered }. Status.Shipped prints as Shipped and equals only itself; each member has a name and a whole-number value (from 0, or given as Low = 1). Status.values() lists the members and Status.parse(name) finds one.",
        ["data"] =
            "Declares a data class, whose fields are given after its name: data class Line(product, qty: number, price = 0). Line(\"tea\", 2) makes one; its fields can't change, two are equal when their fields are, it prints as Line(product: \"tea\", qty: 2, price: 0), line.with({ qty: 3 }) makes a changed copy, and match takes it apart with Line(p, q, _). A body { ... } may add methods and getters.",
        ["trait"] =
            "Declares a trait, methods that classes share without inheriting: trait Comparable { compare(other); lessThan(other) { return self.compare(other) < 0; } }. A method with no body is required; one with a body is given to each class taking the trait (class Money with Comparable) unless it has its own. 'x is Comparable' and the hint 'x: Comparable' accept an instance of any class that takes it.",
        ["with"] =
            "In a class header, the traits the class takes: class Money with Comparable, Printable { ... }. The class gets their methods and must have the ones they require.",
        ["import"] =
            "Runs another script once and names its globals: import \"shapes.smolt\" as shapes; then shapes.Circle(2). The path is relative to this file. import dotnet \"System.Text\" as text; names a .NET namespace's types instead, when the host allows it: text.StringBuilder().",
        ["fun"] = "Declares a function: fun name(a, b) { ... }",
        ["lambda"] =
            "An anonymous function: lambda (a, b) { return a + b; }. The shorter arrow form is (a, b) => a + b, or (a, b) => { ... } for several statements.",
        ["let"] = "Declares a variable: let name = value;",
        ["const"] =
            "Declares a constant, a variable that can't be assigned again: const rate = 0.2",
        ["if"] = "Runs a statement when a condition is truthy: if (cond) ... else ...",
        ["else"] = "The branch an if statement takes when its condition is falsy.",
        ["for"] =
            "A loop: for (let i = 0; i < n; i++) { ... }, or for (let x in items) { ... } over a list, set, map's keys or string.",
        ["in"] =
            "Names the collection a for loop walks: for (let x in items) { ... }. As an operator, x in items is true when items (a list or set) holds x, a map has the key x, or a string contains the text x.",
        ["is"] =
            "Tests a value's type: d is Discount is true when d is an instance of the class Discount or of a class that inherits from it, or an object or enum value of a type the host added, or a member of the enum d names.",
        ["while"] = "Repeats a statement while a condition is truthy.",
        ["break"] = "Leaves the innermost for or while loop.",
        ["continue"] = "Skips to the next iteration of the innermost loop.",
        ["try"] =
            "Runs a block and catches any error it raises: try { ... } catch (e) { ... }, with an optional finally { ... } that always runs after.",
        ["using"] =
            "Runs a block, then disposes of a value however the block ends: using (let reader = io.StreamReader(path)) { ... } closes the reader. The value is a .NET object that can be disposed, an instance whose class has dispose(), or nil.",
        ["finally"] =
            "The block after try (and catch) that runs however the try ends: normally, by return, break or continue, or with an error.",
        ["catch"] =
            "The block that runs when a try block raises an error. catch (e) names the thrown value, or an Error for a runtime error; catch (e: Type) takes only errors of that type, and catch (e if condition) only those the condition passes. A try may have several catches: the first that fits runs.",
        ["throw"] = "Raises an error with any value: throw \"message\";",
        ["yield"] =
            "Hands one value to whoever is going through the generator, and waits there until the next is wanted: yield n. A function with yield in it is a generator: calling it gives a generator, and its body runs a little at each next() or pass of a for loop. yield ...items hands on each item of a list, set or generator.",
        ["match"] =
            "Runs the first arm whose pattern fits: match (value) { 0 => ...; [a, b] => ...; Circle c => ...; Status.Shipped => ...; _ => ...; }",
        ["return"] = "Returns from a function, optionally with a value.",
        ["true"] = "The boolean true.",
        ["false"] = "The boolean false. Only false and nil are falsy.",
        ["nil"] = "The absence of a value. Only false and nil are falsy.",
        ["self"] = "The instance a method was called on.",
        ["base"] = "Calls the superclass's version of a method: base.name(...)",
    };

    public static string? For(string keyword) => Docs.GetValueOrDefault(keyword);
}
