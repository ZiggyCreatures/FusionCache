# FusionCache analyzers

Install `ZiggyCreatures.FusionCache.Analyzers` as an optional development dependency alongside FusionCache and its MemoryPack serializer. The package targets C# compilers based on Roslyn 4.8 or later and adds no runtime dependency.

Enable the MemoryPack check for the files whose caches use that serializer:

```editorconfig
[*.cs]
fusioncache_serializer = memorypack
```

`FC0001` warns at FusionCache `Set`, `GetOrSet`, `GetOrDefault` and `TryGet` calls (including async overloads and inferred type arguments) when the value is a source-declared managed type without `[MemoryPackable]`. Add the attribute and satisfy MemoryPack's partial-type requirements, or register a custom formatter.

Arrays and supported collection wrappers are checked through their element/type arguments. Primitive and unmanaged types, annotated types, unresolved generic parameters, interfaces, anonymous types and types declared in referenced assemblies are not warned about. This is a missing-attribute check, not a complete serialization validator: MemoryPack's generator validates members of annotated types.

Serializer selection is explicit: simply referencing MemoryPack does not enable the rule. The analyzer does not infer runtime DI configuration, named-cache selection, L2 usage or custom formatter registrations. Narrow the editorconfig glob when different files use different serializers. For an intentional custom formatter, suppress the advisory at the call site or configure `dotnet_diagnostic.FC0001.severity = none` for the applicable files.

For MemoryPack's supported types and custom formatter behavior, see the [MemoryPack documentation](https://github.com/Cysharp/MemoryPack#built-in-supported-types).

This first rule covers MemoryPack only; other serializers are not analyzed.
