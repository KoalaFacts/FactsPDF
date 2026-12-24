using System.Text.Json.Serialization;

namespace FactsPDF.CompatHost;

internal sealed record Family(string Name, string Regular, string Bold, string Italic, string BoldItalic, string[]? ExtraFaces = null);

internal sealed record HostEnvironment(Family[] Families, Dictionary<string, string> Generics, string DefaultFamily, string? Platform = null);

internal sealed record HostResource(string Kind, string Name, string Path);

internal sealed record HostRequest(string Id, string Html, HostResource[]? Resources = null);

internal sealed record HostResponse(
    string Id,
    string? Pdf = null,
    string? Code = null,
    string? Message = null,
    string? Crash = null);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(HostEnvironment))]
[JsonSerializable(typeof(HostRequest))]
[JsonSerializable(typeof(HostResponse))]
internal sealed partial class HostJsonContext : JsonSerializerContext;

internal sealed class Renderer
{
    private const int MaxFontResources = 32;
    private const int MaxCachedResourceFonts = 128;
    private readonly PdfWriter baseWriter;
    private readonly Dictionary<string, PdfFont?> resourceFontCache = new(StringComparer.Ordinal);

    public Renderer(HostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var families = environment.Families ?? [];
        var generics = environment.Generics;
        var writer = Pdf.Write().WithTaggedPdf(false).WithStrict(false);
        if (families.Length > 0 || (generics is { Count: > 0 }) || !string.IsNullOrWhiteSpace(environment.DefaultFamily))
        {
            var loaded = new Dictionary<string, PdfFont>(StringComparer.Ordinal);
            PdfFont LoadFont(string path)
            {
                var full = Path.GetFullPath(path);
                if (!loaded.TryGetValue(full, out var font))
                {
                    font = PdfFont.FromFile(full);
                    loaded[full] = font;
                }

                return font;
            }

            writer = writer.WithFonts(setup =>
            {
                setup.MatchChromeOn(environment.Platform switch
                {
                    null or "linux" => ChromePlatform.Linux,
                    "windows" => ChromePlatform.Windows,
                    "macos" => ChromePlatform.MacOS,
                    var other => throw new ArgumentException($"Unknown platform '{other}'.", nameof(environment)),
                });
                var byFamily = new Dictionary<string, (PdfFont Regular, PdfFont Bold, PdfFont Italic, PdfFont BoldItalic)>(
                    StringComparer.OrdinalIgnoreCase);

                var resolvedFamilies = new List<(PdfFont Regular, PdfFont Bold, PdfFont Italic, PdfFont BoldItalic)>(families.Length);
                foreach (var family in families)
                {
                    var regular = LoadFont(family.Regular);
                    var bold = LoadFont(family.Bold);
                    var italic = LoadFont(family.Italic);
                    var boldItalic = LoadFont(family.BoldItalic);
                    var uniqueFonts = new List<PdfFont>(4 + (family.ExtraFaces?.Length ?? 0));
                    void AddUnique(PdfFont f)
                    {
                        if (!uniqueFonts.Contains(f)) uniqueFonts.Add(f);
                    }
                    AddUnique(regular);
                    AddUnique(bold);
                    AddUnique(italic);
                    AddUnique(boldItalic);
                    if (family.ExtraFaces is { Length: > 0 } extraFaces)
                    {
                        foreach (var extraFace in extraFaces)
                        {
                            AddUnique(LoadFont(extraFace));
                        }
                    }
                    setup.Family(family.Name, [.. uniqueFonts]);
                    var quad = (regular, bold, italic, boldItalic);
                    resolvedFamilies.Add(quad);
                    byFamily.TryAdd(family.Name.Trim(), quad);
                }

                if (generics is not null)
                {
                    foreach (var generic in generics)
                    {
                        setup.Generic(generic.Key, generic.Value);
                    }
                }

                if (!string.IsNullOrWhiteSpace(environment.DefaultFamily))
                {
                    var defaultName = environment.DefaultFamily.Trim();
                    if (!byFamily.TryGetValue(defaultName, out var fallback))
                    {
                        throw new ArgumentException(
                            $"Default family '{environment.DefaultFamily}' is not declared.",
                            nameof(environment));
                    }

                    // FactsPDF caps the four default chains at 8 fonts total; start every role
                    // with DefaultFamily and distribute unique fallback faces round-robin.
                    List<PdfFont> regularChain = [fallback.Regular];
                    List<PdfFont> boldChain = [fallback.Bold];
                    List<PdfFont> italicChain = [fallback.Italic];
                    List<PdfFont> boldItalicChain = [fallback.BoldItalic];
                    var total = 4;
                    foreach (var entry in resolvedFamilies)
                    {
                        if (total >= 8) break;
                        List<(List<PdfFont> Chain, PdfFont Font)> slots =
                        [
                            (regularChain, entry.Regular),
                            (boldChain, entry.Bold),
                            (italicChain, entry.Italic),
                            (boldItalicChain, entry.BoldItalic),
                        ];
                        foreach (var (chain, font) in slots)
                        {
                            if (total >= 8) break;
                            if (!chain.Contains(font))
                            {
                                chain.Add(font);
                                total++;
                            }
                        }
                    }

                    setup.Regular([.. regularChain])
                        .Bold([.. boldChain])
                        .Italic([.. italicChain])
                        .BoldItalic([.. boldItalicChain]);
                }
            });
        }

        baseWriter = writer;
    }

