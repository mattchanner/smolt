# Smolt.Modules

The contract for [Smolt](https://github.com/mattchanner/smolt) modules written in .NET. Reference
this package alone to write a module that Smolt scripts can import; it has no other dependencies.

```csharp
using Smolt.Modules;

[SmoltModule("Tax")]
public static class TaxModule
{
    [Doc("Adds tax to an amount.")]
    public static double Add(double amount) => amount * 1.2;
}
```

Build it, put the assembly beside the script (or in a `modules` folder), and import it:

```js
import "Tax.dll" as tax;
print tax.add(100);
```

Methods are named in camelCase in scripts, and `[Doc]` is what `help()`, hover and completion
show. See [Modules written in .NET](https://github.com/mattchanner/smolt/blob/main/docs/embedding.md)
for what converts to what.
