# Enums

[Documentation](../README.md) > Language reference

An enum is a set of named values. Where a script would otherwise use strings such as
`"shipped"`, a misspelt name is an error rather than a value nothing matches, and nothing
confuses one set of names with another.

```js
enum Status { Pending, Shipped, Delivered }

let s = Status.Shipped
print(s)                         // Shipped
print(s == Status.Shipped)       // true
print(s == "Shipped")            // false: a member is never equal to a string
print(Status.values())           // [Pending, Shipped, Delivered]
print(Status.parse("pending"))   // Pending, or nil for a name it doesn't have
```

## Declaring an enum

`enum Name { ... }` lists the members, separated by commas or line breaks, with a trailing comma
allowed. Every member has a whole-number value: the first is 0 and each one after is one more
than the one before, unless it gives its own.

```js
enum Priority {
  Low = 1
  Normal                         // 2
  Urgent = 10,
}

print(Priority.Normal.value)     // 2
print(Priority.Urgent.name)      // Urgent
```

- An enum can be declared wherever a class can: at the top of a script, or inside a function or
  block, where it is local. It binds its name as a class does.
- Its members are made once, when the declaration runs. A function that declares an enum makes a
  new one each time it is called, whose members aren't equal to the last call's.
- Two members can't share a name, and none can be called `values` or `parse`. Values can repeat,
  and can be negative (`Cold = -2`).
- `enum` is a keyword only at the start of a statement, before a name and `{`. Anywhere else it is
  an ordinary name, so a variable or function called `enum` keeps working.
- Members have no methods or fields of their own. For values that carry data or behaviour, use a
  [class](classes.md).

## Using members

A member prints as its name, and `str(member)` gives the name. `type(member)` is `"enum"`, and
`type(Status)` is `"class"`.

| | |
|---|---|
| `member.name` | The name, as a string: `"Shipped"`. |
| `member.value` | The whole-number value: `1`. |
| `Status.values()` | The members, in the order they were declared. |
| `Status.parse(name)` | The member with that name, ignoring case, or `nil`. |
| `x is Status` | True when `x` is a member of `Status`. |

`==` is true only for the same member of the same enum, so `Status.Shipped == Other.Shipped` is
false even when both have the value 1. Compare a member with its name using `str(s) == "Shipped"`
or `s.name == "Shipped"`. Members work as map keys and in sets, and `Json.stringify` writes a
member as its name.

Reading a member the enum doesn't have is an error, "Status has no member 'Shiped'.", and the
editor reports it as you type, with a fix to the name it is closest to.

## Matching members

In a `match`, a dotted name with nothing after it is a value the subject must equal, so each arm
can name a member:

```js
fun label(s: Status) {
  return match (s) {
    Status.Pending => "waiting",
    Status.Shipped => "on its way",
    Status.Delivered => "here"
  }
}
```

`Status s` is still a class pattern, which fits any member of `Status` and names it `s`. A match
expression with no arm that fits is an error, so the editor warns when a match expression over a
value it knows is a `Status` leaves a member out and has no `_` arm.

## Hints and modules

An enum's name is a [type hint](functions.md): `fun ship(s: Status)` is checked when
the function is called, as a class hint is. An enum declared in an imported file is reached
through the module, `orders.Status.Shipped`, and matched the same way; like any global, an enum
whose name starts with `_` stays private to its file.

## Enums from a host

A .NET application running scripts can give them its own enums, which behave the same way and
also have `has` for flags enums. See [Embedding](../embedding.md#enums). Going the other way, a
host that reads a script's enum member as a `string` gets its name, as an `int` or `long` its
value, and otherwise a `ScriptValue`.