    public HostResponse Render(HostRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            var writer = baseWriter;
            if (request.Resources is { Length: > 0 } resources)
            {
                var seenPaths = new Dictionary<(string Kind, string Name), string>();
                var collidingKeys = new HashSet<(string Kind, string Name)>();
                foreach (var resource in resources)
                {
                    if (resource.Kind == "asset")
                    {
                        continue;
                    }
                    var key = (resource.Kind, resource.Name);
                    var fullPath = Path.GetFullPath(resource.Path);
                    if (seenPaths.TryGetValue(key, out var existingPath))
                    {
                        if (!string.Equals(existingPath, fullPath, StringComparison.Ordinal))
                        {
                            collidingKeys.Add(key);
                        }
                    }
                    else
                    {
                        seenPaths[key] = fullPath;
                    }
                }

                var boundKeys = new HashSet<(string Kind, string Name)>();
                var boundFonts = 0;
                foreach (var resource in resources)
                {
                    if (resource.Kind == "asset")
                    {
                        continue;
                    }
                    var key = (resource.Kind, resource.Name);
                    if (collidingKeys.Contains(key) || !boundKeys.Add(key))
                    {
                        continue;
                    }

                    switch (resource.Kind)
                    {
                        case "image":
                            if (IsValidImageName(resource.Name))
                            {
                                try
                                {
                                    writer = writer.WithImage(resource.Name, PdfImage.FromFile(resource.Path));
                                }
                                catch (FactsPdfException)
                                {
                                    // Leave unloadable/unsupported images unbound so unused references (e.g. srcset) do not fail rendering.
                                }
                            }
                            break;
                        case "stylesheet":
                            try
                            {
                                writer = writer.WithStylesheet(resource.Name, File.ReadAllText(resource.Path));
                            }
                            catch (ArgumentException)
                            {
                                // Leave invalid stylesheet names unbound so FactsPDF emits its documented refusal code.
                            }
                            break;
                        case "font":
                            if (boundFonts < MaxFontResources && IsValidFontResourceName(resource.Name))
                            {
                                var font = TryLoadResourceFont(resource.Path);
                                if (font is not null)
                                {
                                    try
                                    {
                                        writer = writer.WithFontResource(resource.Name, font);
                                        boundFonts++;
                                    }
                                    catch (ArgumentException)
                                    {
                                        // Leave invalid font resource names unbound so FactsPDF emits FPDF1508.
                                    }
                                }
                            }
                            break;
                        default:
                            throw new ArgumentException($"Unknown resource kind '{resource.Kind}'.", nameof(request));
                    }
                }
            }

            var pdf = writer.ToBytes(request.Html);
            return new HostResponse(request.Id, Pdf: Convert.ToBase64String(pdf));
        }
        catch (FactsPdfException ex)
        {
            var prefix = $"{ex.Code}: ";
            var message = ex.Message.StartsWith(prefix, StringComparison.Ordinal)
                ? ex.Message[prefix.Length..]
                : ex.Message;
            return new HostResponse(request.Id, Code: ex.Code, Message: message);
        }
        catch (Exception ex)
        {
            return new HostResponse(request.Id, Crash: FormatCrash(ex));
        }
    }

    private PdfFont? TryLoadResourceFont(string path)
    {
        var full = Path.GetFullPath(path);
        if (!resourceFontCache.TryGetValue(full, out var font))
        {
            try
            {
                font = PdfFont.FromFile(full);
            }
            catch (FactsPdfException)
            {
                font = null;
            }
            if (resourceFontCache.Count >= MaxCachedResourceFonts)
            {
                resourceFontCache.Clear();
            }
            resourceFontCache[full] = font;
        }

        return font;
    }

    private static bool IsValidImageName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 128)
        {
            return false;
        }
        var first = name[0];
        if (!IsAsciiLetterOrDigit(first))
        {
            return false;
        }
        for (var i = 1; i < name.Length; i++)
        {
            var c = name[i];
            if (!IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-'))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsAsciiLetterOrDigit(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9');

    private static bool IsValidFontResourceName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 2048)
        {
            return false;
        }
        foreach (var c in name)
        {
            if (c is <= ' ' or > '~')
            {
                return false;
            }
        }
        return true;
    }

    private static string FormatCrash(Exception ex)
    {
        var type = ex.GetType().FullName ?? ex.GetType().Name;
        var firstFrame = ex.StackTrace?
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        return string.IsNullOrEmpty(firstFrame)
            ? $"{type}: {ex.Message}"
            : $"{type}: {ex.Message} {firstFrame}";
    }
}
