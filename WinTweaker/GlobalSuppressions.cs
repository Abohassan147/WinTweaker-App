using System.Diagnostics.CodeAnalysis;

// Trim analysis: WinUI XAML-generated code uses RuntimeHelpers.RunClassConstructor with types
// the trimmer cannot statically analyze (IL2059). Suppress for the generated type info provider.
[assembly: UnconditionalSuppressMessage(
    "Trimming",
    "IL2059",
    Scope = "type",
    Target = "~T:WinTweaker.WinTweaker_XamlTypeInfo.XamlTypeInfoProvider")]

// Trim analysis: XAML-generated Connect(Int32,Object) wires event handlers that have [RequiresUnreferencedCode].
// The handlers are already annotated; the generated connector cannot be.
[assembly: UnconditionalSuppressMessage("Trimming", "IL2026", Scope = "member", Target = "~M:WinTweaker.Views.DebloatPage.Connect(System.Int32,System.Object)")]
