using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Marks tests whose result can depend on the operating system or processor, not only on our code: files,
/// paths and line endings, the CLI, culture data, the C runtime's sin/cos/pow, out-of-range number conversion,
/// and stack depth. macOS runs only these for pull requests and for the older targets on main.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class PlatformSensitiveAttribute : CategoryAttribute;
